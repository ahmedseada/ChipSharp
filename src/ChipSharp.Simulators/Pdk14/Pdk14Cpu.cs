using System.Globalization;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Simulators.Pdk14;

/// <summary>The I/O space of a Padauk chip, as its CPU reaches it: every register but FLAG (0x00) and SP (0x02).</summary>
public interface IPdk14Io
{
    /// <summary>Reads I/O register <paramref name="address"/> (in the core's I/O space: 0x00-0x1F, 0x3F or 0x7F).</summary>
    byte Read(int address);

    /// <summary>Writes I/O register <paramref name="address"/> (in the core's I/O space: 0x00-0x1F, 0x3F or 0x7F).</summary>
    void Write(int address, byte value);

    /// <summary>Timer16's counter, which ldt16 reads and stt16 writes.</summary>
    ushort Timer16 { get; set; }

    /// <summary>wdreset: the watchdog starts again.</summary>
    void ResetWatchdog();
}

/// <summary>How a Padauk CPU sleeps.</summary>
public enum Pdk14Sleep
{
    /// <summary>It runs.</summary>
    None,

    /// <summary>stopsys: the clocks stop, until a pin changes.</summary>
    StopSys,

    /// <summary>stopexe: the CPU stops, the clocks and timers run, until an interrupt request or a pin change.</summary>
    StopExe,
}

/// <summary>
/// A Padauk core, PDK14 (the PFS154's, and the PMS154's, PFS172's...) unless another is given (<see cref="PdkCore"/>:
/// PDK13, the PMS150C's; PDK15, the PFS173's): its instruction words (14 bits on PDK14), a program counter of as many bits
/// as goto reaches (11: 2K words), the accumulator A, FLAG (Z, C, AC, OV in bits 0-3) and SP in the I/O space, the stack
/// in RAM (it grows up: call stores the return address at [SP], [SP+1] and adds 2), and every instruction of the core's
/// Free-PDK table (https://free-pdk.github.io/instruction-sets/PDK14, PDK13, PDK15) but mul, which no chip here has.
/// Each word is decoded through the core's table (<see cref="PdkCore.Decode"/>); what an instruction does is the same on
/// the three cores. Cycles as the Padauk datasheets give them: 1, 2 for goto, call, ret, reti, pcadd, idxm,
/// ldsptl/ldspth, ldtabl/ldtabh, and a skip instruction that skips. The interrupt (<see cref="Interrupt"/>) pushes the PC
/// as a call does, jumps to word 0x10 and turns the global interrupt enable off; reti turns it back on. An instruction the
/// core does not have, one the chip may not have (<see cref="Pdk14ChipModel.Unsupported"/>), or a RAM address past its
/// end (idxm, the stack), throws <see cref="ProgramFault"/>.
/// </summary>
public sealed class Pdk14Cpu
{
    /// <summary>FLAG's bits.</summary>
    public const byte Z = 1, C = 2, AC = 4, OV = 8;

    /// <summary>The I/O addresses of FLAG and SP, which the core keeps itself.</summary>
    public const int FlagAddress = 0x00, SpAddress = 0x02;

    /// <summary>The word address the interrupt jumps to.</summary>
    public const int InterruptVector = 0x10;

    private readonly IPdk14Io _io;
    private readonly int _pcMask;
    private readonly IReadOnlyDictionary<PdkOp, string> _unsupported;
    private readonly bool[] _isUnsupported;

