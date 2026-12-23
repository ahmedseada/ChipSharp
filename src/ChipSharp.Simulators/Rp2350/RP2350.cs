// Ported to C# from c1570/rp2350js src/rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: the Arm side only: the cores are always the Cortex-M33s (coreArch 'arm',
// as run.mjs and two-chips.mjs make the chip), so neither the Hazard3 cores, their decoded-instruction caches
// (sramDecode, flashDecode, psramDecode: invalidateDecodeCache and invalidateFlashDecode do nothing) nor the RISC-V
// accessors (core0, core1, riscvCore0, riscvCore1) are ported, nor the save-state code (flashWritten, psramWritten,
// their change counts, serialize, unserialize, transferState; clock.seal(), which registers the chip's alarms for it).
// C# names and types: the module's constants are RP2350's; the class implements IM33Chip, the seam its cores and PPB
// (P3's) are built on, with uint addresses and values (the core's after its >>> 0), each range check that adds to an
// address made in a long so that it does not wrap; a value written is a long inside the chip, the JavaScript number:
// the core's uint32, or the int32 a byte or halfword write makes from it (which the SIO, the PPB and a block get as it
// is); sram, flash, psram and usbDPRAM are byte arrays and bootrom a uint array, read and written little-endian as
// their typed arrays are on a little-endian host, and sram32, sram16, flash16, flash32, psram16, psram32 and
// usbDPRAMView (views of the same bytes) are not members; the members are built in the constructor, in the order of the
// class's fields, then its constructor's body; the clock is rp2040js's SimulationClock, ported as
// Rp2040.SimulationClock (rp2350js's differs only in its alarm registry, for the save state), and the logger
// Rp2040.ConsoleLogger (rp2350js's logging.ts differs only in its formatting), writing to Console.Out and Console.Error
// (Node's console); the clock listeners a List, called by index as JavaScript's for-of walks an array; the Errors it
// throws are InvalidOperationExceptions with the same text (a number written as JavaScript's toString(16) writes it).
// The A2 boot ROM rp2350js bundles is not in ChipSharp (Raspberry Pi's, BSD-3-Clause, which setup downloads):
// RP2350Options.Bootrom gives its words to the constructor, where rp2350js copies its own in, and LoadBootrom takes
// them as rp2350js's does (or as bytes). The DMA's DREQs are ints (DREQChannel2350's numbers); the USB controller's
// DPRAMUpdated is given the written word's 32 bits; pioActiveSms and pioActivePios are arrays of 12 and 3, as there.
// Hooks for the harness: Peripherals, the map, whose entries run.mjs and two-chips.mjs replace;
// BusAccess, called as each of the six bus methods starts, as psram.mjs wraps them; ReplacedStepThings, which step()
// calls in place of stepThings, as run.mjs replaces it (stepPiosByTheCycle); ReplacedOnTrace, the onTrace field;
// ConsoleWarn, where the parts' direct console.warn calls go (Node: standard error). Nothing else: the same order of
// operations, the same memory accesses in the same order.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>Constructor options for <see cref="RP2350"/> (rp2350.ts's RP2350Options, its Arm side).</summary>
public sealed class RP2350Options
{
    /// <summary>
    /// The boot ROM's 8192 words, copied in where rp2350js copies the A2 boot ROM it bundles (before the first reset).
    /// None leaves the boot ROM zero until <see cref="RP2350.LoadBootrom(uint[])"/>. Not rp2350js's option: ChipSharp
    /// does not hold the boot ROM.
    /// </summary>
    public uint[]? Bootrom { get; init; }

    /// <summary>Path to a HEX/UF2 firmware image to load after initial reset.</summary>
    public string? LoadFirmware { get; init; }
}

/// <summary>
/// rp2350js's RP2350, its Arm side: the chip's memories and its memory map (the boot ROM, the flash and the PSRAM
/// behind XIP, the SRAM, the USB DPRAM, the SIO, the PPB and the APB and AHB blocks), its two Cortex-M33 cores and how
/// it steps them, its pins, its interrupt lines and its blocks.
/// </summary>
public sealed class RP2350 : IM33Chip
{
    public const uint FLASH_START_ADDRESS = 0x10000000;
    public const uint RAM_START_ADDRESS = 0x20000000;
    public const uint APB_START_ADDRESS = 0x40000000;
    public const uint DPRAM_START_ADDRESS = 0x50100000;
    public const uint SIO_START_ADDRESS = 0xd0000000;

    /// <summary>Private Peripheral Bus base (ARMv8-M PPB, per-core).</summary>
    public const uint PPB_START_ADDRESS = 0xe0000000;

    /// <summary>End of internal PPB region (exclusive).</summary>
    public const uint PPB_END_ADDRESS = 0xe1000000;

    /// <summary>Size of the PSRAM behind QMI chip-select 1 (APS6404L-class 8MiB part).</summary>
    public const int PSRAM_SIZE = 8 * MB;

    private const string LOG_NAME = "RP2350";

    private const int KB = 1024;
    private const int MB = 1024 * KB;
    private const int MHz = 1_000_000;

    private const int FLASH_SIZE = 16 * MB;

    // XIP windows are 16MiB each: 0x10xxxxxx = CS0 (flash), 0x11xxxxxx = CS1 (PSRAM).
    // Bits [25:24] pick the chip-select, bits [27:26] pick the alias: 0x10 cached,
    // 0x14 uncached, 0x18 cache maintenance (writes only, never memory), 0x1c
    // uncached + untranslated.
    private const uint XIP_CS_MASK = 0x03000000;
    private const uint XIP_CS1 = 0x01000000;
    private const uint XIP_ALIAS_MASK = 0x0c000000;
    private const uint XIP_MAINTENANCE = 0x08000000;

    // Host listeners notified when clk_sys changes. Push-only: like GPIOPin's listeners,
    // there is no unsubscribe (the closure was untranslatable to C).
    private readonly List<ClockListener> _clockListeners;

