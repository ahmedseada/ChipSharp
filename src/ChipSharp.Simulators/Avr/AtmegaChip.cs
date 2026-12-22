using System.Globalization;
using System.Text;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// A board's tables for <see cref="AtmegaChip"/>: what tools/avr-sim/run.mjs sets up differently for the ATmega328P (the
/// Uno's and the Nano's) and the ATmega32U4 (the Pro Micro's, run.mjs's --chip atmega32u4).
/// </summary>
/// <param name="Name">The chip's name, as run.mjs's messages give it ("ATmega328P").</param>
/// <param name="Command">chipsim's command for it ("atmega328p").</param>
/// <param name="U4">Whether it is the ATmega32U4 (run.mjs's U4): its USB, watchdog and clock prescaler.</param>
/// <param name="SramBytes">The SRAM's size.</param>
/// <param name="Ports">The ports: letter, avr8js's configuration, each pin's name (null for a pin no board has).</param>
/// <param name="Timers">avr8js's timers' configurations, in run.mjs's order.</param>
/// <param name="PwmPins">The pins a timer's compare output drives: TCCRnA, the compare output mode's bits there, the timer.</param>
/// <param name="Usart">The serial port's name in the lines ("USART0") and avr8js's configuration of it.</param>
/// <param name="UsartConfig">The serial port's registers and vectors.</param>
/// <param name="Twi">The TWI's configuration.</param>
/// <param name="Spi">The SPI controller's configuration.</param>
/// <param name="Adc">The ADC's configuration.</param>
/// <param name="Eeprom">The EEPROM's configuration.</param>
public sealed record AtmegaBoard(string Name, string Command, bool U4, int SramBytes,
    IReadOnlyList<(char Letter, AvrPortConfig Config, string?[] Pins)> Ports, IReadOnlyList<AvrTimerConfig> Timers,
    IReadOnlyDictionary<string, (int Tccra, int Mask, int Timer)> PwmPins, string Usart, AvrUsartConfig UsartConfig,
    AvrTwiConfig Twi, AvrSpiConfig Spi, AvrAdcConfig Adc, AvrEepromConfig Eeprom)
{
    /// <summary>The port (an index of <see cref="Ports"/>) and bit of a pin name (D0-D13, A0-A5; the 32U4's D0-D17, D30, A0-A5), or null (run.mjs's pinByName).</summary>
    public (int Port, int Bit, string Name)? PinByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        for (var port = 0; port < Ports.Count; port++)
        {
            var bit = Array.IndexOf(Ports[port].Pins, name.ToUpperInvariant());
            if (bit >= 0 && name.Length >= 2 && name[0] is 'D' or 'd' or 'A' or 'a' && name.Skip(1).All(char.IsAsciiDigit))
            {
                return (port, bit, Ports[port].Pins[bit]!);
            }
        }

        return null;
    }

    /// <summary>A pin's number, the one programs give: Dn is n, An is 14 + n on the Uno and 18 + n on the ATmega32U4 (run.mjs's numberOf).</summary>
    public int NumberOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var n = int.Parse(name.AsSpan(1), CultureInfo.InvariantCulture);
        return name[0] == 'D' ? n : (U4 ? 18 : 14) + n;
    }

    /// <summary>A pin by its name (D10, A4) or its number (10, 18), as that number; null for none (run.mjs's unoPin).</summary>
    public int? PinNumber(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int? pin = text.Length > 0 && text.All(char.IsAsciiDigit)
            ? (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : int.MaxValue)
            : PinByName(text) is { } named ? NumberOf(named.Name) : null;
        return pin is { } some && PlaceOf(some) is not null ? some : null;
    }

    /// <summary>The port (an index of <see cref="Ports"/>) and bit of a pin number; null for a number no pin has (run.mjs's placeOf).</summary>
    public (int Port, int Bit)? PlaceOf(int pin)
    {
        if (!U4)
        {
            return pin is < 0 or >= 20 ? null : pin < 8 ? (2, pin) : pin < 14 ? (0, pin - 8) : (1, pin - 14);
        }

        for (var port = 0; port < Ports.Count; port++)
        {
            var pins = Ports[port].Pins;
            for (var bit = 0; bit < pins.Length; bit++)
            {
                if (pins[bit] is { } name && name.Length >= 2 && name[0] is 'D' or 'A' && name.Skip(1).All(char.IsAsciiDigit) &&
                    NumberOf(name) == pin)
                {
                    return (port, bit);
                }
            }
        }

        return null;
    }
}

/// <summary>
/// An ATmega328P or ATmega32U4 as tools/avr-sim/run.mjs runs it on avr8js (ChipSharp's own code, ported to C#): the
/// CPU (<see cref="AvrCpu"/>, <see cref="AvrInstruction"/>), its GPIO ports with the boards' pin names, the timers, the
/// EEPROM (kept in --eeprom-file), the USART, TWI, SPI and ADC, and on the 32U4 the clock prescaler, the watchdog and
/// the USB port (<see cref="Usb32u4"/>), wired as run.mjs wires avr8js's; the devices of chipsim's catalog on its buses
/// and pins (--i2c, --spi, --pin, --lcd, --tm1638) and on its serial port (--serial) through the shared layer. It prints
/// run.mjs's lines, each with its time worked out from the CPU's cycles as run.mjs works it out, and runs run.mjs's main
/// loop (<see cref="Run"/>): an instruction, then the clock's next event and an interrupt (avr8js's tick), its stops on
/// BREAK, on SLEEP with interrupts off and on flash the image does not fill. Everything is set up in run.mjs's order, as
/// avr8js's clock events at the same cycle run newest first.
/// </summary>
public abstract class AtmegaChip : SimulatedChip
{
    /// <summary>The flash both chips have, in bytes.</summary>
    public const int FlashBytes = 32 * 1024;

    /// <summary>The EEPROM both chips have, in bytes.</summary>
    public const int EepromBytes = 1024;

