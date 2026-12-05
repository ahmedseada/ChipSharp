using System.Globalization;
using System.Runtime.CompilerServices;
using System.Numerics;

namespace ChipSharp.Simulators.Xtensa;

/// <summary>
/// The memory space of an Xtensa core: 32-bit addresses, little-endian. An access of an address with nothing there (or
/// one the bus refuses, as the ESP32's instruction bus refuses bytes) throws <see cref="XtensaBusError"/>, which the
/// core turns into an exception.
/// </summary>
public interface IXtensaBus
{
    /// <summary>The 4 bytes at <paramref name="address"/> (any alignment), little-endian: an instruction in the low ones.</summary>
    uint Fetch(uint address);

    /// <summary>The <paramref name="size"/> bytes (1, 2 or 4) at <paramref name="address"/>, zero-extended.</summary>
    uint Read(uint address, int size);

    /// <summary>Writes the low <paramref name="size"/> bytes (1, 2 or 4) of <paramref name="value"/> at <paramref name="address"/>.</summary>
    void Write(uint address, int size, uint value);

    /// <summary>The cycles an access to <paramref name="address"/> takes beyond the instruction's own (a peripheral's bus).</summary>
    int AccessCycles(uint address);

    /// <summary>
    /// Whether <paramref name="address"/> can hold the program's code (RAM, the flash's mapping): a vector there is the
    /// program's handler. A vector elsewhere (the ROM, whose code the simulator does not have; nothing) is none.
    /// </summary>
    bool HoldsProgram(uint address);
}

/// <summary>An access the bus refused (<see cref="Cause"/>: an EXCCAUSE value), at <see cref="Address"/>.</summary>
public sealed class XtensaBusError(uint address, int cause, string why) : Exception(why)
{
    public uint Address { get; } = address;

    public int Cause { get; } = cause;
}