    public RP2350(RP2350Options? options = null)
    {
        Bootrom = new uint[(32 >>> 2) * KB];
        BootromBytes = (uint)Bootrom.Length * 4;
        Sram = new byte[(256 * 2 + 8) * 1024];
        Flash = new byte[FLASH_SIZE];
        Psram = new byte[PSRAM_SIZE];
        UsbDPRAM = new byte[4 * KB];

        /* Clocks */
        Clock = new SimulationClock(150 * MHz);
        ClkSys = 150 * MHz;
        ClkPeri = 150 * MHz;
        XoscFreq = 12 * MHz;
        RoscFreq = 6.5 * MHz;

        Sio = new RP2350SIO(this, IRQ2350.SIO_IRQ_FIFO, IRQ2350.SIO_IRQ_FIFO, IRQ2350.SIO_IRQ_MTIMECMP);

        Otp = new RP2350OTP(this, "OTP_BASE");

        Watchdog = new RPWatchdog(this, "WATCHDOG_BASE");

        Uart =
        [
            new RPUART(this, "UART0", IRQ2350.UART0_IRQ,
                new IUARTDMAChannels(DREQChannel2350.DREQ_UART0_RX, DREQChannel2350.DREQ_UART0_TX)),
            new RPUART(this, "UART1", IRQ2350.UART1_IRQ,
                new IUARTDMAChannels(DREQChannel2350.DREQ_UART1_RX, DREQChannel2350.DREQ_UART1_TX)),
        ];
        I2c =
        [
            new RPI2C(this, "I2C0", IRQ2350.I2C0_IRQ),
            new RPI2C(this, "I2C1", IRQ2350.I2C1_IRQ),
        ];
        Pwm = new RPPWM(
            this,
            "PWM_BASE",
            IRQ2350.PWM_IRQ_WRAP_0,
            DREQChannel2350.DREQ_PWM_WRAP0);
        Adc = new RPADC(this, "ADC", IRQ2350.ADC_IRQ_FIFO, DREQChannel2350.DREQ_ADC);

        Gpio = new GPIOPin[48];
        for (var i = 0; i < Gpio.Length; i++)
        {
            Gpio[i] = new GPIOPin(this, i);
        }

        Qspi =
        [
            new GPIOPin(this, 0, "SCLK"),
            new GPIOPin(this, 1, "SS"),
            new GPIOPin(this, 2, "SD0"),
            new GPIOPin(this, 3, "SD1"),
            new GPIOPin(this, 4, "SD2"),
            new GPIOPin(this, 5, "SD3"),
        ];

        Dma = new RP2350DMA(this, "DMA", IRQ2350.DMA_IRQ_0);
        Pio =
        [
            new RPPIO(
                this,
                "PIO0",
                IRQ2350.PIO0_IRQ_0,
                0,
                DREQChannel2350.DREQ_PIO0_RX0,
                DREQChannel2350.DREQ_PIO0_TX0),
            new RPPIO(
                this,
                "PIO1",
                IRQ2350.PIO1_IRQ_0,
                1,
                DREQChannel2350.DREQ_PIO1_RX0,
                DREQChannel2350.DREQ_PIO1_TX0),
            new RPPIO(
                this,
                "PIO2",
                IRQ2350.PIO2_IRQ_0,
                2,
                DREQChannel2350.DREQ_PIO2_RX0,
                DREQChannel2350.DREQ_PIO2_TX0),
        ];
        UsbCtrl = new RPUSBController(this, "USB", IRQ2350.USBCTRL_IRQ);
        Spi =
        [
            new RPSPI(this, "SPI0", IRQ2350.SPI0_IRQ,
                new ISPIDMAChannels(DREQChannel2350.DREQ_SPI0_RX, DREQChannel2350.DREQ_SPI0_TX)),
            new RPSPI(this, "SPI1", IRQ2350.SPI1_IRQ,
                new ISPIDMAChannels(DREQChannel2350.DREQ_SPI1_RX, DREQChannel2350.DREQ_SPI1_TX)),
        ];

        Logger = new ConsoleLogger(LogLevel.Debug, Console.Out, Console.Error, true);

        _clockListeners = [];

        IoQspi = new RPIOQSPI(this, "IO_QSPI_BASE");
        XipQmi = new RPXIPQMI(this, "XIP_QMI_BASE");
        Timer0 = new RPTimer(this, "TIMER0_BASE", IRQ2350.TIMER0_IRQ_0);
        Timer1 = new RPTimer(this, "TIMER1_BASE", IRQ2350.TIMER1_IRQ_0);
        Clocks = new RPClocks(this, "CLOCKS_BASE");
        Psm = new RP2350PSM(this, "PSM_BASE");
        Resets = new RPReset(this, "RESETS_BASE");
        PadsBank0 = new RP2350PADS(this, "PADS_BANK0_BASE", IIOBank.Bank0);
        PadsQspi = new RP2350PADS(this, "PADS_QSPI_BASE", IIOBank.Qspi);
        PllSys = new RP2350PLL(this, "PLL_SYS_BASE");
        PllUsb = new RP2350PLL(this, "PLL_USB_BASE");
        BootRam = new RPBootRAM(this, "BOOTRAM_BASE");
        Trng = new RP2350TRNG(this, "TRNG_BASE");
        Sha256 = new RP2350SHA256(this, "SHA256_BASE");
        Powman = new RP2350POWMAN(this, "POWMAN_BASE");

        Peripherals = new Dictionary<int, IPeripheral>
        {
            [0x40000] = new RP2350SysInfo(this, "SYSINFO_BASE"),
            [0x40008] = new RP2350SysCfg(this, "SYSCFG"),
            [0x40010] = Clocks,
            [0x40018] = Psm,
            [0x40020] = Resets,
            [0x40028] = new RP2350IO(this, "IO_BANK0_BASE"),
            [0x40030] = IoQspi,
            [0x40038] = PadsBank0,
            [0x40040] = PadsQspi,
            [0x40048] = new UnimplementedPeripheral(this, "XOSC_BASE"),
            [0x40050] = PllSys,
            [0x40058] = PllUsb,
            [0x40060] = new UnimplementedPeripheral(this, "ACCESSCTRL_BASE"),
            [0x40068] = new UnimplementedPeripheral(this, "BUSCTRL_BASE"), //TODO new RPBUSCTRL(this, 'BUSCTRL_BASE'),
            [0x40070] = Uart[0],
            [0x40078] = Uart[1],
            [0x40080] = Spi[0],
            [0x40088] = Spi[1],
            [0x40090] = I2c[0],
            [0x40098] = I2c[1],
            [0x400a0] = Adc,
            [0x400a8] = Pwm,
            [0x400b0] = Timer0,
            [0x400b8] = Timer1,
            [0x400c0] = new UnimplementedPeripheral(this, "HSTX_CTRL_BASE"),
            [0x400c8] = new UnimplementedPeripheral(this, "XIP_CTRL_BASE"),
            [0x400d0] = XipQmi,
            [0x400d8] = Watchdog,
            [0x400dc] = Watchdog,

            //0x400xx: new RP2040RTC(this, 'RTC_BASE'),
            [0x400e0] = BootRam,
            [0x400e8] = new UnimplementedPeripheral(this, "ROSC_BASE"),
            [0x400f0] = Trng,
            [0x400f8] = Sha256,
            [0x40100] = Powman,
            [0x40108] = new UnimplementedPeripheral(this, "TICKS_BASE"),
            [0x40120] = Otp,
            // OTP_DATA window (16KB at 0x40130000). Spans 4 x 16KB APB blocks.
            [0x40130] = new RP2350OTPData(this, "OTP_DATA", Otp),
            [0x40134] = new RP2350OTPData(this, "OTP_DATA", Otp),
            [0x40138] = new RP2350OTPData(this, "OTP_DATA", Otp),
            [0x4013c] = new RP2350OTPData(this, "OTP_DATA", Otp),
            [0x40160] = new RPTBMAN(this, "TBMAN_BASE"),

            [0x50000] = Dma,
            [0x50110] = UsbCtrl,
            [0x50200] = Pio[0],
            [0x50300] = Pio[1],
            [0x50400] = Pio[2],
        };

        // the constructor's body
        XipQmi.IoQspi = IoQspi; // QMI tracks the bootrom's bitbanged SS chip-select
        Core =
        [
            new CortexM33Core(this, "ARMCore0", 0, CortexMProfile.Rp2350),
            new CortexM33Core(this, "ARMCore1", 1, CortexMProfile.Rp2350),
        ];
        Ppb = new RPPPB2350(this, "PPB");

        // OTP ARCHSEL/ARCHSEL_STATUS (0x158/0x15c, bit0=core0, bit1=core1): the
        // bootrom reads ARCHSEL_STATUS to detect a CPU/image architecture
        // mismatch and reboot into the other arch. Since this emulator fixes one
        // architecture for the chip's lifetime, both registers must match
        // `coreArch` up front, or the bootrom loops forever requesting a switch.
        const uint archsel = 0b00;
        Otp.WriteUint32(0x158, archsel);
        Otp.WriteUint32(0x15c, archsel);

        // Load the boot ROM (rp2350js: its bundled A2 boot ROM) and erased-flash state before the
        // initial reset, so freshly-constructed chips boot the same way real
        // silicon does. Subsequent reset() calls preserve flash contents
        // (matching hardware); callers can override the bootrom via a
        // subsequent `loadBootrom(...)` call.
        options?.Bootrom?.CopyTo(Bootrom, 0);
        Flash.AsSpan().Fill(0xff);

        Reset();
        Core[0].SetOtherCore(Core[1]);
        Core[1].SetOtherCore(Core[0]);

        // Set QSPI CSn pull-up (BOOTSEL not pressed). On real hardware, the flash
        // chip's CSn line has a pull-up resistor. Without this, the bootrom thinks
        // BOOTSEL is pressed and enters USB bootloader instead of flash boot.
        // Need IE=1 (bit 6) in padValue for the SIO GPIO_HI_IN read to see the pin.
        Qspi[1].PadValue = 0x56; // IE=1, PUE=1, ISO=1
        Qspi[1].SetInputValue(true);

        // Watchdog reset: per PSM WDSEL configuration in the bootrom
        // (psm_hw->wdsel = ~PSM_WDSEL_PROC_COLD_BITS), this resets nearly the
        // full chip — cores, peripherals, and the watchdog's own CTRL/LOAD —
        // matching real silicon. Watchdog scratch is outside the PSM reset
        // scope, so vectored-boot info survives.
        // kept from rp2350js: what it resets is the cores, the PWM and the watchdog; every other block keeps its
        // registers, where the silicon's PSM resets them too (the comment above)
        Watchdog.OnWatchdogTrigger = () =>
        {
            Logger.Warn("WATCHDOG", "Watchdog fired — resetting chip");
            Reset();
            Watchdog.Reset();
        };

        if (!string.IsNullOrEmpty(options?.LoadFirmware))
        {
            LoadFirmware(options.LoadFirmware);
        }

        // (rp2350js seals the clock here, for its save state.)
    }

