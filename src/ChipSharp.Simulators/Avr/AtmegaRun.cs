using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>An --input: a pin (its port's index and bit, its name), the level, from the start or from a time on.</summary>
public sealed record AtmegaInput(int Port, int Bit, string Name, bool High, double? At);

/// <summary>A --send or --send-file: the bytes, from the start or from a time on, and how the "input:" line names them (null: quoted).</summary>
public sealed record AtmegaSend(byte[] Bytes, double? At, string? Label);

/// <summary>An --adc: the ADC's channel (null: the temperature sensor), the volts, how the "input:" line names it, its reading, its time.</summary>
public sealed record AtmegaAdc(int? Channel, double Volts, string What, int Reading, double? At);

/// <summary>
/// The image tools/avr-sim/run.mjs loads (its loadHex): an Intel HEX file's data at its addresses in a 32 KB flash of
/// words that starts at 0 (an unfilled word is 0, a NOP), with each word the file fills marked.
/// </summary>
public sealed partial class AtmegaImage
{
    private AtmegaImage(ushort[] program, bool[] loaded, int bytes)
    {
        Program = program;
        Loaded = loaded;
        Bytes = bytes;
    }

    /// <summary>The program memory, a word each.</summary>
    public ushort[] Program { get; }

    /// <summary>Which words the file filled.</summary>
    public bool[] Loaded { get; }

    /// <summary>How many bytes the file loaded.</summary>
    public int Bytes { get; }

    /// <summary>
    /// Reads <paramref name="path"/> for <paramref name="chipName"/>'s flash: data records (00) at their addresses, with the
    /// extended segment (02) and linear (04) address records; start address records (03, 05) are allowed and not needed.
    /// Every record's checksum is checked. Throws <see cref="ImageException"/> with run.mjs's messages. With
    /// <paramref name="erased"/> (a --boot run, ChipSharp's own) the flash starts erased, all ones, so that a word the file
    /// fills one byte of has 0xFF in the other, as the chip's flash has.
    /// </summary>
    public static AtmegaImage Load(string path, string chipName, bool erased = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        string text;
        try
        {
            text = File.ReadAllText(path, System.Text.Encoding.Latin1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImageException($"cannot read '{path}': {e.Message}");
        }

        var program = new ushort[AtmegaChip.FlashBytes / 2];
        if (erased)
        {
            Array.Fill(program, (ushort)0xffff);
        }

        var loaded = new bool[AtmegaChip.FlashBytes / 2];
        var flashBase = 0;
        var bytes = 0;
        var ended = false;
        var lines = text.Split('\n');
        for (var number = 1; number <= lines.Length; number++)
        {
            var line = lines[number - 1].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var where = $"line {number.ToString(CultureInfo.InvariantCulture)} of '{path}'";
            if (ended)
            {
                throw new ImageException($"{where} comes after the end-of-file record.");
            }

            if (!RecordPattern().IsMatch(line) || line.Length < 11)
            {
                throw new ImageException($"{where} is not an Intel HEX record (':' and pairs of hex digits): '{line}'.");
            }

            var record = Convert.FromHexString(line.AsSpan(1));
            var (length, addressHigh, addressLow, type) = (record[0], record[1], record[2], record[3]);
            if (record.Length != length + 5)
            {
                throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                    $"{where} says it has {length} data bytes but has {record.Length - 5}."));
            }

            if ((record.Sum(value => value) & 0xff) != 0)
            {
                throw new ImageException($"{where} has a wrong checksum.");
            }

            var data = record.AsSpan(4, length);
            if (type == 0x00)
            {
                var address = flashBase + ((addressHigh << 8) | addressLow);
                if (address + length > AtmegaChip.FlashBytes)
                {
                    throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                        $"{where} writes {length} bytes at 0x{address:x}, past the {chipName}'s {AtmegaChip.FlashBytes / 1024} KB of flash."));
                }

                for (var at = 0; at < length; at++)
                {
                    var word = (address + at) >> 1;
                    program[word] = ((address + at) & 1) == 0
                        ? (ushort)((program[word] & 0xff00) | data[at])
                        : (ushort)((program[word] & 0x00ff) | (data[at] << 8));
                    loaded[word] = true;
                }

                bytes += length;
            }
            else if (type == 0x01)
            {
                ended = true;
            }
            else if (type == 0x02 && length == 2)
            {
                flashBase = ((data[0] << 8) | data[1]) << 4;
            }
            else if (type == 0x04 && length == 2)
            {
                flashBase = ((data[0] << 8) | data[1]) * 0x10000;
            }
            else if (!((type == 0x03 || type == 0x05) && length == 4))
            {
                throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                    $"{where} is a record of type {type} with {length} bytes, which is not one Intel HEX has."));
            }
        }

        if (!ended)
        {
            throw new ImageException($"'{path}' has no end-of-file record (:00000001FF); is it cut short?");
        }

        if (bytes == 0)
        {
            throw new ImageException($"'{path}' has no data to load.");
        }

        return new AtmegaImage(program, loaded, bytes);
    }

    /// <summary>No program: the flash a --boot run starts with when only the bootloader is given (ChipSharp's own).</summary>
    internal static AtmegaImage None() => new(new ushort[AtmegaChip.FlashBytes / 2], new bool[AtmegaChip.FlashBytes / 2], 0);

    [GeneratedRegex(@"^:([0-9A-Fa-f]{2})+\z")]
    private static partial Regex RecordPattern();
}

