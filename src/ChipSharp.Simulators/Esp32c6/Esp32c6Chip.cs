using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.RiscV;

namespace ChipSharp.Simulators.Esp32c6;

/// <summary>
/// An ESP32-C6 (Espressif; ESP-IDF v6.1.1's soc/esp32c6 and HAL, the datasheet v1.6, its SVD), as the ESP32-C6 SuperMini
/// has it (not yet tried on a real board): the HP CPU (<see cref="RiscVCpu"/> with <see cref="RiscVCore.Esp32c6"/>:
/// RV32IMAC, Zicsr, Zifencei; the PLIC trap model, mtvec vectored), its interrupt lines' controller PLIC_MX
/// (<see cref="EspCpuInterrupts"/> at 0x2000_1000), its memories and the peripherals a runtime needs, at the addresses of
/// <see cref="Esp32c6Map"/>: 512 KB of HP SRAM at 0x4080_0000, 16 KB of LP SRAM at 0x5000_0000, the flash through the
/// MMU at 0x4200_0000 (what an image puts there, read-only), the ROM's functions at 0x4000_0000 (<see cref="Esp32c5Rom"/>
/// with the C6's addresses: a few, done in C#; ROM data reads 0). The peripherals are the C5's generation, the C5's models
/// with the C6's numbers: SYSTIMER, UART0 (its clock PCR_UART0_SCLK_CONF: 1 PLL_F80M, 2 RC_FAST, 3 XTAL), the USB
/// Serial/JTAG controller, the watchdogs (MWDT0, MWDT1, LP_WDT and the super watchdog), I2C0, GP-SPI2, the LEDC (its CONF
/// at 0x1F0, its fades' gamma RAM written through GAMMA_WR, which the model keeps), the SAR ADC1 (channel n on GPIOn);
/// the GPIO block with the C3's register layout (<see cref="EspGpio"/>, <see cref="EspGpioLayout.Esp32c6"/>: the S3's
/// offsets, an 8-bit OUT_SEL whose simple GPIO output is 128), the LEDC's signals 0-5, the RMT's TX channels' 71 and 72 (a
/// level, not measured as PWM: <see cref="EspRmt2"/>, <see cref="EspRmt2Layout.Esp32c6"/>, its clocks PCR_RMT_CONF and
/// PCR_RMT_SCLK_CONF; what it does not model stops the run), the I2C lines (45, 46: open-drain)
/// and SPI's clock (63) and MOSI (65) on the pins through the matrix; the interrupt matrix (77 sources; a source's map
/// register at 4 × the source holds its CPU line, 1-31, or 0; INTR_STATUS_REG_0-2 at 0x134 the sources asserting),
/// INTPRI's CPU_INTR_FROM_CPU_0-3 (software interrupts, sources 22-25), and PCR's clocks (the C6's offsets; the CPU's from
/// SYSCLK_CONF's SOC_CLK_SEL, XTAL 40 MHz, the SPLL's HP root 160 MHz over CPU_FREQ_CONF's divider, or RC_FAST, applied
/// when written; printed as "CPU clock 160 MHz"). The other registers of the peripheral space (0x6000_0000-0x600F_FFFF)
/// only keep what is written. An access of any other address is a bus error: the access-fault exception. A byte or
/// halfword access of a peripheral register reads, or writes, the whole word.
/// <para>
/// Loading (<see cref="Esp32c5Image"/>, chip ID 13): an ELF file or an ESP image; the CPU starts at its entry point, as
/// the ROM's loader leaves it: in machine mode, interrupts off, mie clear (the ROM's csrw mie, zero), sp at the ROM's stack
/// (0x4087_E610), the CPU at XTAL's 40 MHz, MWDT0 and RWDT in flash boot mode and the super watchdog running (the program
/// must turn them off, as its start-up does), UART0 at 115200 baud.
/// </para>
/// <para>
/// Interrupts: a source routed to a line raises it; PLIC_MX lets the line in when it is enabled there and in mie, and its
/// priority (1 or more) is at least the threshold; with mstatus.MIE on the core takes the highest priority line: mepc,
/// mcause 0x80000000 | line, and the vector table's entry at mtvec's base + 4 × line. Time: the CPU's cycles at its clock;
/// a peripheral access 3 cycles more. The run stops as a failure at ebreak, at an exception without a trap handler, at a
/// call of a ROM function the simulator does not have, at a watchdog's reset. It has finished when the CPU waits for an
/// interrupt (wfi) with interrupts off, once UART0 and the USB port have sent what they hold; or with interrupts on, when
/// no interrupt can come (none could be taken, and none will be, from a timer, a byte being sent, a watchdog, or an input
/// to come).
/// </para>
/// </summary>
public sealed class Esp32c6Chip : SimulatedChip, IRiscVBus, IEspRomChip
{
    private const uint SramSize = Esp32c6Map.SramEnd - Esp32c6Map.SramStart;
    private const uint LpSramSize = Esp32c6Map.LpSramEnd - Esp32c6Map.LpSramStart;
    private const int PeripheralCycles = 3;

    // PCR's registers (the C6's offsets: its SVD)
    private const uint PcrUart0Sclk = 0x004, PcrI2cSclk = 0x024, PcrLedcConf = 0x034, PcrLedcSclk = 0x038,
        PcrTg0WdtClk = 0x044, PcrTg1WdtClk = 0x050, PcrPcntConf = 0x094, PcrSpi2Clkm = 0x0C4, PcrSysclk = 0x110,
        PcrCpuFreq = 0x118, PcrRmtConf = 0x02C, PcrRmtSclk = 0x030;