    public uint[] Bootrom { get; }

    public uint BootromBytes { get; }

    public byte[] Sram { get; }

    public byte[] Flash { get; }

    public byte[] Psram { get; }

    public byte[] UsbDPRAM { get; }

    public string Identifier => "rp2350";

    /// <summary>
    /// Architecture of both cores: always "arm" in this port (rp2350js also has "riscv", not ported).
    /// </summary>
    public string CoreArch => "arm";

    /// <summary>Always true in this port: <see cref="CoreArch"/> is "arm".</summary>
    public bool IsArmCore => true;

    /// <summary>The CPU cores: rp2350js's Cortex-M33s.</summary>
    public CortexM33Core[] Core { get; }

    /// <summary>ARM Cortex-M33 core 0.</summary>
    public CortexM33Core ArmCore0 => Core[0];

    /// <summary>ARM Cortex-M33 core 1.</summary>
    public CortexM33Core ArmCore1 => Core[1];

    /// <summary>Per-core Private Peripheral Bus (NVIC, SCB, SysTick, MPU, SAU, FP).</summary>
    public RPPPB2350 Ppb { get; }

    /* Clocks */
    public SimulationClock Clock { get; }

    public double ClkSys { get; set; }

    public double ClkPeri { get; set; }

    /// <summary>Crystal oscillator frequency. 12 MHz on the Raspberry Pi Pico 2 and most other boards.</summary>
    public double XoscFreq { get; set; }

