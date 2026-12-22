using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>An --input of the ATtiny85's: the pin (0 to 5: PB0-PB5), the level, from the start or from a time on.</summary>
public sealed record Attiny85Input(int Pin, bool High, double? At);

/// <summary>
/// An --adc of the ATtiny85's: the pin (2 to 5: PB2-PB5) or the temperature sensor, the number given, whether it is in
/// volts (else a reading, or degrees Celsius for the sensor), from the start or from a time on.
/// </summary>
public sealed record Attiny85Adc(int? Pin, bool Temperature, double Number, bool Volts, double? At);

/// <summary>
/// The image tools/avr-sim/attiny85.mjs loads (its loadHex): an Intel HEX file's data at its addresses in the ATtiny85's
/// 8 KB of flash, a word each (4096 words; a word the file leaves empty is 0, as attiny85.mjs's Uint16Array starts),
/// each word the file fills marked.
/// </summary>
public sealed partial class Attiny85Image
{
    /// <summary>The ATtiny85's flash, in bytes.</summary>
    public const int FlashBytes = 8 * 1024;

    private Attiny85Image(ushort[] program, bool[] loaded, int bytes)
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
    /// Reads <paramref name="path"/> as attiny85.mjs's loadHex does: data records (00) at their addresses, with the extended
    /// segment (02) and linear (04) address records; start address records (03, 05) allowed and not needed; every
    /// record's length and checksum checked. Throws <see cref="ImageException"/> with attiny85.mjs's messages.
    /// </summary>
    public static Attiny85Image Load(string path)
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

        var program = new ushort[FlashBytes / 2];
        var loaded = new bool[FlashBytes / 2];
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
            if (ended || !RecordPattern().IsMatch(line) || line.Length < 11)
            {
                throw new ImageException($"{where} is not an Intel HEX record, or comes after the end-of-file record: '{line}'.");
            }

            var record = Convert.FromHexString(line.AsSpan(1));
            var (length, addressHigh, addressLow, type) = (record[0], record[1], record[2], record[3]);
            if (record.Length != length + 5 || (record.Sum(value => value) & 0xff) != 0)
            {
                throw new ImageException($"{where} has a wrong length or checksum.");
            }

            var data = record.AsSpan(4, length);
            if (type == 0x00)
            {
                var address = flashBase + ((addressHigh << 8) | addressLow);
                if (address + length > FlashBytes)
                {
                    throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                        $"{where} writes {length} bytes at 0x{address:x}, past the ATtiny85's 8 KB of flash."));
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
                    $"{where} is a record of type {type}, which is not one Intel HEX has."));
            }
        }

        if (!ended || bytes == 0)
        {
            throw new ImageException($"'{path}' has no end-of-file record or no data.");
        }

        return new Attiny85Image(program, loaded, bytes);
    }

    [GeneratedRegex(@"^:([0-9A-Fa-f]{2})+\z")]
    private static partial Regex RecordPattern();
}

/// <summary>
/// tools/avr-sim/attiny85.mjs's options (its parseArguments), with its names, syntax and messages: the image, --chip
/// (taken and not used: run.mjs's choice of this model), --board, --clock, --console, --ms, --usart0 (or --console-file),
/// --eeprom-file, --input, --adc, --i2c, --spi and --pin.
/// </summary>
public sealed partial class Attiny85Options
{
    /// <summary>The board: attiny85 (the chip on its own) or digispark.</summary>
    public string Board { get; init; } = "attiny85";

    /// <summary>The CPU's clock in hertz: the board's (8 MHz, 16.5 MHz) or --clock's, a fraction kept as attiny85.mjs keeps it.</summary>
    public double ClockHz { get; init; }

    /// <summary>The console's pin (0 to 5), or -1 for none (--console none).</summary>
    public int ConsolePin { get; init; }

    /// <summary>The console's speed, in baud.</summary>
    public double ConsoleBaud { get; init; }

    public required string Image { get; init; }

    public double Milliseconds { get; init; } = 1000;

    /// <summary>--usart0 (or --console-file): the file the console's bytes go to.</summary>
    public string? Usart0 { get; init; }