    // The GPIO matrix's signals (soc/esp32c6 gpio_sig_map.h)
    private const int LedcSignal0 = 0, RmtSignal0 = 71, Uart0TxSignal = 6, I2cSclSignal = 45, I2cSdaSignal = 46, SpiClockSignal = 63,
        SpiMisoSignal = 64, SpiMosiSignal = 65;

    private static readonly Dictionary<uint, uint> PcrResets = new()
    {
        [0x000] = 0x1, [PcrUart0Sclk] = 0x70_0000, [0x00C] = 0x1, [0x010] = 0x70_0000, [0x020] = 0x1,
        [PcrI2cSclk] = 0x40_0000, [PcrLedcConf] = 0x1, [PcrLedcSclk] = 0x40_0000, [0x03C] = 0x1, [0x040] = 0x40_0000,
        [PcrTg0WdtClk] = 0x40_0000, [0x048] = 0x1, [0x04C] = 0x40_0000, [PcrTg1WdtClk] = 0x40_0000, [0x054] = 0x1,
        [0x058] = 0x40_0000, [PcrPcntConf] = 0x1, [0x0C0] = 0x1, [PcrSpi2Clkm] = 0x40_0000, [PcrSysclk] = 0x2800_0200,
        [PcrRmtConf] = 0x1, [PcrRmtSclk] = 0x50_1000,
    };

    private readonly RiscVCpu _cpu;
    private readonly Esp32c5Rom _rom;
    private readonly byte[] _sram = new byte[SramSize];
    private readonly byte[] _lpSram = new byte[LpSramSize];
    private readonly byte[] _flash;
    private readonly EspCpuInterrupts _plic = new();
    private readonly Esp32c5Systimer _systimer;
    private readonly Esp32c5Uart _uart;
    private readonly Esp32c5UsbSerialJtag _usb;
    private readonly EspGpio _gpio;
    private readonly Esp32c5I2c _i2c;
    private readonly Esp32c5Spi _spi;
    private readonly Esp32c5Adc _adc;
    private readonly Esp32c5Ledc _ledc;
    private readonly EspPcnt _pcnt;
    private readonly EspRmt2 _rmt;
    private readonly AnalogInputs _analog = new(AdcPins, 3.3, 4096);
    private readonly Esp32c5Mwdt _mwdt0;
    private readonly Esp32c5Mwdt _mwdt1;
    private readonly Esp32c5LpWdt _lpWdt;
    private readonly uint[] _map = new uint[Esp32c6Map.SourceCount];
    private readonly uint[] _fromCpu = new uint[4];
    private readonly Dictionary<uint, uint> _pcr = new(PcrResets);
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly int _imageBytes;
    private long _cpuHertz = Esp32c6Map.XtalHz;
    private long _cycleFraction;
    private long _nextPeripheralEvent = long.MaxValue;
    private long _deadline = long.MaxValue;
    private bool _replan = true;
    private bool _checkInterrupts = true;

    /// <summary>ADC1's channels' pins: channel n is GPIOn (soc/esp32c6 adc_channel.h).</summary>
    public static IReadOnlyList<string> AdcPins { get; } = ["GPIO0", "GPIO1", "GPIO2", "GPIO3", "GPIO4", "GPIO5", "GPIO6"];

