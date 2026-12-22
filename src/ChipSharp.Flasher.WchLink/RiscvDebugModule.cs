using System.Globalization;

namespace ChipSharp.Flasher.WchLink;

/// <summary>
/// The few compressed RISC-V instructions (the "C" extension, RVC) the debug module's programs are made of, encoded as the
/// RISC-V Instruction Set Manual, Volume I (Unprivileged ISA), chapter 16 "C" Standard Extension for Compressed
/// Instructions, Version 2.0, gives them: c.lw and c.sw (16.3, their registers x8 to x15, an offset a multiple of 4 from 0 to
/// 124), c.addi and c.andi (16.5), c.bnez (16.4, an even offset from -256 to 254 bytes) and c.ebreak (16.7). The CH32V003's
/// core (QingKe V2A, RV32EC) runs them; its registers are x0 to x15.
/// </summary>
internal static class Rvc
{
    /// <summary>c.lw rd, offset(rs1): loads the word at rs1 + offset into rd.</summary>
    public static ushort Lw(int rd, int rs1, int offset) => (ushort)((0b010 << 13) | MemoryOperands(rd, rs1, offset));

    /// <summary>c.sw rs2, offset(rs1): stores rs2 at rs1 + offset.</summary>
    public static ushort Sw(int rs2, int rs1, int offset) => (ushort)((0b110 << 13) | MemoryOperands(rs2, rs1, offset));

    /// <summary>c.addi rd, value: adds <paramref name="value"/> (-32 to 31, not 0) to rd.</summary>
    public static ushort Addi(int rd, int value)
    {
        if (rd is < 1 or > 15 || value is < -32 or > 31 || value == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "c.addi takes x1 to x15 and -32 to 31, not 0");
        }

        return (ushort)(((value >> 5) & 1) << 12 | rd << 7 | (value & 31) << 2 | 0b01);
    }

    /// <summary>c.andi rd, value: ands rd (x8 to x15) with <paramref name="value"/> (-32 to 31).</summary>
    public static ushort Andi(int rd, int value)
    {
        if (value is < -32 or > 31)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "c.andi takes -32 to 31");
        }

        return (ushort)((0b100 << 13) | ((value >> 5) & 1) << 12 | 0b10 << 10 | Compressed(rd) << 7 | (value & 31) << 2 | 0b01);
    }

    /// <summary>c.bnez rs1, offset: branches by <paramref name="offset"/> bytes (from this instruction) while rs1 is not 0.</summary>
    public static ushort Bnez(int rs1, int offset)
    {
        if (offset is < -256 or > 254 || (offset & 1) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "c.bnez branches by an even -256 to 254 bytes");
        }

        var o = offset & 0x1ff;
        return (ushort)((0b111 << 13) | ((o >> 8) & 1) << 12 | ((o >> 3) & 3) << 10 | Compressed(rs1) << 7
            | ((o >> 6) & 3) << 5 | ((o >> 1) & 3) << 3 | ((o >> 5) & 1) << 2 | 0b01);
    }

    /// <summary>c.ebreak: back into the debug module, the end of a program.</summary>
    public const ushort Ebreak = 0x9002;

    /// <summary>The register, offset and base fields c.lw and c.sw share.</summary>
    private static int MemoryOperands(int register, int rs1, int offset)
    {
        if (offset is < 0 or > 124 || (offset & 3) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "c.lw and c.sw take a multiple of 4 from 0 to 124");
        }

        return ((offset >> 3) & 7) << 10 | Compressed(rs1) << 7 | ((offset >> 2) & 1) << 6 | ((offset >> 6) & 1) << 5
            | Compressed(register) << 2;
    }

    /// <summary>The 3-bit number of x8 to x15, which the compressed forms' register fields hold.</summary>
    private static int Compressed(int register) => register is >= 8 and <= 15
        ? register - 8
        : throw new ArgumentOutOfRangeException(nameof(register), "a compressed instruction's register is x8 to x15");
}

/// <summary>
/// A program for the debug module's program buffer: compressed instructions (<see cref="Rvc"/>), two to a 32-bit word,
/// the first in its low half, padded with c.ebreak.
/// </summary>
internal sealed class DebugProgram
{
    public DebugProgram(string name, params ushort[] instructions)
    {
        Name = name;
        var count = (instructions.Length + 1) / 2;
        var words = new uint[count];
        for (var i = 0; i < count; i++)
        {
            uint low = instructions[2 * i];
            uint high = 2 * i + 1 < instructions.Length ? instructions[(2 * i) + 1] : Rvc.Ebreak;
            words[i] = (high << 16) | low;
        }

        Words = words;
    }