    public string? EepromFile { get; init; }

    public IReadOnlyList<Attiny85Input> Inputs { get; init; } = [];

    public IReadOnlyList<Attiny85Adc> Adc { get; init; } = [];

    /// <summary>The devices on the USI's buses (--i2c, --spi), in the options' order.</summary>
    public IReadOnlyList<BusDevice> Buses { get; init; } = [];

    /// <summary>--pin: each chain's pin (0 to 4) and device, one chain a pin (a later --pin of the same pin takes its place).</summary>
    public IReadOnlyList<(int Pin, string Device)> Pins { get; init; } = [];

    /// <summary>
    /// The options as attiny85.mjs's parseArguments takes them (run.mjs hands it every argument after the script, its
    /// --chip attiny85 among them). Throws <see cref="UsageException"/> with attiny85.mjs's message at the first that is
    /// wrong.
    /// </summary>
    public static Attiny85Options Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? image = null;
        double milliseconds = 1000;
        string? usart0 = null, eepromFile = null;
        var board = "attiny85";
        double? clock = null, consoleBaud = null;
        int? consolePin = null;
        var inputs = new List<Attiny85Input>();
        var adc = new List<Attiny85Adc>();
        var buses = new List<BusDevice>();
        var pins = new List<(int Pin, string Device)>();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string Value() => ++i < args.Count ? args[i] : throw new UsageException($"{arg} needs a value.");
            if (arg == "--chip")
            {
                Value();
            }
            else if (arg == "--board")
            {
                board = Value();
                if (board is not ("attiny85" or "digispark"))
                {
                    throw new UsageException($"--board takes attiny85 (the chip on its own, 8 MHz) or digispark (16.5 MHz), not '{board}'.");
                }
            }
            else if (arg == "--clock")
            {
                var text = Value();
                clock = AtmegaOptions.JsNumber(text);
                if (!double.IsFinite(clock.Value) || clock < 1e6 || clock > 20e6)
                {
                    throw new UsageException($"--clock takes the chip's clock in hertz, 1000000 to 20000000, not '{text}'.");
                }
            }
            else if (arg == "--console")
            {
                var text = Value();
                var match = ConsolePattern().Match(text);
                var pin = !match.Success ? null : text == "none" ? -1 : PinOf(match.Groups[1].Value);
                if (pin is null)
                {
                    throw new UsageException("--console takes the console's pin and maybe its speed, e.g. PB3 or PB0@9600, or none (its " +
                        $"pin printed as the others), not '{text}'.");
                }

                consolePin = pin;
                consoleBaud = match.Groups[2].Success ? double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : null;
            }
            else if (arg == "--ms")
            {
                var text = Value();
                milliseconds = AtmegaOptions.JsNumber(text);
                if (!double.IsFinite(milliseconds) || milliseconds <= 0)
                {
                    throw new UsageException($"--ms must be a positive number of milliseconds, not '{text}'.");
                }
            }
            else if (arg is "--usart0" or "--console-file")
            {
                usart0 = Value();
            }
            else if (arg == "--eeprom-file")
            {
                eepromFile = Value();
            }
            else if (arg == "--input")
            {
                var text = Value();
                var match = InputPattern().Match(text);
                if ((match.Success ? PinOf(match.Groups[1].Value) : null) is not { } pin)
                {
                    throw new UsageException("--input takes an ATtiny85 pin (PB0 to PB5, or P0 to P5), a level and maybe a time, e.g. " +
                        $"PB2=low or P2=high@100ms, not '{text}'.");
                }

                inputs.Add(new Attiny85Input(pin, match.Groups[2].Value.Equals("high", StringComparison.OrdinalIgnoreCase),
                    Time(match.Groups[3])));
            }
            else if (arg == "--adc")
            {
                var text = Value();
                var match = AdcPattern().Match(text);
                var temp = match.Success && match.Groups[1].Value == "temp";
                var pin = !match.Success || temp ? null : PinOf(match.Groups[1].Value);
                if (!match.Success || (!temp && (pin is null || pin < 2)) || temp != (match.Groups[3].Value == "C"))
                {
                    throw new UsageException("--adc takes an analog pin (PB2, PB3, PB4, PB5) and volts or a reading (0 to 1023), or temp " +
                        "and degrees Celsius, and maybe a time, e.g. PB2=2.5V, PB4=512, temp=30C or PB3=1V@100ms, not " +
                        $"'{text}'.");
                }

                adc.Add(new Attiny85Adc(pin, temp, double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                    match.Groups[3].Value == "V", Time(match.Groups[4])));
            }
            else if (arg is "--i2c" or "--spi")
            {
                // a simulated device on the USI's I2C or SPI bus (Devices/DeviceCatalog.cs, catalog.mjs's)
                var text = Value();
                buses.Add(arg == "--i2c" ? DeviceCatalog.ParseI2c(text, [0]) : ParseSpi(text));
            }
            else if (arg == "--pin")
            {
                // a chain of LEDs on a pin the program times itself (Devices/Ws2812Pin.cs, ws2812-pin.mjs's)
                var text = Value();
                var match = PinOptionPattern().Match(text);
                var pin = match.Success ? PinOf(match.Groups[1].Value) : null;
                if (pin is null || pin > 4 || !(match.Groups[2].Value is "ws2812" or "ws2812-classic" or "sk6812rgbw"))
                {
                    throw new UsageException("--pin takes an ATtiny85 pin (PB0 to PB4, or P0 to P4) and a device on it (ws2812, " +
                        $"ws2812-classic, sk6812rgbw), e.g. PB1=ws2812, not '{text}'.");
                }

                // attiny85.mjs keeps its chains in a Map by pin: a later chain on a pin takes the earlier one's place
                var before = pins.FindIndex(chain => chain.Pin == pin);
                if (before >= 0)
                {
                    pins[before] = (pin.Value, match.Groups[2].Value);
                }
                else
                {
                    pins.Add((pin.Value, match.Groups[2].Value));
                }
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"unknown option '{arg}' (with --chip attiny85).");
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