    /// <summary>An ESP32-C6 with <paramref name="image"/> loaded, as the ROM leaves it.</summary>
    public Esp32c6Chip(Esp32c5Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
        var flashEnd = image.Segments.Where(s => s.Address is >= Esp32c6Map.FlashMapStart and < Esp32c6Map.FlashMapEnd)
            .Select(s => (long)s.Address + s.Bytes.Length - Esp32c6Map.FlashMapStart).DefaultIfEmpty(0).Max();
        _flash = new byte[Math.Min(flashEnd, Esp32c6Map.FlashMapEnd - Esp32c6Map.FlashMapStart)];
        foreach (var segment in image.Segments)
        {
            Load(segment);
            _imageBytes += segment.Bytes.Length;
        }

        _cpu = new RiscVCpu(this, RiscVCore.Esp32c6)
        {
            Pc = image.Entry,
            InterruptStateChanged = () => _checkInterrupts = true,
            PendingLines = () => _plic.Pending,
        };
        _cpu.X[2] = Esp32c6Map.RomStack;
        _plic.Changed = () => _checkInterrupts = true;
        _rom = new Esp32c5Rom(this, Esp32c5Rom.Esp32c6Functions);
        // the flash as esptool leaves it, the image at the ROM's boot offset (0x0u) or an app's 0x10000, and the ROM's
        // flash data (rom_spiflash_legacy_data at 0x4087FFECu, esp_rom/esp32c6/ld/esp32c6.rom.ld): what the storage
        // area's runtime reads (espressif_storage.c)
        _rom.PlaceImage(image.EspBytes, 0x0u, 0x4087FFECu, image.IsApp);
        _systimer = new Esp32c5Systimer(this);
        _uart = new Esp32c5Uart(this, "UART0", () => _pcr[PcrUart0Sclk], ClockSource) { Changed = () => _replan = true };
        _usb = new Esp32c5UsbSerialJtag(this, () => true, 0x0210_9220) { Changed = () => _replan = true };
        _gpio = new EspGpio(this, EspGpioLayout.Esp32c6) { Changed = () => _replan = true };
        _i2c = new Esp32c5I2c(this, new I2cBus("I2C0", Print), _ => I2cSourceHertz(_pcr.GetValueOrDefault(PcrI2cSclk)));
        _spi = new Esp32c5Spi(this, new SpiBus("SPI0", Print), _ => SpiSourceHertz(_pcr.GetValueOrDefault(PcrSpi2Clkm)),
            () => _gpio.InputPin(SpiMisoSignal) >= 0);
        _adc = new Esp32c5Adc(this, _analog, AdcPins);
        _ledc = new Esp32c5Ledc(this, LedcLayout.Esp32c6)
        {
            ClocksOn = () => (_pcr.GetValueOrDefault(PcrLedcConf) & 1) != 0 && (_pcr.GetValueOrDefault(PcrLedcSclk) & (1u << 22)) != 0,
            SourceHertz = () => ClockSource((_pcr.GetValueOrDefault(PcrLedcSclk) >> 20) & 3),
            Changed = _ => _gpio.SignalChanged(),
        };
        _rmt = new EspRmt2(this, EspRmt2Layout.Esp32c6)
        {
            Changed = _ => _gpio.SignalChanged(),
            Unmodeled = Fail,
            ApbHertz = () => Esp32c6Map.XtalHz,
            SclkHertz = _ => RmtSclkHertz(_pcr.GetValueOrDefault(PcrRmtSclk)),
        };
        _gpio.Peripheral = PeripheralOnPin;
        _pcnt = new EspPcnt(this, EspPcntLayout.Esp32c6, _gpio.InputPin,
            pin => ((_gpio.Ports[pin >> 3].Levels >> (pin & 7)) & 1) != 0, () => Esp32c6Map.XtalHz)
        {
            Changed = () => _replan = true,
            ClockOn = () => (_pcr.GetValueOrDefault(PcrPcntConf) & 1) != 0,
        };
        PinLevelChanged += (port, bit, high) => _pcnt.Edge(port.FirstGpio!.Value + bit, high);
        _mwdt0 = new Esp32c5Mwdt(this, 0, () => _pcr[PcrTg0WdtClk], Fail, WatchdogSource);
        _mwdt1 = new Esp32c5Mwdt(this, 1, () => _pcr[PcrTg1WdtClk], Fail, WatchdogSource);
        _lpWdt = new Esp32c5LpWdt(this, Fail);
    }

    /// <summary>Loads an ELF file or an ESP image of the ESP32-C6 (chip ID 13) into a new ESP32-C6.</summary>
    public static Esp32c6Chip Load(string path) => new(Esp32c5Image.Load(path, Esp32c5Image.Esp32c6ChipId, "ESP32-C6"));

    public override string Name => "ESP32-C6";

    /// <summary>The image loaded: its segments, entry point and symbols.</summary>
    public Esp32c5Image Image { get; }

    /// <summary>The CPU: its registers and CSRs.</summary>
    public RiscVCpu Cpu => _cpu;

    /// <summary>PLIC_MX, the CPU's interrupt lines' controller.</summary>
    public EspCpuInterrupts Plic => _plic;

    public override IReadOnlyList<GpioPort> Ports => _gpio.Ports;

    public override ISerialInput? SerialInput => _uart;

    public override SerialMonitor? SerialOutput => _uart.Output;

    public override IReadOnlyList<ISerialInput> SerialInputs => [_uart, _usb];

    public override IReadOnlyList<SerialMonitor> SerialOutputs => [_uart.Output, _usb.Output];

    public override IReadOnlyList<I2cBus> I2cBuses => [_i2c.Bus];

    public override IReadOnlyList<SpiBus> SpiBuses => [_spi.Bus];

    public override AnalogInputs Analog => _analog;

    public override int ImageBytes => _imageBytes;

    /// <summary>The SPI flash the ROM's esp_rom_spiflash functions write.</summary>
    public override byte[]? KeptMemory => _rom.SpiFlash;

    /// <summary>The HP SRAM, from 0x4080_0000.</summary>
    public override byte[] Ram => _sram;

    public override int ProgramCounter => (int)_cpu.Pc;

    /// <summary>The CPU's clock, in hertz.</summary>
    public long CpuHertz => _cpuHertz;

    long IEspRomChip.UartIdleTick => _uart.IdleTick;

    long IEspRomChip.TicksToDeadline => Math.Max(1, Math.Min(_deadline, StepLimit) - Ticks);

    void IEspRomChip.RomPutChar(byte value)
    {
        _uart.Write(0, value);
        _replan = true;
    }

    /// <summary>The pin GPIOn.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n < Esp32c6Map.GpioCount)
        {
            return (_gpio.Ports[n / 8], n % 8);
        }

