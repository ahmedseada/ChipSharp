namespace ChipSharp.Simulators.Esp32;

/// <summary>Which of the CPU's buses reaches a memory at an address.</summary>
internal enum EspBus
{
    /// <summary>The data bus: any access.</summary>
    Data,

    /// <summary>The instruction bus: fetches, and 32-bit aligned loads and stores (L32I, S32I, L32R).</summary>
    Instruction,

    /// <summary>Both (the RTC memories).</summary>
    Both,
}

/// <summary>
/// A memory as the CPU sees it at an address range: which bank of the chip, from where in it, through which bus, and
/// whether the instruction bus's words are in the reverse order of the data bus's (the ESP32's SRAM1).
/// </summary>
internal sealed record EspRegion(string Name, uint Start, uint End, int Bank, uint BankOffset, EspBus Bus, bool Reversed = false,
    bool ReadOnly = false);

/// <summary>
/// The memory map of the ESP32 (TRM v5, chapter 3 System and Memory; ESP-IDF's soc.h) and the ESP32-S3 (TRM chapter 4;
/// soc.h), and the addresses and interrupt sources of the peripherals the simulator models (the SVDs; ESP-IDF's
/// soc/interrupts.h agrees with the SVDs' &lt;interrupt&gt; numbers): the banks of SRAM and RTC memory and the ranges each
/// bus reaches them at, the flash's instruction and data ranges (the cache and its MMU), the ROM's, the peripherals'.
/// </summary>
internal sealed record EspXtensaMap
{
    /// <summary>The value that unlocks a watchdog's registers (TIMG_WDT_WKEY, RTC_CNTL_WDT_WKEY).</summary>
    public const uint WatchdogKey = 0x50D8_3AA1;

    /// <summary>The devkits' 40 MHz crystal, the PLL's APB (80 MHz), RC_FAST (the S3's 17.5 MHz).</summary>
    public const long XtalHz = 40_000_000, ApbPllHz = 80_000_000, RcFastHz = 17_500_000;

    /// <summary>
    /// The ESP32: SRAM0 (192 KB, IRAM 0x4007_0000), SRAM1 (128 KB, DRAM 0x3FFE_0000 and, words reversed, IRAM
    /// 0x400A_0000), SRAM2 (200 KB, DRAM 0x3FFA_E000), RTC FAST (8 KB, 0x3FF8_0000 and 0x400C_0000), RTC SLOW (8 KB,
    /// 0x5000_0000); the flash at 0x3F40_0000 (data, 4 MB) and 0x400C_2000 (instructions, to 0x40BF_FFFF); the ROM at
    /// 0x4000_0000 (instructions, 384 KB) and 0x3FF9_0000 (data, 64 KB); the peripherals at 0x3FF0_0000-0x3FF7_FFFF (DPORT)
    /// and their AHB addresses 0x6000_0000-0x6003_FFFF.
    /// </summary>
    public static EspXtensaMap Esp32 { get; } = new()
    {
        Chip = "esp32",
        Name = "ESP32",
        EspChipId = 0,
        BankSizes = [192 * 1024, 128 * 1024, 200 * 1024, 8 * 1024, 8 * 1024],
        Regions =
        [
            new("SRAM2", 0x3FFA_E000, 0x3FFE_0000, 2, 0, EspBus.Data),
            new("SRAM1", 0x3FFE_0000, 0x4000_0000, 1, 0, EspBus.Data),
            new("SRAM0", 0x4007_0000, 0x400A_0000, 0, 0, EspBus.Instruction),
            new("SRAM1", 0x400A_0000, 0x400C_0000, 1, 0, EspBus.Instruction, Reversed: true),
            new("RTC FAST", 0x3FF8_0000, 0x3FF8_2000, 3, 0, EspBus.Data),
            new("RTC FAST", 0x400C_0000, 0x400C_2000, 3, 0, EspBus.Instruction),
            new("RTC SLOW", 0x5000_0000, 0x5000_2000, 4, 0, EspBus.Both),
        ],
        FlashData = (0x3F40_0000, 0x3F80_0000),
        FlashInstruction = (0x400C_2000, 0x40C0_0000),
        RomInstruction = (0x4000_0000, 0x4006_0000),
        RomData = (0x3FF9_0000, 0x3FFA_0000),
        Peripherals = (0x3FF0_0000, 0x3FF8_0000),
        PeripheralAlias = (0x6000_0000, 0x6004_0000, 0x3FF4_0000),
        RomStack = 0x3FFE_3F20,
        Uart0 = 0x3FF4_0000,
        Gpio = 0x3FF4_4000,
        RtcCntl = 0x3FF4_8000,
        RtcIo = 0x3FF4_8400,
        IoMux = 0x3FF4_9000,
        Timg0 = 0x3FF5_F000,
        Timg1 = 0x3FF6_0000,
        Uart1 = 0x3FF5_0000,
        Uart2 = 0x3FF6_E000,
        Ledc = 0x3FF5_9000,
        Pcnt = 0x3FF5_7000,
        I2c0 = 0x3FF5_3000,
        I2c1 = 0x3FF6_7000,
        Spi2 = 0x3FF6_4000,
        Spi3 = 0x3FF6_5000,
        Sens = 0x3FF4_8800,
        System = 0x3FF0_0000,
        ApbCtrl = 0x3FF6_6000,
        InterruptMatrix = 0x3FF0_0104,
        InterruptStatus = 0x3FF0_00EC,
        FromCpu = 0x3FF0_00DC,
        SourceCount = 69,
        Sources = new()
        {
            [EspSource.Gpio] = 22, [EspSource.GpioNmi] = 23, [EspSource.FromCpu0] = 24, [EspSource.Uart0] = 34,
            [EspSource.Tg0T0] = 14, [EspSource.Tg0T1] = 15, [EspSource.Tg0Wdt] = 16, [EspSource.Tg1T0] = 18,
            [EspSource.Tg1T1] = 19, [EspSource.Tg1Wdt] = 20, [EspSource.RtcCore] = 46, [EspSource.Uart1] = 35,
            [EspSource.Uart2] = 36, [EspSource.Pcnt] = 48,
        },
        GpioLayout = EspGpioLayout.Esp32,
        RtcIntEna = 0x3C,
        Core = Xtensa.XtensaCore.Esp32,
    };