    /// <summary>What it does, for traces.</summary>
    public string Name { get; }

    /// <summary>The program buffer's words, from progbuf0.</summary>
    public IReadOnlyList<uint> Words { get; }

    public override string ToString() => Name;
}

/// <summary>
/// The chip's RISC-V debug module, as the RISC-V External Debug Support specification, version 0.13.2
/// (https://github.com/riscv/riscv-debug-spec, its release of 0.13) describes it, reached through the WCH-LinkE's
/// debug-module access (<see cref="WchLinkProbe"/>): dmcontrol (16) to halt the core (haltreq), reset the chip (ndmreset)
/// and run it again (resumereq); dmstatus (17) to see it halted (allhalted) or running (allrunning, allresumeack);
/// abstract commands (command, 23; abstractcs, 22, with busy and cmderr) that access the core's registers and run the
/// program buffer (progbuf0, 32, on: postexec); data0 and data1 (4 and 5), the commands' arguments; and abstractauto (24),
/// whose autoexecdata bit 0 runs the command again whenever data0 is read or written (sections 3.6 Abstract Commands,
/// 3.12 Debug Module Registers).
/// <para>
/// The CH32V003's core (QingKe V2A) has no abstract memory access: memory is read and written by small programs in the
/// program buffer, which find data0 and data1 in memory, at 0xe0000000 + hartinfo's dataaddr (and 4 more). That is
/// minichlink's way (ch32v003fun, MIT: minichlink/minichlink.c, StaticUpdatePROGBUFRegs, DefaultWriteWord,
/// DefaultReadWord: the command that only runs the program, autoexec on data0, data0 and data1 in memory, compressed
/// instructions two to a word); the programs here are ChipSharp's own. Once <see cref="Prepare"/> has run, the core's x10
/// holds data0's address and the command register runs the program buffer, so that writing data0 runs it once:
/// <see cref="Poke"/> writes a word (data1 the address, data0 the value), <see cref="Peek"/> reads one,
/// <see cref="Feed"/> runs a program once for each word of a block, <see cref="ReadWords"/> reads a block. Errors are
/// kept by the debug module until cleared (cmderr; no command runs while it is set), so <see cref="Check"/> after each
/// step finds any.
/// </para>
/// </summary>
internal sealed class RiscvDebugModule(WchLinkProbe probe, Action<int> delay)
{
    /// <summary>The debug module's registers (their DMI addresses).</summary>
    public const byte Data0 = 0x04, Data1 = 0x05, DmControl = 0x10, DmStatus = 0x11, HartInfo = 0x12, AbstractCs = 0x16,
        Command = 0x17, AbstractAuto = 0x18, ProgBuf0 = 0x20;

    /// <summary>dmcontrol's bits.</summary>
    public const uint HaltReq = 1u << 31, ResumeReq = 1u << 30, NdmReset = 1u << 1, DmActive = 1u;

    /// <summary>dmstatus's bits.</summary>
    public const uint AllResumeAck = 1u << 17, AllRunning = 1u << 11, AllHalted = 1u << 9;

    /// <summary>abstractcs's bits: busy, and cmderr (bits 10 to 8, cleared by writing ones).</summary>
    public const uint Busy = 1u << 12, CmdErr = 7u << 8;

    /// <summary>The abstract command "access register" (cmdtype 0) with 32-bit registers (aarsize 2), and its bits.</summary>
    public const uint Access32 = 2u << 20, PostExec = 1u << 18, Transfer = 1u << 17, Write = 1u << 16;

    /// <summary>The register number of x0 in an access-register command (x8 is this + 8).</summary>
    public const uint Gpr = 0x1000;

    /// <summary>Where data0 is in memory, from hartinfo's dataaddr (minichlink's 0xe0000000 | dataaddr).</summary>
    private const uint DataBase = 0xe0000000;

    /// <summary>The register the programs find data0's address in (x10, a0); data1's is 4 more.</summary>
    public const int DataRegister = 10;

    /// <summary>Writes a word: the value from data0, the address from data1.</summary>
    public static readonly DebugProgram WriteProgram = new("write a word",
        Rvc.Lw(8, DataRegister, 0), // x8 = the value (data0)
        Rvc.Lw(9, DataRegister, 4), // x9 = the address (data1)
        Rvc.Sw(8, 9, 0), // write it
        Rvc.Ebreak);