/// <summary>
/// An Xtensa core (Xtensa Instruction Set Architecture Reference Manual; Cadence's Xtensa LX6 and LX7 data books), as
/// the ESP32 (LX6) and the ESP32-S3 (LX7) have it (<see cref="XtensaCore"/>): the core ISA with the options both chips
/// configure: Code Density (the narrow forms), Loop (LOOP, LOOPNEZ, LOOPGTZ with LBEG, LEND and LCOUNT), the 16- and
/// 32-bit multiplies (MUL16U, MUL16S, MULL, MULUH, MULSH), the 32-bit divides (QUOS, QUOU, REMS, REMU: a divisor of 0
/// raises IntegerDivideByZero), MAC16 (ACCLO, ACCHI, M0-M3), NSA and NSAU, MIN, MAX, MINU, MAXU, SEXT, CLAMPS, the
/// Boolean registers (BR) with ANY4, ALL4, ANY8, ALL8, ANDB and their kin, BF, BT, MOVF and MOVT, the conditional
/// moves, S32C1I with SCOMPARE1 (done at once: the ESP32's internal memories are local memories, whatever ATOMCTL
/// says), L32AI and S32RI, THREADPTR, MISC0-3, the single-precision floating-point coprocessor
/// (<see cref="XtensaFloat"/>; coprocessor 0, enabled by CPENABLE bit 0), the ESP32-S3's SALT and SALTU; the
/// Windowed Register Option (64 physical registers, WINDOWBASE and WINDOWSTART, CALL4/8/12, CALLX4/8/12, ENTRY, RETW,
/// MOVSP, ROTW, L32E and S32E, RFWO and RFWU, the window overflow and underflow exceptions); the Exception Option (XEA2:
/// EPC1, EXCCAUSE, EXCVADDR, DEPC, EXCSAVE1, PS.EXCM, the kernel, user and double exception vectors, RFE and RFDE); the
/// interrupts (INTERRUPT, INTENABLE, INTSET, INTCLEAR; levels 1-5 and the NMI's 7 with EPCn, EPSn and EXCSAVEn, RFI;
/// level 1 through the kernel or user vector, EXCCAUSE 4); the timers (CCOUNT, CCOMPARE0-2); relocatable vectors
/// (VECBASE); region protection (8 regions of 512 MB with their attributes: WITLB, WDTLB, and the probes; an access
/// a region's attribute forbids raises InstFetchProhibited, LoadProhibited or StoreProhibited); PRID and CONFIGID. The
/// windows are checked on every register an instruction names, as the ISA has it: one in a quarter of the window an
/// older frame still holds (its WINDOWSTART bit set) raises the overflow exception of that frame's size, before the
/// instruction runs, with PS.WOE 1 and PS.EXCM 0 (CALLn and CALLXn check the register their return address goes to too).
/// <para>
/// The stops ChipSharp's runtimes use: <c>BREAK</c> and <c>BREAK.N</c> set <see cref="BreakHit"/> instead of raising
/// the debug exception, the failure stop, as a debugger would see it; <c>WAITI</c> sets PS.INTLEVEL and
/// <see cref="Waiting"/>, and the chip wakes the core when an interrupt can be taken. <c>SIMCALL</c> is a NOP, as on
/// the chips (LX6 and later), not a simulator call. An exception, or an interrupt, whose vector is not where the program
/// can be (<see cref="IXtensaBus.HoldsProgram"/>: VECBASE as reset leaves it, in the ROM) stops the run, saying what
/// happened (<see cref="ProgramFault"/>).
/// </para>
/// <para>
/// Not modelled: the ESP32-S3's PIE (its EE.* vector instructions, 3- and 4-byte, decoded and illegal), the ESP32's
/// double-precision accelerator instructions (F64*), the debug option's registers beyond keeping what is written (no
/// breakpoints, ICOUNT), the caches' and the TLB's instructions beyond region protection. The FPU's division and square
/// root steps (DIV0.S, DIVN.S, NEXP01.S, SQRT0.S, ADDEXP.S, MADDN.S do nothing; ADDEXPM.S moves; MKDADJ.S divides,
/// MKSADJ.S takes the root; RECIP0.S and RSQRT0.S are exact) follow Espressif's QEMU: their exact results on the chips
/// (DIV0.S's table) are not public.
/// </para>
/// <para>
/// Cycles (the chip turns them into time at its CPU clock; CCOUNT counts them): 1 an instruction (a narrow one too);
/// a taken branch, J, JX, CALLn, CALLXn, RET, RETW and a loop's first iteration not taken (LOOPNEZ, LOOPGTZ skipping
/// it) 2 more, the LX6's and LX7's 5-stage pipeline refetching; a loop's back edge none (zero-overhead); MULL, MULUH,
/// MULSH 1 more (the 32-bit multiplier's 2 cycles); QUOS, QUOU, REMS, REMU 1 to 17 more (an iterative divider, two
/// quotient bits a cycle from the dividend's highest set bit); S32C1I 1 more; a load or store what the bus adds
/// (<see cref="IXtensaBus.AccessCycles"/>); an exception or interrupt 3 more, RFE, RFI, RFDE, RFWO and RFWU 2. Load-use
/// interlocks, the instruction buffer and the caches are not counted.
/// </para>
/// </summary>
public sealed partial class XtensaCpu
{
    /// <summary>PS's fields.</summary>
    public const uint PsIntLevel = 0xF, PsExcm = 1u << 4, PsUm = 1u << 5, PsRing = 3u << 6, PsOwb = 0xFu << 8,
        PsCallinc = 3u << 16, PsWoe = 1u << 18;

    /// <summary>EXCCAUSE values (the ISA's Table 4-64).</summary>
    public const int IllegalInstruction = 0, Syscall = 1, InstructionFetchError = 2, LoadStoreError = 3, Level1Interrupt = 4,
        Alloca = 5, IntegerDivideByZero = 6, Privileged = 8, LoadStoreAlignment = 9, InstrPifAddressError = 14,
        LoadStorePifAddressError = 15, InstFetchProhibited = 20,
        LoadProhibited = 28, StoreProhibited = 29, Coprocessor0Disabled = 32;

    /// <summary>The special registers' numbers.</summary>
    public static class Sr
    {
        public const int Lbeg = 0, Lend = 1, Lcount = 2, Sar = 3, Br = 4, Litbase = 5, Scompare1 = 12, Acclo = 16, Acchi = 17,
            M0 = 32, WindowBase = 72, WindowStart = 73, Mmid = 89, Eraccess = 95, Ibreakenable = 96, Memctl = 97,
            Atomctl = 99, Ddr = 104, Ibreaka0 = 128, Dbreaka0 = 144, Dbreakc0 = 160, Configid0 = 176, Epc1 = 177, Depc = 192,
            Eps2 = 194, Configid1 = 208, Excsave1 = 209, Cpenable = 224, Interrupt = 226, Intclear = 227, Intenable = 228,
            Ps = 230, Vecbase = 231, Exccause = 232, Debugcause = 233, Ccount = 234, Prid = 235, Icount = 236,
            Icountlevel = 237, Excvaddr = 238, Ccompare0 = 240, Misc0 = 244;
    }

    /// <summary>The user registers' numbers (RUR, WUR).</summary>
    public static class Ur
    {
        public const int GpioOut = 12, Expstate = 230, Threadptr = 231, Fcr = 232, Fsr = 233;
    }