    /// <summary>Ring oscillator frequency. Varies with voltage/temperature on real silicon.</summary>
    public double RoscFreq { get; set; }

    public RP2350SIO Sio { get; }

    /// <summary>RP2350 OTP fuse array and control interface.</summary>
    public RP2350OTP Otp { get; }

    public RPWatchdog Watchdog { get; }

    public RPUART[] Uart { get; }

    public RPI2C[] I2c { get; }

    public RPPWM Pwm { get; }

    public RPADC Adc { get; }

    public GPIOPin[] Gpio { get; }

    public GPIOPin[] Qspi { get; }

    public RP2350DMA Dma { get; }

    public RPPIO[] Pio { get; }

    public RPUSBController UsbCtrl { get; }

    public RPSPI[] Spi { get; }

    public ILogger Logger { get; set; }

    /// <summary>
    /// Where the parts' direct console.warn calls go (sio-core.ts's invalid addresses, peripheral.ts's atomicUpdate),
    /// which Node writes to standard error. Not rp2350js's: a hook, so that a run in a process writes them to its own
    /// stream.
    /// </summary>
    public TextWriter ConsoleWarn { get; set; } = Console.Error;

    // The blocks rp2350.ts keeps private: public here, for the harness (two-chips.mjs reaches mcu.resets).
    public RPIOQSPI IoQspi { get; }

    public RPXIPQMI XipQmi { get; }

    public RPTimer Timer0 { get; }

    public RPTimer Timer1 { get; }

    public RPClocks Clocks { get; }

    public RP2350PSM Psm { get; }

    public RPReset Resets { get; }

    public RP2350PADS PadsBank0 { get; }

    public RP2350PADS PadsQspi { get; }

    public RP2350PLL PllSys { get; }

    public RP2350PLL PllUsb { get; }

    public RPBootRAM BootRam { get; }

    public RP2350TRNG Trng { get; }

    public RP2350SHA256 Sha256 { get; }

    public RP2350POWMAN Powman { get; }

    /// <summary>
    /// The blocks of the APB and AHB, by their address's bits 31:14, times 4 (rp2350js's keys). A hook too: run.mjs and
    /// two-chips.mjs put their own blocks in (XOSC, PLL_USB, TICKS), psram.mjs XIP_CTRL.
    /// </summary>
    public Dictionary<int, IPeripheral> Peripherals { get; }

    /// <summary>
    /// The harness's onTrace (a field rp2350.ts has, run.mjs may set): the core's index, the branch's address and the
    /// tag. Not called when null (rp2350js's default does nothing).
    /// </summary>
    public Action<int, uint, string>? ReplacedOnTrace { get; set; }

    /// <summary>
    /// Called as each of the bus methods (ReadUint8, ReadUint16, ReadUint32, WriteUint8, WriteUint16, WriteUint32)
    /// starts, with the address and whether it writes, the calls the chip makes to itself too: psram.mjs wraps those
    /// six methods to watch the XIP space's accesses. Not rp2350js's: a hook.
    /// </summary>
    public Action<uint, bool>? BusAccess { get; set; }

    /// <summary>
    /// The harness's stepThings, which <see cref="Step"/> calls in place of <see cref="StepThings"/> (run.mjs replaces
    /// mcu.stepThings: stepPiosByTheCycle), given the cycles; it calls StepThings for the chip's own. Not rp2350js's: a
    /// hook.
    /// </summary>
    public Action<double>? ReplacedStepThings { get; set; }

    public int CurrentCore { get; set; }

    public string Disassembly { get; private set; } = "";

    public double Cycles => Core[0].GetCycles();

    // Exactly the enabled state machines, and the PIOs owning them; rebuilt by
    // updatePioActiveLists() on every enable/disable.
    public StateMachine[] PioActiveSms { get; } = new StateMachine[12];

    public int PioActiveSmCount { get; set; }

    public RPPIO[] PioActivePios { get; } = new RPPIO[3];

    public int PioActivePioCount { get; set; }

    IReadOnlyList<CortexM33Core> IRPChip.Core => Core;

    IReadOnlyList<GPIOPin> IRPChip.Qspi => Qspi;

    IReadOnlyList<GPIOPin> IRPChip.Gpio => Gpio;

    IClock IRPChip.Clock => Clock;

    IReadOnlyList<RPPIO> IRPChip.Pio => Pio;

    IM33Sio IM33Chip.Sio => Sio;

    /// <summary>Registers a listener to be notified whenever clk_sys changes.</summary>
    public void AddClockListener(ClockListener listener)
    {
        _clockListeners.Add(listener);
    }

    public void OnTrace(int coreNumber, uint pc, string tag)
    {
        ReplacedOnTrace?.Invoke(coreNumber, pc, tag);
    }

    public void LoadBootrom(uint[] bootromData)
    {
        ArgumentNullException.ThrowIfNull(bootromData);
        bootromData.CopyTo(Bootrom, 0);
        Reset();
    }