    /// <summary>Reads a word: the address from data1, the word into data0.</summary>
    public static readonly DebugProgram ReadProgram = new("read a word",
        Rvc.Lw(9, DataRegister, 4), // x9 = the address (data1)
        Rvc.Lw(8, 9, 0), // x8 = the word there
        Rvc.Sw(8, DataRegister, 0), // into data0
        Rvc.Ebreak);

    /// <summary>Reads a word and moves on: the address from data1, the word into data0, the address of the next into data1.</summary>
    public static readonly DebugProgram ReadNextProgram = new("read the next word",
        Rvc.Lw(9, DataRegister, 4), // x9 = the address (data1)
        Rvc.Lw(8, 9, 0), // x8 = the word there
        Rvc.Sw(8, DataRegister, 0), // into data0
        Rvc.Addi(9, 4), // the next word's address
        Rvc.Sw(9, DataRegister, 4), // into data1
        Rvc.Ebreak);

    /// <summary>Nothing: what the program buffer holds while the registers are set up.</summary>
    private static readonly DebugProgram NothingProgram = new("nothing", Rvc.Ebreak);

    private DebugProgram? _loaded;
    private uint? _data1;

    /// <summary>True when data0 holds the word at <see cref="_data1"/>, read by the program the last read of data0 ran.</summary>
    private bool _fresh;

    /// <summary>
    /// Halts the chip's core straight out of a reset, so that no instruction of the program in its flash runs while it is
    /// written: the debug module on (dmactive), the chip reset with the halt asked for (ndmreset and haltreq), then out of
    /// the reset, haltreq held, until dmstatus says it is halted (allhalted). minichlink halts a CH32V003 for writing so
    /// (its HALT_MODE_HALT_AND_RESET).
    /// </summary>
    public void Halt()
    {
        probe.Write(DmControl, DmActive);
        probe.Write(DmControl, HaltReq | NdmReset | DmActive);
        probe.Write(DmControl, HaltReq | DmActive);
        delay(10);
        for (var i = 0; ; i++)
        {
            var status = probe.Read(DmStatus);
            if ((status & AllHalted) != 0)
            {
                break;
            }

            if (i == 50)
            {
                throw new WchLinkException(WchLinkFault.NotHalted, string.Create(CultureInfo.InvariantCulture,
                    $"dmstatus stayed {status} after the halt request"));
            }

            delay(1);
        }

        _loaded = null;
        _data1 = null;
        _fresh = false;
    }

    /// <summary>
    /// Readies the abstract commands for the programs, the core halted: errors cleared, autoexec off, x10 data0's address
    /// (from hartinfo), the core's registers <paramref name="registers"/> what a caller's programs need, then the command
    /// register left running the program buffer (postexec) and autoexec on for data0.
    /// </summary>
    public void Prepare(params (int Register, uint Value)[] registers)
    {
        probe.Write(AbstractCs, CmdErr);
        probe.Write(AbstractAuto, 0);
        Load(NothingProgram);
        var data0 = DataBase | (probe.Read(HartInfo) & 0x7ff);
        Register(DataRegister, data0);
        foreach (var (register, value) in registers)
        {
            Register(register, value);
        }

        probe.Write(Command, Access32 | PostExec);
        probe.Write(AbstractAuto, 1);
        Check();
    }

    /// <summary>Writes the word <paramref name="value"/> at <paramref name="address"/> (<see cref="WriteProgram"/>).</summary>
    public void Poke(uint address, uint value)
    {
        Load(WriteProgram);
        Address(address);
        probe.Write(Data0, value);
        _fresh = false;
    }

    /// <summary>
    /// The word at <paramref name="address"/> (<see cref="ReadProgram"/>): data1 the address, the program run, data0 read.
    /// Reading data0 runs the program again, so reading the same address again (a register polled) is one read of data0,
    /// whose word is from the run the read before started.
    /// </summary>
    public uint Peek(uint address)
    {
        if (!(_fresh && _loaded == ReadProgram && _data1 == address))
        {
            Load(ReadProgram);
            Address(address);
            probe.Write(Command, Access32 | PostExec);
        }

        var value = probe.Read(Data0);
        _fresh = true;
        return value;
    }

