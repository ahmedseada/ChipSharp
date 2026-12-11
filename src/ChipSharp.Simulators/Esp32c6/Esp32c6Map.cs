namespace ChipSharp.Simulators.Esp32c6;

/// <summary>
/// The ESP32-C6's memory map and the addresses of the peripherals the simulator models, in one table. The memories are
/// ESP-IDF's (v6.1.1, components/soc/esp32c6/include/soc/soc.h: SOC_IROM_MASK_*, SOC_IRAM_*, SOC_RTC_IRAM_*, SOC_IROM_*,
/// SOC_ROM_STACK_START), PLIC_MX the register base of soc/esp32c6 reg_base.h (DR_REG_PLIC_MX_BASE), the peripherals' base
/// addresses Espressif's SVD (chips/svd/esp32c6.svd; the C5's, but for the memory), the interrupt sources ESP-IDF's
/// soc/interrupts.h (the SVD's &lt;interrupt&gt; numbers agree), and the interrupt matrix's map registers at 4 × the
/// source, as the SVD and interrupt_plic_ll_route have them; its status registers at 0x134-0x13C.
/// </summary>
public static class Esp32c6Map
{
    /// <summary>The mask ROM (320 KB), where the ROM's functions are (components/esp_rom/esp32c6/ld/esp32c6.rom.ld).</summary>
    public const uint RomStart = 0x4000_0000, RomEnd = 0x4005_0000;

    /// <summary>The HP SRAM (512 KB), instructions and data.</summary>
    public const uint SramStart = 0x4080_0000, SramEnd = 0x4088_0000;

    /// <summary>The LP SRAM (16 KB).</summary>
    public const uint LpSramStart = 0x5000_0000, LpSramEnd = 0x5000_4000;

    /// <summary>Flash through the cache and its MMU: 16 MB of addresses (256 pages of 64 KB).</summary>
    public const uint FlashMapStart = 0x4200_0000, FlashMapEnd = 0x4300_0000;

    /// <summary>PLIC_MX, the controller of the CPU's interrupt lines in machine mode (and PLIC_UX's at 0x400 more).</summary>
    public const uint PlicMx = 0x2000_1000, PlicWindow = 0x800;

    /// <summary>The peripherals' registers.</summary>
    public const uint PeripheralStart = 0x6000_0000, PeripheralEnd = 0x6010_0000;

    public const uint Uart0 = 0x6000_0000, Timg0 = 0x6000_8000, Timg1 = 0x6000_9000, Systimer = 0x6000_A000,
        UsbSerialJtag = 0x6000_F000, InterruptMatrix = 0x6001_0000, IoMux = 0x6009_0000, Gpio = 0x6009_1000,
        Pcr = 0x6009_6000, LpWdt = 0x600B_1C00, Intpri = 0x600C_5000, I2c0 = 0x6000_4000, Ledc = 0x6000_7000,
        ApbSaradc = 0x6000_E000, Spi2 = 0x6008_1000, Pcnt = 0x6001_2000, Rmt = 0x6000_6000;

    /// <summary>The interrupt sources the simulator raises (ETS_..._SOURCE), by ESP-IDF's names.</summary>
    public const int LpWdtSource = 18, FromCpu0Source = 22, GpioSource = 30, GpioNmiSource = 31, Uart0Source = 43,
        UsbSerialJtagSource = 48, Tg0WdtSource = 53, Tg1WdtSource = 56, SystimerTarget0Source = 57, PcntSource = 62;

    /// <summary>The interrupt matrix's sources (ETS_MAX_INTR_SOURCE).</summary>
    public const int SourceCount = 77;

    /// <summary>The GPIO pins: GPIO0 to GPIO30.</summary>
    public const int GpioCount = 31;

    /// <summary>
    /// The clocks: the 40 MHz crystal (the only one, SOC_XTAL_SUPPORT_40M), the SPLL's 480 MHz over 3 (the HP root, 160 MHz)
    /// and its 80 MHz output, RC_FAST (SOC_CLK_RC_FAST_FREQ_APPROX, 17.5 MHz) and RC_SLOW (136 kHz).
    /// </summary>
    public const long XtalHz = 40_000_000, Pll160Hz = 160_000_000, Pll80Hz = 80_000_000, RcFastHz = 17_500_000,
        RcSlowHz = 136_000;

    /// <summary>The value that unlocks a watchdog's registers (TIMG_WDT_WKEY, LP_WDT_WKEY, LP_WDT_SWD_WKEY).</summary>
    public const uint WatchdogKey = 0x50D8_3AA1;

    /// <summary>The ROM's stack, where the ROM leaves sp (soc.h SOC_ROM_STACK_START).</summary>
    public const uint RomStack = 0x4087_E610;

    /// <summary>The peripherals the simulator models, by the SVD's names, and their base addresses (for the tests).</summary>
    public static IReadOnlyDictionary<string, uint> Peripherals { get; } = new Dictionary<string, uint>
    {
        ["UART0"] = Uart0, ["TIMG0"] = Timg0, ["TIMG1"] = Timg1, ["SYSTIMER"] = Systimer, ["USB_DEVICE"] = UsbSerialJtag,
        ["INTERRUPT_CORE0"] = InterruptMatrix, ["IO_MUX"] = IoMux, ["GPIO"] = Gpio, ["PCR"] = Pcr, ["LP_WDT"] = LpWdt,
        ["INTPRI"] = Intpri, ["I2C0"] = I2c0, ["LEDC"] = Ledc, ["APB_SARADC"] = ApbSaradc, ["SPI2"] = Spi2, ["PCNT"] = Pcnt,
        ["RMT"] = Rmt,
    };

    /// <summary>The interrupt sources the simulator raises, by the SVD's names of its &lt;interrupt&gt;s.</summary>
    public static IReadOnlyDictionary<string, int> Interrupts { get; } = new Dictionary<string, int>
    {
        ["LP_WDT"] = LpWdtSource, ["FROM_CPU_INTR0"] = FromCpu0Source, ["FROM_CPU_INTR1"] = FromCpu0Source + 1,
        ["FROM_CPU_INTR2"] = FromCpu0Source + 2, ["FROM_CPU_INTR3"] = FromCpu0Source + 3, ["GPIO"] = GpioSource,
        ["GPIO_NMI"] = GpioNmiSource, ["UART0"] = Uart0Source, ["USB_DEVICE"] = UsbSerialJtagSource,
        ["TG0_WDT_LEVEL"] = Tg0WdtSource, ["TG1_WDT_LEVEL"] = Tg1WdtSource, ["SYSTIMER_TARGET0"] = SystimerTarget0Source,
        ["SYSTIMER_TARGET1"] = SystimerTarget0Source + 1, ["SYSTIMER_TARGET2"] = SystimerTarget0Source + 2,
        ["PCNT"] = PcntSource,
    };
}
