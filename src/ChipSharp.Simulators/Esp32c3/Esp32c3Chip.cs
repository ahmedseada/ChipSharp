using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.RiscV;

namespace ChipSharp.Simulators.Esp32c3;

/// <summary>
/// An ESP32-C3 (Espressif; ESP-IDF v6.1.1's soc/esp32c3 and HAL, its SVD), as the ESP32-C3 SuperMini has it (not yet tried
/// on a real board): the CPU (<see cref="RiscVCpu"/> with <see cref="RiscVCore.Esp32c3"/>: RV32IMC, Zicsr, Zifencei, no A;
/// the C6's trap model, mtvec vectored, without mie), its interrupt lines' controller INTC (<see cref="EspCpuInterrupts"/>,
/// the C6's PLIC_MX's registers, at 0x104 in the interrupt matrix), its memories and the peripherals a runtime needs, at
/// the addresses of <see cref="Esp32c3Map"/>: SRAM1's 384 KB on the instruction bus at 0x4038_0000 and on the data bus at
/// 0x3FC8_0000 (the same bytes), the RTC memory's 8 KB at 0x5000_0000, the flash through the MMU at 0x3C00_0000 (data) and
/// 0x4200_0000 (instructions; what an image puts there, read-only), the ROM's functions at 0x4000_0000
/// (<see cref="Esp32c5Rom"/> with the C3's addresses: a few, done in C#; ROM data reads 0). Its peripherals are two
/// chips': the S3's generation with the C3's numbers, UART0 (<see cref="EspUart"/>, its clock its own CLK_CONF: 1 APB,
/// 2 RC_FAST, 3 XTAL; CONF1 and MEM_CONF the C3's: <see cref="EspUart.C3"/>), I2C0 and GP-SPI2 (their clocks their own
/// CLK_CONF and CLK_GATE), the LEDC (6 channels, its CONF at 0xD0, its fades in CONF1; <see cref="LedcLayout.Esp32c3"/>),
/// the RMT's 2 TX channels (<see cref="EspRmt2"/>, <see cref="EspRmt2Layout.Esp32c3"/>: its clock RMT_SYS_CONF's, 1 APB,
/// 2 RC_FAST, 3 XTAL; what it does not model stops the run),
/// the RTC watchdog and the super watchdog in RTC_CNTL
/// (<see cref="EspRtcWatchdog"/>, WDTCONFIG0 at 0x90), SYSTEM's peripheral clocks and resets (PERIP_CLK_EN0/1,
/// PERIP_RST_EN0/1: a peripheral whose clock bit is clear reads 0 and takes no write; a reset bit written resets it), its
/// software interrupts (CPU_INTR_FROM_CPU_0-3, sources 50-53) and the CPU's clock (SYSCLK_CONF's SOC_CLK_SEL: XTAL 40 MHz
/// over PRE_DIV_CNT + 1, the PLL's 80 or 160 MHz by CPU_PER_CONF's CPUPERIOD_SEL, RC_FAST; printed as "CPU clock 40 MHz"
/// when it changes); and the C5's and C6's generation, SYSTIMER, the USB Serial/JTAG controller, the timer groups'
/// watchdogs (with WDT_CONF_UPDATE_EN) and the SAR ADC1 (one-shot through APB_SARADC, the C6's offsets; channel n on
/// GPIOn, GPIO0-GPIO4). The GPIO block has the C6's register layout with 22 pins (<see cref="EspGpioLayout.Esp32c3"/>: an
/// 8-bit OUT_SEL whose simple output is 128, IN_SEL's matrix bit 6), the LEDC's signals 45-50, the RMT's 51 and 52 (a
/// level, not measured as PWM), UART0's TX 6, the I2C lines
/// (53, 54: open-drain) and SPI's clock (63) and MOSI (65) on the pins through the matrix; the interrupt matrix (62
/// sources; a source's map register at 4 × the source holds its CPU line, 1-31, or 0; INTR_STATUS_0 and _1 at 0xF8 the
/// sources asserting). The other registers of the peripheral space (0x6000_0000-0x600F_FFFF) only keep what is written. An
/// access of any other address is a bus error: the access-fault exception; so is a fetch from the data bus's addresses,
/// and a load or store of less than a word through the instruction bus's (the byte-accessible memory is the data bus's:
/// soc.h SOC_BYTE_ACCESSIBLE_LOW). A byte or halfword access of a peripheral register reads, or writes, the whole word.
/// <para>
/// Loading (<see cref="Esp32c5Image"/>, chip ID 5): an ELF file or an ESP image; the CPU starts at its entry point, as the
/// ROM's loader leaves it: in machine mode, interrupts off, no line enabled in INTC (the ROM clears CPU_INT_ENABLE), sp at
/// the ROM's stack (0x3FCD_E710), the CPU on XTAL's 40 MHz, MWDT0 and RWDT in flash boot mode and the super watchdog running
/// (the program must turn them off, as its start-up does), UART0 at 115200 baud.
/// </para>
/// <para>
/// Interrupts: a source routed to a line raises it; INTC lets the line in when it is enabled there and its priority (1 or
/// more) is at least the threshold, with no mask of the core's (the C3 has no mie: <see cref="RiscVCore.HasMie"/>); with
/// mstatus.MIE on the core takes the highest priority line: mepc, mcause 0x80000000 | line, and the vector table's entry
/// at mtvec's base + 4 × line. Time: the CPU's cycles at its clock; a peripheral access 3 cycles more. The run stops as a
/// failure at ebreak, at an exception without a trap handler (an illegal instruction among them: an A instruction, or a
/// csr of mie), at a call of a ROM function the simulator does not have, at a watchdog's reset. It has finished when the
/// CPU waits for an interrupt (wfi) with interrupts off, once UART0 and the USB port have sent what they hold; or with
/// interrupts on, when no interrupt can come (none could be taken, and none will be, from a timer, a byte being sent, a
/// watchdog, or an input to come).
/// </para>
/// </summary>
public sealed class Esp32c3Chip : SimulatedChip, IRiscVBus, IEspRomChip
{
    private const uint SramSize = Esp32c3Map.IramEnd - Esp32c3Map.IramStart;
    private const uint RtcSize = Esp32c3Map.RtcEnd - Esp32c3Map.RtcStart;
    private const int PeripheralCycles = 3;

