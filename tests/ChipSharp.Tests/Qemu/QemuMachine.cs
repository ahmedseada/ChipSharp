namespace ChipSharp.Tests.Qemu;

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
    /// <see cref="XtensaQemu"/>).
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

    public static IReadOnlyList<QemuMachine> All { get; } = [Esp32, Esp32s3];

    /// <summary>The machine called <paramref name="name"/> (esp32, esp32s3).</summary>
    public static QemuMachine Get(string name) => All.Single(machine => machine.Name == name);

    /// <summary>The sizes of flash QEMU takes for a full flash image (it picks the flash chip by the size).</summary>
    public static IReadOnlyList<long> FlashSizes { get; } = [2 << 20, 4 << 20, 8 << 20, 16 << 20];

    /// <summary>Whether [<paramref name="start"/>, <paramref name="end"/>) is in the internal RAM.</summary>
    public bool InRam(uint start, uint end) => Ram.Any(ram => start >= ram.Start && end <= ram.End);

    public override string ToString() => Name;
}
