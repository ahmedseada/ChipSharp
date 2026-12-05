namespace ChipSharp.Tests.Qemu;

/// <summary>The core of a <see cref="QemuMachine"/>, which says which QEMU runs it and how its program stops.</summary>
internal enum QemuArchitecture
{
    /// <summary>Xtensa LX6, LX7 (qemu-system-xtensa): WAITI and BREAK, <see cref="XtensaStops"/>.</summary>
    Xtensa,

    /// <summary>32-bit RISC-V (qemu-system-riscv32): wfi and ebreak, <see cref="RiscVStops"/>.</summary>
    RiscV32,
}

/// <summary>
/// A machine of Espressif's QEMU: the chip it is, the ROM images QEMU boots it with, where its ROM looks for the program
/// in flash, its internal RAM as QEMU maps it, and the facts of its core the runner needs.
/// </summary>
/// <param name="Name">QEMU's -machine, also esptool's --chip.</param>
/// <param name="Target">The ChipSharp target of its board.</param>
/// <param name="RomFiles">The ROM images in QEMU's data folder (the PRO CPU's first).</param>
/// <param name="BootOffset">Where in flash the ROM loads its second stage from: an ESP image there boots as the program.</param>
/// <param name="Ram">The internal RAM, [start, end): what QEMU can load an ELF into itself (-kernel).</param>
/// <param name="IntEnableRegister">INTENABLE's GDB number in the core's register list.</param>
internal sealed record QemuMachine(string Name, string Target, IReadOnlyList<string> RomFiles, uint BootOffset,
    IReadOnlyList<(uint Start, uint End)> Ram, int IntEnableRegister)
{
    /// <summary>Its core: Xtensa (the default) or RISC-V, which QEMU runs it and how its program stops.</summary>
    public QemuArchitecture Architecture { get; init; } = QemuArchitecture.Xtensa;

    /// <summary>The QEMU program that has the machine: qemu-system-xtensa or qemu-system-riscv32.</summary>
    public string Program => Architecture == QemuArchitecture.RiscV32 ? "qemu-system-riscv32" : "qemu-system-xtensa";

    /// <summary>
    /// The -serial port of the program's console: 0, UART0, on the Xtensa machines and the C3 (built with its console there:
    /// <see cref="BuildTarget"/>); the C6's is its USB Serial/JTAG controller, which Espressif's QEMU puts on -serial 2
    /// (UART0 and UART1 are 0 and 1), output only.
    /// </summary>
    public int ConsoleSerial { get; init; }

    /// <summary>
    /// The board file QEMU's runs build for instead of <see cref="Target"/>, when the machine needs the console elsewhere
    /// than the board has it: its name and its JSON, which inherits the board (the ESP32-C3's "consolePort": "uart0", as
    /// QEMU's C3 USB Serial/JTAG controller is a stub that reads 0); null for the board itself.
    /// </summary>
    public (string Name, string Json)? QemuBoard { get; init; }

    /// <summary>The target QEMU's runs build for: <see cref="QemuBoard"/>'s, else <see cref="Target"/>.</summary>
    public string BuildTarget => QemuBoard?.Name ?? Target;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<string>> TargetFolders = new();

    /// <summary>
    /// The targets folder QEMU's runs build from: the tests' own (the shipped files), or, for a machine with a
    /// <see cref="QemuBoard"/>, a copy of it with that board's file written next to them (once a test run).
    /// </summary>
    public string TargetsFolder => QemuBoard is not { } board
        ? Path.Combine(AppContext.BaseDirectory, "targets")
        : TargetFolders.GetOrAdd(Name, _ => new Lazy<string>(() => ChipSharp.Tests.Build.TargetFiles.WithShipped(
            Path.Combine(Path.GetTempPath(), "chipsharp-tests", $"qemu-targets-{Name}-{Environment.ProcessId}"), board))).Value;

    /// <summary>The GDB number of the PC in the core's register list: Xtensa's 0, RISC-V's 32 (after x0-x31).</summary>
    public int PcRegisterNumber => Architecture == QemuArchitecture.RiscV32 ? 32 : PcRegister;

    /// <summary>The core's debug level: a BREAK takes the debug exception while PS.INTLEVEL is below it, else is nothing.</summary>
    public const int DebugLevel = 6;

    /// <summary>The highest level of the interrupts PS.INTLEVEL masks (6 is the debug level, 7 the NMI's).</summary>
    public const int MaskableLevel = 5;

    /// <summary>The GDB numbers of the registers the runner reads: PC, PS.</summary>
    public const int PcRegister = 0, PsRegister = 73;

    /// <summary>Where both cores start (the static reset vector, in the ROM).</summary>
    public const uint ResetVector = 0x40000400;

    /// <summary>
    /// Whether QEMU runs the APP CPU from reset: the S3's does, through an empty ROM when QEMU loads an ELF itself and
    /// through the ROM's wait for the PRO CPU otherwise, where the ESP32's is held until the program starts it. Its
    /// instructions would count in -icount's time (one count for both cores), so the runner parks it (see
    /// <see cref="EspQemu"/>).
    /// </summary>
    public bool RunsAppCpu { get; init; }

    /// <summary>
    /// The ESP32 (Xtensa LX6, two cores): the ESP32-DevKitC's chip. Its RAM in QEMU: SRAM's data bus 0x3FFAE000 on, its
    /// instruction bus 0x40080000 on (QEMU's two do not alias, as SRAM1's do on the chip), the RTC memories.
    /// </summary>
    public static QemuMachine Esp32 { get; } = new("esp32", "esp32-devkitc", ["esp32-v3-rom.bin", "esp32-v3-rom-app.bin"],
        0x1000, [(0x3FFAE000, 0x40000000), (0x40080000, 0x400C0000), (0x3FF80000, 0x3FF82000), (0x400C0000, 0x400C2000),
            (0x50000000, 0x50002000)], IntEnableRegister: 141);

    /// <summary>
    /// The ESP32-S3 (Xtensa LX7, two cores): the ESP32-S3-DevKitC-1's chip. Its RAM in QEMU: 0x3FC80000 on (data),
    /// 0x40370000 on (instructions; QEMU's two do not alias, as the chip's do), the RTC memories.
    /// </summary>
    public static QemuMachine Esp32s3 { get; } = new("esp32s3", "esp32s3-devkitc", ["esp32s3_rev0_rom.bin"], 0x0,
        [(0x3FC80000, 0x3FDF0000), (0x40370000, 0x403F0000), (0x600FE000, 0x60100000), (0x50000000, 0x50002000)],
        IntEnableRegister: 164)
    {
        RunsAppCpu = true,
    };

    /// <summary>
    /// The ESP32-C6 (RISC-V, RV32IMAC, one HP core: QEMU has no LP core): the SuperMini's chip, not yet tried on a real
    /// board. Its RAM in QEMU: the HP SRAM at 0x40800000 (instructions and data, 512 KB) and the LP SRAM. Espressif's QEMU
    /// (esp-develop-9.2.2-20261109) models its UART0 and UART1, SYSTIMER, the timer groups and MWDT, the interrupt matrix
    /// with PLIC_MX and INTPRI, and the USB Serial/JTAG controller's output on -serial 2 (<see cref="ConsoleSerial"/>); no
    /// GPIO, I2C, SPI, LEDC or ADC. Its ROM boots an ESP image at flash 0x0.
    /// </summary>
    public static QemuMachine Esp32c6 { get; } = new("esp32c6", "esp32c6-supermini", ["esp32c6-rom.bin"], 0x0,
        [(0x40800000, 0x40880000), (0x50000000, 0x50004000)], IntEnableRegister: -1)
    {
        Architecture = QemuArchitecture.RiscV32,
        ConsoleSerial = 2,
    };

    /// <summary>
    /// The ESP32-C3 (RISC-V, RV32IMC, one core): the SuperMini's chip, not yet tried on a real board. Its RAM in QEMU: SRAM
    /// from 0x4037C000 on the instruction bus (with the cache's 16 KB) and 0x3FC80000 on the data bus, the same memory
    /// (QEMU's esp32c3.iram, at 0x4000 into it on the data bus), and the RTC memory. Espressif's QEMU
    /// (esp-develop-9.2.2-20261109) models its UART0 and UART1, SYSTIMER, the timer groups and RTC_CNTL, the interrupt
    /// matrix with INTC, and the USB Serial/JTAG controller as a stub that reads 0 (EP1_CONF never says the FIFO has room),
    /// so its runs build the program with the console on UART0 (<see cref="QemuBoard"/>), -serial 0; no I2C, SPI, LEDC or
    /// ADC. Its ROM boots an ESP image at flash 0x0.
    /// </summary>
    public static QemuMachine Esp32c3 { get; } = new("esp32c3", "esp32c3-supermini", ["esp32c3-rom.bin"], 0x0,
        [(0x3FC80000, 0x3FCE0000), (0x4037C000, 0x403E0000), (0x50000000, 0x50002000)], IntEnableRegister: -1)
    {
        Architecture = QemuArchitecture.RiscV32,
        ConsoleSerial = 0,
        QemuBoard = ("esp32c3-supermini-uart0",
            """{ "inherits": "esp32c3-supermini", "consolePort": "uart0" }"""),
    };

    /// <summary>The Xtensa machines (esp32, esp32s3), which qemu-system-xtensa runs.</summary>
    public static IReadOnlyList<QemuMachine> All { get; } = [Esp32, Esp32s3];

    /// <summary>Every machine the tests run: the Xtensa ones and the RISC-V esp32c6 and esp32c3 (qemu-system-riscv32).</summary>
    public static IReadOnlyList<QemuMachine> Every { get; } = [Esp32, Esp32s3, Esp32c6, Esp32c3];

    /// <summary>The machine called <paramref name="name"/> (esp32, esp32s3, esp32c6, esp32c3).</summary>
    public static QemuMachine Get(string name) => Every.Single(machine => machine.Name == name);

    /// <summary>The sizes of flash QEMU takes for a full flash image (it picks the flash chip by the size).</summary>
    public static IReadOnlyList<long> FlashSizes { get; } = [2 << 20, 4 << 20, 8 << 20, 16 << 20];

    /// <summary>Whether [<paramref name="start"/>, <paramref name="end"/>) is in the internal RAM.</summary>
    public bool InRam(uint start, uint end) => Ram.Any(ram => start >= ram.Start && end <= ram.End);

    public override string ToString() => Name;
}