        return null;
    }

    /// <summary>A clock source of PCR's 2-bit selections (UART0's, the LEDC's): 1 PLL_F80M, 2 RC_FAST, 3 XTAL; 0 none.</summary>
    private static double ClockSource(uint select) => select switch
    {
        1 => Esp32c6Map.Pll80Hz,
        2 => Esp32c6Map.RcFastHz,
        3 => Esp32c6Map.XtalHz,
        _ => 0,
    };

    /// <summary>
    /// The RMT's clock (rmt_sclk) from PCR_RMT_SCLK_CONF (ESP-IDF's rmt_ll_set_group_clock_src for the C6): SCLK_SEL (bits
    /// 21-20: 1 PLL_F80M, 2 RC_FAST, 3 XTAL) over SCLK_DIV_NUM (19-12) + 1 + DIV_A (5-0) / DIV_B (11-6), while SCLK_EN (22).
    /// </summary>
    private static double RmtSclkHertz(uint conf)
    {
        if ((conf & (1u << 22)) == 0)
        {
            return 0;
        }

        var a = conf & 0x3F;
        var b = (conf >> 6) & 0x3F;
        return ClockSource((conf >> 20) & 3) / (((conf >> 12) & 0xFF) + 1 + (b == 0 ? 0 : (double)a / b));
    }

    /// <summary>The RMT's registers are reached while PCR_RMT_CONF's CLK_EN (bit 0) is set and its RST_EN (bit 1) is not.</summary>
    private bool RmtClocked() => (_pcr.GetValueOrDefault(PcrRmtConf) & 3) == 1;

    /// <summary>The timer groups' watchdog clocks (PCR_TGn_WDT_CLK_SEL): 0 XTAL, 1 PLL_F80M, 2 RC_FAST.</summary>
    private static double WatchdogSource(uint select) => select switch
    {
        1 => Esp32c6Map.Pll80Hz,
        2 => Esp32c6Map.RcFastHz,
        _ => Esp32c6Map.XtalHz,
    };

    /// <summary>I2C0's clock from PCR_I2C_SCLK_CONF: SCLK_SEL (bit 20) XTAL or RC_FAST, over SCLK_DIV_NUM (bits 12-19) + 1.</summary>
    private static double I2cSourceHertz(uint configuration) =>
        (double)((configuration & (1u << 20)) != 0 ? Esp32c6Map.RcFastHz : Esp32c6Map.XtalHz) / (((configuration >> 12) & 0xFF) + 1);

    /// <summary>GP-SPI2's clock from PCR_SPI2_CLKM_CONF: SPI2_CLKM_SEL 0 XTAL, 1 PLL_F80M, 2 RC_FAST (no divider in PCR).</summary>
    private static double SpiSourceHertz(uint configuration) => ((configuration >> 20) & 3) switch
    {
        1 => Esp32c6Map.Pll80Hz,
        2 => Esp32c6Map.RcFastHz,
        _ => Esp32c6Map.XtalHz,
    };

    /// <summary>
    /// What a peripheral does with a pin it has through the GPIO matrix (function 1, the GPIO): an LEDC channel's PWM
    /// (signals 0-5), an RMT TX channel's level (71, 72), UART0's TX (6, idle high), the I2C lines (45, 46: open-drain, let go), SPI's clock (63, at its idle
    /// level) and MOSI (65, low between transfers). Null for any other (and for an IO MUX function of a pin's own).
    /// </summary>
    private EspDrive? PeripheralOnPin(int pin, uint function, uint signal)
    {
        _ = pin;
        if (function != 1)
        {
            return function == 0 && pin == 16 ? new EspDrive(true) : null; // U0TXD, IO MUX function 0 of GPIO16: idle high
        }

        return signal switch
        {
            >= LedcSignal0 and < LedcSignal0 + 6 =>
                new EspDrive(_ledc.Level((int)signal - LedcSignal0), _ledc.PeriodTicks((int)signal - LedcSignal0)),
            >= RmtSignal0 and < RmtSignal0 + 2 => new EspDrive(_rmt.Level((int)signal - RmtSignal0)),
            Uart0TxSignal => new EspDrive(true),
            I2cSclSignal or I2cSdaSignal => new EspDrive(true, Released: true),
            SpiClockSignal => new EspDrive(_spi.ClockIdleHigh),
            SpiMosiSignal => new EspDrive(false),
            _ => null,
        };
    }

    /// <summary>Reads <paramref name="size"/> bytes at <paramref name="address"/> as the CPU would (e.g. a test's variable).</summary>
    public uint Read(uint address, int size)
    {
        var offset = address - Esp32c6Map.SramStart;
        if (offset < SramSize - 3)
        {
            return size switch
            {
                4 => BinaryPrimitives.ReadUInt32LittleEndian(_sram.AsSpan((int)offset)),
                2 => BinaryPrimitives.ReadUInt16LittleEndian(_sram.AsSpan((int)offset)),
                _ => _sram[offset],
            };
        }

        return ReadOther(address, size);
    }

    public void Write(uint address, int size, uint value)
    {
        var offset = address - Esp32c6Map.SramStart;
        if (offset < SramSize - 3)
        {
            switch (size)
            {
                case 4:
                    BinaryPrimitives.WriteUInt32LittleEndian(_sram.AsSpan((int)offset), value);
                    return;
                case 2:
                    BinaryPrimitives.WriteUInt16LittleEndian(_sram.AsSpan((int)offset), (ushort)value);
                    return;
                default:
                    _sram[offset] = (byte)value;
                    return;
            }
        }

        WriteOther(address, size, value);
    }

    public uint Fetch(uint address)
    {
        var offset = address - Esp32c6Map.SramStart;
        if (offset < SramSize - 3)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(_sram.AsSpan((int)offset));
        }

        if (offset < SramSize)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(_sram.AsSpan((int)offset));
        }

        var flash = address - Esp32c6Map.FlashMapStart;
        if (flash + 2 <= _flash.Length)
        {
            return flash + 4 <= _flash.Length
                ? BinaryPrimitives.ReadUInt32LittleEndian(_flash.AsSpan((int)flash))
                : BinaryPrimitives.ReadUInt16LittleEndian(_flash.AsSpan((int)flash));
        }

        var lp = address - Esp32c6Map.LpSramStart;
        if (lp + 2 <= LpSramSize)
        {
            return lp + 4 <= LpSramSize
                ? BinaryPrimitives.ReadUInt32LittleEndian(_lpSram.AsSpan((int)lp))
                : BinaryPrimitives.ReadUInt16LittleEndian(_lpSram.AsSpan((int)lp));
        }

        throw new RiscVAccessFault(address);
    }

    public int AccessCycles(uint address) => address - Esp32c6Map.PeripheralStart < Esp32c6Map.PeripheralEnd - Esp32c6Map.PeripheralStart
        ? PeripheralCycles
        : 0;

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
        _deadline = deadline;
        var hooks = Hooks is not null;
        var profiler = Profiler;
        while (true)
        {
            if (_checkInterrupts)
            {
                _checkInterrupts = false;
                TakeInterrupt();
            }

            var pc = _cpu.Pc;
            var stackPointer = _cpu.X[2];
            int cycles;
            if (pc - Esp32c6Map.RomStart < Esp32c6Map.RomEnd - Esp32c6Map.RomStart)
            {
                cycles = _rom.Call(pc, _cpu);
            }
            else
            {
                if (hooks)
                {
                    RunHook((int)pc);
                }

                cycles = _cpu.Step();
            }

            profiler?.Executed((int)pc, cycles, (int)stackPointer);
            AddCycles(cycles);
            if (_cpu.BreakHit)
            {
                Fail(string.Create(CultureInfo.InvariantCulture,
                    $"the program hit a breakpoint (ebreak) at pc 0x{pc:x8}, as a runtime does on a fatal error"));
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
                _deadline = deadline;
            }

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

    /// <summary>Takes the line PLIC_MX and mie let in, when interrupts are on.</summary>
    private void TakeInterrupt()
    {
        if (!_cpu.InterruptsEnabled || _plic.Best(_cpu.Mie) is not { } line)
        {
            return;
        }

        AddCycles(_cpu.TakeVectoredInterrupt(line));
    }

    /// <summary>
    /// wfi. With interrupts off (mstatus.MIE 0), ChipSharp's halt: once UART0 and the USB port have sent what they hold,
    /// the program has finished. With interrupts on, the CPU wakes when a line could be taken, else time passes to the next
    /// event; with none to come, the program has finished too.
    /// </summary>
    private void Sleep(long limit)
    {
        long next;
        if (!_cpu.InterruptsEnabled)
        {
            next = Math.Min(_uart.NextEvent, _usb.NextEvent);
            if (next == long.MaxValue)
            {
                Finish("the program has finished: the CPU waits for an interrupt (wfi) with interrupts off (mstatus.MIE 0)");
                return;
            }
        }
        else if (_plic.Best(_cpu.Mie) is not null)
        {
            _cpu.Waiting = false;
            _checkInterrupts = true;
            return;
        }
        else
        {
            next = NextWakeEvent();
        }

        if (next == long.MaxValue && !(InputsAhead && InputsCouldWake()))
        {
            Finish("the program has finished: the CPU waits for an interrupt (wfi) that nothing can raise any more");
            return;
        }

        var to = Math.Min(Math.Min(limit, StepLimit), next);
        if (to > Ticks)
        {
            Ticks = to;
        }

        if (Ticks >= Math.Min(next, _nextPeripheralEvent))
        {
            AdvancePeripherals();
        }
    }

    /// <summary>What a waiting CPU must not skip: what could wake it, a watchdog, the serial ports sending.</summary>
    private long NextWakeEvent()
    {
        var next = Math.Min(Math.Min(_uart.NextEvent, _usb.NextEvent),
            Math.Min(_mwdt0.NextEvent, Math.Min(_mwdt1.NextEvent, _lpWdt.NextEvent)));
        for (var c = 0; c < 3; c++)
        {
            if (SourceCouldWake(Esp32c6Map.SystimerTarget0Source + c))
            {
                next = Math.Min(next, _systimer.NextEvent(interruptsOnly: true));
            }
        }

        return next;
    }

    private bool InputsCouldWake() =>
        (_gpio.InterruptsOn && SourceCouldWake(Esp32c6Map.GpioSource)) ||
        (_uart.ReceiveInterrupts && SourceCouldWake(Esp32c6Map.Uart0Source)) ||
        (_usb.ReceiveInterrupts && SourceCouldWake(Esp32c6Map.UsbSerialJtagSource));

    private bool SourceCouldWake(int source) => _map[source] is var line and >= 1 and < EspCpuInterrupts.Lines &&
        _plic.CouldWake((int)line, _cpu.Mie);

    private void AdvancePeripherals()
    {
        _uart.Advance();
        _usb.Advance();
        _systimer.Advance();
        _mwdt0.Advance();
        _mwdt1.Advance();
        _lpWdt.Advance();
        Replan();
    }

    /// <summary>The interrupt lines from the sources and the map, and the tick of the next peripheral event.</summary>
    private void Replan()
    {
        _replan = false;
        var lines = 0u;
        var (low, high) = Sources();
        for (var source = 0; source < Esp32c6Map.SourceCount; source++)
        {
            var on = source < 64 ? (low >> source & 1) != 0 : (high >> (source - 64) & 1) != 0;
            if (on && _map[source] is var line and >= 1 and < EspCpuInterrupts.Lines)
            {
                lines |= 1u << (int)line;
            }
        }

        for (var line = 1; line < EspCpuInterrupts.Lines; line++)
        {
            _plic.SetLine(line, (lines & (1u << line)) != 0);
        }

        _nextPeripheralEvent = Math.Min(Math.Min(_uart.NextEvent, _usb.NextEvent), Math.Min(_systimer.NextEvent(),
            Math.Min(_mwdt0.NextEvent, Math.Min(_mwdt1.NextEvent, _lpWdt.NextEvent))));
        _checkInterrupts = true;
    }

    /// <summary>The interrupt sources asserting now: sources 0-63, then 64-76.</summary>
    private (ulong Low, uint High) Sources()
    {
        ulong low = 0;
        void Set(int source, bool on) => low |= on ? 1UL << source : 0;
        Set(Esp32c6Map.LpWdtSource, _lpWdt.InterruptPending);
        for (var n = 0; n < 4; n++)
        {
            Set(Esp32c6Map.FromCpu0Source + n, (_fromCpu[n] & 1) != 0);
        }

        Set(Esp32c6Map.GpioSource, _gpio.InterruptPending);
        Set(Esp32c6Map.GpioNmiSource, _gpio.NmiPending);
        Set(Esp32c6Map.Uart0Source, _uart.InterruptPending);
        Set(Esp32c6Map.UsbSerialJtagSource, _usb.InterruptPending);
        Set(Esp32c6Map.Tg0WdtSource, _mwdt0.InterruptPending);
        Set(Esp32c6Map.Tg1WdtSource, _mwdt1.InterruptPending);
        Set(Esp32c6Map.PcntSource, _pcnt.InterruptPending);
        var systimer = _systimer.Status;
        for (var c = 0; c < 3; c++)
        {
            Set(Esp32c6Map.SystimerTarget0Source + c, (systimer & (1u << c)) != 0);
        }

        return (low, 0);
    }

    private void Load(Esp32c5Segment segment)
    {
        var (address, bytes) = (segment.Address, segment.Bytes);
        var end = (long)address + bytes.Length;
        if (address < 0x10000000)
        {
            return; // a padding segment (esptool's, at address 0)
        }

        if (address >= Esp32c6Map.SramStart && end <= Esp32c6Map.SramEnd)
        {
            bytes.CopyTo(_sram, address - Esp32c6Map.SramStart);
        }
        else if (address >= Esp32c6Map.LpSramStart && end <= Esp32c6Map.LpSramEnd)
        {
            bytes.CopyTo(_lpSram, address - Esp32c6Map.LpSramStart);
        }
        else if (address >= Esp32c6Map.FlashMapStart && end <= Esp32c6Map.FlashMapEnd)
        {
            bytes.CopyTo(_flash, address - Esp32c6Map.FlashMapStart);
        }
        else
        {
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"the image has {bytes.Length} bytes at 0x{address:x8}, which is not memory the ESP32-C6 loads: HP SRAM " +
                $"0x40800000-0x4087ffff, LP SRAM 0x50000000-0x50003fff, flash through the MMU 0x42000000-0x42ffffff"));
        }
    }

    private uint ReadOther(uint address, int size)
    {
        var shift = (int)(address & 3) * 8;
        if (address - Esp32c6Map.PeripheralStart < Esp32c6Map.PeripheralEnd - Esp32c6Map.PeripheralStart)
        {
            return Narrow(ReadPeripheral(address & ~3u), shift, size);
        }

        var lp = address - Esp32c6Map.LpSramStart;
        if ((ulong)lp + (uint)size <= (ulong)LpSramSize)
        {
            return Narrow(ReadBytes(_lpSram, lp, size), 0, size);
        }

        var flash = address - Esp32c6Map.FlashMapStart;
        if ((ulong)flash + (uint)size <= (ulong)_flash.Length)
        {
            return Narrow(ReadBytes(_flash, flash, size), 0, size);
        }

        var sram = address - Esp32c6Map.SramStart;
        if ((ulong)sram + (uint)size <= (ulong)SramSize)
        {
            return Narrow(ReadBytes(_sram, sram, size), 0, size);
        }

        if (address - Esp32c6Map.PlicMx < Esp32c6Map.PlicWindow)
        {
            return Narrow(_plic.Read((address - Esp32c6Map.PlicMx) & ~3u), shift, size);
        }

        if (address - Esp32c6Map.RomStart < Esp32c6Map.RomEnd - Esp32c6Map.RomStart)
        {
            return 0; // the ROM's data: the simulator has no copy of it
        }

        throw new RiscVAccessFault(address);
    }

    private void WriteOther(uint address, int size, uint value)
    {
        var shift = (int)(address & 3) * 8;
        if (address - Esp32c6Map.PeripheralStart < Esp32c6Map.PeripheralEnd - Esp32c6Map.PeripheralStart)
        {
            WritePeripheral(address & ~3u, size == 4 ? value : (value & (size == 1 ? 0xFFu : 0xFFFFu)) << shift);
            return;
        }

        var lp = address - Esp32c6Map.LpSramStart;
        if ((ulong)lp + (uint)size <= (ulong)LpSramSize)
        {
            WriteBytes(_lpSram, lp, size, value);
            return;
        }

        var sram = address - Esp32c6Map.SramStart;
        if ((ulong)sram + (uint)size <= (ulong)SramSize)
        {
            WriteBytes(_sram, sram, size, value);
            return;
        }

        if (address - Esp32c6Map.PlicMx < Esp32c6Map.PlicWindow)
        {
            var register = (address - Esp32c6Map.PlicMx) & ~3u;
            _plic.Write(register, size == 4 ? value : (_plic.Read(register) & ~(Mask(size) << shift)) | ((value & Mask(size)) << shift));
            return;
        }

        throw new RiscVAccessFault(address); // the ROM, the flash's mapping (read-only) and what is not there
    }

    private static uint Mask(int size) => size == 4 ? uint.MaxValue : (1u << (8 * size)) - 1;

    private static uint Narrow(uint word, int shift, int size) => (word >> shift) & Mask(size);

    private static uint ReadBytes(byte[] memory, uint offset, int size)
    {
        uint value = 0;
        for (var b = 0; b < size; b++)
        {
            value |= (uint)memory[offset + b] << (8 * b);
        }

        return value;
    }

    private static void WriteBytes(byte[] memory, uint offset, int size, uint value)
    {
        for (var b = 0; b < size; b++)
        {
            memory[offset + b] = (byte)(value >> (8 * b));
        }
    }

    private uint ReadPeripheral(uint address)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        switch (address)
        {
            case >= Esp32c6Map.Uart0 and < Esp32c6Map.Uart0 + 0x1000:
                if (address == Esp32c6Map.Uart0)
                {
                    _replan = true; // a byte taken from the RX FIFO
                }

                return _uart.Read(address - Esp32c6Map.Uart0);
            case >= Esp32c6Map.I2c0 and < Esp32c6Map.I2c0 + 0x1000:
                return _i2c.Read(address - Esp32c6Map.I2c0);
            case >= Esp32c6Map.Ledc and < Esp32c6Map.Ledc + 0x1000:
                return _ledc.Read(address - Esp32c6Map.Ledc);
            case >= Esp32c6Map.Pcnt and < Esp32c6Map.Pcnt + 0x1000:
                return (_pcr.GetValueOrDefault(PcrPcntConf) & 1) != 0 ? _pcnt.Read(address - Esp32c6Map.Pcnt) : 0;
            case >= Esp32c6Map.Rmt and < Esp32c6Map.Rmt + 0x1000:
                return RmtClocked() ? _rmt.Read(address - Esp32c6Map.Rmt) : 0;
            case >= Esp32c6Map.ApbSaradc and < Esp32c6Map.ApbSaradc + 0x1000:
                return _adc.Read(address - Esp32c6Map.ApbSaradc);
            case >= Esp32c6Map.Spi2 and < Esp32c6Map.Spi2 + 0x1000:
                return _spi.Read(address - Esp32c6Map.Spi2);
            case >= Esp32c6Map.Timg0 and < Esp32c6Map.Timg0 + 0x1000:
                return _mwdt0.Read(address - Esp32c6Map.Timg0);
            case >= Esp32c6Map.Timg1 and < Esp32c6Map.Timg1 + 0x1000:
                return _mwdt1.Read(address - Esp32c6Map.Timg1);
            case >= Esp32c6Map.Systimer and < Esp32c6Map.Systimer + 0x1000:
                return _systimer.Read(address - Esp32c6Map.Systimer);
            case >= Esp32c6Map.UsbSerialJtag and < Esp32c6Map.UsbSerialJtag + 0x1000:
                if (address == Esp32c6Map.UsbSerialJtag)
                {
                    _replan = true;
                }

                return _usb.Read(address - Esp32c6Map.UsbSerialJtag);
            case >= Esp32c6Map.InterruptMatrix and < Esp32c6Map.InterruptMatrix + 0x800:
                return ReadInterruptMatrix(address - Esp32c6Map.InterruptMatrix);
            case >= Esp32c6Map.IoMux and < Esp32c6Map.IoMux + 0x200:
                return _gpio.ReadIoMux(address - Esp32c6Map.IoMux);
            case >= Esp32c6Map.Gpio and < Esp32c6Map.Gpio + 0x800:
                return _gpio.Read(address - Esp32c6Map.Gpio);
            case >= Esp32c6Map.Pcr and < Esp32c6Map.Pcr + 0x1000:
                return _pcr.GetValueOrDefault(address - Esp32c6Map.Pcr);
            case >= Esp32c6Map.LpWdt and < Esp32c6Map.LpWdt + 0x400:
                return _lpWdt.Read(address - Esp32c6Map.LpWdt);
            case >= Esp32c6Map.Intpri + 0x90 and < Esp32c6Map.Intpri + 0xA0:
                return _fromCpu[(address - Esp32c6Map.Intpri - 0x90) / 4];
            default:
                return _registers.GetValueOrDefault(address);
        }
    }

    private void WritePeripheral(uint address, uint value)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        _replan = true;
        switch (address)
        {
            case >= Esp32c6Map.Uart0 and < Esp32c6Map.Uart0 + 0x1000:
                _uart.Write(address - Esp32c6Map.Uart0, value);
                return;
            case >= Esp32c6Map.I2c0 and < Esp32c6Map.I2c0 + 0x1000:
                _i2c.Write(address - Esp32c6Map.I2c0, value);
                return;
            case >= Esp32c6Map.Rmt and < Esp32c6Map.Rmt + 0x1000:
                if (RmtClocked())
                {
                    _rmt.Write(address - Esp32c6Map.Rmt, value);
                }

                return;
            case >= Esp32c6Map.Pcnt and < Esp32c6Map.Pcnt + 0x1000:
                if ((_pcr.GetValueOrDefault(PcrPcntConf) & 1) != 0)
                {
                    _pcnt.Write(address - Esp32c6Map.Pcnt, value);
                }

                return;
            case >= Esp32c6Map.Ledc and < Esp32c6Map.Ledc + 0x1000:
                _ledc.Write(address - Esp32c6Map.Ledc, value);
                return;
            case >= Esp32c6Map.ApbSaradc and < Esp32c6Map.ApbSaradc + 0x1000:
                _adc.Write(address - Esp32c6Map.ApbSaradc, value);
                return;
            case >= Esp32c6Map.Spi2 and < Esp32c6Map.Spi2 + 0x1000:
                _spi.Write(address - Esp32c6Map.Spi2, value);
                return;
            case >= Esp32c6Map.Timg0 and < Esp32c6Map.Timg0 + 0x1000:
                _mwdt0.Write(address - Esp32c6Map.Timg0, value);
                return;
            case >= Esp32c6Map.Timg1 and < Esp32c6Map.Timg1 + 0x1000:
                _mwdt1.Write(address - Esp32c6Map.Timg1, value);
                return;
            case >= Esp32c6Map.Systimer and < Esp32c6Map.Systimer + 0x1000:
                _systimer.Write(address - Esp32c6Map.Systimer, value);
                return;
            case >= Esp32c6Map.UsbSerialJtag and < Esp32c6Map.UsbSerialJtag + 0x1000:
                _usb.Write(address - Esp32c6Map.UsbSerialJtag, value);
                return;
            case >= Esp32c6Map.InterruptMatrix and < Esp32c6Map.InterruptMatrix + 4 * Esp32c6Map.SourceCount:
                _map[(address - Esp32c6Map.InterruptMatrix) / 4] = value & 0x1F;
                return;
            case >= Esp32c6Map.IoMux and < Esp32c6Map.IoMux + 0x200:
                _gpio.WriteIoMux(address - Esp32c6Map.IoMux, value);
                return;
            case >= Esp32c6Map.Gpio and < Esp32c6Map.Gpio + 0x800:
                _gpio.Write(address - Esp32c6Map.Gpio, value);
                return;
            case >= Esp32c6Map.Pcr and < Esp32c6Map.Pcr + 0x1000:
                WritePcr(address - Esp32c6Map.Pcr, value);
                return;
            case >= Esp32c6Map.LpWdt and < Esp32c6Map.LpWdt + 0x400:
                _lpWdt.Write(address - Esp32c6Map.LpWdt, value);
                return;
            case >= Esp32c6Map.Intpri + 0x90 and < Esp32c6Map.Intpri + 0xA0:
                _fromCpu[(address - Esp32c6Map.Intpri - 0x90) / 4] = value & 1;
                return;
            default:
                _registers[address] = value;
                return;
        }
    }

    private uint ReadInterruptMatrix(uint offset)
    {
        if (offset < 4 * Esp32c6Map.SourceCount)
        {
            return _map[offset / 4];
        }

        var (low, high) = Sources();
        return offset switch
        {
            0x134 => (uint)low,
            0x138 => (uint)(low >> 32),
            0x13C => high,
            0x140 => _registers.GetValueOrDefault(Esp32c6Map.InterruptMatrix + offset, 1u),
            0x7FC => 0x0220_3110,
            _ => _registers.GetValueOrDefault(Esp32c6Map.InterruptMatrix + offset),
        };
    }

    private void WritePcr(uint offset, uint value)
    {
        switch (offset)
        {
            case PcrSysclk: // SOC_CLK_SEL; the dividers and CLK_XTAL_FREQ read only here
                _pcr[offset] = (PcrResets[PcrSysclk] & ~0x3_0000u) | (value & 0x3_0000);
                UpdateCpuClock();
                return;
            case PcrCpuFreq:
                _pcr[offset] = value;
                UpdateCpuClock();
                return;
            case PcrLedcConf or PcrLedcSclk:
                _pcr[offset] = value;
                _ledc.ClocksChanged();
                return;
            case PcrRmtConf: // CLK_EN (bit 0), RST_EN (bit 1: the RMT held in reset while set)
                _pcr[offset] = value;
                if ((value & 2) != 0)
                {
                    _rmt.Reset();
                }

                return;
            case PcrPcntConf: // CLK_EN (bit 0), RST_EN (bit 1: the PCNT held in reset while set)
                _pcr[offset] = value;
                if ((value & 2) != 0)
                {
                    _pcnt.Reset();
                }

                return;
            default:
                _pcr[offset] = value;
                return;
        }
    }

    /// <summary>The CPU's clock from SOC_CLK_SEL: XTAL 40 MHz, the SPLL's HP root (160 MHz) over CPU_HS_DIV_NUM + 1, RC_FAST.</summary>
    private void UpdateCpuClock()
    {
        long hertz = ((_pcr[PcrSysclk] >> 16) & 3) switch
        {
            1 => Esp32c6Map.Pll160Hz / (((_pcr.GetValueOrDefault(PcrCpuFreq) >> 8) & 0xFF) + 1),
            2 => Esp32c6Map.RcFastHz,
            _ => Esp32c6Map.XtalHz,
        };
        if (hertz != _cpuHertz)
        {
            _cycleFraction = _cycleFraction * hertz / _cpuHertz;
            _cpuHertz = hertz;
            Print(string.Create(CultureInfo.InvariantCulture, $"CPU clock {hertz / 1e6:0.###} MHz"));
        }
    }
}