    /// <summary>
    /// A core with <paramref name="rom"/> (2^n words, at most the core's <see cref="PdkCore.ProgramWords"/>) and
    /// <paramref name="ram"/>, its I/O space <paramref name="io"/>: <paramref name="core"/>'s (PDK14 when null), less the
    /// instructions in <paramref name="unsupported"/>, each with why the chip has it not.
    /// </summary>
    public Pdk14Cpu(ushort[] rom, byte[] ram, IPdk14Io io, PdkCore? core = null,
        IReadOnlyDictionary<PdkOp, string>? unsupported = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(ram);
        ArgumentNullException.ThrowIfNull(io);
        Core = core ?? PdkCore.Pdk14;
        if (rom.Length == 0 || (rom.Length & (rom.Length - 1)) != 0 || rom.Length > Core.ProgramWords)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"A {Core.Name} core has 2^n words of program memory, at most {Core.ProgramWords}."), nameof(rom));
        }

        Rom = rom;
        Ram = ram;
        _io = io;
        _pcMask = rom.Length - 1;
        _unsupported = unsupported ?? new Dictionary<PdkOp, string>();
        _isUnsupported = new bool[Enum.GetValues<PdkOp>().Length];
        foreach (var op in _unsupported.Keys)
        {
            _isUnsupported[(int)op] = true;
        }
    }

    /// <summary>The core: its encodings and widths.</summary>
    public PdkCore Core { get; }

    /// <summary>Program memory, words of the core's width (14 bits on PDK14).</summary>
    public ushort[] Rom { get; }

    /// <summary>The RAM.</summary>
    public byte[] Ram { get; }

    /// <summary>The accumulator.</summary>
    public byte A { get; set; }

    /// <summary>FLAG: Z, C, AC and OV in bits 0-3.</summary>
    public byte Flags { get; set; }

    /// <summary>The stack pointer: the RAM address the next call stores its return address at.</summary>
    public byte Sp { get; set; }

    /// <summary>
    /// The value the program first wrote to SP (mov sp, a: SDCC's start-up writes the end of its variables there, where
    /// the stack starts), or null before it has.
    /// </summary>
    public byte? StackStart { get; private set; }

    /// <summary>The program counter, a word address.</summary>
    public int Pc { get; set; }

    /// <summary>The global interrupt enable (engint, disgint).</summary>
    public bool InterruptsEnabled { get; set; }

    /// <summary>How the CPU sleeps (stopsys, stopexe), or <see cref="Pdk14Sleep.None"/>.</summary>
    public Pdk14Sleep Sleep { get; set; }

    /// <summary>Whether the program ran reset (the whole chip resets).</summary>
    public bool ResetRequested { get; set; }

    private bool Carry => (Flags & C) != 0;

    /// <summary>Runs the instruction at <see cref="Pc"/>; returns its cycles.</summary>
    public int Step()
    {
        var at = Pc;
        int op = Rom[at];
        Pc = (at + 1) & _pcMask;
        var instruction = Core.Decode(op);
        if (_isUnsupported[(int)instruction.Op])
        {
            throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                $"the program ran {PdkCore.Mnemonic(instruction.Op)} (0x{op:x4}) at pc 0x{at:x3}: {_unsupported[instruction.Op]}"));
        }

        var x = instruction.Operand;
        switch (instruction.Op)
        {
            case PdkOp.Nop:
                return 1;
            case PdkOp.Ldsptl or PdkOp.Ldspth: // a byte of the program word whose address the word at [SP] holds
                return TableRead(Sp, instruction.Op == PdkOp.Ldsptl);
            case PdkOp.Ldtabl or PdkOp.Ldtabh: // a byte of the program word whose address the word at [m] holds
                return TableRead(x, instruction.Op == PdkOp.Ldtabl);
            case PdkOp.AddcA:
                A = Add(A, 0, Carry);
                return 1;
            case PdkOp.SubcA:
                A = Subtract(A, 0, Carry);
                return 1;
            case PdkOp.IzsnA:
                A = Add(A, 1, false);
                return SkipIf(A == 0);
            case PdkOp.DzsnA:
                A = Subtract(A, 1, false);
                return SkipIf(A == 0);
            case PdkOp.PcaddA: // to the address of pcadd + A
                Pc = (at + A) & _pcMask;
                return 2;
            case PdkOp.NotA:
                A = (byte)~A;
                SetZero(A);
                return 1;
            case PdkOp.NegA:
                A = (byte)-A;
                SetZero(A);
                return 1;
            case PdkOp.SrA:
                SetFlag(C, (A & 1) != 0);
                A >>= 1;
                return 1;
            case PdkOp.SlA:
                SetFlag(C, (A & 0x80) != 0);
                A <<= 1;
                return 1;
            case PdkOp.SrcA:
                var right = (byte)((A >> 1) | (Carry ? 0x80 : 0));
                SetFlag(C, (A & 1) != 0);
                A = right;
                return 1;
            case PdkOp.SlcA:
                var left = (byte)((A << 1) | (Carry ? 1 : 0));
                SetFlag(C, (A & 0x80) != 0);
                A = left;
                return 1;
            case PdkOp.SwapA:
                A = (byte)((A << 4) | (A >> 4));
                return 1;
            case PdkOp.Wdreset:
                _io.ResetWatchdog();
                return 1;
            case PdkOp.Pushaf: // [SP] <- A, [SP+1] <- FLAG
                Push(A, Flags);
                return 1;
            case PdkOp.Popaf:
                Sp -= 2;
                A = Load(Sp);
                Flags = (byte)(Load(Sp + 1) & 0x0F);
                return 1;
            case PdkOp.Reset:
                ResetRequested = true;
                return 1;
            case PdkOp.Stopsys:
                Sleep = Pdk14Sleep.StopSys;
                return 1;
            case PdkOp.Stopexe:
                Sleep = Pdk14Sleep.StopExe;
                return 1;
            case PdkOp.Engint:
                InterruptsEnabled = true;
                return 1;
            case PdkOp.Disgint:
                InterruptsEnabled = false;
                return 1;
            case PdkOp.Ret:
                Return();
                return 2;
            case PdkOp.Reti:
                Return();
                InterruptsEnabled = true;
                return 2;
            case PdkOp.XorIoA:
                WriteIo(x, (byte)(ReadIo(x) ^ A));
                return 1;
            case PdkOp.MovIoA:
                WriteIo(x, A);
                return 1;
            case PdkOp.MovAIo:
                A = ReadIo(x);
                SetZero(A);
                return 1;
            case PdkOp.RetK:
                A = (byte)x;
                Return();
                return 2;
            case PdkOp.Stt16:
                _io.Timer16 = (ushort)(Load(x) | (Load(x + 1) << 8));
                return 1;
            case PdkOp.Ldt16:
                var timer = _io.Timer16;
                Store(x, (byte)timer);
                Store(x + 1, (byte)(timer >> 8));
                return 1;
            case PdkOp.IdxmMA: // [m] <- a
                Store(Load(x), A);
                return 2;
            case PdkOp.IdxmAM:
                A = Load(Load(x));
                return 2;
            case PdkOp.SwapcIo: // the carry and bit n of io change places
                var mask = 1 << instruction.Bit;
                var value = ReadIo(x);
                var bitWasSet = (value & mask) != 0;
                WriteIo(x, (byte)(Carry ? value | mask : value & ~mask));
                SetFlag(C, bitWasSet);
                return 1;
            case PdkOp.T0snIo or PdkOp.T1snIo or PdkOp.Set0Io or PdkOp.Set1Io:
                return BitOperation(instruction.Op - PdkOp.T0snIo, instruction.Bit, ReadIo(x), v => WriteIo(x, v));
            case PdkOp.T0snM or PdkOp.T1snM or PdkOp.Set0M or PdkOp.Set1M:
                return BitOperation(instruction.Op - PdkOp.T0snM, instruction.Bit, Load(x), v => Store(x, v));
            case >= PdkOp.CompAM and <= PdkOp.CneqsnAM:
                return Memory(instruction.Op, x);
            case >= PdkOp.AddAK and <= PdkOp.MovAK:
                return Immediate(instruction.Op, (byte)x);
            case PdkOp.Goto:
                Pc = x & _pcMask;
                return 2;
            case PdkOp.Call:
                Push((byte)Pc, (byte)(Pc >> 8));
                Pc = x & _pcMask;
                return 2;
            default:
                throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                    $"the program ran an instruction the {Core.Name} core does not have, 0x{op:x4}, at pc 0x{at:x3}"));
        }
    }

    /// <summary>Takes the interrupt: pushes the PC as a call would, jumps to word 0x10, turns interrupts off.</summary>
    public int Interrupt()
    {
        Push((byte)Pc, (byte)(Pc >> 8));
        Pc = InterruptVector & _pcMask;
        InterruptsEnabled = false;
        Sleep = Pdk14Sleep.None;
        return 2;
    }

    /// <summary>ldsptl/ldspth, ldtabl/ldtabh: A, a byte of the program word whose address the RAM word at <paramref name="pointer"/> holds.</summary>
    private int TableRead(int pointer, bool low)
    {
        var address = Load(pointer) | (Load(pointer + 1) << 8);
        var code = Rom[address & _pcMask];
        A = (byte)(low ? code : code >> 8);
        return 2;
    }

    private int Memory(PdkOp op, int m)
    {
        switch (op)
        {
            case PdkOp.CompAM: // the flags of a - m
                Subtract(A, Load(m), false);
                return 1;
            case PdkOp.CompMA:
                Subtract(Load(m), A, false);
                return 1;
            case PdkOp.NaddAM: // a <- m + -a
                A = Add(Load(m), (byte)-A, false);
                return 1;
            case PdkOp.NaddMA: // m <- -m + a
                Store(m, Add((byte)-Load(m), A, false));
                return 1;
            case PdkOp.NmovAM: // a <- -m (PDK15)
                A = Logic((byte)-Load(m));
                return 1;
            case PdkOp.NmovMA: // m <- -a (PDK15)
                Store(m, Logic((byte)-A));
                return 1;
            case PdkOp.SwapM: // m's nibbles change places (PDK15)
                var swap = Load(m);
                Store(m, (byte)((swap << 4) | (swap >> 4)));
                return 1;
            case PdkOp.AddMA:
                Store(m, Add(Load(m), A, false));
                return 1;
            case PdkOp.SubMA: // m <- m - a
                Store(m, Subtract(Load(m), A, false));
                return 1;
            case PdkOp.AddcMA:
                Store(m, Add(Load(m), A, Carry));
                return 1;
            case PdkOp.SubcMA:
                Store(m, Subtract(Load(m), A, Carry));
                return 1;
            case PdkOp.AndMA:
                Store(m, Logic((byte)(Load(m) & A)));
                return 1;
            case PdkOp.OrMA:
                Store(m, Logic((byte)(Load(m) | A)));
                return 1;
            case PdkOp.XorMA:
                Store(m, Logic((byte)(Load(m) ^ A)));
                return 1;
            case PdkOp.MovMA:
                Store(m, A);
                return 1;
            case PdkOp.AddAM:
                A = Add(A, Load(m), false);
                return 1;
            case PdkOp.SubAM:
                A = Subtract(A, Load(m), false);
                return 1;
            case PdkOp.AddcAM:
                A = Add(A, Load(m), Carry);
                return 1;
            case PdkOp.SubcAM:
                A = Subtract(A, Load(m), Carry);
                return 1;
            case PdkOp.AndAM:
                A = Logic((byte)(A & Load(m)));
                return 1;
            case PdkOp.OrAM:
                A = Logic((byte)(A | Load(m)));
                return 1;
            case PdkOp.XorAM:
                A = Logic((byte)(A ^ Load(m)));
                return 1;
            case PdkOp.MovAM:
                A = Logic(Load(m));
                return 1;
            case PdkOp.AddcM:
                Store(m, Add(Load(m), 0, Carry));
                return 1;
            case PdkOp.SubcM:
                Store(m, Subtract(Load(m), 0, Carry));
                return 1;
            case PdkOp.IzsnM:
                var increased = Add(Load(m), 1, false);
                Store(m, increased);
                return SkipIf(increased == 0);
            case PdkOp.DzsnM:
                var decreased = Subtract(Load(m), 1, false);
                Store(m, decreased);
                return SkipIf(decreased == 0);
            case PdkOp.IncM:
                Store(m, Add(Load(m), 1, false));
                return 1;
            case PdkOp.DecM:
                Store(m, Subtract(Load(m), 1, false));
                return 1;
            case PdkOp.ClearM:
                Store(m, 0);
                return 1;
            case PdkOp.XchM:
                var old = Load(m);
                Store(m, A);
                A = old;
                return 1;
            case PdkOp.NotM:
                Store(m, Logic((byte)~Load(m)));
                return 1;
            case PdkOp.NegM:
                Store(m, Logic((byte)-Load(m)));
                return 1;
            case PdkOp.SrM:
                var sr = Load(m);
                SetFlag(C, (sr & 1) != 0);
                Store(m, (byte)(sr >> 1));
                return 1;
            case PdkOp.SlM:
                var sl = Load(m);
                SetFlag(C, (sl & 0x80) != 0);
                Store(m, (byte)(sl << 1));
                return 1;
            case PdkOp.SrcM:
                var src = Load(m);
                Store(m, (byte)((src >> 1) | (Carry ? 0x80 : 0)));
                SetFlag(C, (src & 1) != 0);
                return 1;
            case PdkOp.SlcM:
                var slc = Load(m);
                Store(m, (byte)((slc << 1) | (Carry ? 1 : 0)));
                SetFlag(C, (slc & 0x80) != 0);
                return 1;
            case PdkOp.CeqsnAM:
                var equal = Load(m);
                Subtract(A, equal, false);
                return SkipIf(A == equal);
            default: // cneqsn a, m
                var other = Load(m);
                Subtract(A, other, false);
                return SkipIf(A != other);
        }
    }

    /// <summary>t0sn, t1sn, set0, set1 (<paramref name="kind"/> 0-3) of bit <paramref name="bit"/> of an I/O register or RAM byte.</summary>
    private int BitOperation(int kind, int bit, byte value, Action<byte> store)
    {
        var mask = 1 << bit;
        switch (kind)
        {
            case 0: // t0sn
                return SkipIf((value & mask) == 0);
            case 1: // t1sn
                return SkipIf((value & mask) != 0);
            case 2: // set0
                store((byte)(value & ~mask));
                return 1;
            default: // set1
                store((byte)(value | mask));
                return 1;
        }
    }

    private int Immediate(PdkOp op, byte k)
    {
        switch (op)
        {
            case PdkOp.AddAK:
                A = Add(A, k, false);
                return 1;
            case PdkOp.SubAK:
                A = Subtract(A, k, false);
                return 1;
            case PdkOp.CeqsnAK:
                Subtract(A, k, false);
                return SkipIf(A == k);
            case PdkOp.CneqsnAK:
                Subtract(A, k, false);
                return SkipIf(A != k);
            case PdkOp.AndAK:
                A = Logic((byte)(A & k));
                return 1;
            case PdkOp.OrAK:
                A = Logic((byte)(A | k));
                return 1;
            case PdkOp.XorAK:
                A = Logic((byte)(A ^ k));
                return 1;
            default: // mov a, k
                A = k;
                return 1;
        }
    }

    /// <summary>a + b + carry, setting Z, C (carry out of bit 7), AC (out of bit 3) and OV.</summary>
    private byte Add(byte a, byte b, bool carry)
    {
        var c = carry ? 1 : 0;
        var result = a + b + c;
        var carryOut = result > 0xFF;
        var carryInto7 = (a & 0x7F) + (b & 0x7F) + c > 0x7F;
        Flags = (byte)(((result & 0xFF) == 0 ? Z : 0) | (carryOut ? C : 0) | ((a & 0xF) + (b & 0xF) + c > 0xF ? AC : 0) |
            (carryOut != carryInto7 ? OV : 0));
        return (byte)result;
    }

    /// <summary>a - b - borrow, setting Z, C (a borrow), AC (a borrow from bit 4) and OV.</summary>
    private byte Subtract(byte a, byte b, bool borrow)
    {
        var c = borrow ? 1 : 0;
        var result = a - b - c;
        var borrowOut = result < 0;
        var borrowInto7 = (a & 0x7F) - (b & 0x7F) - c < 0;
        Flags = (byte)(((result & 0xFF) == 0 ? Z : 0) | (borrowOut ? C : 0) | ((a & 0xF) - (b & 0xF) - c < 0 ? AC : 0) |
            (borrowOut != borrowInto7 ? OV : 0));
        return (byte)result;
    }

    private byte Logic(byte value)
    {
        SetZero(value);
        return value;
    }

    private void SetZero(byte value) => SetFlag(Z, value == 0);

    private void SetFlag(byte flag, bool set) => Flags = (byte)(set ? Flags | flag : Flags & ~flag);

    private int SkipIf(bool skip)
    {
        if (!skip)
        {
            return 1;
        }

        Pc = (Pc + 1) & _pcMask;
        return 2;
    }

    private void Push(byte low, byte high)
    {
        Store(Sp, low);
        Store(Sp + 1, high);
        Sp += 2;
    }

    private void Return()
    {
        Sp -= 2;
        Pc = (Load(Sp) | (Load(Sp + 1) << 8)) & _pcMask;
    }

    private byte ReadIo(int address) => address switch
    {
        FlagAddress => Flags,
        SpAddress => Sp,
        _ => _io.Read(address),
    };

    private void WriteIo(int address, byte value)
    {
        switch (address)
        {
            case FlagAddress:
                Flags = (byte)(value & 0x0F);
                break;
            case SpAddress:
                Sp = value;
                StackStart ??= value;
                break;
            default:
                _io.Write(address, value);
                break;
        }
    }

    private byte Load(int address) => address < Ram.Length ? Ram[address] : throw OutsideRam(address);

    private void Store(int address, byte value)
    {
        if (address >= Ram.Length)
        {
            throw OutsideRam(address);
        }

        Ram[address] = value;
    }

    private ProgramFault OutsideRam(int address) => new(string.Create(CultureInfo.InvariantCulture,
        $"the program used RAM address 0x{address:x2}, past the end of the {Ram.Length} bytes of RAM, at pc 0x{Pc:x3} " +
        $"(SP 0x{Sp:x2}{(address >= Sp ? ": the stack has grown past the end of RAM" : "")})"));
}