    /// <summary>
    /// The access a region protection attribute gives (the ISA's region protection attributes, as QEMU's
    /// region_attribute_to_access reads them): 0-2 and 4-5 read, write and execute; 3 execute only; 14 (isolate) read and
    /// write; the others nothing.
    /// </summary>
    private static readonly byte[] AttributeAccess = [7, 7, 7, 4, 7, 7, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0];

    private const int AccessRead = 1, AccessWrite = 2, AccessExecute = 4;

    private readonly IXtensaBus _bus;
    private readonly XtensaIsa _isa;
    private readonly uint[] _physical = new uint[64];
    private readonly uint[] _epc = new uint[8];
    private readonly uint[] _eps = new uint[8];
    private readonly uint[] _excsave = new uint[8];
    private readonly uint[] _ccompare = new uint[3];
    private readonly uint[] _misc = new uint[4];
    private readonly uint[] _m = new uint[4];
    private readonly uint[] _ibreaka = new uint[2], _dbreaka = new uint[2], _dbreakc = new uint[2];
    private readonly byte[] _instructionAttributes = [2, 2, 2, 2, 2, 2, 2, 2];
    private readonly byte[] _dataAttributes = [2, 2, 2, 2, 2, 2, 2, 2];
    private readonly Dictionary<int, uint> _userRegisters = [];
    private readonly int[] _levels = new int[32];
    private readonly uint[] _levelMasks = new uint[8];
    private readonly uint _softwareMask, _edgeMask, _nmiMask, _levelMask;
    private readonly uint[] _timerBits = new uint[3];
    private int _windowBase;
    private uint _windowStart = 1;
    private int _limit = 16;
    private uint _ps = 0x1F;
    private uint _vecbase;
    private uint _sar, _br, _lbeg, _lend, _lcount, _scompare1, _accLo, _accHi;
    private uint _exccause, _excvaddr, _depc, _cpenable = 0xFF, _intenable, _latched, _lines;
    private uint _atomctl = 0x28, _memctl, _ibreakenable, _debugcause, _icount, _icountlevel, _ddr, _mmid, _eraccess;
    private uint _ccountOffset;
    private ulong _nextCompare = ulong.MaxValue;
    private uint _threadptr, _fcr, _expstate, _gpioOut;
    private int _fsrFlags;
    private int _cycles;

    /// <summary>A core on <paramref name="bus"/>, as reset leaves it (PS 0x1F: level 15, EXCM; WINDOWSTART 1; CPENABLE 0xFF).</summary>
    public XtensaCpu(IXtensaBus bus, XtensaCore core)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(core);
        _bus = bus;
        Core = core;
        _isa = core.Isa;
        _vecbase = core.ResetVecbase;
        for (var n = 0; n < 32; n++)
        {
            _levels[n] = core.Levels[n];
            _levelMasks[core.Levels[n]] |= 1u << n;
            switch (core.Types[n])
            {
                case XtensaInterruptType.Software:
                    _softwareMask |= 1u << n;
                    break;
                case XtensaInterruptType.Edge:
                    _edgeMask |= 1u << n;
                    break;
                case XtensaInterruptType.Nmi:
                    _nmiMask |= 1u << n;
                    break;
                case XtensaInterruptType.Level:
                    _levelMask |= 1u << n;
                    break;
            }
        }

        for (var c = 0; c < 3; c++)
        {
            _timerBits[c] = c < core.TimerInterrupts.Count ? 1u << core.TimerInterrupts[c] : 0; // a core with fewer timers (the LX106's one) raises nothing for the others
        }