    /// <summary>
    /// <see cref="LoadBootrom(uint[])"/> with the boot ROM's bytes (its .bin), read as little-endian words. Not
    /// rp2350js's: a convenience.
    /// </summary>
    public void LoadBootrom(byte[] bootromBytes)
    {
        ArgumentNullException.ThrowIfNull(bootromBytes);
        var words = new uint[bootromBytes.Length / 4];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bootromBytes.AsSpan(i * 4));
        }

        LoadBootrom(words);
    }

    public void LoadDisassembly(string dis)
    {
        Disassembly = dis;
    }

    /// <summary>
    /// Load firmware from a HEX or UF2 file, then (by default) re-initialise the chip so the cores start ready to boot
    /// the loaded image.
    /// </summary>
    /// <remarks>
    /// For SRAM images, watchdog scratch[4..7] is set up as a vectored-boot handshake so the bootrom scans the SRAM
    /// window for an IMAGE_DEF block and launches the firmware (replicating what nsboot does on real hardware after a
    /// UF2 upload). For flash images, the bootrom does its normal flash scan. See LoadFirmware.cs for option details
    /// (override entry PC, skip chip init, etc.).
    /// </remarks>
    public LoadFirmwareResult LoadFirmware(string path, LoadFirmwareOptions? options = null)
    {
        // Writes flash/SRAM directly rather than through writeUint*, so nothing else
        // invalidates the decode caches for it. Matters when loading onto an instance
        // that has already run.
        InvalidateDecodeCache();
        return Firmware.LoadFirmware(this, path, options);
    }

    /// <param name="enableCoprocessors">
    /// ARM only: when true, sets CPACR to enable full access to all 8 coprocessor slots (CP0-CP11) directly, matching
    /// what the real bootrom does during its own boot sequence. Defaults to false (real ARMv8-M reset state: all
    /// coprocessors disabled) so that booting *through* the emulated bootrom — which sets CPACR itself — isn't
    /// short-circuited. Callers that skip the bootrom (e.g. jumping straight to a firmware reset vector) can pass true
    /// to get FPU/DSP access without replicating the bootrom's own CPACR setup.
    /// </param>
    public void Reset(bool enableCoprocessors = false)
    {
        foreach (var c in Core)
        {
            c.Reset(enableCoprocessors);
        }

        Pwm.Reset();
    }

    void IRPChip.Reset() => Reset();

    public uint ReadUint32(uint address)
    {
        BusAccess?.Invoke(address, false);
        // address = address >>> 0: a uint already
        if ((address & 0x3) != 0)
        {
            // Only LDR/STR singles, LDRH/STRH, and TBH may access unaligned
            // addresses (handled separately in execute-thumb16.ts/execute-
            // thumb32.ts via byte-composed reads that never reach this method).
            // Anything that still calls readUint32 with an unaligned address is
            // LDM/LDRD or an exclusive/acquire-release access, which the M33
            // requires to be word-aligned and faults on otherwise (RP2350
            // datasheet / ARMv8-M ARM §B8.3).
            // kept from rp2350js: an Error, which stops the run; the silicon takes a fault (UsageFault, UNALIGNED)
            throw new InvalidOperationException(
                $"{LOG_NAME} unaligned word read from address {Hex(address)} at PC={Hex(Core[CurrentCore].PC)} " +
                $"(core{CurrentCore.ToString(CultureInfo.InvariantCulture)})");
        }

        // Ordered by hit frequency, not address value: SRAM/flash (data/code, the
        // hottest ranges — every instruction fetch lands here) are checked before
        // SIO/PPB/peripherals/bootrom/DPRAM, which are comparatively rare per-step.
        if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(Sram.AsSpan((int)(address - RAM_START_ADDRESS)));
        }
        else if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
        {
            if (IsPsramAddress(address))
            {
                return BinaryPrimitives.ReadUInt32LittleEndian(Psram.AsSpan((int)(address & (PSRAM_SIZE - 1))));
            }

            // XIP mirrors flash four times. Also, reads from invalid adresses
            // don't seem to trigger exceptions (see Micropython)
            return BinaryPrimitives.ReadUInt32LittleEndian(Flash.AsSpan((int)(address & (FLASH_SIZE - 1))));
        }
        else if (address >= SIO_START_ADDRESS && address < SIO_START_ADDRESS + 0x10000000L)
        {
            return Sio.ReadUint32(address - SIO_START_ADDRESS, CurrentCore);
        }
        else if (address >= 0xe0020000 && address < 0xe0030000)
        {
            // NS PPB alias (TrustZone). Strip bit 17 to map to secure PPB offset.
            return ((IPeripheral)Ppb).ReadUint32ViaCore(address & 0xfffdffff & 0xffffff, CurrentCore);
        }
        else if (address >= PPB_START_ADDRESS && address < PPB_END_ADDRESS)
        {
            // ARMv8-M PPB (per-core NVIC/SCB/SysTick/MPU/SAU/FP).
            return ((IPeripheral)Ppb).ReadUint32ViaCore(address & 0xffffff, CurrentCore);
        }

        var peripheral = FindPeripheral(address);
        if (peripheral is not null)
        {
            return peripheral.ReadUint32(address & 0x3fff);
        }

        if (address < BootromBytes)
        {
            return Bootrom[address >> 2];
        }
        else if (address >= DPRAM_START_ADDRESS && address < DPRAM_START_ADDRESS + UsbDPRAM.Length)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(UsbDPRAM.AsSpan((int)(address - DPRAM_START_ADDRESS)));
        }

        // kept from rp2350js: an Error, which stops the run; the silicon takes a BusFault
        throw new InvalidOperationException(
            $"{LOG_NAME} Read from invalid memory address: {Hex(address)} at PC={Hex(Core[CurrentCore].PC)} " +
            $"(core{CurrentCore.ToString(CultureInfo.InvariantCulture)})");
        //return 0xffffffff;
    }

    /// <summary>PLL_SYS output frequency, in Hz, derived from its divider registers.</summary>
    public double GetPllSysFrequency() => PllSys.Frequency;

    /// <summary>PLL_USB output frequency, in Hz, derived from its divider registers.</summary>
    public double GetPllUsbFrequency() => PllUsb.Frequency;

    /// <summary>
    /// Recomputes <see cref="ClkSys"/> and <see cref="ClkPeri"/> from the PLL and CLOCKS registers and updates the
    /// peripherals derived from them. Until firmware configures the clock tree, each keeps its default. Called by the
    /// PLL and CLOCKS peripherals when their registers change.
    /// </summary>
    public void UpdateClocks()
    {
        UpdateClkSys();
        UpdateClkPeri();
    }

    private void UpdateClkSys()
    {
        // Truncate up front to the C build's int32_t clkSys field, so both sides compare,
        // store and hand down the same value even when a fractional divider makes sysFreq
        // non-integer.
        double clkSys = Js.ToInt32(Clocks.SysFreq);
        // 0 means clk_sys is fed from an unmodelled or unconfigured source: keep the last value
        if (clkSys == 0 || clkSys == ClkSys)
        {
            return;
        }

        var oldClkSys = ClkSys;
        ClkSys = clkSys;
        Ppb.SetSystickFrequency(clkSys);
        Pwm.ClkSysChanged();
        for (var i = 0; i < _clockListeners.Count; i++)
        {
            _clockListeners[i](clkSys, oldClkSys);
        }
    }

    private void UpdateClkPeri()
    {
        // See updateClkSys: match the C build's int32_t clkPeri field.
        double clkPeri = Js.ToInt32(Clocks.PeriFreq);
        // 0 means the clock generator is stopped, or the source is one we do not model
        if (clkPeri == 0 || clkPeri == ClkPeri)
        {
            return;
        }

        ClkPeri = clkPeri;
        Uart[0].ClkPeriChanged();
        Uart[1].ClkPeriChanged();
    }

    public IPeripheral? FindPeripheral(uint address) =>
        Peripherals.GetValueOrDefault((int)((address >> 14) << 2));

    /// <summary>We assume the address is 16-bit aligned.</summary>
    public uint ReadUint16(uint address)
    {
        BusAccess?.Invoke(address, false);
        // Same SRAM-before-flash ordering as readUint32, for consistency.
        if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Sram.AsSpan((int)((address - RAM_START_ADDRESS) & ~1u)));
        }
        else if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
        {
            if (IsPsramAddress(address))
            {
                return BinaryPrimitives.ReadUInt16LittleEndian(Psram.AsSpan((int)(address & (PSRAM_SIZE - 1) & ~1u)));
            }

            return BinaryPrimitives.ReadUInt16LittleEndian(Flash.AsSpan((int)(address & (FLASH_SIZE - 1) & ~1u)));
        }

        var value = ReadUint32(address & 0xfffffffc);
        return (address & 0x2) != 0 ? (value & 0xffff0000) >> 16 : value & 0xffff;
    }

    public uint ReadUint8(uint address)
    {
        BusAccess?.Invoke(address, false);
        if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
        {
            if (IsPsramAddress(address))
            {
                return Psram[address & (PSRAM_SIZE - 1)];
            }

            return Flash[address & (FLASH_SIZE - 1)];
        }
        else if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            return Sram[address - RAM_START_ADDRESS];
        }

        var value = ReadUint16(address & 0xfffffffe);
        return (address & 0x1) != 0 ? (value & 0xff00) >> 8 : value & 0xff;
    }

    /// <summary>
    /// True for XIP addresses (0x10000000..0x1fffffff) that hit the CS1 PSRAM window (any alias except the
    /// cache-maintenance one).
    /// </summary>
    private static bool IsPsramAddress(uint address) =>
        (address & XIP_CS_MASK) == XIP_CS1 && (address & XIP_ALIAS_MASK) != XIP_MAINTENANCE;

    /// <summary>
    /// Drops every cached decode. For callers that rewrite code memory behind the caches' back, i.e. anything loading
    /// an image rather than executing stores. The caches are the Hazard3 cores' (not ported): nothing to drop.
    /// </summary>
    public void InvalidateDecodeCache()
    {
    }

    /// <summary>
    /// Drops cached flash decodes covering a flash byte range (offset, len). Called by the QMI direct-mode flash model
    /// after erase/program change chip.flash behind the caches' back (XIP writes bypass writeUint*). The caches are the
    /// Hazard3 cores' and the change count the save state's (neither ported): nothing to do.
    /// </summary>
    public void InvalidateFlashDecode(uint address, int len)
    {
    }

    void IRPChip.WriteUint32(uint address, uint value) => WriteUint32(address, value);

    void ICortexMChip.WriteUint32(uint address, uint value) => WriteUint32(address, value);

    /// <summary>
    /// A word write. <paramref name="value"/> is the JavaScript number: the core's uint32, or the int32 a byte or
    /// halfword write makes, which the SIO, the PPB and a block get as it is.
    /// </summary>
    public void WriteUint32(uint address, long value)
    {
        BusAccess?.Invoke(address, true);
        // address = address >>> 0: a uint already
        if ((address & 0x3) != 0)
        {
            // kept from rp2350js: an Error, which stops the run; the silicon takes a fault (UsageFault, UNALIGNED)
            throw new InvalidOperationException(
                $"{LOG_NAME} unaligned word write to address {Hex(address)} at PC={Hex(Core[CurrentCore].PC)} " +
                $"(core{CurrentCore.ToString(CultureInfo.InvariantCulture)})");
        }

        if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(
                Sram.AsSpan((int)(address - RAM_START_ADDRESS)), unchecked((uint)value));
            // (invalidateSramDecode: the Hazard3 cores' cache)
        }
        else if (address >= SIO_START_ADDRESS && address < SIO_START_ADDRESS + 0x10000000L)
        {
            Sio.WriteUint32(address - SIO_START_ADDRESS, value, CurrentCore);
        }
        else if (address >= 0xe0020000 && address < 0xe0030000)
        {
            // NS PPB alias (TrustZone). Strip bit 17.
            ((IPeripheral)Ppb).WriteUint32ViaCore(address & 0xfffdffff & 0xffffff, value, CurrentCore);
        }
        else if (address >= PPB_START_ADDRESS && address < PPB_END_ADDRESS)
        {
            // ARMv8-M PPB (per-core NVIC/SCB/SysTick/MPU/SAU/FP).
            ((IPeripheral)Ppb).WriteUint32ViaCore(address & 0xffffff, value, CurrentCore);
        }
        else
        {
            var peripheral = FindPeripheral(address);
            if (peripheral is not null)
            {
                var atomicType = (address & 0x3000) >> 12;
                var offset = address & 0xfff;
                peripheral.WriteUint32Atomic(offset, value, atomicType);
            }
            else if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
            {
                if (IsPsramAddress(address))
                {
                    var off = address & (PSRAM_SIZE - 1);
                    BinaryPrimitives.WriteUInt32LittleEndian(Psram.AsSpan((int)off), unchecked((uint)value));
                    // (invalidatePsramDecode: the Hazard3 cores' cache and the save state's count)
                }

                return; // "XIP memory is read-only by default" (writes get downgraded to reads)
            }
            else if (address < BootromBytes)
            {
                return; // Bootrom is mask ROM — real hardware silently ignores writes to it.
            }
            else if (address >= DPRAM_START_ADDRESS && address < DPRAM_START_ADDRESS + UsbDPRAM.Length)
            {
                var offset = address - DPRAM_START_ADDRESS;
                BinaryPrimitives.WriteUInt32LittleEndian(UsbDPRAM.AsSpan((int)offset), unchecked((uint)value));
                UsbCtrl.DPRAMUpdated(offset, unchecked((uint)value));
            }
            else
            {
                // kept from rp2350js: an Error, which stops the run; the silicon takes a BusFault
                throw new InvalidOperationException(
                    $"{LOG_NAME} Write to invalid memory address: {Hex(address)} at PC={Hex(Core[CurrentCore].PC)} " +
                    $"(core{CurrentCore.ToString(CultureInfo.InvariantCulture)})");
            }
        }
    }

    public void WriteUint8(uint address, uint value)
    {
        BusAccess?.Invoke(address, true);
        if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            Sram[address - RAM_START_ADDRESS] = unchecked((byte)value);
            // (invalidateSramDecode: the Hazard3 cores' cache)
            return;
        }

        if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
        {
            if (IsPsramAddress(address))
            {
                var off = address & (PSRAM_SIZE - 1);
                Psram[off] = unchecked((byte)value);
                // (invalidatePsramDecode: the Hazard3 cores' cache and the save state's count)
            }

            return;
        }

        var alignedAddress = address & 0xfffffffc;
        var peripheral = FindPeripheral(address);
        int shift;
        if (peripheral is not null)
        {
            shift = (int)((address & 0x3) << 3);
            if (peripheral.ByteAddressable())
            {
                var byteOffset = alignedAddress & 0x3fff;
                var byteOriginalValue = peripheral.ReadUint32(byteOffset);
                peripheral.WriteUint32(
                    byteOffset,
                    unchecked(((int)byteOriginalValue & ~(0xff << shift)) | ((int)(value & 0xff) << shift)));
                return;
            }

            var atomicType = (alignedAddress & 0x3000) >> 12;
            var offset = alignedAddress & 0xfff;
            var b = (int)(value & 0xff);
            peripheral.WriteUint32Atomic(offset, unchecked(b | (b << 8) | (b << 16) | (b << 24)), atomicType);
            return;
        }

        shift = (int)((address & 0x3) << 3);
        var originalValue = ReadUint32(alignedAddress);
        WriteUint32(
            alignedAddress, unchecked(((int)originalValue & ~(0xff << shift)) | ((int)(value & 0xff) << shift)));
    }

    public void WriteUint16(uint address, uint value)
    {
        BusAccess?.Invoke(address, true);
        // we assume that addess is 16-bit aligned.
        // Ideally we should generate a fault if not!

        if (address >= RAM_START_ADDRESS && address < RAM_START_ADDRESS + Sram.Length)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(
                Sram.AsSpan((int)((address - RAM_START_ADDRESS) & ~1u)), unchecked((ushort)value));
            // (invalidateSramDecode: the Hazard3 cores' cache)
            return;
        }

        if (address >= FLASH_START_ADDRESS && address < RAM_START_ADDRESS)
        {
            if (IsPsramAddress(address))
            {
                var off = address & (PSRAM_SIZE - 1);
                BinaryPrimitives.WriteUInt16LittleEndian(Psram.AsSpan((int)(off & ~1u)), unchecked((ushort)value));
                // (invalidatePsramDecode: the Hazard3 cores' cache and the save state's count)
            }

            return;
        }

        var alignedAddress = address & 0xfffffffc;
        var peripheral = FindPeripheral(address);
        int shift;
        if (peripheral is not null)
        {
            shift = (int)((address & 0x3) << 3);
            if (peripheral.ByteAddressable())
            {
                var halfOffset = alignedAddress & 0x3fff;
                var halfOriginalValue = peripheral.ReadUint32(halfOffset);
                peripheral.WriteUint32(
                    halfOffset,
                    unchecked(((int)halfOriginalValue & ~(0xffff << shift)) | ((int)(value & 0xffff) << shift)));
                return;
            }

            var atomicType = (alignedAddress & 0x3000) >> 12;
            var offset = alignedAddress & 0xfff;
            var h = (int)(value & 0xffff);
            peripheral.WriteUint32Atomic(offset, unchecked(h | (h << 16)), atomicType);
            return;
        }

        // kept from rp2350js: a halfword at an address ending in 3 is cut to its low byte, in the word's top byte (the
        // shift is 24); the core sends only aligned halfwords here, so it is not reached
        shift = (int)((address & 0x3) << 3);
        var originalValue = ReadUint32(alignedAddress);
        WriteUint32(
            alignedAddress, unchecked(((int)originalValue & ~(0xffff << shift)) | ((int)(value & 0xffff) << shift)));
    }

    public void DmaClearDREQ(int dreq)
    {
        Dma.ClearDREQ(dreq);
    }

    public void DmaSetDREQ(int dreq)
    {
        Dma.SetDREQ(dreq);
    }

    public uint GpioValues(int startIndex)
    {
        var gpio = Gpio;
        var result = 0u;
        var endIndex = Math.Min(startIndex + 32, gpio.Length);
        for (var gpioIndex = startIndex; gpioIndex < endIndex; gpioIndex++)
        {
            if (gpio[gpioIndex].InputValue)
            {
                result |= 1u << (gpioIndex - startIndex);
            }
        }

        return result;
    }

    public bool GpioRawOutputValue(int index)
    {
        var functionSelect = Gpio[index].FunctionSelect;
        // (1 << index: JavaScript's << takes the count modulo 32, as C#'s does, so GPIO 32 to 47 read bits 0 to 15)
        var mask = 1 << index;
        switch (functionSelect)
        {
            case GPIOPin.FUNCTION_PWM:
                return (Pwm.GpioValue & mask) != 0;
            case GPIOPin.FUNCTION_SIO:
                return Sio.GetPinValue(index);
            case GPIOPin.FUNCTION_PIO0:
                return Pio[0].GetPinValue(index);
            case GPIOPin.FUNCTION_PIO1:
                return Pio[1].GetPinValue(index);
            case GPIOPin.FUNCTION_PIO2:
                return Pio[2].GetPinValue(index);
            default:
                return false;
        }
    }

    public bool GpioRawOutputEnable(int index)
    {
        var functionSelect = Gpio[index].FunctionSelect;
        var mask = 1u << index;
        switch (functionSelect)
        {
            case GPIOPin.FUNCTION_PWM:
                return (Pwm.GpioDirection & mask) != 0;
            case GPIOPin.FUNCTION_SIO:
                return Sio.GetOutputEnabled(index);
            case GPIOPin.FUNCTION_PIO0:
                return Pio[0].GetPinOutputEnabled(index);
            case GPIOPin.FUNCTION_PIO1:
                return Pio[1].GetPinOutputEnabled(index);
            case GPIOPin.FUNCTION_PIO2:
                return Pio[2].GetPinOutputEnabled(index);
            default:
                return false;
        }
    }

    public void GpioInputValueHasBeenSet(int index)
    {
        if (Gpio[index].FunctionSelect == GPIOPin.FUNCTION_PWM)
        {
            Pwm.GpioOnInput(index);
        }

        // kept from rp2350js: a WAIT on a pin completes the moment the pin changes, not at the machine's next cycle,
        // and it is matched by its pin index without GPIOBASE (a PIO at GPIOBASE 16 checks the WAIT of pin n on GPIO n's
        // change)
        foreach (var pio in Pio)
        {
            foreach (var machine in pio.Machines)
            {
                if (
                    machine.Enabled &&
                    machine.Waiting &&
                    machine.WaitType == WaitType.Pin &&
                    machine.WaitIndex == index)
                {
                    machine.CheckWait();
                }
            }
        }
    }

    public void SetInterrupt(int irq, bool value)
    {
        Core[0].SetInterrupt(irq, value);
        Core[1].SetInterrupt(irq, value);
    }

    public void SetInterruptCore(int irq, bool value, int core)
    {
        Core[core].SetInterrupt(irq, value);
    }

    public void UpdateIOInterrupt()
    {
        var interruptValue = false;
        foreach (var pin in Gpio)
        {
            if (pin.IrqValue)
            {
                interruptValue = true;
            }
        }

        SetInterrupt(IRQ2350.IO_IRQ_BANK0, interruptValue);
    }

    /// <summary>
    /// One instruction of core 0, then core 1 up to core 0's cycle count. Returns core 0's instruction's cycles.
    /// </summary>
    public int StepCores()
    {
        var core0 = Core[0];
        CurrentCore = 0;
        var elapsed = core0.ExecuteInstruction();
        CurrentCore = 1;
        // core0 doesn't execute again here, so its count is invariant for the catch-up.
        Core[1].ExecuteInstructionsUpTo(core0.Cycles);
        return elapsed;
    }

    void IRPChip.StepCores() => StepCores();

    public void UpdatePioActiveLists()
    {
        var smCount = 0;
        var pioCount = 0;
        foreach (var pio in Pio)
        {
            if (pio.MachinesRunning != 0)
            {
                PioActivePios[pioCount] = pio;
                pioCount++;
                for (var i = 0; i < 4; i++)
                {
                    if ((pio.MachinesRunning & (1u << i)) != 0)
                    {
                        PioActiveSms[smCount] = pio.Machines[i];
                        smCount++;
                    }
                }
            }
        }

        PioActiveSmCount = smCount;
        PioActivePioCount = pioCount;
    }

    // Split from stepThings to keep the "no PIO running" path cheap.
    public void StepPios(double cycles)
    {
        for (var cycle = 0; cycle < cycles; cycle++)
        {
            for (var i = 0; i < PioActiveSmCount; i++)
            {
                PioActiveSms[i].StepUnchecked();
            }

            for (var i = 0; i < PioActivePioCount; i++)
            {
                PioActivePios[i].CheckChangedPins();
            }
        }
    }

    public void StepThings(double cycles)
    {
        if (PioActiveSmCount != 0)
        {
            StepPios(cycles);
        }

        // Float64, not plain `number`: nanos-per-cycle is fractional for any clkSys that
        // doesn't divide 1e9 (150MHz → 6.667), and int32_t would truncate it, running the
        // whole simulated clock fast in the C build only.
        var cycleNanos = 1e9 / ClkSys;
        Clock.Tick(cycles * cycleNanos);
    }

    public void Step()
    {
        var cycles = StepCores();
        if (ReplacedStepThings is { } replaced)
        {
            replaced(cycles);
        }
        else
        {
            StepThings(cycles);
        }
    }

    public void Stop()
    {
    }

    public void Execute()
    {
    }

    /// <summary>JavaScript's value.toString(16) of an unsigned number: lowercase digits.</summary>
    private static string Hex(uint value) => value.ToString("x", CultureInfo.InvariantCulture);
}
