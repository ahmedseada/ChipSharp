using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.Xtensa;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// An Espressif ESP32 (TRM v5.x; the ESP32-DevKitC's ESP32-WROOM-32, 40 MHz crystal) or ESP32-S3 (TRM v1.x; the
/// ESP32-S3-DevKitC-1), as chipsim's "esp32" and "esp32s3" run them: the PRO CPU (<see cref="XtensaCpu"/>: the LX6's or
/// LX7's configuration, <see cref="XtensaCore"/>; the APP CPU stays stalled, as the ROM leaves it), the memories of
/// <see cref="EspXtensaMap"/> (SRAM through the data and the instruction bus, the RTC memories, the flash's ranges holding
/// what the image puts there, read-only; the ROM's data reads 0, a call of a ROM function stops the run) and the
/// peripherals a runtime needs: GPIO and IO MUX (<see cref="EspGpio"/>), UART0 (<see cref="EspUart"/>), the timer groups
/// (<see cref="EspTimerGroup"/>: timers and MWDT), RTC_CNTL's watchdogs (<see cref="EspRtcWatchdog"/>), the interrupt
/// matrix (a source's map register holds the CPU interrupt, 0-31, it raises; one mapped to an internal interrupt (6, 7, 11,
/// 15, 16, 29: the reset value 16 among them) raises nothing; the status registers read the sources asserting), the
/// FROM_CPU interrupts (CPU_INTR_FROM_CPU_0-3), the CPU's clock (the ESP32's RTC_CNTL_CLK_CONF.SOC_CLK_SEL,
/// DPORT_CPU_PER_CONF.CPUPERIOD_SEL and APB_CTRL_SYSCLK_CONF.PRE_DIV_CNT; the S3's SYSTEM_SYSCLK_CONF.SOC_CLK_SEL and
/// PRE_DIV_CNT, applied once the register is written (its CLK_DIV_EN, bit 19), and SYSTEM_CPU_PER_CONF's CPUPERIOD_SEL
/// and PLL_FREQ_SEL: XTAL 40 MHz over PRE_DIV_CNT + 1, or the PLL's
/// 80, 160 or 240 MHz, APB 80 MHz on the PLL and the CPU's clock otherwise; printed as "CPU clock 240 MHz"), and on the
/// S3 SYSTIMER and the USB Serial/JTAG console (the ESP32-C5's models: the same IP). On the ESP32 also the peripherals of
/// ChipSharp.Hardware's serial ports, buses and outputs, each through the GPIO matrix (<see cref="EspGpio"/>'s peripheral
/// side) or its IO MUX pins: UART1 and UART2 (<see cref="EspUart"/>, the sources UART1 and UART2), the LEDC
/// (<see cref="EspLedc"/>), I2C0 and I2C1 (<see cref="EspI2c"/>, buses I2C0 and I2C1), SPI2 and SPI3 (<see cref="EspSpi"/>,
/// buses SPI0 and SPI1, as ChipSharp numbers them), the SAR ADCs (<see cref="EspSarAdc"/>), the DACs
/// (<see cref="EspDac"/>: GPIO25 and GPIO26's voltages, printed), the pulse counter (<see cref="EspPcnt"/>: its 8 units
/// count the edges of the pins the GPIO matrix gives them), the RMT's transmitters (<see cref="EspRmt"/>: the bit
/// streams' pins), and DPORT_PERIP_CLK_EN and
/// DPORT_PERIP_RST_EN for them (TRM v5, 5.3): a peripheral whose clock bit is clear reads 0 and takes no write (the
/// register resets to 0xF9C1E06F: UART1, UART2, SPI2 and SPI3 clocked, the LEDC and the I2C controllers not), and a
/// write of its reset bit resets it. The other peripheral registers only keep what is written. An access of any other address is a bus error: the load/store PIF address error exception (an
/// instruction PIF address error for a fetch; a store to the flash or the ROM a load/store error); a byte or halfword access of an instruction-bus address (IRAM, the flash's instruction
/// range) is a load/store error and an unaligned word one a load/store alignment error, as on the chips; a byte or
/// halfword access of a peripheral register reads, or writes, the whole word.
/// <para>
/// Loading (<see cref="EspXtensaImage"/>): an ELF file or an ESP image; the CPU starts at its entry point as the ROM's
/// loader leaves it when it calls the program (measured on Espressif's QEMU with the chips' ROMs): through CALLX8 from
/// a ROM frame (PS.WOE 1, PS.CALLINC 2, PS.UM 1, PS.INTLEVEL 0; WINDOWSTART holding only that frame; a0 and a1 the
/// frame's, a1 the ROM's stack), VECBASE the ROM's vectors (0x4000_0000), INTENABLE 0, CPENABLE 0xFF; both on XTAL's
/// 40 MHz, undivided, APB too (as the ROM leaves the chips after a power-on reset: on the S3 the reset's SYSCLK_CONF, the
/// crystal with PRE_DIV_CNT 1 not applied, which the ROM never writes; QEMU's model reads the S3's PLL at 80 MHz instead);
/// UART0 at 115200 baud; MWDT0 and RWDT in flash boot mode and the S3's super watchdog
/// running (the program must feed or turn them off, as ESP-IDF's start-up does).
/// </para>
/// <para>
/// Time: the CPU's cycles at its clock (CCOUNT counts them); a peripheral access 4 cycles more (the APB bus). The run
/// stops as a failure at BREAK (the runtimes' failure stop), at an exception or interrupt whose vector is not the
/// program's (VECBASE still the ROM's), at a call of a ROM function, at a watchdog's reset. It has finished when the CPU
/// waits for an interrupt (WAITI) with no interrupt that could wake it (none enabled in INTENABLE above PS.INTLEVEL from
/// a CCOMPARE, a software interrupt or a source the matrix maps to it), once UART0 (and the S3's USB port) have sent what
/// they hold; or when none will come: from a timer, a byte being sent, a watchdog, or an input to come. With one to come,
/// the interrupt wakes the CPU and its handler runs.
/// </para>
/// </summary>
public sealed class EspXtensaChip : SimulatedChip, IXtensaBus
{
    private const int PeripheralCycles = 4;

    private readonly EspXtensaMap _map;
    private readonly XtensaCpu _cpu;
    private readonly byte[][] _banks;
    private readonly EspRegion[] _regions;
    private readonly byte[] _flashData;
    private readonly byte[] _flashInstruction;
    private readonly EspGpio _gpio;
    private readonly EspUart _uart;
    private readonly EspTimerGroup _timg0;
    private readonly EspTimerGroup _timg1;
    private readonly EspRtcWatchdog _rtcWdt;
    private readonly Esp32c5Systimer? _systimer;
    private readonly Esp32c5UsbSerialJtag? _usb;
    private readonly EspUart? _uart1;
    private readonly EspUart? _uart2;
    private readonly EspLedc? _ledc;
    private readonly EspPcnt? _pcnt;
    private readonly EspRmt? _rmt;
    private readonly EspI2c[] _i2c = [];
    private readonly EspSpi[] _spi = [];
    private readonly EspSarAdc? _adc;
    private readonly EspDac? _dac;
    private readonly AnalogInputs? _analog;
    private readonly EspS3Peripherals? _s3;
    private uint _periphClock = 0xF9C1_E06F;
    private uint _periphReset;
    private readonly uint[] _intMap;
    private readonly uint[] _fromCpu = new uint[4];
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly int _imageBytes;
    private uint _rtcIntEnable, _rtcRaw;
    private uint _socClock, _cpuPeriod, _preDivider;
    private bool _preDividerOn; // the S3's SYSCLK_CONF.CLK_DIV_EN: PRE_DIV_CNT divides the crystal once the register is written
    private long _cpuHertz;
    private long _apbHertz;
    private long _cycleFraction;
    private long _idleFraction;
    private long _nextPeripheralEvent = long.MaxValue;
    private bool _replan = true;
    private bool _checkInterrupts = true;
    private EspRegion? _lastRegion;