        UpdateWindowLimit();
        PlanCompare();
    }

    /// <summary>The configuration.</summary>
    public XtensaCore Core { get; }

    /// <summary>The address of the next instruction.</summary>
    public uint Pc { get; set; }

    /// <summary>The current window, a0-a15: the 16 physical registers from WINDOWBASE × 4 (see <see cref="Physical"/>).</summary>
    public uint[] A { get; } = new uint[16];

    /// <summary>The floating-point registers f0-f15, as bit patterns.</summary>
    public uint[] F { get; } = new uint[16];

    /// <summary>The cycles counted since reset; CCOUNT is their low 32 bits plus what WSR CCOUNT added.</summary>
    public ulong Cycles { get; private set; }

    /// <summary>Whether the core waits for an interrupt (WAITI); the chip clears it when one is taken.</summary>
    public bool Waiting { get; set; }

    /// <summary>Whether the program ran BREAK or BREAK.N (the failure stop of ChipSharp's runtimes): its operands.</summary>
    public bool BreakHit { get; set; }

    public (int S, int T) BreakOperands { get; private set; }

    /// <summary>The last exception taken, as a sentence ("illegal instruction at pc 0x40080010"), or null.</summary>
    public string? LastException { get; private set; }

    /// <summary>Called when what decides the interrupt to take changed (PS, INTENABLE, INTSET, INTCLEAR, a CCOMPARE match).</summary>
    public Action? InterruptStateChanged { get; set; }

    /// <summary>The physical register file, a0 of window 0 first (the current window's included, as of the last rotation).</summary>
    public IReadOnlyList<uint> Physical
    {
        get
        {
            SyncPhysical();
            return _physical;
        }
    }

    public uint Ps
    {
        get => _ps;
        set
        {
            _ps = value & (PsWoe | PsCallinc | PsOwb | PsUm | PsExcm | PsIntLevel);
            UpdateWindowLimit();
            InterruptStateChanged?.Invoke();
        }
    }

    public int WindowBase
    {
        get => _windowBase;
        set
        {
            Rotate(value & 15);
            UpdateWindowLimit();
        }
    }

    public uint WindowStart
    {
        get => _windowStart;
        set
        {
            _windowStart = value & 0xFFFF;
            UpdateWindowLimit();
        }
    }

    public uint Vecbase
    {
        get => _vecbase;
        set => _vecbase = value;
    }

    public uint Exccause => _exccause;

    public uint Excvaddr => _excvaddr;

    public uint Epc1 => _epc[1];

    public uint Intenable => _intenable;

    /// <summary>INTERRUPT: the interrupts pending, latched ones (software, edge, timer, NMI) and the level lines high.</summary>
    public uint Interrupt => _latched | (_lines & _levelMask);

    /// <summary>The level an interrupt must be above to be taken: PS.INTLEVEL, or XCHAL_EXCM_LEVEL while PS.EXCM is set.</summary>
    public int CurrentLevel
    {
        get
        {
            var level = (int)(_ps & PsIntLevel);
            return (_ps & PsExcm) != 0 && Core.ExcmLevel > level ? Core.ExcmLevel : level;
        }
    }

    /// <summary>CCOUNT now.</summary>
    public uint Ccount => (uint)Cycles + _ccountOffset;

    /// <summary>
    /// The external interrupt lines the chip drives (its interrupt matrix's outputs), by interrupt number: a level one is
    /// pending while its bit is set; an edge one (and the NMI) latches on a rising edge. The internal ones are ignored.
    /// </summary>
    public void SetLines(uint lines)
    {
        var rising = lines & ~_lines & (_edgeMask | _nmiMask);
        var changed = (lines ^ _lines) & _levelMask;
        _lines = lines;
        if (rising != 0)
        {
            _latched |= rising;
        }

        if ((rising | changed) != 0)
        {
            InterruptStateChanged?.Invoke();
        }
    }

    /// <summary>The level of the interrupt the core would take now (above <see cref="CurrentLevel"/>), or 0.</summary>
    public int PendingLevel()
    {
        var pending = Interrupt & (_intenable | _nmiMask);
        if (pending == 0)
        {
            return 0;
        }

        var current = Math.Min(CurrentLevel, 6);
        for (var level = 7; level > current; level--)
        {
            if ((pending & _levelMasks[level]) != 0)
            {
                return level;
            }
        }

        return 0;
    }

    /// <summary>
    /// Whether an interrupt could be taken at all from <paramref name="lines"/> and the latched and timer interrupts
    /// (enabled, above the level the core waits at): with none, a waiting core waits for good.
    /// </summary>
    public bool CouldWake(uint lines)
    {
        var current = Math.Min(CurrentLevel, 6);
        var possible = (lines | _latched | _timerBits[0] | _timerBits[1] | _timerBits[2] | _softwareMask) & (_intenable | _nmiMask);
        for (var level = 7; level > current; level--)
        {
            if ((possible & _levelMasks[level]) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether interrupt <paramref name="number"/> is enabled and above the level the core waits at: it could wake it.</summary>
    public bool Wakes(int number) =>
        ((_intenable | _nmiMask) & (1u << number)) != 0 && _levels[number] > Math.Min(CurrentLevel, 6);

    /// <summary>The cycles until the next CCOMPARE match whose interrupt could wake the core, or ulong.MaxValue.</summary>
    public ulong CyclesToWakingCompare()
    {
        ulong best = ulong.MaxValue;
        for (var c = 0; c < Core.TimerInterrupts.Count; c++)
        {
            if (Wakes(Core.TimerInterrupts[c]))
            {
                best = Math.Min(best, CyclesToCompare(c));
            }
        }

        return best;
    }

    /// <summary>Takes the interrupt <see cref="PendingLevel"/> gives, if any: returns the cycles it took (0 for none).</summary>
    public int TakeInterrupt()
    {
        var level = PendingLevel();
        if (level == 0)
        {
            return 0;
        }

        var offset = level == 1 ? (_ps & PsUm) != 0 ? Core.UserVectorOffset : Core.KernelVectorOffset : Core.LevelVectorOffset(level);
        RequireHandler(offset, string.Create(CultureInfo.InvariantCulture,
            $"a level-{level} interrupt{(level == 7 ? " (the NMI)" : "")} (INTERRUPT 0x{Interrupt:x8}, INTENABLE 0x{_intenable:x8})"));
        Waiting = false;
        if (level == 1)
        {
            _exccause = Level1Interrupt;
            _epc[1] = Pc;
            _ps |= PsExcm;
        }
        else
        {
            _epc[level] = Pc;
            _eps[level] = _ps;
            _ps = (_ps & ~PsIntLevel) | (uint)level | PsExcm;
            if (level == 7)
            {
                _latched &= ~_nmiMask;
            }
        }

        Pc = _vecbase + offset;
        UpdateWindowLimit();
        InterruptStateChanged?.Invoke();
        Cycles += 3;
        CheckCompare();
        return 3;
    }

    /// <summary>Lets <paramref name="cycles"/> pass with the core waiting (WAITI): CCOUNT counts on.</summary>
    public void Idle(ulong cycles)
    {
        Cycles += cycles;
        CheckCompare();
    }

    /// <summary>The cycles from now to CCOMPARE<paramref name="index"/>'s next match: 1 to 2^32.</summary>
    public ulong CyclesToCompare(int index) => (ulong)(_ccompare[index] - Ccount - 1) + 1;

    /// <summary>The value of special register <paramref name="number"/>, as RSR reads it (for tests and the chip).</summary>
    public uint ReadSpecial(int number) => ReadSr(number);

    /// <summary>Writes special register <paramref name="number"/> as WSR would.</summary>
    public void WriteSpecial(int number, uint value) => WriteSr(number, value);

    /// <summary>
    /// Runs one instruction: returns its cycles. An exception it raises is taken (its vector is the next instruction); a
    /// window overflow too, before it runs.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int Step()
    {
        var pc = Pc;
        _cycles = 1;
        try
        {
            Execute(pc);
        }
        catch (XtensaBusError error)
        {
            GeneralException(error.Cause, pc, error.Address, error.Message);
        }

        Cycles += (ulong)_cycles;
        if (Cycles >= _nextCompare)
        {
            CheckCompare();
        }

        return _cycles;
    }

    private void CheckCompare()
    {
        if (Cycles < _nextCompare)
        {
            return;
        }

        // a match within the cycles that passed: CCOUNT went through CCOMPAREn
        var raised = false;
        for (var c = 0; c < 3; c++)
        {
            if (_compareAt[c] <= Cycles)
            {
                _latched |= _timerBits[c];
                raised = true;
            }
        }

        PlanCompare();
        if (raised)
        {
            InterruptStateChanged?.Invoke();
        }
    }

    private readonly ulong[] _compareAt = new ulong[3];

    /// <summary>The cycle counts of each comparator's next match, and the earliest.</summary>
    private void PlanCompare()
    {
        _nextCompare = ulong.MaxValue;
        for (var c = 0; c < 3; c++)
        {
            _compareAt[c] = Cycles + CyclesToCompare(c);
            _nextCompare = Math.Min(_nextCompare, _compareAt[c]);
        }
    }

    /// <summary>Copies the current window into the physical registers.</summary>
    private void SyncPhysical()
    {
        var base4 = _windowBase * 4;
        for (var n = 0; n < 16; n++)
        {
            _physical[(base4 + n) & 63] = A[n];
        }
    }

    /// <summary>WINDOWBASE ← <paramref name="windowBase"/>: the current window becomes the 16 registers from it × 4.</summary>
    private void Rotate(int windowBase)
    {
        SyncPhysical();
        _windowBase = windowBase & 15;
        var base4 = _windowBase * 4;
        for (var n = 0; n < 16; n++)
        {
            A[n] = _physical[(base4 + n) & 63];
        }
    }

    /// <summary>
    /// The registers an instruction may name without a window overflow: the quarters up to the next frame that
    /// WINDOWSTART marks after WINDOWBASE (all 16 while PS.WOE is 0 or PS.EXCM 1).
    /// </summary>
    private void UpdateWindowLimit()
    {
        if ((_ps & (PsWoe | PsExcm)) != PsWoe)
        {
            _limit = 16;
            return;
        }

        var after = Replicated() >> (_windowBase + 1);
        _limit = (BitOperations.TrailingZeroCount(after | 8) + 1) * 4;
    }

    private uint Replicated() => _windowStart | (_windowStart << 16);

    /// <summary>Whether WINDOWSTART marks a frame starting at window <paramref name="frame"/> (modulo 16).</summary>
    private bool Started(int frame) => (_windowStart & (1u << (frame & 15))) != 0;

    /// <summary>
    /// The window overflow exception for an instruction at <paramref name="pc"/> naming a register of a quarter an
    /// older frame holds: the window rotates to that frame (PS.OWB keeps WINDOWBASE), EPC1 is the instruction, and the
    /// handler of the frame's size runs, then RFWO runs the instruction again.
    /// </summary>
    private void WindowOverflow(uint pc)
    {
        var owb = (uint)_windowBase;
        var after = Replicated() >> (_windowBase + 1);
        var n = BitOperations.TrailingZeroCount(after) + 1;
        var size = BitOperations.TrailingZeroCount(after >> n);
        var vector = size switch
        {
            0 => XtensaCore.WindowOverflow4,
            1 => XtensaCore.WindowOverflow8,
            _ => XtensaCore.WindowOverflow12,
        };
        RequireHandler(vector, $"a window overflow ({(size switch { 0 => 4, 1 => 8, _ => 12 })} registers)");
        Rotate(_windowBase + n);
        _ps = (_ps & ~PsOwb) | (owb << 8) | PsExcm;
        _epc[1] = pc;
        Pc = _vecbase + vector;
        UpdateWindowLimit();
        _cycles += 3;
    }

    /// <summary>
    /// A general exception (XEA2) at <paramref name="pc"/>: EXCCAUSE, EXCVADDR; EPC1 and the kernel or user vector, or,
    /// with PS.EXCM set already, DEPC and the double exception vector; PS.EXCM set.
    /// </summary>
    private void GeneralException(int cause, uint pc, uint? address = null, string? detail = null)
    {
        var what = Describe(cause, pc, address, detail);
        var vector = (_ps & PsExcm) != 0 ? Core.DoubleVectorOffset : (_ps & PsUm) != 0 ? Core.UserVectorOffset : Core.KernelVectorOffset;
        RequireHandler(vector, what, exception: true);
        LastException = what;
        if ((_ps & PsExcm) != 0)
        {
            _depc = pc;
        }
        else
        {
            _epc[1] = pc;
        }

        _exccause = (uint)cause;
        if (address is { } at)
        {
            _excvaddr = at;
        }

        _ps |= PsExcm;
        Pc = _vecbase + vector;
        UpdateWindowLimit();
        InterruptStateChanged?.Invoke();
        _cycles += 3;
    }

    /// <summary>Stops the run when the vector at VECBASE + <paramref name="offset"/> is not the program's: what happened.</summary>
    private void RequireHandler(uint offset, string what, bool exception = false)
    {
        var address = _vecbase + offset;
        if (!_bus.HoldsProgram(address))
        {
            throw new ProgramFault(string.Create(CultureInfo.InvariantCulture,
                $"{(exception ? "the program raised " : "")}{what}, whose vector (0x{address:x8}, VECBASE 0x{_vecbase:x8} + " +
                $"0x{offset:x3}) is not the program's{(_vecbase == Core.ResetVecbase ? ": VECBASE is still the ROM's, whose handlers the simulator does not have" : "")}"));
        }
    }

    private static string Describe(int cause, uint pc, uint? address, string? detail)
    {
        var name = cause switch
        {
            IllegalInstruction => "an illegal instruction",
            Syscall => "SYSCALL",
            InstructionFetchError => "an instruction fetch error",
            LoadStoreError => "a load/store error",
            Alloca => "an alloca exception (MOVSP)",
            IntegerDivideByZero => "an integer divide by zero",
            Privileged => "a privileged instruction",
            LoadStoreAlignment => "a load/store alignment error",
            InstrPifAddressError => "an instruction PIF address error (no memory there)",
            LoadStorePifAddressError => "a load/store PIF address error (no memory there)",
            InstFetchProhibited => "an instruction fetch prohibited",
            LoadProhibited => "a load prohibited",
            StoreProhibited => "a store prohibited",
            >= 32 and < 40 => $"coprocessor {cause - 32} disabled",
            _ => $"exception {cause}",
        };
        return string.Create(CultureInfo.InvariantCulture,
            $"{name} (EXCCAUSE {cause}) at pc 0x{pc:x8}{(address is { } at ? $", address 0x{at:x8}" : "")}{(detail is null ? "" : $": {detail}")}");
    }

    /// <summary>An instruction's load: region protection, then the bus (with its cycles).</summary>
    private uint Load(uint address, int size)
    {
        if ((AttributeAccess[_dataAttributes[address >> 29]] & AccessRead) == 0)
        {
            throw new XtensaBusError(address, LoadProhibited, "the region's attribute forbids loads");
        }

        _cycles += _bus.AccessCycles(address);
        return _bus.Read(address, size);
    }

    private void Store(uint address, int size, uint value)
    {
        if ((AttributeAccess[_dataAttributes[address >> 29]] & AccessWrite) == 0)
        {
            throw new XtensaBusError(address, StoreProhibited, "the region's attribute forbids stores");
        }

        _cycles += _bus.AccessCycles(address);
        _bus.Write(address, size, value);
    }

    private uint Fetch(uint pc)
    {
        if ((AttributeAccess[_instructionAttributes[pc >> 29]] & AccessExecute) == 0)
        {
            throw new XtensaBusError(pc, InstFetchProhibited, "the region's attribute forbids execution");
        }

        try
        {
            return _bus.Fetch(pc);
        }
        catch (XtensaBusError error) when (error.Cause == LoadStoreError)
        {
            throw new XtensaBusError(pc, InstructionFetchError, error.Message);
        }
    }

    private uint ReadSr(int number)
    {
        switch (number)
        {
            case Sr.Lbeg: return _lbeg;
            case Sr.Lend: return _lend;
            case Sr.Lcount: return _lcount;
            case Sr.Sar: return _sar;
            case Sr.Br: return _br;
            case Sr.Litbase: return 0;
            case Sr.Scompare1: return _scompare1;
            case Sr.Acclo: return _accLo;
            case Sr.Acchi: return _accHi;
            case >= Sr.M0 and < Sr.M0 + 4: return _m[number - Sr.M0];
            case Sr.WindowBase: return (uint)_windowBase;
            case Sr.WindowStart: return _windowStart;
            case Sr.Mmid: return _mmid;
            case Sr.Eraccess: return _eraccess;
            case Sr.Ibreakenable: return _ibreakenable;
            case Sr.Memctl: return _memctl;
            case Sr.Atomctl: return _atomctl;
            case Sr.Ddr: return _ddr;
            case Sr.Ibreaka0 or Sr.Ibreaka0 + 1: return _ibreaka[number - Sr.Ibreaka0];
            case Sr.Dbreaka0 or Sr.Dbreaka0 + 1: return _dbreaka[number - Sr.Dbreaka0];
            case Sr.Dbreakc0 or Sr.Dbreakc0 + 1: return _dbreakc[number - Sr.Dbreakc0];
            case Sr.Configid0: return Core.ConfigId0;
            case >= Sr.Epc1 and < Sr.Epc1 + 7: return _epc[number - Sr.Epc1 + 1];
            case Sr.Depc: return _depc;
            case >= Sr.Eps2 and < Sr.Eps2 + 6: return _eps[number - Sr.Eps2 + 2];
            case Sr.Configid1: return Core.ConfigId1;
            case >= Sr.Excsave1 and < Sr.Excsave1 + 7: return _excsave[number - Sr.Excsave1 + 1];
            case Sr.Cpenable: return _cpenable;
            case Sr.Interrupt: return Interrupt;
            case Sr.Intenable: return _intenable;
            case Sr.Ps: return _ps;
            case Sr.Vecbase: return _vecbase;
            case Sr.Exccause: return _exccause;
            case Sr.Debugcause: return _debugcause;
            case Sr.Ccount: return Ccount;
            case Sr.Prid: return Core.Prid;
            case Sr.Icount: return _icount;
            case Sr.Icountlevel: return _icountlevel;
            case Sr.Excvaddr: return _excvaddr;
            case >= Sr.Ccompare0 and < Sr.Ccompare0 + 3: return _ccompare[number - Sr.Ccompare0];
            case >= Sr.Misc0 and < Sr.Misc0 + 4: return _misc[number - Sr.Misc0];
            default: return 0;
        }
    }

    private void WriteSr(int number, uint value)
    {
        switch (number)
        {
            case Sr.Lbeg: _lbeg = value; break;
            case Sr.Lend: _lend = value; break;
            case Sr.Lcount: _lcount = value; break;
            case Sr.Sar: _sar = value & 0x3F; break;
            case Sr.Br: _br = value & 0xFFFF; break;
            case Sr.Litbase: break;
            case Sr.Scompare1: _scompare1 = value; break;
            case Sr.Acclo: _accLo = value; break;
            case Sr.Acchi: _accHi = (uint)(sbyte)value; break;
            case >= Sr.M0 and < Sr.M0 + 4: _m[number - Sr.M0] = value; break;
            case Sr.WindowBase: Rotate((int)(value & 15)); UpdateWindowLimit(); break;
            case Sr.WindowStart: _windowStart = value & 0xFFFF; UpdateWindowLimit(); break;
            case Sr.Mmid: _mmid = value; break;
            case Sr.Eraccess: _eraccess = value & 0xFFFF; break;
            case Sr.Ibreakenable: _ibreakenable = value & 3; break;
            case Sr.Memctl: _memctl = value; break;
            case Sr.Atomctl: _atomctl = value & 0x3F; break;
            case Sr.Ddr: _ddr = value; break;
            case Sr.Ibreaka0 or Sr.Ibreaka0 + 1: _ibreaka[number - Sr.Ibreaka0] = value; break;
            case Sr.Dbreaka0 or Sr.Dbreaka0 + 1: _dbreaka[number - Sr.Dbreaka0] = value; break;
            case Sr.Dbreakc0 or Sr.Dbreakc0 + 1: _dbreakc[number - Sr.Dbreakc0] = value; break;
            case >= Sr.Epc1 and < Sr.Epc1 + 7: _epc[number - Sr.Epc1 + 1] = value; break;
            case Sr.Depc: _depc = value; break;
            case >= Sr.Eps2 and < Sr.Eps2 + 6: _eps[number - Sr.Eps2 + 2] = value; break;
            case >= Sr.Excsave1 and < Sr.Excsave1 + 7: _excsave[number - Sr.Excsave1 + 1] = value; break;
            case Sr.Cpenable: _cpenable = value & 0xFF; break;
            case Sr.Interrupt:
                // WSR INTSET: the software interrupts
                _latched |= value & _softwareMask;
                InterruptStateChanged?.Invoke();
                break;
            case Sr.Intclear:
                _latched &= ~(value & (_softwareMask | _edgeMask));
                InterruptStateChanged?.Invoke();
                break;
            case Sr.Intenable:
                _intenable = value;
                InterruptStateChanged?.Invoke();
                break;
            case Sr.Ps:
                Ps = value;
                break;
            case Sr.Vecbase: _vecbase = value; break;
            case Sr.Exccause: _exccause = value; break;
            case Sr.Debugcause: _debugcause = value; break;
            case Sr.Ccount:
                _ccountOffset = value - (uint)Cycles;
                PlanCompare();
                break;
            case Sr.Icount: _icount = value; break;
            case Sr.Icountlevel: _icountlevel = value & 0xF; break;
            case Sr.Excvaddr: _excvaddr = value; break;
            case >= Sr.Ccompare0 and < Sr.Ccompare0 + 3:
                _ccompare[number - Sr.Ccompare0] = value;
                _latched &= ~_timerBits[number - Sr.Ccompare0];
                PlanCompare();
                InterruptStateChanged?.Invoke();
                break;
            case >= Sr.Misc0 and < Sr.Misc0 + 4: _misc[number - Sr.Misc0] = value; break;
        }
    }

    private uint ReadUr(int number) => number switch
    {
        Ur.Threadptr => _threadptr,
        Ur.Fcr => _fcr,
        Ur.Fsr => (uint)_fsrFlags << 7,
        Ur.Expstate => _expstate,
        Ur.GpioOut when Core.Isa.FourByteFormat => _gpioOut,
        _ => _userRegisters.GetValueOrDefault(number),
    };

    private void WriteUr(int number, uint value)
    {
        switch (number)
        {
            case Ur.Threadptr: _threadptr = value; break;
            case Ur.Fcr: _fcr = value & 0x7F; break;
            case Ur.Fsr: _fsrFlags = (int)(value >> 7) & 0x1F; break;
            case Ur.Expstate: _expstate = value; break;
            case Ur.GpioOut when Core.Isa.FourByteFormat: _gpioOut = value & 0xFF; break;
            default: _userRegisters[number] = value; break;
        }
    }

    /// <summary>The ESP32-S3's dedicated GPIO outputs (the GPIO_OUT user register, EE.WR_MASK_GPIO_OUT and its kin), 8 bits.</summary>
    public uint DedicatedGpioOut => _gpioOut;

    /// <summary>What EE.GET_GPIO_IN reads: the ESP32-S3's dedicated GPIO inputs (the chip's), 8 bits.</summary>
    public Func<uint>? DedicatedGpioIn { get; set; }

    /// <summary>Called when the dedicated GPIO outputs changed.</summary>
    public Action? DedicatedGpioChanged { get; set; }
}