    // SYSTEM's registers (its SVD) and their bits for the peripherals modelled (PERIP_CLK_EN0 and PERIP_RST_EN0 alike)
    private const uint SysPerConf = 0x08, SysClkEn0 = 0x10, SysClkEn1 = 0x14, SysRstEn0 = 0x18, SysRstEn1 = 0x1C,
        SysFromCpu0 = 0x28, SysSysclk = 0x58;
    private const uint Uart0Bit = 1 << 2, Spi2Bit = 1 << 6, I2c0Bit = 1 << 7, RmtBit = 1 << 9, LedcBit = 1 << 11,
        ApbSaradcBit = 1 << 28;

    // LEDC_CONF (APB_CLK_SEL: 1 APB, 2 RC_FAST, 3 XTAL)
    private const uint LedcConf = 0xD0;

    // RTC_CNTL's WDTCONFIG0 (the S3's registers 8 bytes lower)
    private const uint RtcWdtConfig0 = 0x90;

    // The GPIO matrix's signals (soc/esp32c3 gpio_sig_map.h)
    private const int LedcSignal0 = 45, RmtSignal0 = 51, Uart0TxSignal = 6, I2cSclSignal = 53, I2cSdaSignal = 54, SpiClockSignal = 63,
        SpiMisoSignal = 64, SpiMosiSignal = 65;

    private readonly RiscVCpu _cpu;
    private readonly Esp32c5Rom _rom;
    private readonly byte[] _sram = new byte[SramSize];
    private readonly byte[] _rtc = new byte[RtcSize];
    private readonly byte[] _drom;
    private readonly byte[] _irom;
    private readonly EspCpuInterrupts _intc = new();
    private readonly Esp32c5Systimer _systimer;
    private readonly EspUart _uart;
    private readonly Esp32c5UsbSerialJtag _usb;
    private readonly EspGpio _gpio;
    private readonly Esp32c5I2c _i2c;
    private readonly Esp32c5Spi _spi;
    private readonly Esp32c5Adc _adc;
    private readonly Esp32c5Ledc _ledc;
    private readonly EspRmt2 _rmt;
    private readonly AnalogInputs _analog = new(AdcPins, 3.3, 4096);
    private readonly Esp32c5Mwdt _mwdt0;
    private readonly Esp32c5Mwdt _mwdt1;
    private readonly EspRtcWatchdog _rtcWdt;
    private readonly uint[] _map = new uint[Esp32c3Map.SourceCount];
    private readonly uint[] _fromCpu = new uint[4];
    private readonly Dictionary<uint, uint> _registers = [];
    private readonly int _imageBytes;
    private uint _clock0 = 0xF9C1_E06F, _clock1 = 0x200, _reset0, _reset1 = 0x1FE, _sysclk = 0x1, _perConf = 0xC;
    private long _cpuHertz = Esp32c3Map.XtalHz;
    private long _cycleFraction;
    private long _nextPeripheralEvent = long.MaxValue;
    private long _deadline = long.MaxValue;
    private bool _replan = true;
    private bool _checkInterrupts = true;