/// <summary>
/// tools/avr-sim/run.mjs's options (its parseArguments), with its names, syntax and messages: the image, --ms, --usart0
/// (--usart1 on the 32U4), --input, --send, --send-file, --eeprom-file, --adc, --i2c, --spi, --pin, --lcd, --tm1638, --serial,
/// --profile, --profile-from, --profile-waits, --clock, --chip, the 32U4's USB options (--usb-send, --usb-file, --usb-open,
/// --usb-port, --usb-touch, --bootloader, --no-usb-host), --uart-timing and --break.
/// </summary>
public sealed partial class AtmegaOptions
{
    /// <summary>The board: run.mjs's --chip (the command's chip unless given).</summary>
    public required AtmegaBoard Board { get; init; }

    /// <summary>The CPU's clock in hertz: 16 MHz, or --clock's.</summary>
    public required double ClockHz { get; init; }

    public required string Image { get; init; }

    public double Milliseconds { get; init; } = 1000;

    /// <summary>--usart0 (or --usart1 on the 32U4): the file the USART's bytes go to.</summary>
    public string? Usart0 { get; init; }

    public string? EepromFile { get; init; }

    public IReadOnlyList<AtmegaInput> Inputs { get; init; } = [];

    public IReadOnlyList<AtmegaSend> Sends { get; init; } = [];

    public IReadOnlyList<AtmegaAdc> Adc { get; init; } = [];

    /// <summary>The devices on the buses (--i2c, --spi), in the options' order.</summary>
    public IReadOnlyList<BusDevice> Buses { get; init; } = [];

    /// <summary>The inputs of the devices that have them (--adc 0x48:A0=1.25V).</summary>
    public IReadOnlyList<DeviceAnalogInput> DeviceAnalog { get; init; } = [];

    /// <summary>--pin: each chain's pin (as given) and device.</summary>
    public IReadOnlyList<(string Pin, string Device)> Pins { get; init; } = [];

    public LcdPinsOption? Lcd { get; init; }

    /// <summary>--tm1638: the board's pins (as numbers) and its buttons.</summary>
    public Tm1638Option? Tm1638 { get; init; }

    /// <summary>--serial: the devices on the serial port's wires (UART 0: the USART), in the options' order.</summary>
    public IReadOnlyList<SerialOption> Serial { get; init; } = [];

    public string? Profile { get; init; }

    public long? ProfileFrom { get; init; }

    public IReadOnlyList<ProfileWait> ProfileWaits { get; init; } = [];

    public IReadOnlyList<Usb32u4Send> UsbSends { get; init; } = [];

    public string? UsbFile { get; init; }

    public double? UsbOpen { get; init; }

    public IReadOnlyList<Usb32u4Port> UsbPorts { get; init; } = [];

    public bool UsbHost { get; init; } = true;

    public string? Bootloader { get; init; }

    public bool UartTiming { get; init; }

    /// <summary>--break: the times, in milliseconds, of the breaks put in the receiver.</summary>
    public IReadOnlyList<double> Breaks { get; init; } = [];

    // ChipSharp's own options, not run.mjs's: the board's bootloader and its serial port on TCP (AvrBoot.cs, AvrSpm.cs,
    // AvrUsartFifo.cs, AvrSerialTcp.cs)

    /// <summary>--boot: the bootloader's .hex, in the boot section; with it the run starts there (null: run.mjs's run).</summary>
    public string? Boot { get; init; }

    /// <summary>--boot-size: the boot section's size in bytes (BOOTSZ), or null for the smallest that holds the bootloader.</summary>
    public int? BootSize { get; init; }

    /// <summary>Whether the program image was given (a --boot run may have the bootloader alone).</summary>
    public bool HasImage { get; init; } = true;

    /// <summary>--reset: the times, in milliseconds, of external resets (the RESET pin).</summary>
    public IReadOnlyList<double> Resets { get; init; } = [];