        var digispark = board == "digispark";
        return new Attiny85Options
        {
            Image = image ?? throw new UsageException("which .hex image?"),
            Board = board,
            ClockHz = clock ?? (digispark ? 16.5e6 : 8e6),
            ConsolePin = consolePin ?? (digispark ? 0 : 3),
            ConsoleBaud = consoleBaud ?? 115200,
            Milliseconds = milliseconds,
            Usart0 = usart0,
            EepromFile = eepromFile,
            Inputs = inputs,
            Adc = adc,
            Buses = buses,
            Pins = pins,
        };

        static double? Time(Group group) => group.Success ? double.Parse(group.Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>A pin by its name or number, as attiny85.mjs's pinOf takes it: PB0-PB5, the Digispark's P0-P5, 0-5; null for none.</summary>
    public static int? PinOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = PinPattern().Match(text);
        return match.Success ? match.Groups[1].Value[0] - '0' : null;
    }

    // catalog.mjs's parseSpiOption with the ATtiny85's pins (attiny85.mjs's pinOf): a part's pins and bus checked as
    // spi-parts.mjs checks them
    private static BusDevice ParseSpi(string value)
    {
        var device = DeviceCatalog.ParseSpi(value, [0], "PB3", text => PinOf(text) is not null);
        if (device.Pins is { } parts && (device.Bus != 0 || parts.Any(pin => pin is not null && PinOf(pin) is null)))
        {
            // the part's own message, as spi-parts.mjs gives it for a pin or bus the chip has not
            var usage = SpiParts.Usage.Split('|').FirstOrDefault(text => text.StartsWith(device.Device + "@", StringComparison.Ordinal)) ??
                device.Device;
            throw new UsageException($"--spi takes for a {device.Device} <bus>={usage}, not '{value}'.");
        }

        return device;
    }

    // JavaScript's \w and \d are ASCII, its $ (no m flag) the end of the text, and its i flag folds ASCII letters only:
    // the patterns spell their classes out and end with \z

