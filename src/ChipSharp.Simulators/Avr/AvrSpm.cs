// ChipSharp's own code, not avr8js's: self-programming (SPM) as the ATmega328P and the ATmega32U4 do it, for chipsim's
// --boot runs (docs/contributing/chipsim-avr.md, phase 3). avr8js runs SPM as nothing; a bootloader writes the flash
// with it. The facts are the datasheets' chapter "Boot Loader Support - Read-While-Write Self-Programming" (ATmega328P,
// Atmel-7810D; the ATmega32U4, Atmel-7766J, the same for these points):
//  - SPMCSR (data 0x57): SPMIE, RWWSB, SIGRD, RWWSRE, BLBSET, PGWRT, PGERS, SPMEN (SELFPRGEN on the 328P). SPMEN
//    written with one or none of the others gives the next SPM, within four cycles, its meaning: alone, R1:R0 into the
//    temporary page buffer at Z; with PGERS, the page Z points at erased; with PGWRT, the buffer written into it; with
//    RWWSRE, the RWW section readable again (and the buffer erased); with BLBSET, R0 into the boot lock bits. SPMEN
//    clears when the SPM is done, or after four cycles with none; during a page erase or write it, and PGERS or PGWRT,
//    stay set until the operation is done.
//  - BLBSET or SIGRD with SPMEN: an LPM within three cycles reads a fuse or lock byte (Z: 0 the low fuse, 1 the lock
//    bits, 2 the extended fuse, 3 the high fuse) or the signature row (Z: 0, 2, 4 the signature's bytes).
//  - The page: 64 words (128 bytes) on both chips, Z's bits 13:7 (PCPAGE); the word in it, Z's bits 6:1 (PCWORD).
//  - A page erase or write takes 3.7 to 4.5 ms (tWD_FLASH); here 4 ms. Of a page in the RWW section (below the NRWW
//    section, the upper 4 KB) the CPU goes on running from the NRWW section, RWWSB set until RWWSRE; of a page in the
//    NRWW section the CPU is halted until it is done.
//  - SPM runs only from the boot section; from the application section it does nothing. The boot lock bits a board's
//    bootloader is burnt with keep SPM from writing the boot section (boards.txt's lock byte: the Uno's and the Nano's
//    0x0F, BLB1 mode 3; the Pro Micro's 0x2F, BLB1 mode 2; both "SPM is not allowed to write to the Boot Loader
//    section").
// A bit of a written word goes from 1 to 0 only, as a flash cell does (a page not erased keeps its zeros), and a buffer
// word written twice keeps both writes' zeros, as W6b's model had it. A page written counts as filled flash
// (AtmegaChip's loaded words), a page erased as erased.

using System.Globalization;

namespace ChipSharp.Simulators.Avr;

/// <summary>A board's fuse and lock bytes, as a bootloader reads them with BLBSET.</summary>
/// <param name="Low">The low fuse byte.</param>
/// <param name="High">The high fuse byte (BOOTSZ, BOOTRST).</param>
/// <param name="Extended">The extended fuse byte.</param>
/// <param name="Lock">The lock byte, its unused bits read as 1.</param>
public sealed record AvrFuses(byte Low, byte High, byte Extended, byte Lock);

/// <summary>
/// SPM and the reads BLBSET and SIGRD give (ChipSharp's own, on in a --boot run only): AtmegaChip's run loop hands it
/// each instruction first (<see cref="Step"/>); it runs SPM, and LPM when a fuse or signature read is armed, and leaves
/// every other instruction to <see cref="AvrInstruction"/>.
/// </summary>
public sealed class AvrSpm
{
    /// <summary>SPMCSR's data address, on both chips.</summary>
    public const int SPMCSR = 0x57;

    /// <summary>The words of a flash page, on both chips.</summary>
    public const int PageWords = 64;

    /// <summary>The first word of the NRWW section, on both chips (the upper 4 KB).</summary>
    public const int NrwwStart = 0x3800;

    private const int SPMIE = 0x80;
    private const int RWWSB = 0x40;
    private const int SIGRD = 0x20;
    private const int RWWSRE = 0x10;
    private const int BLBSET = 0x08;
    private const int PGWRT = 0x04;
    private const int PGERS = 0x02;
    private const int SPMEN = 0x01;
    private const int Operations = SIGRD | RWWSRE | BLBSET | PGWRT | PGERS | SPMEN;
    private const double WriteMilliseconds = 4;

