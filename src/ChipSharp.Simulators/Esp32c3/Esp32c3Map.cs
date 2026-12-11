namespace ChipSharp.Simulators.Esp32c3;

/// <summary>
/// The ESP32-C3's memory map and the addresses of the peripherals the simulator models, in one table. The memories are
/// ESP-IDF's (v6.1.1, components/soc/esp32c3/include/soc/soc.h: SOC_IROM_MASK_*, SOC_DIRAM_IRAM_* and SOC_DIRAM_DRAM_*,
/// SOC_RTC_IRAM_*, SOC_DROM_*, SOC_IROM_*, SOC_ROM_STACK_START), the peripherals' base addresses ESP-IDF's soc/esp32c3
/// reg_base.h and Espressif's SVD (chips/svd/esp32c3.svd: all of them other than the C5's and the C6's), the interrupt
/// sources ESP-IDF's soc/interrupts.h (the SVD's &lt;interrupt&gt; numbers agree), and the interrupt matrix's map registers at
/// 4 × the source, INTR_STATUS_0 and _1 at 0xF8 and 0xFC, and INTC, the CPU lines' controller, from 0x104 (CPU_INT_ENABLE
/// to CPU_INT_THRESH at 0x194: interrupt_core0_reg.h).
/// </summary>
public static class Esp32c3Map
{
    /// <summary>The mask ROM (384 KB), where the ROM's functions are (components/esp_rom/esp32c3/ld/esp32c3.rom.ld).</summary>
    public const uint RomStart = 0x4000_0000, RomEnd = 0x4006_0000;

    /// <summary>
    /// SRAM1 (384 KB) on the instruction bus and on the data bus: the same bytes, 0x70_0000 apart (bootloader.memory.ld.in
    /// iram_dram_offset). The instruction cache's 16 KB below it (0x4037_C000) is not RAM a program has.
    /// </summary>
    public const uint IramStart = 0x4038_0000, IramEnd = 0x403E_0000, DramStart = 0x3FC8_0000, DramEnd = 0x3FCE_0000;

    /// <summary>An SRAM1 byte's instruction-bus address less its data-bus one.</summary>
    public const uint IramDramOffset = IramStart - DramStart;

    /// <summary>The RTC slow memory (8 KB), instructions and data at the same addresses.</summary>
    public const uint RtcStart = 0x5000_0000, RtcEnd = 0x5000_2000;

    /// <summary>Flash through the cache and its MMU: the data bus's 8 MB (DROM) and the instruction bus's (IROM).</summary>
    public const uint DromStart = 0x3C00_0000, DromEnd = 0x3C80_0000, IromStart = 0x4200_0000, IromEnd = 0x4280_0000;

    /// <summary>The peripherals' registers.</summary>
    public const uint PeripheralStart = 0x6000_0000, PeripheralEnd = 0x6010_0000;

    public const uint Uart0 = 0x6000_0000, Gpio = 0x6000_4000, RtcCntl = 0x6000_8000, IoMux = 0x6000_9000,
        I2c0 = 0x6001_3000, Rmt = 0x6001_6000, Ledc = 0x6001_9000, Timg0 = 0x6001_F000, Timg1 = 0x6002_0000, Systimer = 0x6002_3000,
        Spi2 = 0x6002_4000, ApbSaradc = 0x6004_0000, UsbSerialJtag = 0x6004_3000, System = 0x600C_0000,
        InterruptMatrix = 0x600C_2000;

    /// <summary>INTC's registers in the interrupt matrix: CPU_INT_ENABLE, the first, at 0x104.</summary>
    public const uint IntcOffset = 0x104;

    /// <summary>The interrupt sources the simulator raises (ETS_..._SOURCE), by ESP-IDF's names.</summary>
    public const int GpioSource = 16, GpioNmiSource = 17, Uart0Source = 21, UsbSerialJtagSource = 26, RtcCoreSource = 27,
        Tg0WdtSource = 33, Tg1WdtSource = 35, SystimerTarget0Source = 37, FromCpu0Source = 50;

    /// <summary>The interrupt matrix's sources (ETS_MAX_INTR_SOURCE).</summary>
    public const int SourceCount = 62;

    /// <summary>The GPIO pins: GPIO0 to GPIO21.</summary>
    public const int GpioCount = 22;

    /// <summary>
    /// The clocks: the 40 MHz crystal (the only one, SOC_XTAL_SUPPORT_40M), the PLL's 80 and 160 MHz for the CPU (CPU_PER_CONF's
    /// CPUPERIOD_SEL), APB's 80 MHz on the PLL, RC_FAST (SOC_CLK_RC_FAST_FREQ_APPROX, 17.5 MHz).
    /// </summary>
    public const long XtalHz = 40_000_000, Pll80Hz = 80_000_000, Pll160Hz = 160_000_000, RcFastHz = 17_500_000;

    /// <summary>The value that unlocks a timer group's watchdog's registers (TIMG_WDT_WKEY).</summary>
    public const uint WatchdogKey = 0x50D8_3AA1;

    /// <summary>The ROM's stack, where the ROM leaves sp (soc.h SOC_ROM_STACK_START).</summary>
    public const uint RomStack = 0x3FCD_E710;

    /// <summary>The peripherals the simulator models, by the SVD's names, and their base addresses (for the tests).</summary>
    public static IReadOnlyDictionary<string, uint> Peripherals { get; } = new Dictionary<string, uint>
    {
        ["UART0"] = Uart0, ["GPIO"] = Gpio, ["RTC_CNTL"] = RtcCntl, ["IO_MUX"] = IoMux, ["I2C0"] = I2c0, ["RMT"] = Rmt, ["LEDC"] = Ledc,
        ["TIMG0"] = Timg0, ["TIMG1"] = Timg1, ["SYSTIMER"] = Systimer, ["SPI2"] = Spi2, ["APB_SARADC"] = ApbSaradc,
        ["USB_DEVICE"] = UsbSerialJtag, ["SYSTEM"] = System, ["INTERRUPT_CORE0"] = InterruptMatrix,
    };

    /// <summary>The interrupt sources the simulator raises, by the SVD's names of its &lt;interrupt&gt;s.</summary>
    public static IReadOnlyDictionary<string, int> Interrupts { get; } = new Dictionary<string, int>
    {
        ["GPIO"] = GpioSource, ["GPIO_NMI"] = GpioNmiSource, ["UART0"] = Uart0Source, ["USB_DEVICE"] = UsbSerialJtagSource,
        ["RTC_CORE"] = RtcCoreSource, ["TG0_WDT_LEVEL"] = Tg0WdtSource, ["TG1_WDT_LEVEL"] = Tg1WdtSource,
        ["SYSTIMER_TARGET0"] = SystimerTarget0Source, ["SYSTIMER_TARGET1"] = SystimerTarget0Source + 1,
        ["SYSTIMER_TARGET2"] = SystimerTarget0Source + 2, ["FROM_CPU_INTR0"] = FromCpu0Source,
        ["FROM_CPU_INTR1"] = FromCpu0Source + 1, ["FROM_CPU_INTR2"] = FromCpu0Source + 2, ["FROM_CPU_INTR3"] = FromCpu0Source + 3,
    };
}