    /// <summary>ADC1's channels' pins: channel n is GPIOn (soc/esp32c3 adc_channel.h).</summary>
    public static IReadOnlyList<string> AdcPins { get; } = ["GPIO0", "GPIO1", "GPIO2", "GPIO3", "GPIO4"];

    /// <summary>An ESP32-C3 with <paramref name="image"/> loaded, as the ROM leaves it.</summary>
    public Esp32c3Chip(Esp32c5Image image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
        _drom = new byte[MappedBytes(image, Esp32c3Map.DromStart, Esp32c3Map.DromEnd)];
        _irom = new byte[MappedBytes(image, Esp32c3Map.IromStart, Esp32c3Map.IromEnd)];
        foreach (var segment in image.Segments)
        {
            Load(segment);
            _imageBytes += segment.Bytes.Length;
        }

        _cpu = new RiscVCpu(this, RiscVCore.Esp32c3)
        {
            Pc = image.Entry,
            InterruptStateChanged = () => _checkInterrupts = true,
            PendingLines = () => _intc.Pending,
        };
        _cpu.X[2] = Esp32c3Map.RomStack;
        _intc.Changed = () => _checkInterrupts = true;
        _rom = new Esp32c5Rom(this, Esp32c5Rom.Esp32c3Functions);
        // the flash as esptool leaves it, the image at the ROM's boot offset (0x0u) or an app's 0x10000, and the ROM's
        // flash data (rom_spiflash_legacy_data at 0x3FCDFFF0u, esp_rom/esp32c3/ld/esp32c3.rom.ld): what the storage
        // area's runtime reads (espressif_storage.c)
        _rom.PlaceImage(image.EspBytes, 0x0u, 0x3FCDFFF0u, image.IsApp);
        _systimer = new Esp32c5Systimer(this, 0x0200_6171);
        _gpio = new EspGpio(this, EspGpioLayout.Esp32c3) { Changed = () => _replan = true };
        _uart = new EspUart(this, "UART0", true, ApbHertz) { Changed = () => _replan = true, C3 = true };
        _usb = new Esp32c5UsbSerialJtag(this, () => true, 0x0200_7300) { Changed = () => _replan = true };
        _i2c = new Esp32c5I2c(this, new I2cBus("I2C0", Print), I2cSourceHertz);
        _spi = new Esp32c5Spi(this, new SpiBus("SPI0", Print), SpiSourceHertz, () => _gpio.InputPin(SpiMisoSignal) >= 0);
        _adc = new Esp32c5Adc(this, _analog, AdcPins);
        _ledc = new Esp32c5Ledc(this, LedcLayout.Esp32c3)
        {
            ClocksOn = () => (_clock0 & LedcBit) != 0,
            Changed = _ => _gpio.SignalChanged(),
        };
        _ledc.SourceHertz = () => (_ledc.Register(LedcConf) & 3) switch
        {
            1 => ApbHertz(),
            2 => Esp32c3Map.RcFastHz,
            3 => Esp32c3Map.XtalHz,
            _ => 0,
        };
        _rmt = new EspRmt2(this, EspRmt2Layout.Esp32c3)
        {
            Changed = _ => _gpio.SignalChanged(),
            Unmodeled = Fail,
            ApbHertz = () => ApbHertz(),
            SclkHertz = sysConf => EspRmt2.SysConfSclk(sysConf, source => source switch
            {
                1 => ApbHertz(),
                2 => Esp32c3Map.RcFastHz,
                3 => Esp32c3Map.XtalHz,
                _ => 0,
            }),
        };
        _gpio.Peripheral = PeripheralOnPin;
        // the timer groups' watchdogs count APB (WDTCONFIG0's WDT_USE_XTAL picks the crystal instead: 40 MHz either way
        // while the CPU runs on the crystal); their clock is always on (no PCR's TGn_WDT_CLK_EN on the C3)
        _mwdt0 = new Esp32c5Mwdt(this, 0, () => 1u << 22, Fail, _ => ApbHertz());
        _mwdt1 = new Esp32c5Mwdt(this, 1, () => 1u << 22, Fail, _ => ApbHertz());
        _rtcWdt = new EspRtcWatchdog(this, true, Fail, RtcWdtConfig0);
    }

    /// <summary>Loads an ELF file or an ESP image of the ESP32-C3 (chip ID 5) into a new ESP32-C3.</summary>
    public static Esp32c3Chip Load(string path) => new(Esp32c5Image.Load(path, EspChipId, "ESP32-C3"));

