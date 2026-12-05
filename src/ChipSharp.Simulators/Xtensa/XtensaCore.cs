namespace ChipSharp.Simulators.Xtensa;

/// <summary>How an interrupt of an Xtensa core is raised (Xtensa ISA Reference Manual, 4.4.6: the interrupt types).</summary>
public enum XtensaInterruptType
{
    /// <summary>An external level-sensitive line: pending while the line is high.</summary>
    Level,

    /// <summary>An external edge-triggered line: latched in INTERRUPT on a rising edge, cleared by INTCLEAR.</summary>
    Edge,

    /// <summary>Raised by WSR INTSET, cleared by INTCLEAR.</summary>
    Software,

    /// <summary>A CCOMPAREn match; cleared by writing CCOMPAREn.</summary>
    Timer,

    /// <summary>The non-maskable interrupt: edge-triggered, taken at level 7 whatever INTENABLE and PS.INTLEVEL say.</summary>
    Nmi,

    /// <summary>The performance counters' (not modelled: never raised).</summary>
    Profiling,
}

/// <summary>
/// An Xtensa core configuration as the simulator needs it: its instruction set (<see cref="XtensaIsa"/>), its interrupts
/// (each one's level and type), the timers' interrupts, the vectors' offsets from VECBASE and the reset values of VECBASE,
/// PRID and CONFIGID. The ESP32's and the ESP32-S3's cores have the same interrupts, levels and vectors (their
/// configurations' core-isa.h: XCHAL_INTn_LEVEL, XCHAL_INTn_TYPE, XCHAL_TIMERn_INTERRUPT, XCHAL_*_VECOFS): six interrupt
/// levels and the NMI's 7, EXCM masking up to level 3 (XCHAL_EXCM_LEVEL), the debug level 6.
/// </summary>
public sealed record XtensaCore
{
    /// <summary>The levels of interrupts 0-31: XCHAL_INT0_LEVEL ... XCHAL_INT31_LEVEL.</summary>
    private static readonly int[] EspLevels =
        [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 3, 1, 1, 7, 3, 5, 1, 1, 2, 2, 2, 3, 3, 4, 4, 5, 3, 4, 3, 4, 5];

    private static readonly XtensaInterruptType[] EspTypes = [.. Enumerable.Range(0, 32).Select(n => n switch
    {
        6 or 15 or 16 => XtensaInterruptType.Timer,
        7 or 29 => XtensaInterruptType.Software,
        10 or 22 or 28 or 30 => XtensaInterruptType.Edge,
        11 => XtensaInterruptType.Profiling,
        14 => XtensaInterruptType.Nmi,
        _ => XtensaInterruptType.Level,
    })];

    /// <summary>The ESP32's PRO CPU (Xtensa LX6, release LX6.0.3; CONFIGID 0xC2BCFFFE, 0x1CC5FE96; PRID 0xCDCD).</summary>
    public static XtensaCore Esp32 { get; } = new()
    {
        Name = "Xtensa LX6",
        Isa = XtensaIsa.Esp32,
        ConfigId0 = 0xC2BC_FFFE,
        ConfigId1 = 0x1CC5_FE96,
    };

    /// <summary>The ESP32-S3's core 0 (Xtensa LX7, release LX7.0.12; CONFIGID 0xC2F0FFFE, 0x23090F1F; PRID 0xCDCD).</summary>
    public static XtensaCore Esp32s3 { get; } = new()
    {
        Name = "Xtensa LX7",
        Isa = XtensaIsa.Esp32s3,
        ConfigId0 = 0xC2F0_FFFE,
        ConfigId1 = 0x2309_0F1F,
    };

    /// <summary>"Xtensa LX6".</summary>
    public required string Name { get; init; }

    public required XtensaIsa Isa { get; init; }

    /// <summary>Each interrupt's level, 1-7.</summary>
    public IReadOnlyList<int> Levels { get; init; } = EspLevels;

    public IReadOnlyList<XtensaInterruptType> Types { get; init; } = EspTypes;

    /// <summary>The interrupts of CCOMPARE0, 1 and 2.</summary>
    public IReadOnlyList<int> TimerInterrupts { get; init; } = [6, 15, 16];

    /// <summary>The highest level of the ordinary interrupts (2-6 are the medium and high ones), and the levels PS.EXCM masks.</summary>
    public int InterruptLevels { get; init; } = 6;

    public int ExcmLevel { get; init; } = 3;