    private const int SleepOpcode = 0x9588; // the opcodes run.mjs watches for (avr8js runs both as nothing)
    private const int BreakOpcode = 0x9598;
    private const int SregI = 0x80;
    private const int Mcusr = 0x54;
    private const int Wdrf = 0x08;
    private const double Avcc = 5; // the reference of A0-A5: the Uno's 5 V
    private const double InternalReference = 1.1;
    private const double Temperature = 25;

    // The ATmega32U4's single-ended ADC inputs by pin name (DS Table 24-4; pins_arduino.h's analog_pin_to_channel_PGM).
    internal static readonly IReadOnlyDictionary<string, int> U4Adc = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["A0"] = 7, ["A1"] = 6, ["A2"] = 5, ["A3"] = 4, ["A4"] = 1, ["A5"] = 0, ["D4"] = 8, ["D12"] = 9, ["D6"] = 10,
        ["D8"] = 11, ["D9"] = 12, ["D10"] = 13,
    };

    private readonly AtmegaBoard _board;
    private readonly AtmegaOptions _options;
    private readonly double _clockHz;
    private readonly ushort[] _program;
    private readonly bool[] _loaded;
    private readonly int _imageBytes;
    private readonly AvrCpu _cpu;
    private readonly AvrEepromMemoryBackend _eeprom;
    private readonly AvrIoPort[] _avrPorts;
    private readonly GpioPort[] _ports;
    private readonly AvrPinState[][] _states;
    private readonly HashSet<int> _driven = []; // the pins an --input drives, from its time on (port * 8 + bit)
    private readonly HashSet<int> _chains = []; // the pins a --pin chain or the --lcd watches
    private readonly HashSet<int> _quiet = []; // the chip selects whose changes are not printed (run.mjs's quiet: the W5500's)
    private readonly Dictionary<int, (Tm1638OnPins Board, int Role)> _boards = []; // port * 8 + bit: the --tm1638 board on the pin
    private readonly Dictionary<string, PwmOutput> _pwmOutputs = new(StringComparer.Ordinal);
    private readonly AvrUsart _usart;
    private readonly List<byte> _usartBytes = [];
    private readonly AvrTwi _twi;
    private readonly I2cBus _i2c;
    private readonly AvrSpi _spi;
    private readonly SpiBus _spiBus;
    private readonly AvrAdc _adc;
    private readonly double[] _analogVolts = new double[14];
    private readonly Usb32u4? _usb;
    private readonly Profile? _profile;
    private readonly Action _finishPins;
    private readonly Action _finishLcd;
    private readonly Action _finishSerial;
    private readonly bool _chipDelay;
    private readonly AvrBootSection? _bootSection; // ChipSharp's own (--boot): AvrBoot.cs, AvrSpm.cs, AvrUsartFifo.cs, AvrSerialTcp.cs
    private readonly AvrUsartFifo? _fifo;
    private readonly AvrSpm? _spm;
    private readonly AvrBoot? _boot;
    private readonly AvrSerialTcp? _serial;
    private List<byte> _usartLine = [];
    private long? _baud;
    private string _format = "8N1"; // the frame format last printed (8N1 is not)
    private double _temperatureVolts = SensorVolts(Temperature);

    /// <summary>
    /// The chip of <paramref name="board"/>, its flash <paramref name="image"/>'s (loaded by <see cref="AtmegaImage.Load"/>),
    /// set up for <paramref name="options"/>: it prints run.mjs's "booting" line to <paramref name="log"/> on the way, and
    /// every line after it. Throws <see cref="UsageException"/> for a device or pin the chip cannot take.
    /// </summary>
    protected AtmegaChip(AtmegaBoard board, AtmegaOptions options, AtmegaImage image, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(image);
        _board = board;
        _options = options;
        _clockHz = options.ClockHz;
        _program = image.Program;
        _loaded = image.Loaded;
        _imageBytes = image.Bytes;
        Log = log;

        // --boot (ChipSharp's own): the bootloader in the boot section, the flash neither fills erased
        _bootSection = options.Boot is null ? null : AvrBoot.Load(board, options, _program, _loaded);
        if (board.U4 && !(_bootSection is not null && _loaded[0x7ffe / 2]))
        {
            // FLASHEND - 1 (0x7ffe): Caterina's last word here, or a newer LUFA bootloader's signature 0xDCFB (--bootloader
            // lufa), which Arduino's CDC.cpp (and the runtime) read to place the bootloader's key; read only, never run
            _program[0x7ffe / 2] = options.Bootloader == "lufa" ? (ushort)0xdcfb : (ushort)0xffff;
        }

        _cpu = new AvrCpu(_program, board.SramBytes);

        // the EEPROM (1 KB, erased: 0xFF), kept in --eeprom-file from one run to the next
        _eeprom = new AvrEepromMemoryBackend(EepromBytes);
        if (options.EepromFile is { } eepromFile && File.Exists(eepromFile))
        {
            var kept = File.ReadAllBytes(eepromFile);
            kept.AsSpan(0, Math.Min(kept.Length, EepromBytes)).CopyTo(_eeprom.Memory);
        }

        _ = new AvrEeprom(_cpu, _eeprom, board.Eeprom);

        log($"booting {options.Image} ({(options.HasImage ? _imageBytes : _bootSection!.Bytes)} bytes of flash), running {JsText.Number(options.Milliseconds)} ms of simulated time");
        if (_bootSection is { } section)
        {
            Print(string.Create(CultureInfo.InvariantCulture, $"bootloader: {section.Path}, {section.Bytes} bytes in the boot " +
                $"section from {Hex(section.StartWord)} ({section.SizeBytes} bytes; the high fuse 0x{section.Fuses.High:x2}, " +
                $"BOOTRST){(options.HasImage ? "" : ", the rest of the flash erased")}: the chip starts there"));
        }

        // the timers (delays, PWM), with the ports they drive
        foreach (var config in board.Timers)
        {
            _ = new AvrTimer(_cpu, config);
        }

        // the ATmega32U4's clock prescaler (CLKPR, which its runtime writes) and watchdog (WDT: vector 13, word address
        // 0x18), whose reset ends the run; with --boot the ATmega328P's too (vector 7, 0x0c), and the reset goes on
        if (board.U4)
        {
            _ = new AvrWatchdog(_cpu, AvrWatchdog.WatchdogConfig with { WatchdogInterrupt = 0x18 },
                new AvrClock(_cpu, _clockHz, AvrClock.ClockConfig));
        }
        else if (_bootSection is not null)
        {
            _ = new AvrWatchdog(_cpu, AvrWatchdog.WatchdogConfig, new AvrClock(_cpu, _clockHz, AvrClock.ClockConfig));
        }

        // a part that a program asks many thousand times a second (the W5500): its chip select's changes go unprinted
        foreach (var text in DeviceCatalog.QuietPins(options.Buses))
        {
            var (port, bit) = Place(text);
            _quiet.Add(port * 8 + bit);
        }

        // the pins: every change printed (a PWM output's measured instead, a --pin chain's decoded, a quiet chip select's not
        // at all); an input no --input drives reads its pull-up; the pins a shift register's latch is on are watched for their
        // rising edges
        _avrPorts = new AvrIoPort[board.Ports.Count];
        _ports = new GpioPort[board.Ports.Count];
        _states = new AvrPinState[board.Ports.Count][];
        for (var index = 0; index < board.Ports.Count; index++)
        {
            var (letter, config, pins) = board.Ports[index];
            var port = new AvrIoPort(_cpu, config);
            _avrPorts[index] = port;
            var mask = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                mask |= pins[bit] is null ? 0 : 1 << bit;
            }

            _ports[index] = new GpioPort(this, letter, (byte)mask, null, new BoardPins(this, index), pins);
            _states[index] = [.. pins.Select(_ => AvrPinState.Input)];
            var portIndex = index;
            port.AddListener((_, _) => PortChanged(portIndex));
        }

        // --pin: each chain on its pin, reading its edges at the simulated time they come
        foreach (var (text, device) in options.Pins)
        {
            var (port, bit) = Place(text);
            _chains.Add(port * 8 + bit);
        }

        _finishPins = Ws2812Pin.Attach(this, [.. options.Pins.Select(pin => new PinDevice(pin.Pin, pin.Device))], Pin);

        // --lcd: the display's pins, their edges its own
        if (options.Lcd is { } lcd)
        {
            foreach (var text in lcd.Pins)
            {
                var (port, bit) = Place(text);
                _chains.Add(port * 8 + bit);
            }
        }

        _finishLcd = LcdOnPins.Attach(this, options.Lcd, Pin);

        // --tm1638: the board's three pins, their states its own; it drives DIO's level from outside (the chip's answer)
        if (options.Tm1638 is { } tm1638)
        {
            var (dioPort, dioBit) = Place(tm1638.Pins[Tm1638OnPins.Dio]);
            var ledsAndKeys = new Tm1638OnPins(tm1638, this, Print, high =>
            {
                _driven.Add(dioPort * 8 + dioBit);
                _avrPorts[dioPort].SetPin(dioBit, high);
            });
            for (var role = 0; role < tm1638.Pins.Count; role++)
            {
                var (port, bit) = Place(tm1638.Pins[role]);
                _boards[port * 8 + bit] = (ledsAndKeys, role);
            }
        }

        foreach (var input in options.Inputs)
        {
            if (input.At is not { } at)
            {
                _driven.Add(input.Port * 8 + input.Bit);
                _avrPorts[input.Port].SetPin(input.Bit, input.High);
                continue;
            }

            _cpu.AddClockEvent(() =>
            {
                Print($"input: {input.Name} {(input.High ? "high" : "low")}");
                _driven.Add(input.Port * 8 + input.Bit);
                _avrPorts[input.Port].SetPin(input.Bit, input.High);
            }, (long)JsText.Round(at * _clockHz / 1000));
        }

        // the USART (the ATmega32U4's USART1): what the program writes, a line at a time; its speed when it changes;
        // what --send sends to it
        _usart = new AvrUsart(_cpu, board.UsartConfig, _clockHz)
        {
            OnByteTransmit = value =>
            {
                _usartBytes.Add(value);
                if (value == 0x0a)
                {
                    var line = Encoding.Latin1.GetString([.. _usartLine]);
                    Print($"{board.Usart}: {(line.EndsWith('\r') ? line[..^1] : line)}");
                    _usartLine = [];
                }
                else
                {
                    _usartLine.Add(value);
                }
            },
        };
        _usart.OnConfigurationChange = () =>
        {
            if (_usart.BaudRate != _baud && (_usart.TxEnable || _usart.RxEnable))
            {
                _baud = _usart.BaudRate;
                Print(string.Create(CultureInfo.InvariantCulture, $"{board.Usart} baud {_baud}"));
            }

            var now = string.Create(CultureInfo.InvariantCulture,
                $"{_usart.BitsPerChar}{(_usart.ParityEnabled ? _usart.ParityOdd ? 'O' : 'E' : 'N')}{_usart.StopBits}");
            if (now != _format && (_usart.TxEnable || _usart.RxEnable))
            {
                _format = now;
                Print($"{board.Usart} format {_format}");
            }
        };

        // --boot: the receiver's two-byte FIFO, which --send, --break and the serial port on TCP feed (AvrUsartFifo.cs)
        _fifo = _bootSection is null ? null : new AvrUsartFifo(_cpu, _usart, board.Usart, Print);

        if (options.UartTiming)
        {
            UartTiming();
        }

        // --break: a 0 with FE (no stop bit) in the receiver; FE cleared again when the program reads UDR
        foreach (var at in options.Breaks)
        {
            _cpu.AddClockEvent(() =>
            {
                Print($"input: {board.Usart} break");
                if (_fifo is not null)
                {
                    _fifo.Receive(0, frameError: true);
                    return;
                }

                _usart.WriteByte(0, true);
                _cpu.Data[_usart.Config.UCSRA] |= 0x10;
            }, Math.Max(1, (long)JsText.Round(at * _clockHz / 1000)));
        }

        if (options.Breaks.Count > 0 && _fifo is null)
        {
            var read = _cpu.ReadHooks[_usart.Config.UDR]!;
            _cpu.ReadHooks[_usart.Config.UDR] = address =>
            {
                _cpu.Data[_usart.Config.UCSRA] &= unchecked((byte)~0x10);
                return read(address);
            };
        }

        // --serial: the devices on the port's wires (Devices/SerialDevices.cs), which take the USART as a UART
        // (AvrSerialPort.cs): its speed, its frame and its bytes both ways; the console's lines still printed. No pins:
        // run.mjs gives the devices none (the HC-12 has no SET pin, so transparent mode only)
        _finishSerial = SerialDevices.Start(options.Serial, [new AvrSerialPort(_usart, _fifo)], this, Print);
        _chipDelay = options.Serial.Count > 0;

        if (options.Sends.Count > 0)
        {
            ScheduleSends();
        }

        // I2C0: the TWI, whose steps (start, address, byte, stop) avr8js hands to an event handler, which the devices answer
        _i2c = new I2cBus("I2C0", Print);
        _spiBus = new SpiBus("SPI0", Print);
        DeviceCatalog.Attach(this, [.. options.Buses.Where(device => device.Kind == "i2c")], [], options.DeviceAnalog, Pin);
        _twi = new AvrTwi(_cpu, board.Twi, _clockHz);
        _twi.EventHandler = new TwiDevices(this);

        // SPI0: each byte to the devices, and the selected one's answer back once the byte's time (8 bits of SCK) has passed
        DeviceCatalog.Attach(this, [.. options.Buses.Where(device => device.Kind == "spi")], [], [], Pin);
        _spi = new AvrSpi(_cpu, board.Spi, _clockHz);
        _spi.OnByte = value =>
        {
            // SPCR: CPOL (bit 3), the clock's level when idle, and CPHA (bit 2), the edge data is read on
            var spcr = _cpu.Data[AvrSpi.SpiConfig.SPCR];
            var mode = ((spcr & 0x08) != 0 ? 2 : 0) + ((spcr & 0x04) != 0 ? 1 : 0);
            var hertz = (int)JsText.Round(_clockHz / (double)_spi.ClockDivider);
            var answer = _spiBus.Transfer(value, mode, hertz);
            _cpu.AddClockEvent(() => _spi.CompleteTransfer(answer), _spi.TransferCycles);
        };

        // each conversion reads the voltage of its input against the reference the program chose (avr8js: AVcc, AREF or
        // the internal 1.1 V), as the chip's 10 bits, after the ADC's 13 (the first 25) clocks
        _adc = new AvrAdc(_cpu, board.Adc);
        _adc.OnADCRead = decoded =>
        {
            var input = board.U4 ? U4Input() : decoded;
            var volts = input.Type switch
            {
                AvrAdcMuxInputType.SingleEnded => input.Channel < _analogVolts.Length ? _analogVolts[input.Channel] : 0,
                AvrAdcMuxInputType.Temperature => _temperatureVolts,
                AvrAdcMuxInputType.Constant => input.Voltage,
                _ => 0,
            };
            var exact = Math.Min(Math.Max(Math.Floor(volts / _adc.ReferenceVoltage * 1024), 0), 1023);
            var reading = double.IsNaN(exact) ? 0 : (int)exact; // NaN reads as 0, as avr8js's bit operations take it
            _cpu.AddClockEvent(() => _adc.CompleteADCRead(reading), _adc.SampleCycles);
        };

        foreach (var input in options.Adc)
        {
            void Set()
            {
                if (input.Channel is null)
                {
                    _temperatureVolts = input.Volts;
                }
                else
                {
                    _analogVolts[input.Channel.Value] = input.Volts;
                }
            }

            if (input.At is not { } at)
            {
                Set();
            }
            else
            {
                _cpu.AddClockEvent(() =>
                {
                    Print(string.Create(CultureInfo.InvariantCulture, $"input: {input.What} ({input.Reading})"));
                    Set();
                }, (long)JsText.Round(at * _clockHz / 1000));
            }
        }

        // the ATmega32U4's USB port (Usb32u4.cs, from tools/avr-sim/usb32u4.mjs)
        _usb = board.U4
            ? new Usb32u4(_cpu, _clockHz, Print, new Usb32u4Options(options.UsbHost, options.UsbOpen, options.UsbSends, options.UsbPorts))
            {
                OptionsOnce = _bootSection is not null, // ChipSharp's own: the chip enumerates again after a reset
            }
            : null;

        // --profile: the cycles of each instruction, by its address in bytes (avr8js counts the pc in words)
        _profile = options.Profile is null ? null : new Profile(this, options.ProfileFrom, options.ProfileWaits);

        // --boot (ChipSharp's own): SPM, the start at the boot section, IVSEL and the resets (AvrSpm.cs, AvrBoot.cs); the
        // external resets of --reset; the serial port on TCP or its replay (AvrSerialTcp.cs)
        if (_bootSection is { } boot)
        {
            byte[] signature = board.U4 ? [0x1e, 0x95, 0x87] : [0x1e, 0x95, 0x0f];
            _spm = new AvrSpm(_cpu, _program, _loaded, boot.StartWord, _clockHz, boot.Fuses, signature, Print);
            _boot = new AvrBoot(board, boot, _cpu, _clockHz, _usart, _fifo!, _spm, Print);
            foreach (var at in options.Resets)
            {
                var bootloader = _boot;
                _cpu.AddClockEvent(() => bootloader.ExternalReset("the RESET pin (--reset)"),
                    Math.Max(1, (long)JsText.Round(at * _clockHz / 1000)));
            }

            if (options.SerialTcp is not null || options.SerialReplay is not null)
            {
                _serial = new AvrSerialTcp(_cpu, _clockHz, Print, _boot, _usart, _fifo!, _usb, options.SerialTouch,
                    options.SerialTcp, options.SerialRecord, options.SerialReplay);
            }
        }
    }

    /// <summary>The CPU, its data space and program memory.</summary>
    public AvrCpu Cpu => _cpu;

    /// <summary>The bytes the USART (the 32U4's USART1) sent.</summary>
    public IReadOnlyList<byte> UsartBytes => _usartBytes;

    /// <summary>The EEPROM's bytes.</summary>
    public byte[] Eeprom => _eeprom.Memory;

    /// <summary>The 32U4's USB port, or null.</summary>
    public Usb32u4? Usb => _usb;

    /// <inheritdoc/>
    public override string Name => _board.Name;

    /// <inheritdoc/>
    public override IReadOnlyList<GpioPort> Ports => _ports;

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

    /// <summary>The simulated time: the CPU's cycles at its clock, as run.mjs's clock.nanos.</summary>
    public override double Nanoseconds => _cpu.Cycles * 1e9 / _clockHz;

    /// <summary>run.mjs's devices take clock.nanos, the CPU's cycles now, for an event's time too.</summary>
    public override double EventNanoseconds => Nanoseconds;

    /// <summary>run.mjs's milliseconds(cpu.cycles): "[   12.000 ms]", toFixed's rounding.</summary>
    public override string Timestamp() => $"[{JsText.Fixed(_cpu.Cycles * 1000.0 / _clockHz, 3),10} ms]";

    /// <summary>
    /// run.mjs's clock alarm: a clock event of avr8js's, at the nearest cycle, a half up, and at least one cycle on
    /// (Math.max(1, Math.round(nanos * CLOCK_HZ / 1e9))). <paramref name="signal"/> changes nothing: run.mjs has none.
    /// </summary>
    public override void Schedule(double nanoseconds, Action action, bool signal = false) =>
        _cpu.AddClockEvent(action, Math.Max(1, (long)JsText.Round(nanoseconds * _clockHz / 1e9)));

    /// <summary>A clock event a cycle on: the soonest avr8js's clock runs one.</summary>
    public override void RunSoon(Action action) => _cpu.AddClockEvent(action, 1);

    /// <summary>A cancelled alarm's clock event leaves avr8js's list, as run.mjs's alarm.cancel (clearClockEvent) takes it.</summary>
    public override void Unschedule(Action action) => _cpu.ClearClockEvent(action);

    /// <summary>False: run.mjs's loop runs this chip, not SimulatedChip.Run, so At's events would never happen.</summary>
    protected override bool RunsTickEvents => false;

    /// <summary>run.mjs's pinState(select) === PinState.Low: the pin an output, low.</summary>
    public override bool DrivenLow(GpioPort port, int bit) => State(port, bit) == AvrPinState.Low;

    /// <summary>run.mjs's pinState(pin) === PinState.High: the pin an output, high.</summary>
    public override bool DrivenHigh(GpioPort port, int bit) => State(port, bit) == AvrPinState.High;

    /// <summary>A pin by the board's name (D13, A0) or its number (13), as run.mjs's options take it.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _board.PinNumber(name) is { } number && _board.PlaceOf(number) is var (port, bit) ? (_ports[port], bit) : null;
    }

    /// <summary>
    /// Runs run.mjs's main loop until the time given or a stop, then what run.mjs does at the end (the devices'
    /// last lines, the files, the "stopped:" line); returns run.mjs's exit code: 0, or 3 when the program went wrong
    /// (BREAK, flash the image does not fill, a USB error).
    /// </summary>
    public int Run()
    {
        var milliseconds = _options.Milliseconds;
        var end = (long)JsText.Round(milliseconds * _clockHz / 1000);
        var reason = $"{JsText.Number(milliseconds)} ms of simulated time have passed";
        var exitCode = 0;
        try
        {
            while (_cpu.Cycles < end)
            {
                if (_boot is not null && _boot.HeldUntil > _cpu.Cycles)
                {
                    // ChipSharp's own (--boot): held in reset for the start-up time, only the clock events run
                    var next = _cpu.NextClockEventCycles ?? long.MaxValue;
                    _cpu.Cycles = Math.Max(_cpu.Cycles, Math.Min(Math.Min(_boot.HeldUntil, end), next));
                    _cpu.Tick();
                    continue;
                }

                var pc = _cpu.Pc;
                if (pc >= _program.Length || !_loaded[pc])
                {
                    if (_boot is not null && pc < _program.Length)
                    {
                        _boot.Erased(pc); // ChipSharp's own (--boot): erased flash runs on, as on the chip
                    }
                    else
                    {
                        reason = $"the program ran into flash the image does not fill, at pc {Hex(pc)}";
                        exitCode = 3;
                        break;
                    }
                }

                var opcode = _program[pc];
                if (opcode == BreakOpcode)
                {
                    // the runtime stops this way on a fatal error
                    reason = $"the program hit a breakpoint (break) at pc {Hex(pc)}, e.g. a division by zero";
                    exitCode = 3;
                    break;
                }

                if (opcode == SleepOpcode && (_cpu.SREG & SregI) == 0)
                {
                    reason = "the program has finished: the CPU sleeps with interrupts off, so nothing can wake it";
                    break;
                }

                var before = _cpu.Cycles;
                var entered = _profile is null ? 0 : _cpu.SP;

                // With a serial device (run.mjs's chipDelay): once interrupts are allowed again (SEI, RETI, an OUT to
                // SREG), the chip runs one more instruction before it takes one (ATmega328P datasheet, Atmel-7810D
                // 01/2015, 6.7: "the instruction following SEI will be executed before any pending interrupts", and one
                // more after an interrupt's return), where avr8js takes it at once. So the instruction that sets I runs
                // without the tick after it (no clock event, no interrupt). Compiled code counts on this: a function
                // writes SPH, SREG, then SPL, and an interrupt between them, with the stack across a 256-byte boundary,
                // pushes over what is there. Without a serial device a run is timed as it always was.
                var off = _chipDelay && (_cpu.SREG & SregI) == 0;
                if (_spm is null || !_spm.Step(opcode))
                {
                    AvrInstruction.Execute(_cpu);
                }

                var pcBefore = _cpu.Pc;
                var wdrfBefore = (_cpu.Data[Mcusr] & Wdrf) != 0;
                if (!off || (_cpu.SREG & SregI) == 0)
                {
                    _cpu.Tick();
                }

                _profile?.Executed(pc * 2, _cpu.Cycles - before, _cpu.SP, before * 1e9 / _clockHz, entered);
                if (_boot is not null)
                {
                    _boot.AfterTick(pcBefore, wdrfBefore); // ChipSharp's own (--boot): the watchdog's reset goes on
                }
                else if (_board.U4 && (_cpu.Data[Mcusr] & Wdrf) != 0)
                {
                    // the watchdog reset the chip (avr8js's AVRWatchdog: the CPU back at 0, WDRF set): what Caterina would find
                    Print($"watchdog reset: MCUSR WDRF set, the bootloader's key {Word(0x800)} at 0x0800 and {Word(0xafe)} at " +
                        "0x0afe (RAMEND - 1); Caterina stays in its bootloader when it finds 0x7777 where it looks");
                    reason = "the watchdog reset the chip";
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
        finally
        {
            _serial?.Dispose();
            _finishSerial(); // (not run.mjs's: the ESP-AT modem's sockets of the PC closed, as Node.js's end closes them)
        }

        _usb?.Finish();
        if (_usb is not null && _options.UsbFile is { } usbFile)
        {
            File.WriteAllBytes(usbFile, [.. _usb.ConsoleBytes]);
        }

        if (_usb is not null && _usb.Errors > 0 && exitCode == 0)
        {
            exitCode = 3;
        }

        // what the devices have not printed yet (an LCD that has not settled)
        _i2c.Finish();
        _spiBus.Finish();
        _finishPins();
        _finishLcd();
        if (_usartLine.Count > 0)
        {
            Print($"{_board.Usart}: {Encoding.Latin1.GetString([.. _usartLine])} (no line ending)");
        }

        if (_options.Usart0 is { } usart0)
        {
            File.WriteAllBytes(usart0, [.. _usartBytes]);
        }

        if (_options.EepromFile is { } eepromFile)
        {
            File.WriteAllBytes(eepromFile, _eeprom.Memory);
        }

        _profile?.Write(_options.Profile!, _cpu.Cycles * 1e9 / _clockHz);

        // --boot (ChipSharp's own): what SPM did; --flash-file: the flash, a byte each, low byte of a word first
        if (_spm is not null)
        {
            Print(string.Create(CultureInfo.InvariantCulture,
                $"self-programming: SPM wrote {_spm.PagesWritten} pages and erased {_spm.PagesErased} (of {AvrSpm.PageWords * 2} bytes)"));
        }

        if (_options.FlashFile is { } flashFile)
        {
            File.WriteAllBytes(flashFile, [.. _program.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) })]);
        }

        Print($"stopped: {reason}");
        return exitCode;
    }

    /// <summary>
    /// Not used: an AVR chip runs through its own <c>Run()</c>, run.mjs's main loop with its profile hook, its watchdog
    /// reset and its time kept in CPU cycles; <see cref="SimulatedChip.Run"/>'s tick loop would give other output.
    /// </summary>
    protected override void Step(long limit) =>
        throw new NotSupportedException("an AVR chip runs through its own Run(), as tools/avr-sim/run.mjs's main loop");

    // The temperature sensor's voltage at a temperature: what reads, against the 1.1 V reference, as the runtime's formula
    // (atmega328p_adc.c) turns into those degrees: 352 at 25 C, 1.28 more a degree.
    internal static double SensorVolts(double celsius) =>
        (JsText.Round(352 + (celsius - 25) * 1.28) + 0.5) * InternalReference / 1024;

    // A flash address as the .elf and its disassembly give it: in bytes (the CPU counts words).
    private static string Hex(int wordAddress) => $"0x{(wordAddress * 2).ToString("x4", CultureInfo.InvariantCulture)}";

    private string Word(int address) =>
        $"0x{(_cpu.Data[address] | (_cpu.Data[address + 1] << 8)).ToString("x4", CultureInfo.InvariantCulture)}";

    private AvrPinState State(GpioPort port, int bit) => _avrPorts[Array.IndexOf(_ports, port)].PinState(bit);

    // A pin of the options' (a name or a number run.mjs's unoPin takes), as its port index and bit.
    private (int Port, int Bit) Place(string text) =>
        _board.PinNumber(text) is { } number && _board.PlaceOf(number) is { } place ? place
            : throw new UsageException($"the {_board.Name} has no pin {text}.");

    private (GpioPort Port, int Bit) Pin(string text)
    {
        var (port, bit) = Place(text);
        return (_ports[port], bit);
    }

    // The port's listener (run.mjs's port.addListener): each named pin's pull-up when nothing drives it; each pin whose
    // state changed printed (a PWM output's edge measured, a --pin chain's or the LCD's handed to it, a --tm1638 board's
    // state handed to the board and nothing more), and handed to the devices that watch it (a latch's rising edge,
    // through GpioPort.ExternalChanged).
    private void PortChanged(int index)
    {
        var port = _avrPorts[index];
        var pins = _board.Ports[index].Pins;
        var states = _states[index];
        for (var bit = 0; bit < 8; bit++)
        {
            if (pins[bit] is not { } name)
            {
                continue;
            }

            var state = port.PinState(bit);
            if (!_driven.Contains(index * 8 + bit))
            {
                port.SetPin(bit, state == AvrPinState.InputPullUp);
            }

            if (state == states[bit])
            {
                continue;
            }

            states[bit] = state;
            if (_boards.TryGetValue(index * 8 + bit, out var board))
            {
                board.Board.Pin(board.Role, BoardState(state)); // its states the board's, not printed
                continue;
            }

            if (_chains.Contains(index * 8 + bit))
            {
                _ports[index].ExternalChanged(bit); // its bits decoded, not printed
                continue;
            }

            if (_board.PwmPins.TryGetValue(name, out var pwm) && (_cpu.Data[pwm.Tccra] & pwm.Mask) != 0)
            {
                var pinBit = bit;
                PwmEdge(name, state == AvrPinState.High, () => port.PinState(pinBit) == AvrPinState.High);
            }
            else
            {
                if (_pwmOutputs.Remove(name, out var output))
                {
                    output.Steady.Cancel();
                }

                if (!_quiet.Contains(index * 8 + bit))
                {
                    Print($"{name} {StateText(state)}");
                }
            }

            _ports[index].ExternalChanged(bit);
        }
    }

    // A pin's state as the --tm1638 board takes it (run.mjs's BOARD_STATES: low, high, pull-up, else input).
    private static PinState BoardState(AvrPinState state) => state switch
    {
        AvrPinState.Low => PinState.Low,
        AvrPinState.High => PinState.High,
        AvrPinState.InputPullUp => PinState.InputPullUp,
        _ => PinState.Input,
    };

    private static string StateText(AvrPinState state) => state switch
    {
        AvrPinState.Low => "low",
        AvrPinState.High => "high",
        AvrPinState.Input => "input",
        AvrPinState.InputPullUp => "input pull-up",
        _ => $"state {(int)state}",
    };

    // ---- PWM outputs, measured (run.mjs's pwmEdge) ----

    // A PWM output's period in clock cycles until one is measured, from its timer's registers: TOP + 1 counts (510 phase
    // correct, up and down) of Timer0's or Timer2's divider. Timer1 runs in normal mode as the runtime's clock, and its
    // compare A times D9's edges itself, at any frequency from 1 Hz: a second.
    private double TimerCycles(int timer)
    {
        if (timer == 1)
        {
            return _clockHz;
        }

        // Timer3 in its 8-bit modes (1 phase correct, 5 fast), as the ATmega32U4's runtime runs it: WGM30 in TCCR3A,
        // WGM32 in TCCR3B
        var (tccra, tccrb, dividers) = timer switch
        {
            0 => (0x44, 0x45, new[] { 0, 1, 8, 64, 256, 1024 }),
            3 => (0x90, 0x91, new[] { 0, 1, 8, 64, 256, 1024 }),
            _ => (0xb0, 0xb1, new[] { 0, 1, 8, 32, 64, 128, 256, 1024 }),
        };
        var phase = timer == 3 ? (_cpu.Data[tccrb] & 0x08) == 0 : (_cpu.Data[tccra] & 0x03) == 1;
        var select = _cpu.Data[tccrb] & 0x07;
        var cycles = (phase ? 510L : 256L) * (select < dividers.Length ? dividers[select] : 0);
        return cycles != 0 ? cycles : _clockHz;
    }

    // A PWM output's edge: a whole period (rising edge to rising edge, high until the falling edge between) is printed
    // when it differs from the one before; no edge for 2.5 periods is printed as steady low or high.
    private void PwmEdge(string name, bool high, Func<bool> level)
    {
        if (!_pwmOutputs.TryGetValue(name, out var output))
        {
            var created = new PwmOutput();
            created.Steady = CreateAlarm(() =>
            {
                Say(created, name, $"steady {(level() ? "high" : "low")}");
                created.Rise = null; // the next period starts with the next rising edge
                created.Fall = null;
            });
            _pwmOutputs[name] = output = created;
        }

        var now = Nanoseconds;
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

        var timer = _board.PwmPins[name].Timer;
        output.Steady.Schedule(2.5 * (output.Period ?? TimerCycles(timer) * 1e9 / _clockHz));
    }

    private void Say(PwmOutput output, string name, string text)
    {
        if (text != output.Printed)
        {
            Print($"{name} PWM {text}");
            output.Printed = text;
        }
    }

    // ---- the USART's options ----

    // --uart-timing: the transmit buffer (UDR) in front of the shift register, as the chip has it (ATmega328P datasheet
    // 24.6.3 and 24.12.2): a byte written while the shift register is empty moves into it at once, UDRE set again; one
    // written while it shifts waits in UDR, UDRE clear, until the shift register is free; TXC once it is empty with
    // nothing in UDR. Each run of bytes is printed once its last stop bit has gone.
    private void UartTiming()
    {
        var run = new List<byte>();
        long end = 0;
        var transmit = _usart.OnByteTransmit!;
        int? waiting = null; // the byte in UDR behind the shift register's
        Action? shifted = null;
        void Shift(byte value)
        {
            _usart.OnByteTransmit!(value);
            _cpu.AddClockEvent(shifted!, _usart.CyclesPerChar);
        }

        shifted = () =>
        {
            if (_cpu.Cycles < end)
            {
                return;
            }

            if (waiting is { } value)
            {
                waiting = null;
                Shift((byte)value);
                _cpu.SetInterruptFlag(_usart.UDRE);
            }
            else
            {
                _cpu.SetInterruptFlag(_usart.TXC);
            }
        };
        _cpu.WriteHooks[_usart.Config.UDR] = (value, _, _, _) =>
        {
            _cpu.ClearInterrupt(_usart.TXC);
            if (_cpu.Cycles >= end && waiting is null)
            {
                Shift(value);
                _cpu.SetInterruptFlag(_usart.UDRE); // (avr8js's UCSRA write, just before, cleared it: UDRE is read-only on the chip)
            }
            else
            {
                waiting = value;
                _cpu.ClearInterrupt(_usart.UDRE);
            }

            return false;
        };
        Action? idle = null;
        idle = () =>
        {
            if (_cpu.Cycles < end || waiting is not null)
            {
                _cpu.AddClockEvent(idle!, Math.Max(1, end - _cpu.Cycles)); // (a byte waits to follow, or follows now)
                return;
            }

            var shown = string.Join(' ', run.Take(16).Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));
            var more = run.Count > 16 ? string.Create(CultureInfo.InvariantCulture, $" and {run.Count - 16} more") : "";
            Print(string.Create(CultureInfo.InvariantCulture,
                $"{_board.Usart} sent {run.Count} byte{(run.Count == 1 ? "" : "s")}: {shown}{more}, the last stop bit at ") +
                $"{JsText.Fixed(end * 1000.0 / _clockHz, 3)} ms");
            run = [];
        };
        _usart.OnByteTransmit = value =>
        {
            transmit(value);
            end = _cpu.Cycles + _usart.CyclesPerChar;
            if (run.Count == 0)
            {
                _cpu.AddClockEvent(idle, _usart.CyclesPerChar);
            }

            run.Add(value);
        };
    }

    // One send after the other, in the order given, each from its time (or once the one before is done).
    private void ScheduleSends()
    {
        var queue = new Queue<AtmegaSend>(_options.Sends);
        AtmegaSend? send = null;
        var next = 0;
        Action? sendByte = null;
        sendByte = () =>
        {
            if (send is null)
            {
                send = queue.Dequeue();
                next = 0;
                Print($"input: {_board.Usart} {send.Label ?? $"\"{SimulationOptions.Escape(send.Bytes)}\""}");
            }

            if (next < send.Bytes.Length)
            {
                if (_fifo is not null)
                {
                    _fifo.Receive(send.Bytes[next++]); // ChipSharp's own (--boot): into the receiver's FIFO
                }
                else
                {
                    _usart.WriteByte(send.Bytes[next++], true);
                }
            }

            var byteCycles = (long)JsText.Round(10.0 * _clockHz / (_usart.BaudRate != 0 ? _usart.BaudRate : 9600));
            if (next < send.Bytes.Length)
            {
                _cpu.AddClockEvent(sendByte!, byteCycles);
            }
            else if (queue.Count > 0)
            {
                send = null;
                _cpu.AddClockEvent(sendByte!, Math.Max(byteCycles,
                    (long)JsText.Round((queue.Peek().At ?? 0) * _clockHz / 1000) - _cpu.Cycles));
            }
        };
        _cpu.AddClockEvent(sendByte, (long)JsText.Round((queue.Peek().At ?? 0) * _clockHz / 1000));
    }

    // The ATmega32U4's input from ADMUX's MUX4:0 and ADCSRB's MUX5, its bit 5 (DS 24.9.4, Table 24-4): ADC0, ADC1,
    // ADC4-ADC7 (000000-000111), the band gap (011110), 0 V (011111), ADC8-ADC13 (100000-100101), the temperature
    // sensor (100111)
    private AvrAdcMuxInput U4Input()
    {
        var mux = (_cpu.Data[0x7c] & 0x1f) | (_cpu.Data[0x7b] & 0x20);
        return mux <= 7 && mux != 2 && mux != 3 ? new AvrAdcMuxInput(AvrAdcMuxInputType.SingleEnded, Channel: mux)
            : mux is >= 0x20 and <= 0x25 ? new AvrAdcMuxInput(AvrAdcMuxInputType.SingleEnded, Channel: mux - 0x18)
            : mux == 0x27 ? new AvrAdcMuxInput(AvrAdcMuxInputType.Temperature)
            : mux == 0x1e ? new AvrAdcMuxInput(AvrAdcMuxInputType.Constant, Voltage: 1.1)
            : new AvrAdcMuxInput(AvrAdcMuxInputType.Constant, Voltage: 0);
    }

    private sealed class PwmOutput
    {
        public double? Rise { get; set; }

        public double? Fall { get; set; }

        public double? Period { get; set; }

        public string? Printed { get; set; }

        public DeviceAlarm Steady { get; set; } = null!;
    }

    // A port's pins as the devices see them: the level the program drives (run.mjs hands its devices state === High),
    // what a pin does, and an input from outside as run.mjs drives one (driven.add, setPin).
    private sealed class BoardPins(AtmegaChip chip, int index) : IExternalPins
    {
        public bool Level(int bit) => chip._avrPorts[index].PinState(bit) == AvrPinState.High;

        public PinState State(int bit) => chip._avrPorts[index].PinState(bit) switch
        {
            AvrPinState.Low => PinState.Low,
            AvrPinState.High => PinState.High,
            AvrPinState.InputPullUp => PinState.InputPullUp,
            _ => PinState.Input,
        };

        public void Drive(int bit, bool high)
        {
            chip._driven.Add(index * 8 + bit);
            chip._avrPorts[index].SetPin(bit, high);
        }
    }

    // run.mjs's TWI event handler: the I2C bus's devices answer each step.
    private sealed class TwiDevices(AtmegaChip chip) : IAvrTwiEventHandler
    {
        public void Start(bool repeated)
        {
            chip._i2c.Start();
            chip._twi.CompleteStart();
        }

        public void Stop()
        {
            chip._i2c.Stop();
            chip._twi.CompleteStop();
        }

        public void ConnectToSlave(byte addr, bool write)
        {
            var answered = chip._i2c.Connect(addr, !write, (int)JsText.Round(chip._twi.SclFrequency));
            if (answered is { } ack)
            {
                chip._twi.CompleteConnect(ack); // else the device holds the clock low: the step never ends
            }
        }

        public void WriteByte(byte value) => chip._twi.CompleteWrite(chip._i2c.Write(value));

        public void ReadByte(bool ack) => chip._twi.CompleteRead(chip._i2c.Read());
    }
}