    /// <summary>A chip of <paramref name="map"/> with <paramref name="image"/> loaded, as the ROM leaves it.</summary>
    internal EspXtensaChip(EspXtensaMap map, EspXtensaImage image)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(image);
        _map = map;
        Image = image;
        _banks = [.. map.BankSizes.Select(size => new byte[size])];
        _regions = [.. map.Regions];
        _flashData = new byte[Extent(image, map.FlashData)];
        _flashInstruction = new byte[Extent(image, map.FlashInstruction)];
        foreach (var segment in image.Segments)
        {
            Load(segment);
            _imageBytes += segment.Bytes.Length;
        }

        _cpu = new XtensaCpu(this, map.Core) { InterruptStateChanged = () => _checkInterrupts = true };
        _intMap = new uint[map.SourceCount];
        Array.Fill(_intMap, 16u);
        // the ROM leaves the CPU on the crystal, undivided: 40 MHz, APB the same. On the S3 the reset is SYSCLK_CONF 0x1
        // (SOC_CLK_SEL 0 XTAL_CLK, PRE_DIV_CNT 1, CLK_DIV_EN 0: the divider not applied; ESP-IDF's system_reg.h) and
        // CPU_PER_CONF 0xc (PLL_FREQ_SEL 480 MHz: the SVD), and the ROM never writes either (GDB watchpoints on QEMU's ROM;
        // its frequency function, 0x4004537c, returns the crystal's while SOC_CLK_SEL is 0 and CLK_DIV_EN clear, and it
        // programs UART0 for 40 MHz); Espressif's QEMU reads the PLL at 80 MHz instead, its clock model's reset values
        // (hw/xtensa esp32s3_clk.c, esp32s3_clock_reset), not what a ROM does
        if (map.IsS3)
        {
            (_socClock, _cpuPeriod, _preDivider) = (0, 0xC, 1);
        }

        _cpuHertz = EspXtensaMap.XtalHz;
        _apbHertz = EspXtensaMap.XtalHz;

        _gpio = new EspGpio(this, map.GpioLayout) { Changed = () => _replan = true };
        _uart = new EspUart(this, "UART0", map.IsS3, () => _apbHertz) { Changed = () => _replan = true };
        _timg0 = new EspTimerGroup(this, 0, map.IsS3, () => _apbHertz, Fail);
        _timg1 = new EspTimerGroup(this, 1, map.IsS3, () => _apbHertz, Fail);
        _rtcWdt = new EspRtcWatchdog(this, map.IsS3, Fail);
        if (map.IsS3)
        {
            _systimer = new Esp32c5Systimer(this, 0x0201_2251, coreStalled: core => core == 1); // core 1 never runs
            _usb = new Esp32c5UsbSerialJtag(this, () => true, 0x0210_1200) { Changed = () => _replan = true };
            // the S3's UART1 and UART2 run as UART0 does (events, interrupts, monitors); their registers, and the LEDC's,
            // the I2C and SPI controllers', the ADCs' and their clocks', are the S3 peripherals'
            _s3 = new EspS3Peripherals(this, _gpio, () => _apbHertz, () => _replan = true) { Stop = Fail };
            _uart1 = _s3.Uart1;
            _uart2 = _s3.Uart2;
            _gpio.Peripheral = _s3.PeripheralOnPin;
        }
        else
        {
            _uart1 = new EspUart(this, "UART1", false, () => _apbHertz)
            {
                Changed = () => _replan = true,
                TxConnected = () => _gpio.OutputRouted(Uart1Signal),
                RxConnected = () => _gpio.InputPin(Uart1Signal) >= 0,
            };
            _uart2 = new EspUart(this, "UART2", false, () => _apbHertz)
            {
                Changed = () => _replan = true,
                TxConnected = () => _gpio.OutputRouted(Uart2Signal),
                RxConnected = () => _gpio.InputPin(Uart2Signal) >= 0,
            };
            _ledc = new EspLedc(this, () => _apbHertz)
            {
                Changed = _ => _gpio.SignalChanged(),
                ClocksOn = () => (_periphClock & LedcClock) != 0,
            };
            _i2c =
            [
                new EspI2c(this, new I2cBus("I2C0", Print), () => _apbHertz) { PinsConnected = () => I2cConnected(29, 30) },
                new EspI2c(this, new I2cBus("I2C1", Print), () => _apbHertz) { PinsConnected = () => I2cConnected(95, 96) },
            ];
            _spi =
            [
                new EspSpi(this, new SpiBus("SPI0", Print), () => _apbHertz)
                {
                    OutputsConnected = () => SpiOutputs(8, 10, 14, 13), MisoConnected = () => SpiMiso(9, 12),
                },
                new EspSpi(this, new SpiBus("SPI1", Print), () => _apbHertz)
                {
                    OutputsConnected = () => SpiOutputs(63, 65, 18, 23), MisoConnected = () => SpiMiso(64, 19),
                },
            ];
            _pcnt = new EspPcnt(this, EspPcntLayout.Esp32, _gpio.InputPin, PinLevel, () => _apbHertz)
            {
                Changed = () => _replan = true,
                ClockOn = () => Clocked(PcntClock),
            };
            PinLevelChanged += (port, bit, high) => _pcnt.Edge(port.FirstGpio!.Value + bit, high);
            _rmt = new EspRmt(this, () => _apbHertz, Fail) { Changed = _gpio.SignalChanged };
            _analog = new AnalogInputs(EspSarAdc.Pins, EspSarAdc.ReferenceVolts, 4096);
            _adc = new EspSarAdc(this, _analog, () => _registers.GetValueOrDefault(map.ApbCtrl + 0x10));
            // SENS_SAR_DAC_CTRL2 resets with the cosine generator as both DACs' source, SENS_SAR_MEAS_CTRL2 with the DACs'
            // power following ADC1's controller (SAR1_DAC_XPD_FSM 3)
            _registers[map.Sens + EspDac.DacCtrl2] = EspDac.DacCtrl2Reset;
            _registers[map.Sens + EspSarAdc.MeasCtrl2] = EspSarAdc.MeasCtrl2Reset;
            _dac = new EspDac(this, _gpio.ReadRtcIo, offset => _registers.GetValueOrDefault(map.Sens + offset));
            _gpio.Peripheral = PeripheralOnPin;
            _gpio.PinLevelChanged = RxLevelChanged;
        }