    /// <summary>The ESP image's chip ID for the ESP32-C3 (esptool's IMAGE_CHIP_ID).</summary>
    public const int EspChipId = 5;

    public override string Name => "ESP32-C3";

    /// <summary>The image loaded: its segments, entry point and symbols.</summary>
    public Esp32c5Image Image { get; }

    /// <summary>The CPU: its registers and CSRs.</summary>
    public RiscVCpu Cpu => _cpu;

    /// <summary>INTC, the CPU's interrupt lines' controller.</summary>
    public EspCpuInterrupts Intc => _intc;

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

    /// <summary>SRAM1, from 0x3FC8_0000 on the data bus (0x4038_0000 on the instruction bus).</summary>
    public override byte[] Ram => _sram;

    public override int ProgramCounter => (int)_cpu.Pc;

    /// <summary>The CPU's clock, in hertz.</summary>
    public long CpuHertz => _cpuHertz;

    /// <summary>APB's clock: the CPU's on the crystal (or RC_FAST), 80 MHz on the PLL.</summary>
    public long ApbHertz() => ((_sysclk >> 10) & 3) == 1 ? Esp32c3Map.Pll80Hz : _cpuHertz;

    long IEspRomChip.UartIdleTick => _uart.IdleTick;

    long IEspRomChip.TicksToDeadline => Math.Max(1, Math.Min(_deadline, StepLimit) - Ticks);

    void IEspRomChip.RomPutChar(byte value)
    {
        _uart.Put(value);
        _replan = true;
    }

    /// <summary>The pin GPIOn.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n < Esp32c3Map.GpioCount)
        {
            return (_gpio.Ports[n / 8], n % 8);
        }