    private readonly AvrCpu _cpu;
    private readonly ushort[] _program;
    private readonly bool[] _loaded;
    private readonly int _bootStart;
    private readonly double _clockHz;
    private readonly AvrFuses _fuses;
    private readonly byte[] _signature;
    private readonly Action<string> _print;
    private readonly ushort[] _buffer = new ushort[PageWords];
    private readonly HashSet<string> _said = [];
    private long _armedAt = long.MinValue;
    private bool _busy;

    /// <summary>
    /// SPM on <paramref name="cpu"/>, writing <paramref name="program"/> (and marking <paramref name="loaded"/>), for a boot
    /// section from word <paramref name="bootStart"/>; <paramref name="fuses"/> and <paramref name="signature"/> are what
    /// BLBSET and SIGRD read.
    /// </summary>
    public AvrSpm(AvrCpu cpu, ushort[] program, bool[] loaded, int bootStart, double clockHz, AvrFuses fuses, byte[] signature,
        Action<string> print)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(fuses);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(print);
        _cpu = cpu;
        _program = program;
        _loaded = loaded;
        _bootStart = bootStart;
        _clockHz = clockHz;
        _fuses = fuses;
        _signature = signature;
        _print = print;
        Array.Fill(_buffer, (ushort)0xffff);
        cpu.WriteHooks[SPMCSR] = (value, _, _, _) =>
        {
            Expire();
            if (_busy)
            {
                // a page erase or write going on: only SPMIE can change
                cpu.Data[SPMCSR] = (byte)((cpu.Data[SPMCSR] & ~SPMIE) | (value & SPMIE));
                return true;
            }

            cpu.Data[SPMCSR] = (byte)((value & ~RWWSB) | (cpu.Data[SPMCSR] & RWWSB));
            if ((value & SPMEN) != 0)
            {
                _armedAt = cpu.Cycles;
            }

            return true;
        };
        cpu.ReadHooks[SPMCSR] = _ =>
        {
            Expire();
            return cpu.Data[SPMCSR];
        };
    }

    /// <summary>The pages SPM erased.</summary>
    public int PagesErased { get; private set; }

    /// <summary>The pages SPM wrote.</summary>
    public int PagesWritten { get; private set; }

    /// <summary>
    /// Runs the instruction at the PC when it is SPM, or LPM with a fuse or signature read armed: true when it did (the PC
    /// past it, its cycles counted); false for any other, which <see cref="AvrInstruction.Execute"/> runs.
    /// </summary>
    public bool Step(int opcode)
    {
        if (opcode == 0x95e8)
        {
            Spm();
            _cpu.Pc++;
            _cpu.Cycles++;
            return true;
        }

        // LPM (R0), LPM Rd, Z and LPM Rd, Z+ within three cycles of BLBSET or SIGRD with SPMEN
        var lpm = opcode == 0x95c8 || (opcode & 0xfe0e) == 0x9004;
        if (!lpm || _busy || _cpu.Cycles - _armedAt > 3 || (_cpu.Data[SPMCSR] & SPMEN) == 0 ||
            (_cpu.Data[SPMCSR] & (BLBSET | SIGRD)) == 0)
        {
            return false;
        }

        var data = _cpu.Data;
        var z = data[30] | (data[31] << 8);
        var value = (data[SPMCSR] & BLBSET) != 0
            ? (z & 3) switch { 0 => _fuses.Low, 1 => _fuses.Lock, 2 => _fuses.Extended, _ => _fuses.High }
            : (z & 1) == 0 && z >> 1 < _signature.Length ? _signature[z >> 1] : (byte)0xff;
        var target = opcode == 0x95c8 ? 0 : (opcode & 0x1f0) >> 4;
        data[target] = value;
        if ((opcode & 0xfe0f) == 0x9005)
        {
            z = (z + 1) & 0xffff;
            data[30] = (byte)z;
            data[31] = (byte)(z >> 8);
        }

        data[SPMCSR] &= unchecked((byte)~(SPMEN | BLBSET | SIGRD));
        _cpu.Pc++;
        _cpu.Cycles += 3;
        return true;
    }

    /// <summary>A reset: the temporary page buffer erased, SPMCSR 0 (an erase or write under way still finishes).</summary>
    public void Reset()
    {
        Array.Fill(_buffer, (ushort)0xffff);
        _armedAt = long.MinValue;
        if (!_busy)
        {
            _cpu.Data[SPMCSR] = 0;
        }
    }

    // SPMEN and the operation's bit clear four cycles after the write when no SPM came (not during an erase or write)
    private void Expire()
    {
        if (!_busy && _armedAt != long.MinValue && _cpu.Cycles - _armedAt > 4)
        {
            _cpu.Data[SPMCSR] &= unchecked((byte)~Operations);
            _armedAt = long.MinValue;
        }
    }

    private void Spm()
    {
        var pc = _cpu.Pc;
        if (pc < _bootStart)
        {
            Once("application", $"SPM at {Hex(pc)}, in the application section: the chip runs SPM only from the boot section, so it does nothing");
            return;
        }

        Expire();
        var control = _cpu.Data[SPMCSR];
        if (_busy || (control & SPMEN) == 0)
        {
            return; // SPMEN not written within four cycles, or the flash busy: no meaning
        }

        var data = _cpu.Data;
        var z = data[30] | (data[31] << 8);
        var page = (z >> 1) & ~(PageWords - 1) & (_program.Length - 1);
        switch (control & (SIGRD | RWWSRE | BLBSET | PGWRT | PGERS))
        {
            case 0:
                // the temporary page buffer: R1:R0 at Z's word in the page
                _buffer[(z >> 1) & (PageWords - 1)] &= (ushort)(data[0] | (data[1] << 8));
                Done();
                break;
            case PGERS:
            case PGWRT:
                var erase = (control & PGERS) != 0;
                if (page >= _bootStart)
                {
                    Once("locked", $"SPM {(erase ? "page erase" : "page write")} of the boot section ({Hex(page)}): the boot lock " +
                        "bits the board's bootloader is burnt with keep SPM from writing it, so nothing is written");
                    Done();
                    break;
                }

                var words = new ushort[PageWords];
                _buffer.CopyTo(words, 0);
                if (!erase)
                {
                    Array.Fill(_buffer, (ushort)0xffff); // the buffer is erased once written
                }

                var cycles = (long)Math.Round(WriteMilliseconds * _clockHz / 1000);
                if (page < NrwwStart)
                {
                    // the RWW section: the CPU goes on (from the NRWW section), the flash busy, RWWSB set until RWWSRE
                    _busy = true;
                    data[SPMCSR] = (byte)((control & (SPMIE | PGERS | PGWRT | SPMEN)) | RWWSB);
                    _cpu.AddClockEvent(() =>
                    {
                        Program(page, erase, words);
                        _busy = false;
                        _armedAt = long.MinValue;
                        _cpu.Data[SPMCSR] &= unchecked((byte)~(PGERS | PGWRT | SPMEN));
                    }, cycles);
                }
                else
                {
                    // the NRWW section: the CPU halted until it is done
                    Program(page, erase, words);
                    _cpu.Cycles += cycles;
                    Done();
                }

                break;
            case RWWSRE:
                data[SPMCSR] &= unchecked((byte)~RWWSB);
                Array.Fill(_buffer, (ushort)0xffff);
                Done();
                break;
            case BLBSET:
                Once("lock", "SPM with BLBSET: the boot lock bits stay as the board's bootloader is burnt with (not modelled)");
                Done();
                break;
            default:
                Done(); // SIGRD with SPM, or more than one operation: no effect
                break;
        }
    }

    private void Done()
    {
        _cpu.Data[SPMCSR] &= unchecked((byte)~Operations);
        _armedAt = long.MinValue;
    }

    private void Program(int page, bool erase, ushort[] words)
    {
        for (var i = 0; i < PageWords; i++)
        {
            if (erase)
            {
                _program[page + i] = 0xffff;
                _loaded[page + i] = false;
            }
            else
            {
                _program[page + i] &= words[i];
                _loaded[page + i] = true;
            }
        }

        if (erase)
        {
            PagesErased++;
        }
        else
        {
            PagesWritten++;
        }
    }

    private void Once(string key, string text)
    {
        if (_said.Add(key))
        {
            _print(text);
        }
    }

    private static string Hex(int word) => $"0x{(word * 2).ToString("x4", CultureInfo.InvariantCulture)}";
}