    [GeneratedRegex(@"^(?:[Pp][Bb]|[Pp])?([0-5])\z")]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"^([A-Za-z0-9_]+?)(?:@([0-9]+))?\z")]
    private static partial Regex ConsolePattern();

    [GeneratedRegex(@"^([A-Za-z0-9_]+)=([Hh][Ii][Gg][Hh]|[Ll][Oo][Ww])(?:@([0-9]+(?:\.[0-9]+)?)[Mm][Ss])?\z")]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^([A-Za-z0-9_]+)=(-?[0-9]+(?:\.[0-9]+)?)(V|C)?(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z")]
    private static partial Regex AdcPattern();

    [GeneratedRegex(@"^([A-Za-z0-9_]+)=([a-z0-9-]+)\z")]
    private static partial Regex PinOptionPattern();
}

/// <summary>
/// chipsim's command for the ATtiny85: <c>chipsim attiny85 &lt;image.hex&gt; [attiny85.mjs's options]</c>, which runs the
/// image as <c>node tools/avr-sim/run.mjs &lt;image.hex&gt; --chip attiny85 ...</c> does (tools/avr-sim/attiny85.mjs;
/// <see cref="Attiny85Chip"/>) and prints its lines; the exit code is attiny85.mjs's (0 ran, 1 the image is not valid,
/// 2 wrong arguments, 3 the program or the console's timing went wrong).
/// </summary>
public static class Attiny85Run
{
    /// <summary>The command's usage: attiny85.mjs's options.</summary>
    public const string Usage = """
        Usage: chipsim attiny85 <image.hex> [--board attiny85|digispark] [--clock <hertz>] [--console <pin>[@<baud>]|none]
                                [--ms <simulated milliseconds, default 1000>] [--usart0 <file for the console's bytes>]
                                [--input <pin>=<high|low>[@<milliseconds>ms]]...
                                [--adc <PB2|PB3|PB4|PB5|temp>=<volts>V|<reading>|<celsius>C[@<milliseconds>ms]]...
                                [--i2c 0:<address>=<device>]... [--spi 0=<device>[@<pin>]]...
                                [--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]... [--eeprom-file <file>] [--chip attiny85]

        Runs an ATtiny85's Intel HEX image (as chipsharp build -t attiny85 or -t digispark writes it) as
        node tools/avr-sim/run.mjs <image.hex> --chip attiny85 runs it (tools/avr-sim/attiny85.mjs says what it models and
        prints): the chip on its own at 8 MHz, or the Digispark at 16.5 MHz (--board digispark); its pins PB0-PB5 (the
        Digispark's P0-P5: --input takes either); Timer1's PWM on PB1 and PB4; the USI as an I2C or SPI controller with
        chipsim's devices on its bus; the ADC; the EEPROM; the watchdog; and the console, Console.Write's text sent bit by
        bit on a pin (PB3, the Digispark's P0; --console changes it), read as "CONSOLE: ..." lines. --chip is taken and not
        used (run.mjs's choice of this model). Exit code: 0 when the program ran, 1 when the image is not valid, 2 for
        wrong arguments, 3 when the program went wrong (BREAK, flash the image does not fill, an instruction the avr25
        core lacks) or the console's timing did.
        """;

    /// <summary>
    /// Runs <paramref name="arguments"/> (after the command's name); every line goes to <paramref name="output"/>. Returns
    /// attiny85.mjs's exit code; throws <see cref="UsageException"/> or <see cref="ImageException"/> for wrong arguments
    /// or an image that is not valid.
    /// </summary>
    public static int Run(IReadOnlyList<string> arguments, Action<string> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var options = Attiny85Options.Parse(arguments);
        var image = Attiny85Image.Load(options.Image);
        return new Attiny85Chip(options, image, output).Run();
    }

    /// <summary>The command line after "chipsim": attiny85, then attiny85.mjs's options. Returns the exit code.</summary>
    public static int Command(string[] arguments, TextWriter output, TextWriter errors)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        try
        {
            return Run(arguments[1..], output.WriteLine);
        }
        catch (UsageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            errors.WriteLine(Usage.Split('\n')[0]);
            return 2;
        }
        catch (ImageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            return 1;
        }
    }
}