    /// <summary>
    /// The ESP32-S3: SRAM0 (32 KB, IRAM 0x4037_0000), SRAM1 (416 KB, IRAM 0x4037_8000 and DRAM 0x3FC8_8000), SRAM2 (64 KB,
    /// DRAM 0x3FCF_0000), RTC FAST (8 KB, 0x600F_E000), RTC SLOW (8 KB, 0x5000_0000); the flash at 0x3C00_0000 (data, 32 MB)
    /// and 0x4200_0000 (instructions, 32 MB); the ROM at 0x4000_0000 (instructions, 384 KB) and 0x3FF0_0000 (data, 128 KB);
    /// the peripherals at 0x6000_0000-0x600D_FFFF.
    /// </summary>
    public static EspXtensaMap Esp32s3 { get; } = new()
    {
        Chip = "esp32s3",
        Name = "ESP32-S3",
        EspChipId = 9,
        BankSizes = [32 * 1024, 416 * 1024, 64 * 1024, 8 * 1024, 8 * 1024],
        Regions =
        [
            new("SRAM1", 0x3FC8_8000, 0x3FCF_0000, 1, 0, EspBus.Data),
            new("SRAM2", 0x3FCF_0000, 0x3FD0_0000, 2, 0, EspBus.Data),
            new("SRAM0", 0x4037_0000, 0x4037_8000, 0, 0, EspBus.Instruction),
            new("SRAM1", 0x4037_8000, 0x403E_0000, 1, 0, EspBus.Instruction),
            new("RTC FAST", 0x600F_E000, 0x6010_0000, 3, 0, EspBus.Both),
            new("RTC SLOW", 0x5000_0000, 0x5000_2000, 4, 0, EspBus.Both),
        ],
        FlashData = (0x3C00_0000, 0x3E00_0000),
        FlashInstruction = (0x4200_0000, 0x4400_0000),
        RomInstruction = (0x4000_0000, 0x4006_0000),
        RomData = (0x3FF0_0000, 0x3FF2_0000),
        Peripherals = (0x6000_0000, 0x600E_0000),
        RomStack = 0x3FCE_B700,
        Uart0 = 0x6000_0000,
        Gpio = 0x6000_4000,
        RtcCntl = 0x6000_8000,
        IoMux = 0x6000_9000,
        Timg0 = 0x6001_F000,
        Timg1 = 0x6002_0000,
        Systimer = 0x6002_3000,
        UsbSerialJtag = 0x6003_8000,
        System = 0x600C_0000,
        InterruptMatrix = 0x600C_2000,
        InterruptStatus = 0x600C_218C,
        FromCpu = 0x600C_0030,
        SourceCount = 99,
        Sources = new()
        {
            [EspSource.Gpio] = 16, [EspSource.GpioNmi] = 17, [EspSource.FromCpu0] = 79, [EspSource.Uart0] = 27,
            [EspSource.Tg0T0] = 50, [EspSource.Tg0T1] = 51, [EspSource.Tg0Wdt] = 52, [EspSource.Tg1T0] = 53,
            [EspSource.Tg1T1] = 54, [EspSource.Tg1Wdt] = 55, [EspSource.RtcCore] = 39, [EspSource.SystimerTarget0] = 57,
            [EspSource.UsbSerialJtag] = 96, [EspSource.Uart1] = 28, [EspSource.Uart2] = 29, [EspSource.Pcnt] = 41,
        },
        GpioLayout = EspGpioLayout.Esp32s3,
        RtcIntEna = 0x40,
        Core = Xtensa.XtensaCore.Esp32s3,
    };