        return null;
    }

    private static long MappedBytes(Esp32c5Image image, uint start, uint end) => Math.Min(
        image.Segments.Where(s => s.Address >= start && s.Address < end).Select(s => (long)s.Address + s.Bytes.Length - start)
            .DefaultIfEmpty(0).Max(), end - start);

    /// <summary>I2C0's clock from its CLK_CONF: SCLK_SEL (bit 20) XTAL or RC_FAST, over SCLK_DIV_NUM (bits 0-7) + 1.</summary>
    private static double I2cSourceHertz(uint configuration) =>
        (double)((configuration & (1u << 20)) != 0 ? Esp32c3Map.RcFastHz : Esp32c3Map.XtalHz) / ((configuration & 0xFF) + 1);

    /// <summary>GP-SPI2's clock from its CLK_GATE: MST_CLK_SEL (bit 2) the PLL's 80 MHz, else XTAL.</summary>
    private static double SpiSourceHertz(uint gate) => (gate & 4) != 0 ? Esp32c3Map.Pll80Hz : Esp32c3Map.XtalHz;

    /// <summary>
    /// What a peripheral does with a pin it has: through the GPIO matrix (function 1, the GPIO) an LEDC channel's PWM
    /// (signals 45-50), an RMT TX channel's level (51, 52), UART0's TX (6, idle high), the I2C lines (53, 54: open-drain, let go), SPI's clock (63, at its idle
    /// level) and MOSI (65, low between transfers); U0TXD, IO MUX function 0 of GPIO21, idle high. Null for any other.
    /// </summary>
    private EspDrive? PeripheralOnPin(int pin, uint function, uint signal)
    {
        if (function != 1)
        {
            return function == 0 && pin == 21 ? new EspDrive(true) : null;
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
        var offset = address - Esp32c3Map.DramStart;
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
        var offset = address - Esp32c3Map.DramStart;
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

    /// <summary>An instruction: from SRAM1 through the instruction bus, the RTC memory, or the flash's instruction range.</summary>
    public uint Fetch(uint address)
    {
        var offset = address - Esp32c3Map.IramStart;
        if (offset < SramSize - 3)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(_sram.AsSpan((int)offset));
        }

        if (offset < SramSize)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(_sram.AsSpan((int)offset));
        }

        var flash = address - Esp32c3Map.IromStart;
        if (flash + 2 <= _irom.Length)
        {
            return flash + 4 <= _irom.Length
                ? BinaryPrimitives.ReadUInt32LittleEndian(_irom.AsSpan((int)flash))
                : BinaryPrimitives.ReadUInt16LittleEndian(_irom.AsSpan((int)flash));
        }

        var rtc = address - Esp32c3Map.RtcStart;
        if (rtc + 2 <= RtcSize)
        {
            return rtc + 4 <= RtcSize
                ? BinaryPrimitives.ReadUInt32LittleEndian(_rtc.AsSpan((int)rtc))
                : BinaryPrimitives.ReadUInt16LittleEndian(_rtc.AsSpan((int)rtc));
        }

        throw new RiscVAccessFault(address); // the data bus's addresses among them: not executable
    }

    public int AccessCycles(uint address) => address - Esp32c3Map.PeripheralStart < Esp32c3Map.PeripheralEnd - Esp32c3Map.PeripheralStart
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
            if (pc - Esp32c3Map.RomStart < Esp32c3Map.RomEnd - Esp32c3Map.RomStart)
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

    /// <summary>Takes the line INTC lets in, when interrupts are on: no mask of the core's (the C3 has no mie).</summary>
    private void TakeInterrupt()
    {
        if (!_cpu.InterruptsEnabled || _intc.Best(uint.MaxValue) is not { } line)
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
        else if (_intc.Best(uint.MaxValue) is not null)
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
            Math.Min(_mwdt0.NextEvent, Math.Min(_mwdt1.NextEvent, _rtcWdt.NextEvent)));
        for (var c = 0; c < 3; c++)
        {
            if (SourceCouldWake(Esp32c3Map.SystimerTarget0Source + c))
            {
                next = Math.Min(next, _systimer.NextEvent(interruptsOnly: true));
            }
        }

        return next;
    }

    private bool InputsCouldWake() =>
        (_gpio.InterruptsOn && SourceCouldWake(Esp32c3Map.GpioSource)) ||
        (_uart.ReceiveInterrupts && SourceCouldWake(Esp32c3Map.Uart0Source)) ||
        (_usb.ReceiveInterrupts && SourceCouldWake(Esp32c3Map.UsbSerialJtagSource));

    private bool SourceCouldWake(int source) => _map[source] is var line and >= 1 and < EspCpuInterrupts.Lines &&
        _intc.CouldWake((int)line, uint.MaxValue);

    private void AdvancePeripherals()
    {
        _uart.Advance();
        _usb.Advance();
        _systimer.Advance();
        _mwdt0.Advance();
        _mwdt1.Advance();
        _rtcWdt.Advance();
        Replan();
    }

    /// <summary>The interrupt lines from the sources and the map, and the tick of the next peripheral event.</summary>
    private void Replan()
    {
        _replan = false;
        var lines = 0u;
        var sources = Sources();
        for (var source = 0; source < Esp32c3Map.SourceCount; source++)
        {
            if ((sources >> source & 1) != 0 && _map[source] is var line and >= 1 and < EspCpuInterrupts.Lines)
            {
                lines |= 1u << (int)line;
            }
        }

        for (var line = 1; line < EspCpuInterrupts.Lines; line++)
        {
            _intc.SetLine(line, (lines & (1u << line)) != 0);
        }

        _nextPeripheralEvent = Math.Min(Math.Min(_uart.NextEvent, _usb.NextEvent), Math.Min(_systimer.NextEvent(),
            Math.Min(_mwdt0.NextEvent, Math.Min(_mwdt1.NextEvent, _rtcWdt.NextEvent))));
        _checkInterrupts = true;
    }

    /// <summary>The interrupt sources asserting now, a bit each (sources 0-61).</summary>
    private ulong Sources()
    {
        ulong sources = 0;
        void Set(int source, bool on) => sources |= on ? 1UL << source : 0;
        for (var n = 0; n < 4; n++)
        {
            Set(Esp32c3Map.FromCpu0Source + n, (_fromCpu[n] & 1) != 0);
        }

        Set(Esp32c3Map.GpioSource, _gpio.InterruptPending);
        Set(Esp32c3Map.GpioNmiSource, _gpio.NmiPending);
        Set(Esp32c3Map.Uart0Source, _uart.InterruptPending);
        Set(Esp32c3Map.UsbSerialJtagSource, _usb.InterruptPending);
        Set(Esp32c3Map.RtcCoreSource, _rtcWdt.InterruptRaised);
        Set(Esp32c3Map.Tg0WdtSource, _mwdt0.InterruptPending);
        Set(Esp32c3Map.Tg1WdtSource, _mwdt1.InterruptPending);
        var systimer = _systimer.Status;
        for (var c = 0; c < 3; c++)
        {
            Set(Esp32c3Map.SystimerTarget0Source + c, (systimer & (1u << c)) != 0);
        }

        return sources;
    }

    private void Load(Esp32c5Segment segment)
    {
        var (address, bytes) = (segment.Address, segment.Bytes);
        var end = (long)address + bytes.Length;
        if (address < 0x10000000)
        {
            return; // a padding segment (esptool's, at address 0)
        }

        if (address >= Esp32c3Map.IramStart && end <= Esp32c3Map.IramEnd)
        {
            bytes.CopyTo(_sram, address - Esp32c3Map.IramStart);
        }
        else if (address >= Esp32c3Map.DramStart && end <= Esp32c3Map.DramEnd)
        {
            bytes.CopyTo(_sram, address - Esp32c3Map.DramStart);
        }
        else if (address >= Esp32c3Map.RtcStart && end <= Esp32c3Map.RtcEnd)
        {
            bytes.CopyTo(_rtc, address - Esp32c3Map.RtcStart);
        }
        else if (address >= Esp32c3Map.DromStart && end <= Esp32c3Map.DromEnd)
        {
            bytes.CopyTo(_drom, address - Esp32c3Map.DromStart);
        }
        else if (address >= Esp32c3Map.IromStart && end <= Esp32c3Map.IromEnd)
        {
            bytes.CopyTo(_irom, address - Esp32c3Map.IromStart);
        }
        else
        {
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"the image has {bytes.Length} bytes at 0x{address:x8}, which is not memory the ESP32-C3 loads: SRAM1 " +
                $"0x40380000-0x403dffff (instructions) and 0x3fc80000-0x3fcdffff (data), the RTC memory 0x50000000-0x50001fff, " +
                $"flash through the MMU 0x3c000000-0x3c7fffff and 0x42000000-0x427fffff"));
        }
    }

    private uint ReadOther(uint address, int size)
    {
        var shift = (int)(address & 3) * 8;
        if (address - Esp32c3Map.PeripheralStart < Esp32c3Map.PeripheralEnd - Esp32c3Map.PeripheralStart)
        {
            return Narrow(ReadPeripheral(address & ~3u), shift, size);
        }

        var sram = address - Esp32c3Map.DramStart;
        if ((ulong)sram + (uint)size <= (ulong)SramSize)
        {
            return Narrow(ReadBytes(_sram, sram, size), 0, size);
        }

        var iram = address - Esp32c3Map.IramStart;
        if ((ulong)iram + (uint)size <= (ulong)SramSize)
        {
            return size == 4 ? ReadBytes(_sram, iram, 4) : throw ByteThroughInstructionBus(address, size);
        }

        var rtc = address - Esp32c3Map.RtcStart;
        if ((ulong)rtc + (uint)size <= (ulong)RtcSize)
        {
            return Narrow(ReadBytes(_rtc, rtc, size), 0, size);
        }

        var drom = address - Esp32c3Map.DromStart;
        if ((ulong)drom + (uint)size <= (ulong)_drom.Length)
        {
            return Narrow(ReadBytes(_drom, drom, size), 0, size);
        }

        var irom = address - Esp32c3Map.IromStart;
        if ((ulong)irom + (uint)size <= (ulong)_irom.Length)
        {
            return Narrow(ReadBytes(_irom, irom, size), 0, size);
        }

        if (address - Esp32c3Map.RomStart < Esp32c3Map.RomEnd - Esp32c3Map.RomStart)
        {
            return 0; // the ROM's data: the simulator has no copy of it
        }

        throw new RiscVAccessFault(address);
    }

    private void WriteOther(uint address, int size, uint value)
    {
        var shift = (int)(address & 3) * 8;
        if (address - Esp32c3Map.PeripheralStart < Esp32c3Map.PeripheralEnd - Esp32c3Map.PeripheralStart)
        {
            WritePeripheral(address & ~3u, size == 4 ? value : (value & (size == 1 ? 0xFFu : 0xFFFFu)) << shift);
            return;
        }

        var sram = address - Esp32c3Map.DramStart;
        if ((ulong)sram + (uint)size <= (ulong)SramSize)
        {
            WriteBytes(_sram, sram, size, value);
            return;
        }

        var iram = address - Esp32c3Map.IramStart;
        if ((ulong)iram + (uint)size <= (ulong)SramSize)
        {
            if (size != 4)
            {
                throw ByteThroughInstructionBus(address, size);
            }

            WriteBytes(_sram, iram, 4, value);
            return;
        }

        var rtc = address - Esp32c3Map.RtcStart;
        if ((ulong)rtc + (uint)size <= (ulong)RtcSize)
        {
            WriteBytes(_rtc, rtc, size, value);
            return;
        }

        throw new RiscVAccessFault(address); // the ROM, the flash's mapping (read-only) and what is not there
    }

    /// <summary>
    /// A load or store of less than a word through the instruction bus's addresses: the C3's byte-accessible memory is the
    /// data bus's (soc.h SOC_BYTE_ACCESSIBLE_LOW 0x3FC80000), so a runtime keeps its constants and variables there.
    /// </summary>
    private static RiscVAccessFault ByteThroughInstructionBus(uint address, int size) => new(address);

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

    private static bool In(uint address, uint start, uint length, out uint offset)
    {
        offset = address - start;
        return offset < length;
    }

    private uint ReadPeripheral(uint address)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        if (In(address, Esp32c3Map.Uart0, 0x1000, out var offset))
        {
            if (offset == 0)
            {
                _replan = true; // a byte taken from the RX FIFO
            }

            return (_clock0 & Uart0Bit) != 0 ? _uart.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.I2c0, 0x1000, out offset))
        {
            return (_clock0 & I2c0Bit) != 0 ? _i2c.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.Ledc, 0x1000, out offset))
        {
            return (_clock0 & LedcBit) != 0 ? _ledc.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.Rmt, 0x1000, out offset))
        {
            return (_clock0 & RmtBit) != 0 ? _rmt.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.Spi2, 0x1000, out offset))
        {
            return (_clock0 & Spi2Bit) != 0 ? _spi.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.ApbSaradc, 0x1000, out offset))
        {
            return (_clock0 & ApbSaradcBit) != 0 ? _adc.Read(offset) : 0;
        }

        if (In(address, Esp32c3Map.Timg0, 0x1000, out offset))
        {
            return _mwdt0.Read(offset);
        }

        if (In(address, Esp32c3Map.Timg1, 0x1000, out offset))
        {
            return _mwdt1.Read(offset);
        }

        if (In(address, Esp32c3Map.Systimer, 0x1000, out offset))
        {
            return _systimer.Read(offset);
        }

        if (In(address, Esp32c3Map.UsbSerialJtag, 0x1000, out offset))
        {
            if (offset == 0)
            {
                _replan = true;
            }

            return _usb.Read(offset);
        }

        if (In(address, Esp32c3Map.InterruptMatrix, 0x800, out offset))
        {
            return ReadInterruptMatrix(offset);
        }

        if (In(address, Esp32c3Map.IoMux, 0x100, out offset))
        {
            return _gpio.ReadIoMux(offset);
        }

        if (In(address, Esp32c3Map.Gpio, 0x800, out offset))
        {
            return _gpio.Read(offset);
        }

        if (In(address, Esp32c3Map.RtcCntl, 0x200, out offset) && _rtcWdt.Owns(offset))
        {
            return _rtcWdt.Read(offset);
        }

        if (In(address, Esp32c3Map.System, 0x1000, out offset))
        {
            return offset switch
            {
                SysPerConf => _perConf,
                SysClkEn0 => _clock0,
                SysClkEn1 => _clock1,
                SysRstEn0 => _reset0,
                SysRstEn1 => _reset1,
                >= SysFromCpu0 and < SysFromCpu0 + 16 => _fromCpu[(offset - SysFromCpu0) / 4],
                SysSysclk => _sysclk | (40u << 12), // CLK_XTAL_FREQ: 40 (MHz)
                _ => _registers.GetValueOrDefault(address),
            };
        }

        return _registers.GetValueOrDefault(address);
    }

    private void WritePeripheral(uint address, uint value)
    {
        if (Ticks >= _nextPeripheralEvent)
        {
            AdvancePeripherals();
        }

        _replan = true;
        if (In(address, Esp32c3Map.Uart0, 0x1000, out var offset))
        {
            if ((_clock0 & Uart0Bit) != 0)
            {
                _uart.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.I2c0, 0x1000, out offset))
        {
            if ((_clock0 & I2c0Bit) != 0)
            {
                _i2c.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.Ledc, 0x1000, out offset))
        {
            if ((_clock0 & LedcBit) != 0)
            {
                _ledc.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.Rmt, 0x1000, out offset))
        {
            if ((_clock0 & RmtBit) != 0)
            {
                _rmt.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.Spi2, 0x1000, out offset))
        {
            if ((_clock0 & Spi2Bit) != 0)
            {
                _spi.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.ApbSaradc, 0x1000, out offset))
        {
            if ((_clock0 & ApbSaradcBit) != 0)
            {
                _adc.Write(offset, value);
            }

            return;
        }

        if (In(address, Esp32c3Map.Timg0, 0x1000, out offset))
        {
            _mwdt0.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.Timg1, 0x1000, out offset))
        {
            _mwdt1.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.Systimer, 0x1000, out offset))
        {
            _systimer.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.UsbSerialJtag, 0x1000, out offset))
        {
            _usb.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.InterruptMatrix, 0x800, out offset))
        {
            WriteInterruptMatrix(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.IoMux, 0x100, out offset))
        {
            _gpio.WriteIoMux(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.Gpio, 0x800, out offset))
        {
            _gpio.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.RtcCntl, 0x200, out offset) && _rtcWdt.Owns(offset))
        {
            _rtcWdt.Write(offset, value);
            return;
        }

        if (In(address, Esp32c3Map.System, 0x1000, out offset))
        {
            WriteSystem(address, offset, value);
            return;
        }

        _registers[address] = value;
    }

    private uint ReadInterruptMatrix(uint offset)
    {
        if (offset < 4 * Esp32c3Map.SourceCount)
        {
            return _map[offset / 4];
        }

        if (offset >= Esp32c3Map.IntcOffset && offset < Esp32c3Map.IntcOffset + EspCpuInterrupts.ThresholdOffset + 4)
        {
            return _intc.Read(offset - Esp32c3Map.IntcOffset);
        }

        var sources = Sources();
        return offset switch
        {
            0xF8 => (uint)sources,
            0xFC => (uint)(sources >> 32),
            0x100 => _registers.GetValueOrDefault(Esp32c3Map.InterruptMatrix + offset, 1u),
            0x7FC => 0x0200_7210,
            _ => _registers.GetValueOrDefault(Esp32c3Map.InterruptMatrix + offset),
        };
    }

    private void WriteInterruptMatrix(uint offset, uint value)
    {
        if (offset < 4 * Esp32c3Map.SourceCount)
        {
            _map[offset / 4] = value & 0x1F;
        }
        else if (offset >= Esp32c3Map.IntcOffset && offset < Esp32c3Map.IntcOffset + EspCpuInterrupts.ThresholdOffset + 4)
        {
            _intc.Write(offset - Esp32c3Map.IntcOffset, value);
        }
        else if (offset is not (0xF8 or 0xFC))
        {
            _registers[Esp32c3Map.InterruptMatrix + offset] = value;
        }
    }

    private void WriteSystem(uint address, uint offset, uint value)
    {
        switch (offset)
        {
            case SysClkEn0:
                _clock0 = value;
                _ledc.ClocksChanged();
                _gpio.SignalChanged();
                return;
            case SysClkEn1:
                _clock1 = value;
                return;
            case SysRstEn0:
                _reset0 = value;
                Reset(value);
                return;
            case SysRstEn1:
                _reset1 = value;
                return;
            case >= SysFromCpu0 and < SysFromCpu0 + 16:
                _fromCpu[(offset - SysFromCpu0) / 4] = value & 1;
                return;
            case SysSysclk: // PRE_DIV_CNT and SOC_CLK_SEL; CLK_XTAL_FREQ and CLK_DIV_EN read only
                _sysclk = value & 0xFFF;
                UpdateCpuClock();
                return;
            case SysPerConf:
                _perConf = value;
                UpdateCpuClock();
                return;
            default:
                _registers[address] = value;
                return;
        }
    }

    /// <summary>PERIP_RST_EN0 written: each modelled peripheral whose bit is set is reset.</summary>
    private void Reset(uint bits)
    {
        if ((bits & Uart0Bit) != 0)
        {
            _uart.Reset();
        }

        if ((bits & LedcBit) != 0)
        {
            _ledc.Reset();
        }

        if ((bits & RmtBit) != 0)
        {
            _rmt.Reset();
        }

        if ((bits & I2c0Bit) != 0)
        {
            _i2c.Reset();
        }

        if ((bits & Spi2Bit) != 0)
        {
            _spi.Reset();
        }

        _gpio.SignalChanged();
    }

    /// <summary>
    /// The CPU's clock from SYSCLK_CONF's SOC_CLK_SEL: XTAL 40 MHz over PRE_DIV_CNT + 1, the PLL's 80 or 160 MHz by
    /// CPU_PER_CONF's CPUPERIOD_SEL (0, 1), RC_FAST.
    /// </summary>
    private void UpdateCpuClock()
    {
        long hertz = ((_sysclk >> 10) & 3) switch
        {
            1 => (_perConf & 3) == 1 ? Esp32c3Map.Pll160Hz : Esp32c3Map.Pll80Hz,
            2 => Esp32c3Map.RcFastHz,
            _ => Esp32c3Map.XtalHz / ((_sysclk & 0x3FF) + 1),
        };
        if (hertz != _cpuHertz)
        {
            _cycleFraction = _cycleFraction * hertz / _cpuHertz;
            _cpuHertz = hertz;
            _uart.ClockChanged();
            Print(string.Create(CultureInfo.InvariantCulture, $"CPU clock {hertz / 1e6:0.###} MHz"));
        }
    }
}