    /// <summary>
    /// Runs <paramref name="program"/> once for each of <paramref name="words"/>: data1 <paramref name="address"/> first,
    /// then data0 each word in turn. The program must take its value from data0 and its address from data1, and leave the
    /// next address (4 more) in data1.
    /// </summary>
    public void Feed(DebugProgram program, uint address, ReadOnlySpan<uint> words)
    {
        Load(program);
        Address(address);
        foreach (var word in words)
        {
            probe.Write(Data0, word);
        }

        _data1 = address + (uint)(4 * words.Length);
        _fresh = false;
    }

    /// <summary>
    /// Reads the words from <paramref name="address"/> on into <paramref name="words"/> (<see cref="ReadNextProgram"/>):
    /// each read of data0 runs the program for the next, but the last, which would read past them (past the end of the
    /// flash, for a program as long as the flash), is read with autoexec off.
    /// </summary>
    public void ReadWords(uint address, Span<uint> words)
    {
        if (words.IsEmpty)
        {
            return;
        }

        Load(ReadNextProgram);
        Address(address);
        probe.Write(Command, Access32 | PostExec);
        for (var i = 0; i < words.Length; i++)
        {
            if (i == words.Length - 1)
            {
                probe.Write(AbstractAuto, 0);
            }

            words[i] = probe.Read(Data0);
        }

        probe.Write(AbstractAuto, 1);
        _data1 = address + (uint)(4 * words.Length);
        _fresh = false;
    }

    /// <summary>
    /// Waits until the last command is done (abstractcs's busy clear), and throws <see cref="WchLinkFault.CommandFailed"/>
    /// with what cmderr says when one failed since the last check (after clearing it).
    /// </summary>
    public void Check()
    {
        for (var i = 0; ; i++)
        {
            var status = probe.Read(AbstractCs);
            if ((status & Busy) != 0)
            {
                if (i == 100)
                {
                    throw new WchLinkException(WchLinkFault.Busy, "the debug module's last command did not end");
                }

                delay(1);
                continue;
            }

            var error = (status & CmdErr) >> 8;
            if (error == 0)
            {
                return;
            }

            probe.Write(AbstractCs, CmdErr);
            _fresh = false;
            throw new WchLinkException(WchLinkFault.CommandFailed, error switch
            {
                1 => "a command came while the one before was still running",
                2 => "it does not support the command",
                3 => "an exception in the core while it ran the program buffer",
                4 => "the core was not halted",
                5 => "a bus error",
                _ => string.Create(CultureInfo.InvariantCulture, $"its error {error}"),
            });
        }
    }

    /// <summary>
    /// Restarts the chip into its program: reset with the halt asked for (ndmreset and haltreq), out of the reset until
    /// halted, then run (resumereq; minichlink's steps of HALT_MODE_HALT_AND_RESET and HALT_MODE_RESUME). True when
    /// dmstatus then says the core runs (allresumeack or allrunning).
    /// </summary>
    public bool ResetAndRun()
    {
        probe.Write(AbstractAuto, 0);
        probe.Write(DmControl, HaltReq | NdmReset | DmActive);
        probe.Write(DmControl, HaltReq | DmActive);
        delay(10);
        for (var i = 0; i < 50 && (probe.Read(DmStatus) & AllHalted) == 0; i++)
        {
            delay(1);
        }

        probe.Write(DmControl, ResumeReq | DmActive);
        _loaded = null;
        _data1 = null;
        _fresh = false;
        return (probe.Read(DmStatus) & (AllResumeAck | AllRunning)) != 0;
    }

    /// <summary>Writes <paramref name="value"/> into the core's register x<paramref name="register"/> (an access-register command).</summary>
    private void Register(int register, uint value)
    {
        probe.Write(Data0, value);
        probe.Write(Command, Access32 | Transfer | Write | (Gpr + (uint)register));
    }

    /// <summary>Puts <paramref name="program"/> into the program buffer, unless it is there.</summary>
    private void Load(DebugProgram program)
    {
        if (_loaded == program)
        {
            return;
        }

        for (var i = 0; i < program.Words.Count; i++)
        {
            probe.Write((byte)(ProgBuf0 + i), program.Words[i]);
        }

        _loaded = program;
        _fresh = false;
    }

    /// <summary>Puts <paramref name="address"/> into data1, unless it is there.</summary>
    private void Address(uint address)
    {
        if (_data1 != address)
        {
            probe.Write(Data1, address);
            _data1 = address;
        }
    }
}