    /// <summary>--serial-tcp: the TCP port on 127.0.0.1 the serial port is served on.</summary>
    public int? SerialTcp { get; init; }

    /// <summary>--serial-record: the file the TCP session is written to.</summary>
    public string? SerialRecord { get; init; }

    /// <summary>--serial-replay: a --serial-record file played back instead of a TCP port.</summary>
    public string? SerialReplay { get; init; }

    /// <summary>--serial-touch (ATmega32U4): a connection first touches the USB port at 1200 baud.</summary>
    public bool SerialTouch { get; init; }

    /// <summary>--flash-file: the file the flash (32 KB) is written to at the end.</summary>
    public string? FlashFile { get; init; }

    /// <summary>
    /// The options after the command's chip (<paramref name="board"/>, the default of --chip), as run.mjs's
    /// parseArguments takes them (--clock and --chip found first, as run.mjs finds them in its arguments). Throws
    /// <see cref="UsageException"/> with run.mjs's message at the first that is wrong.
    /// </summary>
    public static AtmegaOptions Parse(AtmegaBoard board, IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(args);
        var clockAt = IndexOf(args, "--clock");
        var clock = clockAt < 0 ? 16e6 : JsNumber(clockAt + 1 < args.Count ? args[clockAt + 1] : null);
        var chipAt = IndexOf(args, "--chip");
        if (chipAt >= 0 && chipAt + 1 < args.Count)
        {
            board = args[chipAt + 1] switch
            {
                "atmega328p" => Atmega328pChip.Board,
                "atmega32u4" => Atmega32u4Chip.Board,
                // Run hands an ATtiny85's arguments to Attiny85Run before they reach here; Parse on its own refuses them
                "attiny85" => throw new UsageException("--chip attiny85: the ATtiny85 runs through chipsim attiny85 (Attiny85Run)."),
                _ => board,
            };
        }

        var u4 = board.U4;
        string? image = null;
        double milliseconds = 1000;
        string? usart0 = null, eepromFile = null, profile = null, usbFile = null, bootloader = null;
        long? profileFrom = null;
        double? usbOpen = null;
        IReadOnlyList<ProfileWait> profileWaits = [];
        var inputs = new List<AtmegaInput>();
        var sends = new List<AtmegaSend>();
        var adc = new List<AtmegaAdc>();
        var buses = new List<BusDevice>();
        var deviceAnalog = new List<DeviceAnalogInput>();
        var pins = new List<(string, string)>();
        LcdPinsOption? lcd = null;
        Tm1638Option? tm1638 = null;
        var serial = new List<SerialOption>();
        var usbSends = new List<Usb32u4Send>();
        var usbPorts = new List<Usb32u4Port>();
        var usbHost = true;
        var uartTiming = false;
        var breaks = new List<double>();
        string? boot = null, serialRecord = null, serialReplay = null, flashFile = null;
        int? bootSize = null, serialTcp = null;
        var serialTouch = false;
        var resets = new List<double>();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? Next() => ++i < args.Count ? args[i] : null;
            if (ChipSharp.Simulators.Devices.Profile.Options.Contains(arg))
            {
                var value = Next() ?? throw new UsageException($"{arg} needs a value.");
                switch (arg)
                {
                    case "--profile":
                        profile = value;
                        break;
                    case "--profile-waits":
                        profileWaits = ChipSharp.Simulators.Devices.Profile.ReadWaits(value);
                        break;
                    default:
                        profileFrom = ChipSharp.Simulators.Devices.Profile.ParseFrom(value);
                        break;
                }
            }
            else if (arg is "--i2c" or "--spi")
            {
                // a simulated device on a bus (Devices/DeviceCatalog.cs, catalog.mjs's)
                var value = Next() ?? "";
                buses.Add(arg == "--i2c" ? DeviceCatalog.ParseI2c(value, [0]) : ParseSpi(board, value));
            }
            else if (arg == "--adc")
            {
                // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options; a pin's to the ADC
                var value = Next() ?? "";
                if (DeviceCatalog.ParseDeviceAnalog(value) is { } device)
                {
                    deviceAnalog.Add(device);
                }
                else
                {
                    adc.Add(ParseAdc(board, value));
                }
            }
            else if (arg == "--pin")
            {
                // a chain of LEDs on a pin the program times itself (Devices/Ws2812Pin.cs, ws2812-pin.mjs's)
                var value = Next() ?? "";
                var match = PinOptionPattern().Match(value);
                if (!match.Success || board.PinNumber(match.Groups[1].Value) is null ||
                    !(match.Groups[2].Value is "ws2812" or "ws2812-classic" or "sk6812rgbw"))
                {
                    throw new UsageException($"--pin takes a pin ({(u4 ? "D0 to D17, D30, A0 to A5" : "D0 to D13, A0 to A5")}, or its " +
                        $"number) and a device on it (ws2812, ws2812-classic, sk6812rgbw), e.g. D6=ws2812, not '{value}'.");
                }

                pins.Add((match.Groups[1].Value, match.Groups[2].Value));
            }
            else if (arg == "--lcd")
            {
                // a character LCD on pins of its own (Devices/LcdPins.cs, lcd-pins.mjs's)
                lcd = ParseLcd(board, Next());
            }
            else if (arg == "--tm1638")
            {
                // a TM1638 LED and key board on three pins (Devices/Tm1638.cs, tm1638.mjs's), each by run.mjs's unoPin
                tm1638 = Tm1638OnPins.Parse(Next(), text => board.PinNumber(text)?.ToString(CultureInfo.InvariantCulture));
            }
            else if (arg == "--serial")
            {
                // a device on the serial port (Devices/SerialDevices.cs, serial-devices.mjs's), the board's one UART: 0
                serial.Add(SerialDevices.Parse(Next(), [0]));
            }
            else if (arg == "--chip")
            {
                var value = Next();
                if (value is not ("atmega328p" or "atmega32u4"))
                {
                    throw new UsageException($"--chip takes atmega328p (the Uno's and the Nano's) or atmega32u4 (the Pro Micro's), not '{value}'.");
                }
            }
            else if (arg == "--clock")
            {
                var value = Next();
                if (u4)
                {
                    throw new UsageException("--clock is for the ATmega328P: the Pro Micro's ATmega32U4 runs at its 16 MHz.");
                }

                if (!(JsNumber(value) is >= 1e6 and <= 20e6))
                {
                    throw new UsageException("--clock takes the ATmega328P's clock in hertz, 1000000 to 20000000 (8000000 for " +
                        $"atmega328p-bare), not '{value}'.");
                }
            }
            else if (u4 && arg is "--usb-send" or "--usb-file" or "--usb-open" or "--usb-port" or "--usb-touch" or "--bootloader")
            {
                var value = Next() ?? throw new UsageException($"{arg} needs a value.");
                switch (arg)
                {
                    case "--usb-send":
                        var send = SendPattern().Match(value);
                        var bytes = SimulationOptions.Unescape(send.Groups[1].Value);
                        usbSends.Add(new Usb32u4Send(bytes, Time(send.Groups[2]) ?? 0, $"\"{SimulationOptions.Escape(bytes)}\""));
                        break;
                    case "--usb-file":
                        usbFile = value;
                        break;
                    case "--usb-open":
                        usbOpen = JsNumber(value.EndsWith("ms", StringComparison.Ordinal) ? value[..^2] : value);
                        if (!double.IsFinite(usbOpen.Value) || usbOpen < 0)
                        {
                            throw new UsageException($"--usb-open takes a time in milliseconds, not '{value}'.");
                        }

                        break;
                    case "--usb-port":
                        var port = UsbPortPattern().Match(value);
                        if (!port.Success)
                        {
                            throw new UsageException($"--usb-port takes a speed, DTR on or off and a time, e.g. 1200:off@500ms, not '{value}'.");
                        }

                        usbPorts.Add(new Usb32u4Port((long)JsNumber(port.Groups[1].Value), port.Groups[2].Value == "on",
                            JsNumber(port.Groups[3].Value)));
                        break;
                    case "--usb-touch":
                        var at = JsNumber(value.EndsWith("ms", StringComparison.Ordinal) ? value[..^2] : value);
                        if (!double.IsFinite(at) || at < 0)
                        {
                            throw new UsageException($"--usb-touch takes a time in milliseconds, not '{value}'.");
                        }

                        usbPorts.Add(new Usb32u4Port(1200, true, at));
                        usbPorts.Add(new Usb32u4Port(1200, false, at + 1));
                        break;
                    default:
                        if (value != "lufa")
                        {
                            throw new UsageException($"--bootloader takes lufa (0xDCFB at FLASHEND - 1), not '{value}'.");
                        }

                        bootloader = value;
                        break;
                }
            }
            else if (u4 && arg == "--no-usb-host")
            {
                usbHost = false;
            }
            else if (arg == "--uart-timing")
            {
                uartTiming = true;
            }
            else if (arg == "--break")
            {
                // a break in the receiver, from the start or at a time (the value is optional: "@10ms")
                var match = BreakPattern().Match(i + 1 < args.Count ? args[i + 1] : "");
                breaks.Add(match.Success ? JsNumber(match.Groups[1].Value) : 0);
                if (match.Success)
                {
                    i++;
                }
            }
            else if (arg == "--reset")
            {
                // ChipSharp's own: an external reset, from the start or at a time (the value is optional: "@10ms")
                var match = BreakPattern().Match(i + 1 < args.Count ? args[i + 1] : "");
                resets.Add(match.Success ? JsNumber(match.Groups[1].Value) : 0);
                if (match.Success)
                {
                    i++;
                }
            }
            else if (u4 && arg == "--serial-touch")
            {
                serialTouch = true;
            }
            else if (arg is "--boot" or "--boot-size" or "--serial-tcp" or "--serial-record" or "--serial-replay" or "--flash-file")
            {
                // ChipSharp's own: the board's bootloader, its serial port on TCP, the flash at the end
                var value = Next() ?? throw new UsageException($"{arg} needs a value.");
                switch (arg)
                {
                    case "--boot":
                        boot = value;
                        break;
                    case "--boot-size":
                        bootSize = value switch { "512" => 512, "1024" => 1024, "2048" => 2048, "4096" => 4096, _ => (int?)null } ??
                            throw new UsageException($"--boot-size takes the boot section's bytes (BOOTSZ): 512, 1024, 2048 or 4096, not '{value}'.");
                        break;
                    case "--serial-tcp":
                        serialTcp = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var tcp) && tcp is > 0 and <= 65535
                            ? tcp
                            : throw new UsageException($"--serial-tcp takes a TCP port, 1 to 65535 (on 127.0.0.1), not '{value}'.");
                        break;
                    case "--serial-record":
                        serialRecord = value;
                        break;
                    case "--serial-replay":
                        serialReplay = value;
                        break;
                    default:
                        flashFile = value;
                        break;
                }
            }
            else if (arg is "--ms" or "--usart0" or "--input" or "--send" or "--send-file" or "--eeprom-file" ||
                (u4 && arg == "--usart1"))
            {
                var value = Next() ?? throw new UsageException($"{arg} needs a value.");
                switch (arg)
                {
                    case "--ms":
                        milliseconds = JsNumber(value);
                        if (!double.IsFinite(milliseconds) || milliseconds <= 0)
                        {
                            throw new UsageException($"--ms must be a positive number of milliseconds, not '{value}'.");
                        }

                        break;
                    case "--input":
                        var match = InputPattern().Match(value);
                        var pin = match.Success ? board.PinByName(match.Groups[1].Value) : null;
                        if (pin is not var (port, bit, name))
                        {
                            throw new UsageException($"--input takes {(u4 ? "an ATmega32U4 pin (D0 to D17, D30, A0 to A5)" : "an Uno pin (D0 to D13, A0 to A5)")}, " +
                                $"a level and maybe a time, e.g. D2=high or A0=low@100ms, not '{value}'.");
                        }

                        inputs.Add(new AtmegaInput(port, bit, name, match.Groups[2].Value.Equals("high", StringComparison.OrdinalIgnoreCase),
                            Time(match.Groups[3])));
                        break;
                    case "--send":
                        var send = SendPattern().Match(value);
                        sends.Add(new AtmegaSend(SimulationOptions.Unescape(send.Groups[1].Value), Time(send.Groups[2]), null));
                        break;
                    case "--send-file":
                        var file = SendFilePattern().Match(value);
                        byte[] bytes;
                        try
                        {
                            bytes = File.ReadAllBytes(file.Groups[1].Value);
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            throw new UsageException($"--send-file: cannot read '{file.Groups[1].Value}': {e.Message}");
                        }

                        sends.Add(new AtmegaSend(bytes, Time(file.Groups[2]),
                            string.Create(CultureInfo.InvariantCulture, $"{bytes.Length} bytes of {file.Groups[1].Value}")));
                        break;
                    case "--eeprom-file":
                        eepromFile = value;
                        break;
                    default:
                        usart0 = value;
                        break;
                }
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"unknown option '{arg}'.");
            }
            else if (image is null)
            {
                image = arg;
            }
            else
            {
                throw new UsageException($"only one image, please ('{image}' and '{arg}').");
            }
        }

        // ChipSharp's own options need the bootloader, and the TCP port's go together
        foreach (var (given, name) in new[] { (resets.Count > 0, "--reset"), (serialTcp is not null, "--serial-tcp"),
            (serialReplay is not null, "--serial-replay"), (serialTouch, "--serial-touch"), (bootSize is not null, "--boot-size") })
        {
            if (given && boot is null)
            {
                throw new UsageException($"{name} needs --boot <bootloader.hex>: the board's reset and serial port are the bootloader's.");
            }
        }

        if (serialTcp is not null && serialReplay is not null)
        {
            throw new UsageException("--serial-tcp and --serial-replay: the one or the other (a replay has no TCP port).");
        }

        if (serialRecord is not null && serialTcp is null)
        {
            throw new UsageException("--serial-record needs --serial-tcp: it records what comes on the TCP port.");
        }

        if (serialTouch && serialTcp is null && serialReplay is null)
        {
            throw new UsageException("--serial-touch needs --serial-tcp (or --serial-replay): it is what a connection does.");
        }

        return new AtmegaOptions
        {
            Board = board,
            ClockHz = clock,
            Image = image ?? boot ?? throw new UsageException("which .hex image?"),
            HasImage = image is not null,
            Boot = boot,
            BootSize = bootSize,
            Resets = resets,
            SerialTcp = serialTcp,
            SerialRecord = serialRecord,
            SerialReplay = serialReplay,
            SerialTouch = serialTouch,
            FlashFile = flashFile,
            Milliseconds = milliseconds,
            Usart0 = usart0,
            EepromFile = eepromFile,
            Inputs = inputs,
            Sends = sends,
            Adc = adc,
            Buses = buses,
            DeviceAnalog = deviceAnalog,
            Pins = pins,
            Lcd = lcd,
            Tm1638 = tm1638,
            Serial = serial,
            Profile = profile,
            ProfileFrom = profileFrom,
            ProfileWaits = profileWaits,
            UsbSends = usbSends,
            UsbFile = usbFile,
            UsbOpen = usbOpen,
            UsbPorts = usbPorts,
            UsbHost = usbHost,
            Bootloader = bootloader,
            UartTiming = uartTiming,
            Breaks = breaks,
        };

        static double? Time(Group group) => group.Success ? JsNumber(group.Value) : null;
    }

    /// <summary>A number as JavaScript's Number(text) takes it: NaN when it is none (null: undefined, NaN).</summary>
    internal static double JsNumber(string? text)
    {
        if (text is null)
        {
            return double.NaN;
        }

        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return 0;
        }

        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(trimmed.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? hex : double.NaN;
        }

        if (trimmed is "Infinity" or "+Infinity")
        {
            return double.PositiveInfinity;
        }

        if (trimmed == "-Infinity")
        {
            return double.NegativeInfinity;
        }

        return JsNumberPattern().IsMatch(trimmed) &&
            double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
    }

    private static int IndexOf(IReadOnlyList<string> args, string option)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == option)
            {
                return i;
            }
        }

        return -1;
    }

    // catalog.mjs's parseSpiOption for the board: its parts' pins and bus checked as spi-parts.mjs checks them.
    private static BusDevice ParseSpi(AtmegaBoard board, string value)
    {
        var device = DeviceCatalog.ParseSpi(value, [0], "D10", text => board.PinNumber(text) is not null);
        if (device.Pins is { } parts && (device.Bus != 0 || parts.Any(pin => pin is not null && board.PinNumber(pin) is null)))
        {
            // the part's own message, as spi-parts.mjs gives it for a pin or bus the chip has not
            throw new UsageException($"--spi takes for a {device.Device} <bus>={PartUsage(device.Device)}, not '{value}'.");
        }

        return device;
    }

    private static string PartUsage(string device) =>
        SpiParts.Usage.Split('|').FirstOrDefault(usage => usage.StartsWith(device + "@", StringComparison.Ordinal)) ?? device;

    // run.mjs's parseAdc: one --adc of a pin or the temperature.
    private static AtmegaAdc ParseAdc(AtmegaBoard board, string value)
    {
        var u4 = board.U4;
        var match = (u4 ? U4AdcPattern() : AdcPattern()).Match(value);
        if (!match.Success || (match.Groups[1].Value == "temp") != (match.Groups[3].Value == "C"))
        {
            throw new UsageException($"--adc takes an analog pin ({(u4 ? "A0 to A5, D4, D6, D8, D9, D10, D12" : "A0 to A7")}) and volts or a " +
                "reading (0 to 1023), or temp and degrees Celsius, and maybe a time, e.g. A0=2.5V, A1=512, temp=30C or A0=1V@100ms, " +
                $"not '{value}'.");
        }

        var number = JsNumber(match.Groups[2].Value);
        double? at = match.Groups[4].Success ? JsNumber(match.Groups[4].Value) : null;
        if (match.Groups[1].Value == "temp")
        {
            var sensor = AtmegaChip.SensorVolts(number);
            return new AtmegaAdc(null, sensor, $"temperature {JsText.Number(number)} C", (int)Math.Floor(sensor / 1.1 * 1024), at);
        }

        var volts = match.Groups[3].Value == "V" ? number : (number + 0.5) * 5 / 1024;
        var reading = Math.Min(Math.Floor(volts / 5 * 1024), 1023);
        if (match.Groups[3].Value == "V" ? !(volts >= 0 && volts <= 5) : !(number == Math.Floor(number) && number >= 0 && number <= 1023))
        {
            throw new UsageException($"--adc: '{value}' is outside what the ADC reads: 0 to 5 V, 0 to 1023.");
        }

        var name = match.Groups[1].Value.ToUpperInvariant();
        return new AtmegaAdc(u4 ? AtmegaChip.U4Adc[name] : name[1] - '0', volts,
            $"{name} {JsText.Fixed(match.Groups[3].Value == "V" ? volts : reading * 5 / 1024, 3)} V", (int)reading, at);
    }

    // lcd-pins.mjs's parseLcdOption with run.mjs's pins (a name or a number): the pins as the board names them.
    private static LcdPinsOption ParseLcd(AtmegaBoard board, string? value)
    {
        var match = LcdPattern().Match(value ?? "");
        var numbers = match.Success ? match.Groups[1].Value.Split(',').Select(board.PinNumber).ToList() : [];
        if (!match.Success || !(match.Groups[2].Value is "lcd1602" or "lcd2004") || numbers.Count is < 6 or > 7 ||
            numbers.Contains(null) || numbers.Distinct().Count() != numbers.Count)
        {
            throw new UsageException("--lcd takes the pins of RS, E, D4, D5, D6, D7 and maybe the backlight, all different, and a " +
                $"display (lcd1602, lcd2004), e.g. 12,11,5,4,3,2=lcd1602, not '{value}'.");
        }

        return new LcdPinsOption([.. numbers.Select(number => number!.Value.ToString(CultureInfo.InvariantCulture))], match.Groups[2].Value);
    }

    [GeneratedRegex(@"^([DA]\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^(.*?)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.Singleline)]
    private static partial Regex SendPattern();

    [GeneratedRegex(@"^(.+?)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.Singleline)]
    private static partial Regex SendFilePattern();

    [GeneratedRegex(@"^([^=]+)=([a-z0-9-]+)\z")]
    private static partial Regex PinOptionPattern();

    [GeneratedRegex(@"^([A-Za-z0-9,]+)=([a-z0-9]+)\z")]
    private static partial Regex LcdPattern();

    [GeneratedRegex(@"^(\d+):(on|off)@(\d+(?:\.\d+)?)ms\z")]
    private static partial Regex UsbPortPattern();

    [GeneratedRegex(@"^@(\d+(?:\.\d+)?)ms\z")]
    private static partial Regex BreakPattern();

    [GeneratedRegex(@"^([Aa][0-7]|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?\z")]
    private static partial Regex AdcPattern();

    [GeneratedRegex(@"^([Aa][0-5]|[Dd](?:4|6|8|9|10|12)|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?\z")]
    private static partial Regex U4AdcPattern();

    [GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?\z")]
    private static partial Regex JsNumberPattern();
}

/// <summary>
/// chipsim's commands for the AVR chips: <c>chipsim atmega328p &lt;image.hex&gt; [run.mjs's options]</c> and
/// <c>chipsim atmega32u4 ...</c>, which run the image as tools/avr-sim/run.mjs does (<see cref="AtmegaChip"/>) and print
/// its lines; the exit code is run.mjs's (0 ran, 1 the image is not valid, 2 wrong arguments, 3 the program went wrong).
/// </summary>
public static class AtmegaRun
{
    /// <summary>The commands' usage: run.mjs's options.</summary>
    public const string Usage = """
        Usage: chipsim <atmega328p|atmega32u4> <image.hex> [--ms <simulated milliseconds, default 1000>] [--usart0 <output file>]
                                                           [--input <pin>=<high|low>[@<milliseconds>ms]]... [--send <text>[@<milliseconds>ms]]...
                                                           [--send-file <file>[@<milliseconds>ms]]... [--eeprom-file <file>]
                                                           [--adc <A0-A7|temp|<address>:A<n>>=<volts>V|<reading>|<celsius>C[@<milliseconds>ms]]...
                                                           [--i2c 0:<address>=<device>]... [--spi 0=<device>[@<pin>][=<file or values>]]...
                                                           [--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]...
                                                           [--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]
                                                           [--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]
                                                           [--serial 0=<dfplayer|tmc2209|modbus|pms5003|mhz19|espat|hc12>[@<option>]]
                                                           [--profile <file> [--profile-from <address>] [--profile-waits <file>]]
                                                           [--clock <hertz, default 16000000>] [--chip <atmega328p|atmega32u4>]
                                                           [--usb-send <text>[@<milliseconds>ms]]... [--usb-file <file>] [--usb-open <milliseconds>]
                                                           [--usb-port <baud>:<on|off>@<milliseconds>ms]... [--usb-touch <milliseconds>]
                                                           [--bootloader lufa] [--no-usb-host] [--uart-timing] [--break [@<milliseconds>ms]]...
                                                           [--boot <bootloader.hex> [--boot-size <512|1024|2048|4096>] [--reset [@<milliseconds>ms]]...
                                                            [--serial-tcp <port> [--serial-record <file>] | --serial-replay <file>] [--serial-touch]]
                                                           [--flash-file <file>]

        Runs an ATmega328P (the Uno's, the Nano's) or ATmega32U4 (the Pro Micro's) Intel HEX image as tools/avr-sim/run.mjs
        runs it on avr8js, with run.mjs's options and lines (tools/avr-sim/run.mjs says what each does and prints): the
        pins by the boards' names (D0-D13, A0-A5; the 32U4's D0-D17, D30, A0-A5), USART0 (the 32U4's USART1), the TWI
        (I2C0) and SPI0 with chipsim's devices on them, the ADC, the EEPROM, and on the 32U4 its USB port with a host
        (--usb-*). --serial 0=<device> puts one of chipsim's serial devices on the USART's two wires (TX and RX; on the
        32U4 USART1's): a DFPlayer Mini, a TMC2209, a Modbus unit, a PMS5003, an MH-Z19, an ESP-AT modem whose connections
        are the PC's own sockets, an HC-12 (with no SET pin here: transparent mode only); with it the chip runs one more
        instruction once interrupts are allowed again (SEI, RETI) before it takes one, as the chip does. Exit code: 0
        when the program ran, 1 when the image is not valid, 2 for wrong arguments, 3 when the program went wrong (BREAK,
        flash the image does not fill, a USB error).

        ChipSharp's own, not run.mjs's: --boot puts a board's bootloader (Optiboot, ATmegaBOOT, Caterina) in the boot
        section, where the run starts (BOOTRST); the image, if one is given, is the program already in the flash, the rest
        erased. With it the chip self-programs (SPM), moves its vectors (IVSEL), holds two received bytes (the USART's
        FIFO), and goes on after a watchdog reset and an external one (--reset). --serial-tcp serves the serial port on
        127.0.0.1 (the 32U4's USB port): a connection resets an ATmega328P, as an Uno's port does when it opens, and
        --serial-touch makes it touch the 32U4's port at 1200 baud; simulated time then keeps to the PC's. --serial-record
        and --serial-replay keep and play back what came. --flash-file writes the flash at the end.
        """;

    /// <summary>Whether <paramref name="chip"/> names one of these commands' chips.</summary>
    public static bool IsChip(string chip) => chip is "atmega328p" or "atmega32u4";

    /// <summary>
    /// Runs <paramref name="arguments"/> (after the chip) on <paramref name="chip"/>'s board; every line goes to
    /// <paramref name="output"/>. Returns run.mjs's exit code; throws <see cref="UsageException"/> or
    /// <see cref="ImageException"/> for wrong arguments or an image that is not valid.
    /// </summary>
    public static int Run(string chip, IReadOnlyList<string> arguments, Action<string> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        // run.mjs hands every argument to attiny85.mjs when its first --chip says attiny85 (run.mjs's CHIP)
        var chipAt = 0;
        while (chipAt < arguments.Count && arguments[chipAt] != "--chip")
        {
            chipAt++;
        }

        if (chipAt + 1 < arguments.Count && arguments[chipAt + 1] == "attiny85")
        {
            return Attiny85Run.Run(arguments, output);
        }

        var options = AtmegaOptions.Parse(chip == "atmega32u4" ? Atmega32u4Chip.Board : Atmega328pChip.Board, arguments);
        var image = options.HasImage ? AtmegaImage.Load(options.Image, options.Board.Name, options.Boot is not null) : AtmegaImage.None();
        AtmegaChip machine = options.Board.U4
            ? new Atmega32u4Chip(options, image, output)
            : new Atmega328pChip(options, image, output);
        return machine.Run();
    }

    /// <summary>The command line after "chipsim": the chip, then run.mjs's options. Returns the exit code.</summary>
    public static int Command(string[] arguments, TextWriter output, TextWriter errors)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        try
        {
            return Run(arguments[0], arguments[1..], output.WriteLine);
        }
        catch (UsageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            // the usage of the chip the run went to: the ATtiny85's after --chip attiny85's hand-over
            var tiny = Array.IndexOf(arguments, "--chip") is var at && at >= 0 && at + 1 < arguments.Length
                && arguments[at + 1] == "attiny85";
            errors.WriteLine((tiny ? Attiny85Run.Usage : Usage).Split('\n')[0]);
            return 2;
        }
        catch (ImageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            return 1;
        }
    }
}