    /// <summary>The chip's name as chipsim takes it ("esp32") and as the lines print it ("ESP32").</summary>
    public required string Chip { get; init; }

    public required string Name { get; init; }

    /// <summary>The ESP image's chip ID (esptool's IMAGE_CHIP_ID): the ESP32's 0, the S3's 9.</summary>
    public required int EspChipId { get; init; }

    /// <summary>The sizes of the memory banks the regions name: SRAM0, SRAM1, SRAM2, RTC FAST, RTC SLOW.</summary>
    public required IReadOnlyList<int> BankSizes { get; init; }

    public required IReadOnlyList<EspRegion> Regions { get; init; }

    public required (uint Start, uint End) FlashData { get; init; }

    public required (uint Start, uint End) FlashInstruction { get; init; }

    public required (uint Start, uint End) RomInstruction { get; init; }

    public required (uint Start, uint End) RomData { get; init; }

    public required (uint Start, uint End) Peripherals { get; init; }

    /// <summary>The ESP32's AHB addresses of its peripherals: the range, and the DPORT address its start reaches.</summary>
    public (uint Start, uint End, uint Target)? PeripheralAlias { get; init; }

    /// <summary>Where the ROM's loader leaves the stack pointer (a1) when it calls the program.</summary>
    public required uint RomStack { get; init; }

    public required uint Uart0 { get; init; }

    public required uint Gpio { get; init; }

    public required uint RtcCntl { get; init; }

    /// <summary>The ESP32's RTCIO, where its RTC pads' pulls are (0 on the S3, whose IO MUX has every pad's).</summary>
    public uint RtcIo { get; init; }

    public required uint IoMux { get; init; }

    public required uint Timg0 { get; init; }

    public required uint Timg1 { get; init; }

    /// <summary>
    /// The ESP32's peripherals of ChipSharp.Hardware's buses and outputs (0 on the S3, whose are not modelled here): UART1 and
    /// UART2, the LEDC, I2C0 and I2C1, SPI2 and SPI3, and SENS (the SAR ADCs' RTC controllers).
    /// </summary>
    public uint Uart1 { get; init; }

    public uint Uart2 { get; init; }

    public uint Ledc { get; init; }

    /// <summary>The ESP32's pulse counter (PCNT); 0 on the S3, whose peripherals model their own.</summary>
    public uint Pcnt { get; init; }

    public uint I2c0 { get; init; }

    public uint I2c1 { get; init; }

    public uint Spi2 { get; init; }

    public uint Spi3 { get; init; }

    public uint Sens { get; init; }

    /// <summary>The S3's SYSTIMER and USB Serial/JTAG (0 on the ESP32, which has neither).</summary>
    public uint Systimer { get; init; }

    public uint UsbSerialJtag { get; init; }

    /// <summary>DPORT (the ESP32) or SYSTEM (the S3): the CPU's clock and the FROM_CPU interrupts.</summary>
    public required uint System { get; init; }

    /// <summary>The ESP32's APB_CTRL (SYSCLK_CONF's PRE_DIV_CNT); 0 on the S3, whose SYSTEM has it.</summary>
    public uint ApbCtrl { get; init; }

    /// <summary>The interrupt matrix's map registers (source n at 4n), its status registers, CPU_INTR_FROM_CPU_0-3.</summary>
    public required uint InterruptMatrix { get; init; }

    public required uint InterruptStatus { get; init; }

    public required uint FromCpu { get; init; }

    /// <summary>The interrupt matrix's sources.</summary>
    public required int SourceCount { get; init; }

    public required Dictionary<EspSource, int> Sources { get; init; }

    public required EspGpioLayout GpioLayout { get; init; }

    /// <summary>RTC_CNTL's INT_ENA (INT_RAW, INT_ST, INT_CLR the next three).</summary>
    public required uint RtcIntEna { get; init; }

    public required Xtensa.XtensaCore Core { get; init; }

    public bool IsS3 => EspChipId == 9;

    /// <summary>Whether <paramref name="address"/> is in the range [start, end).</summary>
    public static bool In(uint address, (uint Start, uint End) range) => address - range.Start < range.End - range.Start;
}

/// <summary>The interrupt sources the simulator raises, by ESP-IDF's names (ETS_*_INTR_SOURCE).</summary>
internal enum EspSource
{
    Gpio,
    GpioNmi,
    FromCpu0,
    Uart0,
    Tg0T0,
    Tg0T1,
    Tg0Wdt,
    Tg1T0,
    Tg1T1,
    Tg1Wdt,
    RtcCore,
    SystimerTarget0,
    UsbSerialJtag,
    Uart1,
    Uart2,
    Pcnt,
}
