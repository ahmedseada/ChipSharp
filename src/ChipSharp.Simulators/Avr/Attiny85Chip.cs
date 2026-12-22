using System.Globalization;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATtiny85 as tools/avr-sim/attiny85.mjs runs it on avr8js (ChipSharp's own code, ported to C#): the chip on its own
/// at 8 MHz (targets/chip/attiny85.json) or the Digispark at 16.5 MHz (targets/board/digispark.json), modelled from its
/// datasheet (ATtiny25/45/85, Atmel-2586Q) on avr8js's CPU and peripherals:
/// <list type="bullet">
/// <item>8 KB of flash (the program counter wraps round its 4K words, as the chip's RJMP and RCALL count on), 512 bytes of
/// SRAM (data addresses 0x60-0x25f), 512 bytes of EEPROM (EE_RDY: vector 6), kept in --eeprom-file;</item>
/// <item>the avr25 core: an instruction the ATtiny85 lacks (MUL, MULS, MULSU, FMUL*, JMP, CALL, ELPM, EIJMP, EICALL), which
/// avr8js would run all the same, stops the run as an error (exit code 3);</item>
/// <item>port B, PB0-PB5 (the Digispark's P0-P5), avr8js's port with no interrupts of its own: INT0 on PB2 and the pin
/// change interrupt PCINT0 are attiny85.mjs's own, on this chip's registers;</item>
/// <item>Timer0, avr8js's 8-bit timer (<see cref="AvrTimer"/>) on this chip's registers, bits and vectors; Timer1,
/// attiny85.mjs's own (<see cref="Attiny85Timer1"/>), its PWM on PB1 and PB4 measured;</item>
/// <item>the ADC, avr8js's (<see cref="AvrAdc"/>), its input and reference read here from ADMUX;</item>
/// <item>the USI, attiny85.mjs's own (<see cref="Attiny85Usi"/>), with chipsim's devices on its I2C and SPI buses;</item>
/// <item>the watchdog, avr8js's, whose reset stops the run;</item>
/// <item>the console, the text sent bit by bit on a pin, read as attiny85.mjs reads it (<see cref="Attiny85Console"/>).</item>
/// </list>
/// Everything is set up in attiny85.mjs's order, as avr8js's clock events at the same cycle run newest first, and it runs
/// attiny85.mjs's loop (<see cref="Run"/>), printing its lines with their times worked out from the CPU's cycles.
/// </summary>
public sealed class Attiny85Chip : SimulatedChip
{
    /// <summary>The flash, in words: the program counter wraps round it.</summary>
    public const int FlashWords = Attiny85Image.FlashBytes / 2;

    /// <summary>The SRAM, in bytes.</summary>
    public const int SramBytes = 512;

    /// <summary>The EEPROM, in bytes.</summary>
    public const int EepromBytes = 512;

    private const int SleepOpcode = 0x9588; // the opcodes the loop watches for (avr8js runs both as nothing)
    private const int BreakOpcode = 0x9598;
    private const int SregI = 0x80;
    private const double Vcc = 5;

    // The registers the chip uses here, as data addresses (the I/O address + 0x20; DS 22, Register Summary)
    private const int Pinb = 0x36;
    private const int Ddrb = 0x37;
    private const int Portb = 0x38;
    private const int Pcmsk = 0x35;
    private const int Gimsk = 0x5b;
    private const int Gifr = 0x5a;
    private const int Mcucr = 0x55;
    private const int Mcusr = 0x54;
    private const int Tifr = 0x58;
    private const int Timsk = 0x59;
    private const int Tccr1 = 0x50;
    private const int Gtccr = 0x4c;
    private const int Admux = 0x27;
    private const int Wdrf = 0x08;

    private static readonly string?[] PinNames = ["PB0", "PB1", "PB2", "PB3", "PB4", "PB5", null, null];

    private readonly Attiny85Options _options;
    private readonly double _clockHz;
    private readonly ushort[] _program;
    private readonly bool[] _loaded;
    private readonly int _imageBytes;
    private readonly AvrCpu _cpu;
    private readonly AvrEepromMemoryBackend _eeprom;
    private readonly AvrIoPort _avrPort;
    private readonly GpioPort _gpio;
    private readonly HashSet<int> _driven = []; // the pins an --input (or a device) drives, from its time on
    private readonly AvrInterruptConfig _int0;
    private readonly AvrInterruptConfig _pcint;
    private readonly Dictionary<string, PwmOutput> _pwmOutputs = new(StringComparer.Ordinal);
    private readonly Attiny85Timer1 _timer1;
    private readonly AvrAdc _adc;
    private readonly double[] _channelVolts = new double[4]; // ADC0 (PB5), ADC1 (PB2), ADC2 (PB4), ADC3 (PB3)
    private readonly I2cBus _i2c;
    private readonly SpiBus _spiBus;
    private readonly Attiny85Usi _usi;
    private readonly Attiny85Console _console;
    private readonly AvrPinState[] _states = [.. Enumerable.Repeat(AvrPinState.Input, 6)];
    private readonly HashSet<int> _chains = []; // the pins a --pin chain watches
    private readonly Action _finishPins;
    private double _temperatureVolts = SensorVolts(25);
    private string? _failure; // what went wrong, which stops the run with exit code 3

    /// <summary>
    /// The chip with <paramref name="image"/> in its flash (loaded by <see cref="Attiny85Image.Load"/>), set up for
    /// <paramref name="options"/>: it prints attiny85.mjs's "booting" line to <paramref name="log"/> on the way, and every
    /// line after it.
    /// </summary>
    public Attiny85Chip(Attiny85Options options, Attiny85Image image, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(image);
        _options = options;
        _clockHz = options.ClockHz;
        _program = image.Program;
        _loaded = image.Loaded;
        _imageBytes = image.Bytes;
        Log = log;
        _cpu = new AvrCpu(_program, SramBytes);

        log($"booting {options.Image} ({_imageBytes} bytes of flash), running {JsText.Number(options.Milliseconds)} ms of simulated " +
            $"time on an ATtiny85 at {JsText.Number(_clockHz / 1e6)} MHz ({options.Board})");

        // the EEPROM (erased: 0xFF), kept in --eeprom-file from one run to the next; its erase and write times 1.8 ms at
        // the chip's clock
        _eeprom = new AvrEepromMemoryBackend(EepromBytes);
        if (options.EepromFile is { } eepromFile && File.Exists(eepromFile))
        {
            var kept = File.ReadAllBytes(eepromFile);
            kept.AsSpan(0, Math.Min(kept.Length, EepromBytes)).CopyTo(_eeprom.Memory);
        }

        var eepromCycles = (long)JsText.Round(0.0018 * _clockHz);
        _ = new AvrEeprom(_cpu, _eeprom, AvrEeprom.EepromConfig with
        {
            EepromReadyInterrupt = 6, EECR = 0x3c, EEDR = 0x3d, EEARL = 0x3e, EEARH = 0x3f, EraseCycles = eepromCycles,
            WriteCycles = eepromCycles,
        });

        // ---- port B: avr8js's port, with no interrupts of its own (INT0 and PCINT0 are this chip's, below) ----
        _avrPort = new AvrIoPort(_cpu, new AvrPortConfig(PIN: Pinb, DDR: Ddrb, PORT: Portb, PinChange: null, ExternalInterrupts: []));
        _gpio = new GpioPort(this, 'B', 0x3f, null, new BoardPins(this), PinNames);

        // PINB as the pins read: avr8js's, but for SDA and SCL in the USI's two-wire mode, open drain: low when the chip or
        // a device pulls them low, else high (the bus's pull-ups)
        _cpu.ReadHooks[Pinb] = _ =>
        {
            int value = _cpu.Data[Pinb];
            if (_usi!.TwoWire) // (set further down, before the program runs)
            {
                foreach (var bit in (ReadOnlySpan<int>)[0, 2])
                {
                    value = _usi.BusLow(bit) ? value & ~(1 << bit) : value | (1 << bit);
                }
            }

            return (byte)value;
        };

        // ---- INT0 and the pin change interrupt (DS 9.2, 9.3) ----
        _int0 = new AvrInterruptConfig(Address: 1, EnableRegister: Gimsk, EnableMask: 0x40, FlagRegister: Gifr, FlagMask: 0x40);
        _pcint = new AvrInterruptConfig(Address: 2, EnableRegister: Gimsk, EnableMask: 0x20, FlagRegister: Gifr, FlagMask: 0x20);
        _cpu.WriteHooks[Gimsk] = (value, _, _, _) =>
        {
            _cpu.Data[Gimsk] = value;
            _cpu.UpdateInterruptEnable(_int0, value);
            _cpu.UpdateInterruptEnable(_pcint, value);
            return true;
        };
        _cpu.WriteHooks[Gifr] = (value, _, _, _) =>
        {
            _cpu.ClearInterruptByFlag(_int0, value); // write one to clear
            _cpu.ClearInterruptByFlag(_pcint, value);
            return true;
        };
        for (var bit = 0; bit < 6; bit++)
        {
            var pin = bit;
            _avrPort.ExternalClockListeners[pin] = high => PinChanged(pin, high);
        }

        // ---- Timer0, Timer1, and TIFR ----

        // Timer0: avr8js's 8-bit timer on this chip's registers, bits and vectors (word addresses: the vectors are a word each)
        _ = new AvrTimer(_cpu, AvrTimer.Timer0Config with
        {
            TIFR = Tifr, TIMSK = Timsk, TCNT = 0x52, TCCRA = 0x4a, TCCRB = 0x53, OCRA = 0x49, OCRB = 0x48, TOV = 0x02, OCFA = 0x10,
            OCFB = 0x08, TOIE = 0x02, OCIEA = 0x10, OCIEB = 0x08, OvfInterrupt = 5, CompAInterrupt = 10, CompBInterrupt = 11,
            CompPortA = Portb, CompPinA = 0, CompPortB = Portb, CompPinB = 1, ExternalClockPort = 0, ExternalClockPin = 0,
        });

        // Timer1, its compare outputs' edges measured as PWM
        _timer1 = new Attiny85Timer1(_cpu, _avrPort, PwmEdge);

        // TIFR, which Timer0 and Timer1 share: a one written clears that flag and leaves the others (avr8js's Timer0 would
        // write the whole register)
        var timer0Flags = _cpu.WriteHooks[Tifr]!;
        _cpu.WriteHooks[Tifr] = (value, old, address, mask) =>
        {
            var before = _cpu.Data[Tifr];
            timer0Flags(value, old, address, mask);
            foreach (var irq in _timer1.Interrupts)
            {
                _cpu.ClearInterruptByFlag(irq, value);
            }

            _cpu.Data[Tifr] = (byte)(before & ~value);
            return true;
        };
        var timer0Mask = _cpu.WriteHooks[Timsk]!;
        _cpu.WriteHooks[Timsk] = (value, old, address, mask) =>
        {
            timer0Mask(value, old, address, mask);
            _cpu.Data[Timsk] = value;
            foreach (var irq in _timer1.Interrupts)
            {
                _cpu.UpdateInterruptEnable(irq, value);
            }

            return true;
        };

        // ---- the watchdog: avr8js's, on WDTCR and MCUSR, vector 12, with the clock prescaler (CLKPR) ----
        _ = new AvrWatchdog(_cpu, AvrWatchdog.WatchdogConfig with { WatchdogInterrupt = 12, MCUSR = Mcusr, WDTCSR = 0x41 },
            new AvrClock(_cpu, _clockHz, new AvrClockConfig(CLKPR: 0x46)));

        // ---- the ADC: avr8js's, the input and the reference read here from ADMUX (DS Tables 17-3, 17-4) ----
        _adc = new AvrAdc(_cpu, AvrAdc.AdcConfig with
        {
            ADMUX = Admux, ADCSRA = 0x26, ADCSRB = 0x23, ADCL = 0x24, ADCH = 0x25, DIDR0 = 0x34, AdcInterrupt = 8, NumChannels = 4,
            MuxInputMask = 0x0f, MuxChannels = new Dictionary<int, AvrAdcMuxInput>(),
        });
        _adc.OnADCRead = _ => AdcRead();
        foreach (var input in options.Adc)
        {
            AdcInput(input);
        }

        // ---- the USI (DS 15) and the buses' devices ----
        _i2c = new I2cBus("I2C0", Print);
        _spiBus = new SpiBus("SPI0", Print);
        DeviceCatalog.Attach(this, [.. options.Buses.Where(device => device.Kind == "i2c")], [], [], Pin);
        DeviceCatalog.Attach(this, [.. options.Buses.Where(device => device.Kind == "spi")], [], [], Pin);
        _usi = new Attiny85Usi(_cpu, _avrPort, _i2c, _spiBus, Print, _clockHz);

        // ---- the console: the bits on its pin, read as a USB-UART adapter would ----
        _console = new Attiny85Console(_cpu, _clockHz, options.ConsoleBaud,
            $"PB{options.ConsolePin.ToString(CultureInfo.InvariantCulture)}", Print, failure => _failure ??= failure);

        // ---- the pins: every change printed; --pin: each chain on its pin, its changes not printed ----
        foreach (var (pin, _) in options.Pins)
        {
            _chains.Add(pin);
        }

        _finishPins = Ws2812Pin.Attach(this,
            [.. options.Pins.Select(chain => new PinDevice($"PB{chain.Pin.ToString(CultureInfo.InvariantCulture)}", chain.Device))], Pin);
        _avrPort.AddListener((_, _) => PortChanged());

        foreach (var input in options.Inputs)
        {
            if (input.At is not { } at)
            {
                _driven.Add(input.Pin);
                _avrPort.SetPin(input.Pin, input.High);
                continue;
            }

            _cpu.AddClockEvent(() =>
            {
                Print($"input: PB{input.Pin.ToString(CultureInfo.InvariantCulture)} {(input.High ? "high" : "low")}");
                _driven.Add(input.Pin);
                _avrPort.SetPin(input.Pin, input.High);
            }, (long)JsText.Round(at * _clockHz / 1000));
        }
    }

    /// <summary>The CPU, its data space and program memory.</summary>
    public AvrCpu Cpu => _cpu;

    /// <summary>The bytes the console sent.</summary>
    public IReadOnlyList<byte> ConsoleBytes => _console.Bytes;

    /// <summary>The EEPROM's bytes.</summary>
    public byte[] Eeprom => _eeprom.Memory;

    /// <inheritdoc/>
    public override string Name => "ATtiny85";

    /// <inheritdoc/>
    public override IReadOnlyList<GpioPort> Ports => [_gpio];

    /// <inheritdoc/>
    public override int ImageBytes => _imageBytes;

    /// <inheritdoc/>
    public override byte[] Ram => _cpu.Data;

    /// <inheritdoc/>
    public override int ProgramCounter => _cpu.Pc * 2;

    /// <inheritdoc/>
    public override IReadOnlyList<I2cBus> I2cBuses => [_i2c];

    /// <inheritdoc/>
    public override IReadOnlyList<SpiBus> SpiBuses => [_spiBus];

    /// <inheritdoc/>
    public override byte[]? KeptMemory => _eeprom.Memory;

    /// <summary>The simulated time: the CPU's cycles at its clock, as attiny85.mjs's clock.nanos.</summary>
    public override double Nanoseconds => _cpu.Cycles * 1e9 / _clockHz;

    /// <summary>attiny85.mjs's devices take clock.nanos, the CPU's cycles now, for an event's time too.</summary>
    public override double EventNanoseconds => Nanoseconds;

    /// <summary>attiny85.mjs's milliseconds(cpu.cycles): "[   12.000 ms]", toFixed's rounding.</summary>
    public override string Timestamp() => $"[{JsText.Fixed(_cpu.Cycles * 1000.0 / _clockHz, 3),10} ms]";

    /// <summary>
    /// attiny85.mjs's clock alarm: a clock event of avr8js's, at the nearest cycle, a half up, and at least one cycle on
    /// (Math.max(1, Math.round(nanos * CLOCK_HZ / 1e9))). <paramref name="signal"/> changes nothing: attiny85.mjs has none.
    /// </summary>
    public override void Schedule(double nanoseconds, Action action, bool signal = false) =>
        _cpu.AddClockEvent(action, Math.Max(1, (long)JsText.Round(nanoseconds * _clockHz / 1e9)));

    /// <summary>A clock event a cycle on: the soonest avr8js's clock runs one.</summary>
    public override void RunSoon(Action action) => _cpu.AddClockEvent(action, 1);

    /// <summary>A cancelled alarm's clock event leaves avr8js's list, as attiny85.mjs's alarm.cancel (clearClockEvent) takes it.</summary>
    public override void Unschedule(Action action) => _cpu.ClearClockEvent(action);

    /// <summary>False: attiny85.mjs's loop runs this chip, not SimulatedChip.Run, so At's events would never happen.</summary>
    protected override bool RunsTickEvents => false;

    /// <summary>attiny85.mjs's pinState(select) === PinState.Low: the pin an output, low.</summary>
    public override bool DrivenLow(GpioPort port, int bit) => _avrPort.PinState(bit) == AvrPinState.Low;

    /// <summary>attiny85.mjs's pinState(pin) === PinState.High: the pin an output, high.</summary>
    public override bool DrivenHigh(GpioPort port, int bit) => _avrPort.PinState(bit) == AvrPinState.High;

    /// <summary>A pin by its name or number, as attiny85.mjs's options take it: PB0-PB5, P0-P5, 0-5.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name) =>
        Attiny85Options.PinOf(name) is { } bit ? (_gpio, bit) : null;

    /// <summary>
    /// Runs attiny85.mjs's loop until the time given or a stop, then what attiny85.mjs does at the end (the devices' last
    /// lines, the console's unended line, the files, the "stopped:" line); returns its exit code: 0, or 3 when the program
    /// went wrong (BREAK, flash the image does not fill, an instruction the avr25 core lacks) or the console's timing did.
    /// </summary>
    public int Run()
    {
        var milliseconds = _options.Milliseconds;
        var end = JsText.Round(milliseconds * _clockHz / 1000);
        var reason = $"{JsText.Number(milliseconds)} ms of simulated time have passed";
        var exitCode = 0;
        try
        {
            while (_cpu.Cycles < end)
            {
                if (_cpu.Pc < 0)
                {
                    _cpu.Pc += FlashWords; // RJMP and RCALL wrap round the 4K words, as the chip's program counter does
                }

                var pc = _cpu.Pc;
                if (pc >= _program.Length || !_loaded[pc])
                {
                    reason = $"the program ran into flash the image does not fill, at pc {Hex(pc)}";
                    exitCode = 3;
                    break;
                }

                var opcode = _program[pc];
                if (MissingInstruction(opcode) is { } missing)
                {
                    reason = $"the program ran {missing} at pc {Hex(pc)}, an instruction the ATtiny85's avr25 core does not have";
                    exitCode = 3;
                    break;
                }

                if (opcode == BreakOpcode)
                {
                    reason = $"the program hit a breakpoint (break) at pc {Hex(pc)}, e.g. a division by zero";
                    exitCode = 3;
                    break;
                }

                if (opcode == SleepOpcode && (_cpu.SREG & SregI) == 0)
                {
                    reason = "the program has finished: the CPU sleeps with interrupts off, so nothing can wake it";
                    break;
                }

                AvrInstruction.Execute(_cpu);
                if (_cpu.Pc < 0)
                {
                    _cpu.Pc += FlashWords;
                }

                _cpu.Tick();
                if ((_cpu.Data[Mcusr] & Wdrf) != 0)
                {
                    Print("watchdog reset: MCUSR WDRF set");
                    reason = "the watchdog reset the chip";
                    break;
                }

                if (_failure is not null)
                {
                    reason = _failure;
                    exitCode = 3;
                    break;
                }
            }
        }
        catch (ProgramFault fault)
        {
            // ChipSharp's own: AvrGpio.cs's guard against avr8js's endless recursion (avr-sim dies there)
            reason = fault.Message;
            exitCode = 3;
        }

        _i2c.Finish();
        _spiBus.Finish();
        _finishPins();
        _console.Finish();
        if (_options.Usart0 is { } usart0)
        {
            File.WriteAllBytes(usart0, [.. _console.Bytes]);
        }

        if (_options.EepromFile is { } eepromFile)
        {
            File.WriteAllBytes(eepromFile, _eeprom.Memory);
        }

        Print($"stopped: {reason}");
        return exitCode;
    }

    /// <summary>
    /// Not used: the ATtiny85 runs through its own <c>Run()</c>, attiny85.mjs's loop with its stops, its watchdog reset and
    /// its time kept in CPU cycles; <see cref="SimulatedChip.Run"/>'s tick loop would give other output.
    /// </summary>
    protected override void Step(long limit) =>
        throw new NotSupportedException("the ATtiny85 runs through its own Run(), as tools/avr-sim/attiny85.mjs's loop");

    // The instructions the avr25 core does not have (AVR Instruction Set Manual, its tables of the cores), by opcode.
    private static string? MissingInstruction(int opcode) =>
        (opcode & 0xfc00) == 0x9c00 ? "mul"
        : (opcode & 0xff00) == 0x0200 ? "muls"
        : (opcode & 0xff00) == 0x0300 ? "mulsu or fmul"
        : (opcode & 0xfe0e) == 0x940c ? "jmp"
        : (opcode & 0xfe0e) == 0x940e ? "call"
        : opcode == 0x95d8 || (opcode & 0xfe0e) == 0x9006 ? "elpm"
        : opcode == 0x9419 ? "eijmp"
        : opcode == 0x9519 ? "eicall"
        : null;

    // A flash address as the .elf and its disassembly give it: in bytes (the CPU counts words).
    private static string Hex(int wordAddress) => $"0x{(wordAddress * 2).ToString("x4", CultureInfo.InvariantCulture)}";

    // The temperature sensor's volts at a temperature: what reads, against 1.1 V, as the runtime's formula
    // (attiny85_adc.c) turns into those degrees: 300 at 25 C, 1.12 more a degree.
    private static double SensorVolts(double celsius) => (JsText.Round(300 + (celsius - 25) * 1.12) + 0.5) * 1.1 / 1024;

    private static string StateText(AvrPinState state) => state switch
    {
        AvrPinState.Low => "low",
        AvrPinState.High => "high",
        AvrPinState.Input => "input",
        AvrPinState.InputPullUp => "input pull-up",
        _ => $"state {(int)state}",
    };

    // A pin of the options' (attiny85.mjs's pinOf), for the devices and the chains.
    private (GpioPort Port, int Bit) Pin(string text) =>
        Attiny85Options.PinOf(text) is { } bit ? (_gpio, bit) : throw new UsageException($"the ATtiny85 has no pin {text}.");

    // A pin's level changed (PINB's bit, driven or read): INT0's edge on PB2 (ISC01:ISC00: 0 low, 1 any change, 2 falling,
    // 3 rising), a change of a pin PCMSK has, the USI's clock and data.
    private void PinChanged(int bit, bool high)
    {
        if (bit == 2)
        {
            var sense = _cpu.Data[Mcucr] & 0x03;
            if (sense == 1 || (sense == 2 && !high) || (sense == 3 && high) || (sense == 0 && !high))
            {
                _cpu.SetInterruptFlag(_int0);
            }
        }

        if ((_cpu.Data[Pcmsk] & (1 << bit)) != 0)
        {
            _cpu.SetInterruptFlag(_pcint);
        }

        // the USI's part once the port has done with this change (it drives pins too), at the end of the instruction
        _cpu.AddClockEvent(() => _usi.PinChanged(bit, high), 0);
    }

    // The port's listener (attiny85.mjs's port.addListener): each pin's pull-up when nothing drives it (but an --input's,
    // the I2C bus's and SPI's DI, which the devices drive); the console's pin read as the console; each other pin whose
    // state changed printed (a PWM output's measured instead, a --pin chain's decoded, the buses' clock and data not
    // printed), and handed to the devices that watch it (a latch's rising edge).
    private void PortChanged()
    {
        for (var bit = 0; bit < 6; bit++)
        {
            var state = _avrPort.PinState(bit);
            if (!_driven.Contains(bit) && !(_usi.TwoWire && (bit == 0 || bit == 2)) && !(_usi.Mode == 1 && bit == 0))
            {
                _avrPort.SetPin(bit, state == AvrPinState.InputPullUp);
            }

            if (bit == _options.ConsolePin)
            {
                _console.Level(state != AvrPinState.Low);
            }

            if (state == _states[bit])
            {
                continue;
            }

            _states[bit] = state;
            if (bit == _options.ConsolePin)
            {
                continue; // the console's line: read as text, not printed as a pin
            }

            if (_chains.Contains(bit))
            {
                _gpio.ExternalChanged(bit); // its bits decoded, not printed
                continue;
            }

            var pwm = (bit == 1 && _timer1.Pwm && _timer1.Com(1) != 0 && (_cpu.Data[Tccr1] & 0x40) != 0) ||
                (bit == 4 && _timer1.Pwm && _timer1.Com(4) != 0 && (_cpu.Data[Gtccr] & 0x40) != 0);
            if (pwm || (_usi.Mode == 1 && (bit == 1 || bit == 2)) || (_usi.TwoWire && (bit == 0 || bit == 2)))
            {
                continue; // measured as PWM, or the buses' clock and data
            }

            var name = PinNames[bit]!;
            if (_pwmOutputs.Remove(name, out var output))
            {
                output.Steady.Cancel();
            }

            Print($"{name} {StateText(state)}");

            // a shift register's latch or a chip select on this pin: its rising edge (DeviceCatalog.WatchLatch)
            _gpio.ExternalChanged(bit);
        }
    }

    // A PWM output's edge (Timer1's, at the cycle of its count): a whole period (rising edge to rising edge, high until
    // the falling edge between) is printed when it differs from the one before; no edge for 2.5 periods (a second before
    // one is measured) is printed as steady low or high.
    private void PwmEdge(int pin, bool high, long at)
    {
        var name = PinNames[pin]!;
        if (!_pwmOutputs.TryGetValue(name, out var output))
        {
            var created = new PwmOutput();
            created.Steady = CreateAlarm(() =>
            {
                Say(created, name, $"steady {(_avrPort.PinState(pin) == AvrPinState.High ? "high" : "low")}");
                created.Rise = null;
                created.Fall = null;
            });
            _pwmOutputs[name] = output = created;
        }

        var now = at * 1e9 / _clockHz;
        if (high && output.Rise is { } rise && output.Fall is { } fall && fall > rise)
        {
            var period = now - rise;
            var highTime = fall - rise;
            output.Period = period;
            Say(output, name, $"{JsText.Fixed(1e9 / period, 2)} Hz, duty {JsText.Fixed(100 * highTime / period, 2)}% " +
                $"({JsText.Fixed(highTime / 1000, 2)} us high)");
        }

        if (high)
        {
            output.Rise = now;
        }
        else
        {
            output.Fall = now;
        }

        output.Steady.Schedule(2.5 * (output.Period ?? 1e9));
    }

    private void Say(PwmOutput output, string name, string text)
    {
        if (text != output.Printed)
        {
            Print($"{name} PWM {text}");
            output.Printed = text;
        }
    }

    // A conversion: the input ADMUX's MUX3:0 chooses (ADC0-ADC3, the temperature sensor 1111, the band gap 1100, else
    // GND) against the reference its REFS2:0 choose (Vcc, the 1.1 V, the 2.56 V), as the chip's 10 bits, after the ADC's
    // 13 (the first 25) clocks.
    private void AdcRead()
    {
        int admux = _cpu.Data[Admux];
        var refs = ((admux >> 6) & 0x03) | ((admux >> 2) & 0x04); // REFS2 (bit 4), REFS1:0 (bits 7:6)
        var reference = (refs & 0x03) == 0 ? Vcc : (refs & 0x03) == 1 ? Vcc : (refs & 0x04) != 0 ? 2.56 : 1.1;
        var mux = admux & 0x0f;
        var volts = mux <= 3 ? _channelVolts[mux] : mux == 0x0f ? _temperatureVolts : mux == 0x0c ? 1.1 : 0;
        var reading = (int)Math.Min(Math.Max(Math.Floor(volts / reference * 1024), 0), 1023);
        _cpu.AddClockEvent(() => _adc.CompleteADCRead(reading), _adc.SampleCycles);
    }

    // One --adc: a pin's volts (a reading's middle, against the 5 V), or the temperature sensor's, from the start or at its time.
    private void AdcInput(Attiny85Adc input)
    {
        var value = input.Temperature ? SensorVolts(input.Number) : input.Volts ? input.Number : (input.Number + 0.5) * Vcc / 1024;
        void Set()
        {
            if (input.Temperature)
            {
                _temperatureVolts = value;
            }
            else
            {
                // ADC0 (PB5), ADC1 (PB2), ADC2 (PB4), ADC3 (PB3)
                _channelVolts[input.Pin switch { 5 => 0, 2 => 1, 4 => 2, _ => 3 }] = value;
            }
        }

        if (input.At is not { } at)
        {
            Set();
            return;
        }

        _cpu.AddClockEvent(() =>
        {
            Print(input.Temperature
                ? $"input: temperature {JsText.Number(input.Number)} C"
                : $"input: PB{input.Pin!.Value.ToString(CultureInfo.InvariantCulture)} {JsText.Fixed(value, 3)} V");
            Set();
        }, (long)JsText.Round(at * _clockHz / 1000));
    }

    private sealed class PwmOutput
    {
        public double? Rise { get; set; }

        public double? Fall { get; set; }

        public double? Period { get; set; }

        public string? Printed { get; set; }

        public DeviceAlarm Steady { get; set; } = null!;
    }

    // Port B's pins as the devices see them: the level the program drives (attiny85.mjs hands its devices state === High),
    // what a pin does, and an input from outside as attiny85.mjs drives one (driven.add, setPin).
    private sealed class BoardPins(Attiny85Chip chip) : IExternalPins
    {
        public bool Level(int bit) => chip._avrPort.PinState(bit) == AvrPinState.High;

        public PinState State(int bit) => chip._avrPort.PinState(bit) switch
        {
            AvrPinState.Low => PinState.Low,
            AvrPinState.High => PinState.High,
            AvrPinState.InputPullUp => PinState.InputPullUp,
            _ => PinState.Input,
        };

        public void Drive(int bit, bool high)
        {
            chip._driven.Add(bit);
            chip._avrPort.SetPin(bit, high);
        }
    }
}