    /// <summary>The debug exception's level (BREAK's, when a debugger is attached).</summary>
    public int DebugLevel { get; init; } = 6;

    /// <summary>VECBASE after reset: the vectors in the ROM.</summary>
    public uint ResetVecbase { get; init; } = 0x4000_0000;

    /// <summary>PRID: the PRO CPU's (APP_CPU's is 0xABAB).</summary>
    public uint Prid { get; init; } = 0xCDCD;

    public uint ConfigId0 { get; init; }

    public uint ConfigId1 { get; init; }

    /// <summary>The offsets from VECBASE of the window vectors: overflow and underflow of 4, 8 and 12 registers.</summary>
    public const uint WindowOverflow4 = 0x000, WindowUnderflow4 = 0x040, WindowOverflow8 = 0x080, WindowUnderflow8 = 0x0C0,
        WindowOverflow12 = 0x100, WindowUnderflow12 = 0x140;

    /// <summary>The offsets of the level-n interrupt vectors, n 2-7 (6 is the debug vector, 7 the NMI's).</summary>
    public static uint LevelVector(int level) => 0x180 + 0x40 * (uint)(level - 2);

    /// <summary>The kernel, user and double exception vectors' offsets.</summary>
    public const uint KernelVector = 0x300, UserVector = 0x340, DoubleVector = 0x3C0;

    /// <summary>This configuration's kernel exception vector's offset from VECBASE (the ESP32s': <see cref="KernelVector"/>).</summary>
    public uint KernelVectorOffset { get; init; } = KernelVector;

    /// <summary>This configuration's user exception vector's offset (the ESP32s': <see cref="UserVector"/>).</summary>
    public uint UserVectorOffset { get; init; } = UserVector;

    /// <summary>This configuration's double exception vector's offset (the ESP32s': <see cref="DoubleVector"/>).</summary>
    public uint DoubleVectorOffset { get; init; } = DoubleVector;

    /// <summary>This configuration's level-n interrupt vectors' offsets, by level (null: the ESP32s', <see cref="LevelVector"/>).</summary>
    public IReadOnlyDictionary<int, uint>? LevelVectorOffsets { get; init; }

    /// <summary>The offset of the level-<paramref name="level"/> interrupt vector of this configuration.</summary>
    public uint LevelVectorOffset(int level) => LevelVectorOffsets is { } offsets ? offsets[level] : LevelVector(level);

    /// <summary>
    /// The ESP8266's core (Tensilica's L106, an Xtensa LX106: QEMU's target/xtensa/core-lx106/core-isa.h; CONFIGID
    /// 0xC28CDAFA, 0x1082B6F6): the call0 ABI (no windowed registers), <see cref="XtensaIsa.Lx106"/>; 15 interrupts, 0-13 at
    /// level 1 (0-5 level-, 8-13 edge-triggered lines, 6 CCOMPARE0, the one timer, 7 software), 14 the NMI at level 3;
    /// two interrupt levels and the debug level 2, XCHAL_EXCM_LEVEL 1; the vectors at VECBASE + 0x10 (debug, level 2), 0x20
    /// (NMI, level 3), 0x30 (kernel), 0x50 (user), 0x70 (double). Interrupts 15-31 do not exist: never raised.
    /// </summary>
    public static XtensaCore Lx106 { get; } = new()
    {
        Name = "Xtensa LX106",
        Isa = XtensaIsa.Lx106,
        ConfigId0 = 0xC28C_DAFA,
        ConfigId1 = 0x1082_B6F6,
        Levels = [.. Enumerable.Range(0, 32).Select(n => n == 14 ? 3 : 1)],
        Types = [.. Enumerable.Range(0, 32).Select(n => n switch
        {
            <= 5 => XtensaInterruptType.Level,
            6 => XtensaInterruptType.Timer,
            7 => XtensaInterruptType.Software,
            <= 13 => XtensaInterruptType.Edge,
            14 => XtensaInterruptType.Nmi,
            _ => XtensaInterruptType.Profiling,
        })],
        TimerInterrupts = [6],
        InterruptLevels = 2,
        ExcmLevel = 1,
        DebugLevel = 2,
        KernelVectorOffset = 0x30,
        UserVectorOffset = 0x50,
        DoubleVectorOffset = 0x70,
        LevelVectorOffsets = new Dictionary<int, uint> { [2] = 0x10, [3] = 0x20 },
    };
}