        StartAsRomLeavesIt();
    }

    /// <summary>
    /// A pin's level changed: each UART whose RX reads it sees the edge (its baud rate detection, <see cref="EspUart.RxLevel"/>).
    /// UART0's RX is GPIO3's IO MUX function 0 (U0RXD) unless the matrix gives the signal another pin; UART1's and UART2's
    /// are the matrix's.
    /// </summary>
    private void RxLevelChanged(int pin, bool high)
    {
        var uart0 = _gpio.InputPin(Uart0Signal);
        if (uart0 == pin || (uart0 == -1 && pin == 3 && _gpio.Function(3) == 0))
        {
            _uart.RxLevel(high);
        }

        if (_uart1 is not null && Clocked(Uart1Clock) && _gpio.InputPin(Uart1Signal) == pin)
        {
            _uart1.RxLevel(high);
        }

        if (_uart2 is not null && Clocked(Uart2Clock) && _gpio.InputPin(Uart2Signal) == pin)
        {
            _uart2.RxLevel(high);
        }
    }

    /// <summary>Loads an ELF file or an ESP image into a new ESP32.</summary>
    public static EspXtensaChip LoadEsp32(string path) => Load(EspXtensaMap.Esp32, path);

    /// <summary>Loads an ELF file or an ESP image into a new ESP32-S3.</summary>
    public static EspXtensaChip LoadEsp32s3(string path) => Load(EspXtensaMap.Esp32s3, path);

    private static EspXtensaChip Load(EspXtensaMap map, string path) =>
        new(map, EspXtensaImage.Load(path, map.EspChipId, map.Name));

    public override string Name => _map.Name;

    /// <summary>The image loaded: its segments, entry point and symbols.</summary>
    public EspXtensaImage Image { get; }

    /// <summary>The CPU: its registers.</summary>
    public XtensaCpu Cpu => _cpu;

    public override IReadOnlyList<GpioPort> Ports => _gpio.Ports;

    public override ISerialInput? SerialInput => _uart;

    public override SerialMonitor? SerialOutput => _uart.Output;

    public override IReadOnlyList<ISerialInput> SerialInputs => _s3 is not null ? [_uart, _usb!, _s3.Uart1, _s3.Uart2]
        : _usb is not null ? [_uart, _usb]
        : _uart1 is not null && _uart2 is not null ? [_uart, _uart1, _uart2] : [_uart];

    public override IReadOnlyList<SerialMonitor> SerialOutputs => _s3 is not null
        ? [_uart.Output, _usb!.Output, _s3.Uart1.Output, _s3.Uart2.Output]
        : _usb is not null ? [_uart.Output, _usb.Output]
        : _uart1 is not null && _uart2 is not null ? [_uart.Output, _uart1.Output, _uart2.Output] : [_uart.Output];

    public override IReadOnlyList<I2cBus> I2cBuses => _s3?.I2cBuses ?? [.. _i2c.Select(controller => controller.Bus)];

    public override IReadOnlyList<SpiBus> SpiBuses => _s3?.SpiBuses ?? [.. _spi.Select(controller => controller.Bus)];

    public override AnalogInputs? Analog => _s3?.Analog ?? _analog;

    // The ESP32's peripherals' GPIO matrix signals (soc/esp32 gpio_sig_map.h) and DPORT_PERIP_CLK_EN's (and _RST_EN's)
    // bits (dport_reg.h)
    private const int Uart0Signal = 14, Uart1Signal = 17, Uart2Signal = 198;
    private const uint Uart1Clock = 1 << 5, Uart2Clock = 1 << 23, LedcClock = 1 << 11, I2c0Clock = 1 << 7,
        I2c1Clock = 1 << 18, Spi2Clock = 1 << 6, Spi3Clock = 1 << 16, PcntClock = 1 << 10, RmtClock = 1 << 9;

    /// <summary>A pin's level, as the GPIO's ports have it.</summary>
    private bool PinLevel(int pin) => ((_gpio.Ports[pin >> 3].Levels >> (pin & 7)) & 1) != 0;

    /// <summary>Whether an I2C controller's SCL and SDA output signals reach pins and its input signals read them.</summary>
    private bool I2cConnected(int scl, int sda) => _gpio.OutputRouted(scl) && _gpio.OutputRouted(sda) &&
        _gpio.InputPin(scl) >= 0 && _gpio.InputPin(sda) >= 0;

    /// <summary>Whether an SPI controller's clock and MOSI reach pins: through the GPIO matrix, or its IO MUX pins in function 1.</summary>
    private bool SpiOutputs(int clockSignal, int mosiSignal, int clockPin, int mosiPin) =>
        (_gpio.OutputRouted(clockSignal) || _gpio.Function(clockPin) == 1) &&
        (_gpio.OutputRouted(mosiSignal) || _gpio.Function(mosiPin) == 1);

    /// <summary>Whether an SPI controller's MISO reads a pin: through the matrix, or its IO MUX pin in function 1.</summary>
    private bool SpiMiso(int signal, int pin) => _gpio.InputPin(signal) switch
    {
        >= 0 => true,
        -1 => _gpio.Function(pin) == 1,
        _ => false,
    };

    /// <summary>
    /// What the ESP32's peripherals do with a pin whose output they have (<see cref="EspGpio.Peripheral"/>): through the GPIO
    /// matrix (function 2) an LEDC channel's PWM, an RMT channel's level (or nothing while it idles without IDLE_OUT_EN),
    /// UART1's and UART2's TX (idle high), the I2C lines (open-drain, let go), SPI2's and SPI3's clock (at its idle level)
    /// and MOSI (low between transfers); in the IO MUX's function 1 the SPI buses' own clock and MOSI pins (and their MISO
    /// pins, inputs). Null for any other.
    /// </summary>
    private EspDrive? PeripheralOnPin(int pin, uint function, uint signal)
    {
        if (function == 2)
        {
            return signal switch
            {
                >= EspLedc.FirstSignal and < EspLedc.FirstSignal + EspLedc.Channels when _ledc is not null =>
                    new EspDrive(_ledc.Level((int)signal - EspLedc.FirstSignal), _ledc.PeriodTicks((int)signal - EspLedc.FirstSignal)),
                >= EspRmt.FirstSignal and < EspRmt.FirstSignal + EspRmt.Channels when _rmt is not null =>
                    _rmt.Drive((int)signal - EspRmt.FirstSignal),
                Uart1Signal or Uart2Signal => new EspDrive(true),
                29 or 30 or 95 or 96 => new EspDrive(true, Released: true),
                8 => new EspDrive(_spi[0].ClockIdleHigh),
                63 => new EspDrive(_spi[1].ClockIdleHigh),
                10 or 65 => new EspDrive(false),
                _ => null,
            };
        }

        if (function == 1)
        {
            return pin switch
            {
                14 => new EspDrive(_spi[0].ClockIdleHigh),
                18 => new EspDrive(_spi[1].ClockIdleHigh),
                13 or 23 => new EspDrive(false),
                12 or 19 => new EspDrive(true, Released: true),
                _ => null,
            };
        }

        return null;
    }

    /// <summary>Whether DPORT_PERIP_CLK_EN has the peripheral's clock on.</summary>
    private bool Clocked(uint bit) => (_periphClock & bit) != 0;

    /// <summary>DPORT_PERIP_RST_EN written: each modelled peripheral whose bit is set is reset.</summary>
    private void ResetPeripherals(uint value)
    {
        _periphReset = value;
        if ((value & Uart1Clock) != 0)
        {
            _uart1?.Reset();
        }

        if ((value & Uart2Clock) != 0)
        {
            _uart2?.Reset();
        }

        if ((value & LedcClock) != 0)
        {
            _ledc?.Reset();
        }

        if ((value & PcntClock) != 0)
        {
            _pcnt?.Reset();
        }

        if ((value & RmtClock) != 0)
        {
            _rmt?.Reset();
        }

        if ((value & I2c0Clock) != 0 && _i2c.Length > 0)
        {
            _i2c[0].Reset();
        }

        if ((value & I2c1Clock) != 0 && _i2c.Length > 1)
        {
            _i2c[1].Reset();
        }

        if ((value & Spi2Clock) != 0 && _spi.Length > 0)
        {
            _spi[0].Reset();
        }

        if ((value & Spi3Clock) != 0 && _spi.Length > 1)
        {
            _spi[1].Reset();
        }

        _gpio.SignalChanged();
    }

    public override int ImageBytes => _imageBytes;

    /// <summary>The internal SRAM's data bank most programs use: SRAM2 on the ESP32 (DRAM 0x3FFA_E000), SRAM1 on the S3.</summary>
    public override byte[] Ram => _banks[_map.IsS3 ? 1 : 2];

    public override int ProgramCounter => (int)_cpu.Pc;

    /// <summary>The CPU's clock and APB's, in hertz.</summary>
    public long CpuHertz => _cpuHertz;

    public long ApbHertz => _apbHertz;

    /// <summary>The pin GPIOn.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && _gpio.Has(n))
        {
            return (_gpio.Ports[n / 8], n % 8);
        }

        return null;
    }

    /// <summary>The CPU's registers as the ROM's loader leaves them when it calls the program's entry (CALLX8).</summary>
    private void StartAsRomLeavesIt()
    {
        _cpu.Pc = Image.Entry;
        var (windowBase, a0) = _map.IsS3 ? (3, 0x8004_3AB9u) : (1, 0x4000_0740u);
        _cpu.WindowBase = windowBase;
        _cpu.WindowStart = 1u << windowBase;
        _cpu.Ps = XtensaCpu.PsWoe | (2u << 16) | ((uint)(windowBase + 2) << 8) | XtensaCpu.PsUm;
        _cpu.A[0] = a0;
        _cpu.A[1] = _map.RomStack;
    }

    /// <summary>The bytes of the image in <paramref name="range"/>: the flash's mapping holds as much.</summary>
    private static long Extent(EspXtensaImage image, (uint Start, uint End) range) => image.Segments
        .Where(s => EspXtensaMap.In(s.Address, range))
        .Select(s => (long)s.Address + s.Bytes.Length - range.Start).DefaultIfEmpty(0).Max();

    private void Load(EspXtensaSegment segment)
    {
        var (address, bytes) = (segment.Address, segment.Bytes);
        var end = (long)address + bytes.Length;
        if (address < 0x1000_0000)
        {
            // a padding segment (esptool's, at address 0): ESP-IDF's bootloader loads nothing below 0x10000000 (should_load)
            return;
        }

        if (EspXtensaMap.In(address, _map.FlashData) && end <= _map.FlashData.End)
        {
            bytes.CopyTo(_flashData, (int)(address - _map.FlashData.Start));
            return;
        }

        if (EspXtensaMap.In(address, _map.FlashInstruction) && end <= _map.FlashInstruction.End)
        {
            bytes.CopyTo(_flashInstruction, (int)(address - _map.FlashInstruction.Start));
            return;
        }

        foreach (var region in _regions)
        {
            if (address >= region.Start && end <= region.End)
            {
                for (var i = 0; i < bytes.Length; i++)
                {
                    _banks[region.Bank][Offset(region, address + (uint)i)] = bytes[i];
                }

                return;
            }
        }

        var memories = string.Join(", ", _regions.Select(r => string.Create(CultureInfo.InvariantCulture,
            $"{r.Name} 0x{r.Start:x8}-0x{r.End - 1:x8}")));
        throw new ImageException(string.Create(CultureInfo.InvariantCulture,
            $"the image has {bytes.Length} bytes at 0x{address:x8}, which is not memory the {_map.Name} loads: {memories}, " +
            $"the flash's data 0x{_map.FlashData.Start:x8}-0x{_map.FlashData.End - 1:x8} and instructions " +
            $"0x{_map.FlashInstruction.Start:x8}-0x{_map.FlashInstruction.End - 1:x8}"));
    }

    /// <summary>Where <paramref name="address"/> of <paramref name="region"/> is in its bank (the ESP32's SRAM1 IRAM words reversed).</summary>
    private static uint Offset(EspRegion region, uint address) => region.Reversed
        ? region.BankOffset + (region.End - 4 - (address & ~3u) - region.Start) + (address & 3)
        : region.BankOffset + address - region.Start;

    private EspRegion? Find(uint address)
    {
        if (_lastRegion is { } last && address - last.Start < last.End - last.Start)
        {
            return last;
        }

        foreach (var region in _regions)
        {
            if (address - region.Start < region.End - region.Start)
            {
                _lastRegion = region;
                return region;
            }
        }

        return null;
    }

    // ---- the CPU's bus

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public uint Fetch(uint address)
    {
        if (Find(address) is { Bus: not EspBus.Data } region && !region.Reversed)
        {
            var bank = _banks[region.Bank];
            var offset = region.BankOffset + address - region.Start;
            return offset + 4 <= bank.Length
                ? BinaryPrimitives.ReadUInt32LittleEndian(bank.AsSpan((int)offset))
                : ReadSpan(bank, offset, (int)Math.Min(4, bank.Length - offset));
        }

        var flash = address - _map.FlashInstruction.Start;
        if (flash < _flashInstruction.Length)
        {
            return ReadSpan(_flashInstruction, flash, (int)Math.Min(4, _flashInstruction.Length - flash));
        }

        if (Find(address) is { Bus: not EspBus.Data, Reversed: true } reversed)
        {
            uint value = 0;
            for (var b = 0; b < 4 && address + b < reversed.End; b++)
            {
                value |= (uint)_banks[reversed.Bank][Offset(reversed, address + (uint)b)] << (8 * b);
            }

            return value;
        }

        throw new XtensaBusError(address, XtensaCpu.InstrPifAddressError,
            string.Create(CultureInfo.InvariantCulture, $"no instruction memory at 0x{address:x8}"));
    }

    private static uint ReadSpan(byte[] memory, uint offset, int count)
    {
        uint value = 0;
        for (var b = 0; b < count; b++)
        {
            value |= (uint)memory[offset + b] << (8 * b);
        }

        return value;
    }

    /// <summary>Reads <paramref name="size"/> bytes at <paramref name="address"/> as the CPU would (e.g. a test's variable).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public uint Read(uint address, int size)
    {
        if (Find(address) is { } region && address + (uint)size <= region.End)
        {
            CheckInstructionBus(region, address, size);
            var bank = _banks[region.Bank];
            if (!region.Reversed)
            {
                var offset = (int)(region.BankOffset + address - region.Start);
                return size switch
                {
                    4 => BinaryPrimitives.ReadUInt32LittleEndian(bank.AsSpan(offset)),
                    2 => BinaryPrimitives.ReadUInt16LittleEndian(bank.AsSpan(offset)),
                    _ => bank[offset],
                };
            }

            return bank[Offset(region, address)] | (uint)bank[Offset(region, address + 1)] << 8 |
                (uint)bank[Offset(region, address + 2)] << 16 | (uint)bank[Offset(region, address + 3)] << 24;
        }

        return ReadOther(address, size);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Write(uint address, int size, uint value)
    {
        if (Find(address) is { } region && address + (uint)size <= region.End)
        {
            CheckInstructionBus(region, address, size);
            var bank = _banks[region.Bank];
            for (var b = 0; b < size; b++)
            {
                bank[Offset(region, address + (uint)b)] = (byte)(value >> (8 * b));
            }

            return;
        }

        WriteOther(address, size, value);
    }

    public int AccessCycles(uint address) => InPeripherals(address) ? PeripheralCycles : 0;

    public bool HoldsProgram(uint address) => Find(address) is { Bus: not EspBus.Data } ||
        address - _map.FlashInstruction.Start < _flashInstruction.Length;

    private bool InPeripherals(uint address) => EspXtensaMap.In(address, _map.Peripherals) ||
        (_map.PeripheralAlias is { } alias && EspXtensaMap.In(address, (alias.Start, alias.End)));

    /// <summary>The instruction bus takes only aligned words: a byte or halfword is a load/store error, an unaligned word an alignment error.</summary>
    private static void CheckInstructionBus(EspRegion region, uint address, int size)
    {
        if (region.Bus != EspBus.Instruction)
        {
            return;
        }

        if (size != 4)
        {
            throw new XtensaBusError(address, XtensaCpu.LoadStoreError, string.Create(CultureInfo.InvariantCulture,
                $"a {size}-byte access of {region.Name} through the instruction bus, which takes 32-bit words only"));
        }

        if ((address & 3) != 0)
        {
            throw new XtensaBusError(address, XtensaCpu.LoadStoreAlignment,
                $"an unaligned word access of {region.Name} through the instruction bus");
        }
    }

    private uint ReadOther(uint address, int size)
    {
        var shift = (int)(address & 3) * 8;
        if (InPeripherals(address))
        {
            var register = Peripheral(address) & ~3u;
            if (register != (address & ~3u) && UartFifoName(register) is { } uart)
            {
                Fail(string.Create(CultureInfo.InvariantCulture, $"the program read {uart}'s FIFO through its AHB address " +
                    $"0x{address & ~3u:x8}, which the ESP32's TRM says gives unpredictable results (3.3.5: \"using AHB address " +
                    $"to read FIFO registers will cause unpredictable errors\"; the errata's CPU-3.3: \"Software cannot use AHB " +
                    $"addresses to read FIFO\"): read it at its DPORT address, 0x{register:x8}"));
            }

            return Narrow(ReadPeripheral(register), shift, size);
        }

        var data = address - _map.FlashData.Start;
        if ((ulong)data + (uint)size <= (ulong)_flashData.Length)
        {
            return ReadSpan(_flashData, data, size);
        }

        var instruction = address - _map.FlashInstruction.Start;
        if ((ulong)instruction + (uint)size <= (ulong)_flashInstruction.Length)
        {
            CheckInstructionBus(new EspRegion("the flash", 0, 0, 0, 0, EspBus.Instruction), address, size);
            return ReadSpan(_flashInstruction, instruction, size);
        }

        if (EspXtensaMap.In(address, _map.RomData) || EspXtensaMap.In(address, _map.RomInstruction))
        {
            return 0; // the ROM's data: the simulator has no copy of it
        }

        throw new XtensaBusError(address, XtensaCpu.LoadStorePifAddressError,
            string.Create(CultureInfo.InvariantCulture, $"nothing at 0x{address:x8}"));
    }

    private void WriteOther(uint address, int size, uint value)
    {
        var shift = (int)(address & 3) * 8;
        if (InPeripherals(address))
        {
            var register = Peripheral(address) & ~3u;
            WritePeripheral(register, size == 4 ? value : (value & Mask(size)) << shift);
            return;
        }

        var readOnly = EspXtensaMap.In(address, _map.FlashData) || EspXtensaMap.In(address, _map.FlashInstruction) ||
            EspXtensaMap.In(address, _map.RomData) || EspXtensaMap.In(address, _map.RomInstruction);
        throw new XtensaBusError(address, readOnly ? XtensaCpu.LoadStoreError : XtensaCpu.LoadStorePifAddressError, string.Create(CultureInfo.InvariantCulture,
            $"{(EspXtensaMap.In(address, _map.FlashData) || EspXtensaMap.In(address, _map.FlashInstruction) ? "a store to the flash's read-only mapping" : EspXtensaMap.In(address, _map.RomData) || EspXtensaMap.In(address, _map.RomInstruction) ? "a store to the ROM" : "nothing")} at 0x{address:x8}"));
    }

    /// <summary>The UART whose FIFO register (offset 0) <paramref name="register"/> is, by its DPORT address, or null.</summary>
    private string? UartFifoName(uint register) =>
        register == _map.Uart0 ? "UART0" : register == _map.Uart1 && _map.Uart1 != 0 ? "UART1"
        : register == _map.Uart2 && _map.Uart2 != 0 ? "UART2" : null;

    /// <summary>A peripheral address: the ESP32's AHB ones (0x6000_0000 on) are the DPORT ones (0x3FF4_0000 on).</summary>
    private uint Peripheral(uint address) => _map.PeripheralAlias is { } alias && EspXtensaMap.In(address, (alias.Start, alias.End))
        ? address - alias.Start + alias.Target
        : address;

    private static uint Mask(int size) => size == 4 ? uint.MaxValue : (1u << (8 * size)) - 1;

    private static uint Narrow(uint word, int shift, int size) => (word >> shift) & Mask(size);

    private static bool InBlock(uint address, uint start, uint length) => start != 0 && address - start < length;

    private uint ReadPeripheral(uint address)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        var m = _map;
        if (InBlock(address, m.Uart0, 0x1000))
        {
            if (address == m.Uart0)
            {
                _replan = true; // a byte taken from the RX FIFO
            }

            return _uart.Read(address - m.Uart0);
        }

        if (InBlock(address, m.Gpio, 0x1000))
        {
            return _gpio.Read(address - m.Gpio);
        }

        if (_s3 is not null && _s3.TryRead(address, out var s3Value))
        {
            return s3Value;
        }

        if (_uart1 is not null && InBlock(address, m.Uart1, 0x1000))
        {
            if (address == m.Uart1)
            {
                _replan = true;
            }

            return Clocked(Uart1Clock) ? _uart1.Read(address - m.Uart1) : 0;
        }

        if (_uart2 is not null && InBlock(address, m.Uart2, 0x1000))
        {
            if (address == m.Uart2)
            {
                _replan = true;
            }

            return Clocked(Uart2Clock) ? _uart2.Read(address - m.Uart2) : 0;
        }

        if (_ledc is not null && InBlock(address, m.Ledc, 0x1000))
        {
            return Clocked(LedcClock) ? _ledc.Read(address - m.Ledc) : 0;
        }

        if (_pcnt is not null && InBlock(address, m.Pcnt, 0x1000))
        {
            return Clocked(PcntClock) ? _pcnt.Read(address - m.Pcnt) : 0;
        }

        if (_rmt is not null && InBlock(address, EspRmt.Base, 0x1000))
        {
            return Clocked(RmtClock) ? _rmt.Read(address - EspRmt.Base) : 0;
        }

        if (_i2c.Length > 0 && InBlock(address, m.I2c0, 0x1000))
        {
            return Clocked(I2c0Clock) ? _i2c[0].Read(address - m.I2c0) : 0;
        }

        if (_i2c.Length > 1 && InBlock(address, m.I2c1, 0x1000))
        {
            return Clocked(I2c1Clock) ? _i2c[1].Read(address - m.I2c1) : 0;
        }

        if (_spi.Length > 0 && InBlock(address, m.Spi2, 0x1000))
        {
            return Clocked(Spi2Clock) ? _spi[0].Read(address - m.Spi2) : 0;
        }

        if (_spi.Length > 1 && InBlock(address, m.Spi3, 0x1000))
        {
            return Clocked(Spi3Clock) ? _spi[1].Read(address - m.Spi3) : 0;
        }

        if (_adc is not null && InBlock(address, m.Sens, 0x400) && EspSarAdc.Owns(address - m.Sens))
        {
            return _adc.Read(address - m.Sens);
        }

        if (InBlock(address, m.IoMux, 0x1000))
        {
            return _gpio.ReadIoMux(address - m.IoMux);
        }

        if (InBlock(address, m.Timg0, 0x1000))
        {
            return _timg0.Read(address - m.Timg0);
        }

        if (InBlock(address, m.Timg1, 0x1000))
        {
            return _timg1.Read(address - m.Timg1);
        }

        if (InBlock(address, m.RtcCntl, 0x400))
        {
            return ReadRtc(address - m.RtcCntl);
        }

        if (InBlock(address, m.RtcIo, 0x400))
        {
            return _gpio.ReadRtcIo(address - m.RtcIo);
        }

        if (_systimer is not null && InBlock(address, m.Systimer, 0x1000))
        {
            return _systimer.Read(address - m.Systimer);
        }

        if (_usb is not null && InBlock(address, m.UsbSerialJtag, 0x1000))
        {
            if (address == m.UsbSerialJtag)
            {
                _replan = true;
            }

            return _usb.Read(address - m.UsbSerialJtag);
        }

        if (address - m.InterruptMatrix < 4u * (uint)m.SourceCount)
        {
            return _intMap[(address - m.InterruptMatrix) / 4];
        }

        if (address - m.InterruptStatus < 16)
        {
            var sources = Sources();
            var index = (int)(address - m.InterruptStatus) / 4;
            return (uint)(sources >> (32 * index));
        }

        if (address - m.FromCpu < 16)
        {
            return _fromCpu[(address - m.FromCpu) / 4];
        }

        if (!m.IsS3 && address == m.System + 0x3C)
        {
            return _cpuPeriod;
        }

        if (!m.IsS3 && address == m.System + 0xC0)
        {
            return _periphClock;
        }

        if (!m.IsS3 && address == m.System + 0xC4)
        {
            return _periphReset;
        }

        if (!m.IsS3 && address == m.ApbCtrl)
        {
            return _preDivider | 0x2000;
        }

        if (m.IsS3 && address == m.System + 0x10)
        {
            return _cpuPeriod;
        }

        if (m.IsS3 && address == m.System + 0x60)
        {
            return _preDivider | (_socClock << 10) | (40u << 12) | (_preDividerOn ? 1u << 19 : 0);
        }

        if (m.IsS3 && address == S3CacheState)
        {
            return 0x1001; // EXTMEM_CACHE_STATE: the instruction and data caches idle (ICACHE_STATE, DCACHE_STATE 1)
        }

        return _registers.GetValueOrDefault(address);
    }

    /// <summary>The S3's EXTMEM_CACHE_STATE (its SVD), which waits for the data cache to be idle read (<see cref="S3RomWithoutPsram"/>).</summary>
    private const uint S3CacheState = 0x600C_4130;

    private void WritePeripheral(uint address, uint value)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        _replan = true;
        var m = _map;
        if (InBlock(address, m.Uart0, 0x1000))
        {
            _uart.Write(address - m.Uart0, value);
            return;
        }

        if (InBlock(address, m.Gpio, 0x1000))
        {
            _gpio.Write(address - m.Gpio, value);
            return;
        }

        if (_s3 is not null && _s3.TryWrite(address, value))
        {
            return;
        }

        if (_uart1 is not null && InBlock(address, m.Uart1, 0x1000))
        {
            if (Clocked(Uart1Clock))
            {
                _uart1.Write(address - m.Uart1, value);
            }

            return;
        }

        if (_uart2 is not null && InBlock(address, m.Uart2, 0x1000))
        {
            if (Clocked(Uart2Clock))
            {
                _uart2.Write(address - m.Uart2, value);
            }

            return;
        }

        if (_ledc is not null && InBlock(address, m.Ledc, 0x1000))
        {
            if (Clocked(LedcClock))
            {
                _ledc.Write(address - m.Ledc, value);
            }

            return;
        }

        if (_pcnt is not null && InBlock(address, m.Pcnt, 0x1000))
        {
            if (Clocked(PcntClock))
            {
                _pcnt.Write(address - m.Pcnt, value);
            }

            return;
        }

        if (_rmt is not null && InBlock(address, EspRmt.Base, 0x1000))
        {
            if (Clocked(RmtClock))
            {
                _rmt.Write(address - EspRmt.Base, value);
            }

            return;
        }

        if (_i2c.Length > 0 && InBlock(address, m.I2c0, 0x1000))
        {
            if (Clocked(I2c0Clock))
            {
                _i2c[0].Write(address - m.I2c0, value);
            }

            return;
        }

        if (_i2c.Length > 1 && InBlock(address, m.I2c1, 0x1000))
        {
            if (Clocked(I2c1Clock))
            {
                _i2c[1].Write(address - m.I2c1, value);
            }

            return;
        }

        if (_spi.Length > 0 && InBlock(address, m.Spi2, 0x1000))
        {
            if (Clocked(Spi2Clock))
            {
                _spi[0].Write(address - m.Spi2, value);
            }

            return;
        }

        if (_spi.Length > 1 && InBlock(address, m.Spi3, 0x1000))
        {
            if (Clocked(Spi3Clock))
            {
                _spi[1].Write(address - m.Spi3, value);
            }

            return;
        }

        if (_adc is not null && InBlock(address, m.Sens, 0x400) && EspSarAdc.Owns(address - m.Sens))
        {
            _adc.Write(address - m.Sens, value, offset => _registers.GetValueOrDefault(m.Sens + offset));
            return;
        }

        if (InBlock(address, m.IoMux, 0x1000))
        {
            _gpio.WriteIoMux(address - m.IoMux, value);
            return;
        }

        if (InBlock(address, m.Timg0, 0x1000))
        {
            _timg0.Write(address - m.Timg0, value);
            return;
        }

        if (InBlock(address, m.Timg1, 0x1000))
        {
            _timg1.Write(address - m.Timg1, value);
            return;
        }

        if (InBlock(address, m.RtcCntl, 0x400))
        {
            WriteRtc(address - m.RtcCntl, value);
            return;
        }

        if (InBlock(address, m.RtcIo, 0x400))
        {
            _gpio.WriteRtcIo(address - m.RtcIo, value);
            if (_dac is not null && EspDac.OwnsRtcIo(address - m.RtcIo))
            {
                _dac.Update();
            }

            return;
        }

        if (_systimer is not null && InBlock(address, m.Systimer, 0x1000))
        {
            _systimer.Write(address - m.Systimer, value);
            return;
        }

        if (_usb is not null && InBlock(address, m.UsbSerialJtag, 0x1000))
        {
            _usb.Write(address - m.UsbSerialJtag, value);
            return;
        }

        if (address - m.InterruptMatrix < 4u * (uint)m.SourceCount)
        {
            _intMap[(address - m.InterruptMatrix) / 4] = value & 0x1F;
            return;
        }

        if (address - m.FromCpu < 16)
        {
            _fromCpu[(address - m.FromCpu) / 4] = value & 1;
            return;
        }

        if (!m.IsS3 && address == m.System + 0x3C)
        {
            _cpuPeriod = value & 3;
            UpdateClocks();
            return;
        }

        if (!m.IsS3 && address == m.System + 0xC0)
        {
            _periphClock = value;
            _gpio.SignalChanged();
            return;
        }

        if (!m.IsS3 && address == m.System + 0xC4)
        {
            ResetPeripherals(value);
            return;
        }

        if (!m.IsS3 && address == m.ApbCtrl)
        {
            _preDivider = value & 0x3FF;
            UpdateClocks();
            return;
        }

        if (m.IsS3 && address == m.System + 0x10)
        {
            _cpuPeriod = value & 0xFF;
            UpdateClocks();
            return;
        }

        if (m.IsS3 && address == m.System + 0x60)
        {
            _preDivider = value & 0x3FF;
            _socClock = (value >> 10) & 3;
            _preDividerOn = true;
            UpdateClocks();
            return;
        }

        _registers[address] = value;
        if (_dac is not null && (address == m.Sens + EspDac.DacCtrl1 || address == m.Sens + EspDac.DacCtrl2))
        {
            _dac.Update();
        }
    }

    private uint ReadRtc(uint offset)
    {
        if (_rtcWdt.Owns(offset))
        {
            return _rtcWdt.Read(offset);
        }

        var ena = _map.RtcIntEna;
        if (offset == ena)
        {
            return _rtcIntEnable;
        }

        if (offset == ena + 4)
        {
            return RtcRaw;
        }

        if (offset == ena + 8)
        {
            return RtcRaw & _rtcIntEnable;
        }

        return offset switch
        {
            0x34 when !_map.IsS3 => 0x3001, // RESET_STATE: a power-on reset
            0x38 when _map.IsS3 => 0x3001,
            0x70 when !_map.IsS3 => _registers.GetValueOrDefault(_map.RtcCntl + offset, 0x0000_2210u) & ~(3u << 27) | (_socClock << 27),
            0x13C when !_map.IsS3 => 0x0160_4280,
            0x1FC when _map.IsS3 => 0x0210_1271,
            _ => _registers.GetValueOrDefault(_map.RtcCntl + offset),
        };
    }

    private void WriteRtc(uint offset, uint value)
    {
        if (_rtcWdt.Owns(offset))
        {
            _rtcWdt.Write(offset, value);
            return;
        }

        var ena = _map.RtcIntEna;
        if (offset == ena)
        {
            _rtcIntEnable = value;
        }
        else if (offset == ena + 0xC)
        {
            _rtcRaw &= ~value;
            if ((value & 8) != 0)
            {
                _rtcWdt.InterruptRaised = false;
            }
        }
        else if (offset == 0x70 && !_map.IsS3)
        {
            _registers[_map.RtcCntl + offset] = value;
            _socClock = (value >> 27) & 3;
            UpdateClocks();
        }
        else
        {
            _registers[_map.RtcCntl + offset] = value;
        }
    }

    /// <summary>RTC_CNTL's INT_RAW: its WDT bit (3) from the watchdogs.</summary>
    private uint RtcRaw => _rtcRaw | (_rtcWdt.InterruptRaised ? 8u : 0);

    /// <summary>The CPU's clock and APB's from the clock registers; printed when the CPU's changes.</summary>
    private void UpdateClocks()
    {
        long cpu, apb;
        if (_map.IsS3)
        {
            var pll480 = (_cpuPeriod & 4) != 0;
            switch (_socClock)
            {
                case 1:
                    cpu = (_cpuPeriod & 3) switch { 0 => 80_000_000, 1 => 160_000_000, _ => pll480 ? 240_000_000 : 160_000_000 };
                    apb = EspXtensaMap.ApbPllHz;
                    break;
                case 2:
                    cpu = apb = EspXtensaMap.RcFastHz / (_preDividerOn ? _preDivider + 1 : 1);
                    break;
                default:
                    cpu = apb = EspXtensaMap.XtalHz / (_preDividerOn ? _preDivider + 1 : 1);
                    break;
            }
        }
        else
        {
            switch (_socClock)
            {
                case 1:
                    cpu = (_cpuPeriod & 3) switch { 0 => 80_000_000, 1 => 160_000_000, _ => 240_000_000 };
                    apb = EspXtensaMap.ApbPllHz;
                    break;
                case 2:
                    cpu = apb = 8_000_000;
                    break;
                case 3:
                    cpu = apb = 80_000_000; // APLL: as the PLL's lowest
                    break;
                default:
                    cpu = apb = EspXtensaMap.XtalHz / (_preDivider + 1);
                    break;
            }
        }

        if (apb != _apbHertz)
        {
            _apbHertz = apb;
            _uart.ClockChanged();
        }

        if (cpu != _cpuHertz)
        {
            _cycleFraction = _cycleFraction * cpu / _cpuHertz;
            _cpuHertz = cpu;
            Print(string.Create(CultureInfo.InvariantCulture, $"CPU clock {cpu / 1e6:0.###} MHz"));
        }
    }

    // ---- running

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override void Step(long limit)
    {
        if (_replan)
        {
            Replan();
        }

        if (_cpu.Waiting)
        {
            Sleep(limit);
            return;
        }

        var deadline = Math.Min(limit, _nextPeripheralEvent);
        var hooks = Hooks is not null;
        var profiler = Profiler;
        while (true)
        {
            if (_checkInterrupts)
            {
                _checkInterrupts = false;
                AddCycles(_cpu.TakeInterrupt());
            }

            var pc = _cpu.Pc;
            if (EspXtensaMap.In(pc, _map.RomInstruction))
            {
                if (!(_map.IsS3 && S3RomWithoutPsram.Contains(pc)))
                {
                    Fail(string.Create(CultureInfo.InvariantCulture,
                        $"the program called the ROM at 0x{pc:x8}: a ROM function the simulator does not have"));
                    return;
                }

                ReturnFromRom(0);
                AddCycles(20);
                continue;
            }

            if (hooks)
            {
                RunHook((int)pc);
            }

            var stackPointer = _cpu.A[1];
            var cycles = _cpu.Step();
            profiler?.Executed((int)pc, cycles, (int)stackPointer);
            AddCycles(cycles);
            if (_cpu.BreakHit)
            {
                var (s, t) = _cpu.BreakOperands;
                Fail(string.Create(CultureInfo.InvariantCulture,
                    $"the program hit a breakpoint (BREAK {s}, {t}) at pc 0x{pc:x8}, as a runtime does on a fatal error"));
                return;
            }

            if (StopReason is not null)
            {
                return;
            }

            if (_replan)
            {
                Replan();
                deadline = Math.Min(limit, _nextPeripheralEvent);
            }

            // StepLimit: an event a peripheral queued meanwhile (a register write's) for before the deadline
            if (_cpu.Waiting || Ticks >= deadline || Ticks >= StepLimit)
            {
                break;
            }
        }

        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }
    }

    /// <summary>
    /// The S3's ROM functions a program's PSRAM bring-up calls (esp32s3_psram.c; ESP-IDF's esp32s3.rom.ld), which the
    /// simulator does as on a module without PSRAM (the DevKitC-1's N8): rom_Cache_Suspend_DCache (0x400018B4, the cache's
    /// autoload 0), Cache_Resume_DCache (0x400018C0), esp_rom_opiflash_pin_config (0x40000894),
    /// esp_rom_spi_set_dtr_swap_mode (0x4000093C) and esp_rom_opiflash_exec_cmd (0x400008B8: nothing answers on CS1, so
    /// what it reads into the caller's buffer stays as it was). Each returns at once (<see cref="ReturnFromRom"/>); the
    /// cache's state register reads idle (EXTMEM_CACHE_STATE, 0x600C4130).
    /// </summary>
    private static readonly HashSet<uint> S3RomWithoutPsram = [0x4000_18B4, 0x4000_18C0, 0x4000_0894, 0x4000_093C, 0x4000_08B8];

    /// <summary>
    /// Back from a ROM function the CPU has just called (CALL4, CALL8 or CALL12: PS.CALLINC says which; ENTRY not run): its
    /// result in the callee's a2 (the caller's a[4 * CALLINC + 2]), on at the return address in the caller's a[4 * CALLINC]
    /// (its low 30 bits, in the 1 GB the call was in).
    /// </summary>
    private void ReturnFromRom(uint result)
    {
        var increment = (int)((_cpu.Ps & XtensaCpu.PsCallinc) >> 16);
        _cpu.A[4 * increment + 2] = result;
        _cpu.Pc = (_cpu.A[4 * increment] & 0x3FFF_FFFF) | (_cpu.Pc & 0xC000_0000);
    }

    private void AddCycles(int cycles)
    {
        _cycleFraction += cycles * TicksPerSecond;
        if (_cycleFraction >= _cpuHertz)
        {
            var ticks = _cycleFraction / _cpuHertz;
            Ticks += ticks;
            _cycleFraction -= ticks * _cpuHertz;
        }
    }

    /// <summary>
    /// WAITI: the CPU wakes when an interrupt can be taken; else time passes to the next event. With no interrupt that
    /// could wake it (ChipSharp's halt), or none to come, the program has finished, once the serial ports have sent what
    /// they hold.
    /// </summary>
    private void Sleep(long limit)
    {
        if (_cpu.PendingLevel() > 0)
        {
            _cpu.Waiting = false;
            _checkInterrupts = true;
            return;
        }

        var serial = Math.Min(Math.Min(_uart.NextEvent, _usb?.NextEvent ?? long.MaxValue),
            Math.Min(_uart1?.NextEvent ?? long.MaxValue, _uart2?.NextEvent ?? long.MaxValue));
        long next;
        if (!AnyInterruptCouldWake())
        {
            next = serial;
            if (next == long.MaxValue)
            {
                Finish("the program has finished: the CPU waits for an interrupt (WAITI) with interrupts off (none enabled above PS.INTLEVEL)");
                return;
            }
        }
        else
        {
            next = Math.Min(serial, NextWakeEvent());
            if (next == long.MaxValue && !(InputsAhead && InputsCouldWake()))
            {
                Finish("the program has finished: the CPU waits for an interrupt (WAITI) that nothing can raise any more");
                return;
            }
        }

        var to = Math.Min(Math.Min(limit, StepLimit), next); // StepLimit: an event queued since the step began
        if (to > Ticks)
        {
            Idle(to - Ticks);
        }

        if (Ticks >= Math.Min(next, _nextPeripheralEvent))
        {
            AdvancePeripherals();
        }
    }

    /// <summary>Lets <paramref name="ticks"/> pass with the CPU waiting: CCOUNT counts on.</summary>
    private void Idle(long ticks)
    {
        _idleFraction += ticks * _cpuHertz;
        var cycles = _idleFraction / TicksPerSecond;
        _idleFraction -= cycles * TicksPerSecond;
        _cpu.Idle((ulong)cycles);
        Ticks += ticks;
    }

    /// <summary>The ticks until CCOMPARE's next match that could wake the CPU, from now.</summary>
    private long CompareTick()
    {
        var cycles = _cpu.CyclesToWakingCompare();
        return cycles == ulong.MaxValue ? long.MaxValue : Ticks + (long)Math.Ceiling(cycles * (double)TicksPerSecond / _cpuHertz);
    }

    /// <summary>Whether any interrupt is enabled above the level the CPU waits at, from something that can raise it.</summary>
    private bool AnyInterruptCouldWake()
    {
        for (var n = 0; n < 32; n++)
        {
            if (!_cpu.Wakes(n))
            {
                continue;
            }

            var type = _map.Core.Types[n];
            if (type is XtensaInterruptType.Timer or XtensaInterruptType.Software)
            {
                return true;
            }

            if (type is XtensaInterruptType.Level or XtensaInterruptType.Edge or XtensaInterruptType.Nmi && _intMap.Any(m => m == n))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a source the matrix maps to an interrupt that could wake the CPU.</summary>
    private bool SourceCouldWake(EspSource source) => _map.Sources.TryGetValue(source, out var number) && _intMap[number] is var n &&
        n < 32 && _map.Core.Types[(int)n] is XtensaInterruptType.Level or XtensaInterruptType.Edge or XtensaInterruptType.Nmi &&
        _cpu.Wakes((int)n);

    /// <summary>What a waiting CPU must not skip: what could wake it, a watchdog, the serial ports sending.</summary>
    private long NextWakeEvent()
    {
        var next = Math.Min(CompareTick(), Math.Min(Math.Min(_timg0.NextWatchdogEvent, _timg1.NextWatchdogEvent), _rtcWdt.NextEvent));
        if (SourceCouldWake(EspSource.Tg0T0) || SourceCouldWake(EspSource.Tg0T1))
        {
            next = Math.Min(next, _timg0.NextInterruptEvent);
        }

        if (SourceCouldWake(EspSource.Tg1T0) || SourceCouldWake(EspSource.Tg1T1))
        {
            next = Math.Min(next, _timg1.NextInterruptEvent);
        }

        if (_systimer is not null && SourceCouldWake(EspSource.SystimerTarget0))
        {
            next = Math.Min(next, _systimer.NextEvent(interruptsOnly: true));
        }

        return next;
    }

    private bool InputsCouldWake() =>
        (_gpio.InterruptsOn && (SourceCouldWake(EspSource.Gpio) || SourceCouldWake(EspSource.GpioNmi))) ||
        (_uart.ReceiveInterrupts && SourceCouldWake(EspSource.Uart0)) ||
        (_uart1 is not null && _uart1.ReceiveInterrupts && SourceCouldWake(EspSource.Uart1)) ||
        (_uart2 is not null && _uart2.ReceiveInterrupts && SourceCouldWake(EspSource.Uart2)) ||
        (_usb is not null && _usb.ReceiveInterrupts && SourceCouldWake(EspSource.UsbSerialJtag));

    private void AdvancePeripherals()
    {
        _uart.Advance();
        _uart1?.Advance();
        _uart2?.Advance();
        _usb?.Advance();
        _systimer?.Advance();
        _timg0.Advance();
        _timg1.Advance();
        _rtcWdt.Advance();
        Replan();
    }

    /// <summary>The interrupt lines from the sources and the matrix, and the tick of the next peripheral event.</summary>
    private void Replan()
    {
        _replan = false;
        var sources = Sources();
        uint lines = 0;
        for (var source = 0; source < _intMap.Length; source++)
        {
            if (((sources >> source) & 1) != 0 && _intMap[source] < 32)
            {
                lines |= 1u << (int)_intMap[source];
            }
        }

        _cpu.SetLines(lines);
        _nextPeripheralEvent = Math.Min(Math.Min(Math.Min(_uart.NextEvent, _usb?.NextEvent ?? long.MaxValue),
            Math.Min(_systimer?.NextEvent() ?? long.MaxValue, _timg0.NextEvent)), Math.Min(_timg1.NextEvent, _rtcWdt.NextEvent));
        _nextPeripheralEvent = Math.Min(_nextPeripheralEvent,
            Math.Min(_uart1?.NextEvent ?? long.MaxValue, _uart2?.NextEvent ?? long.MaxValue));
        _checkInterrupts = true;
    }

    /// <summary>The interrupt sources asserting now, a bit each (sources 0-127).</summary>
    private UInt128 Sources()
    {
        UInt128 bits = 0;
        void Set(EspSource source, bool on)
        {
            if (on && _map.Sources.TryGetValue(source, out var number))
            {
                bits |= UInt128.One << number;
            }
        }

        Set(EspSource.Gpio, _gpio.InterruptPending);
        Set(EspSource.GpioNmi, _gpio.NmiPending);
        for (var n = 0; n < 4; n++)
        {
            if ((_fromCpu[n] & 1) != 0)
            {
                bits |= UInt128.One << (_map.Sources[EspSource.FromCpu0] + n);
            }
        }

        Set(EspSource.Uart0, _uart.InterruptPending);
        Set(EspSource.Uart1, _uart1?.InterruptPending ?? false);
        Set(EspSource.Uart2, _uart2?.InterruptPending ?? false);
        Set(EspSource.Pcnt, (_pcnt ?? _s3?.Pcnt)?.InterruptPending ?? false);
        Set(EspSource.Tg0T0, _timg0.TimerPending(0));
        Set(EspSource.Tg0T1, _timg0.TimerPending(1));
        Set(EspSource.Tg0Wdt, _timg0.WatchdogPending);
        Set(EspSource.Tg1T0, _timg1.TimerPending(0));
        Set(EspSource.Tg1T1, _timg1.TimerPending(1));
        Set(EspSource.Tg1Wdt, _timg1.WatchdogPending);
        Set(EspSource.RtcCore, (RtcRaw & _rtcIntEnable) != 0);
        if (_systimer is not null)
        {
            var status = _systimer.Status;
            for (var c = 0; c < 3; c++)
            {
                if ((status & (1u << c)) != 0)
                {
                    bits |= UInt128.One << (_map.Sources[EspSource.SystimerTarget0] + c);
                }
            }
        }

        Set(EspSource.UsbSerialJtag, _usb?.InterruptPending ?? false);
        return bits;
    }
}
