// ChipSharp's own (W6e P4): the options of the modules tools/rp2040-sim/run.mjs and tools/rp2350-sim/run.mjs both import
// (devices/buses.mjs and catalog.mjs's parsers, devices/ads1115.mjs's parseDeviceAnalog, devices/ws2812-pin.mjs,
// devices/lcd-pins.mjs, devices/pin-waves.mjs, devices/padauk-socket.mjs, uart-line.mjs) and --send's escapes, which the
// two run.mjs files write alike: parsed as those modules parse them, for both runners (Rp2040Run and Rp2350Run), moved
// out of Rp2040Run. A value that is not valid is a UsageException with the module's message, which each runner prints
// with its own usage.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;
using static ChipSharp.Simulators.Rp2.Rp2Text;

namespace ChipSharp.Simulators.Rp2;

/// <summary>The options both run.mjs files take from the same modules, parsed as those modules parse them.</summary>
internal static partial class Rp2Options
{
    // ---- the usage: the parts the modules give -------------------------------------------------------------------------
    public const string PIN_USAGE = "[--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]..."; // devices/ws2812-pin.mjs's
    public const string LCD_USAGE = "[--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]"; // devices/lcd-pins.mjs's
    public const string WAVE_USAGE = "[--wave <pin>=<hertz>[@<milliseconds>ms]]... [--loop <pin>,<pin>=<hertz>[@<milliseconds>ms]]..."; // devices/pin-waves.mjs's

    // devices/padauk-socket.mjs's
    public const string PADAUK_USAGE = "[--padauk <chip|empty>,pa3=<pin>,pa6=<pin>[,pa4=<pin>],vdd=<pin>x<gain>|<volts>V," +
        "vpp=<pin>x<gain>|<volts>V[,boost=<pin>][,rc=<ms>][,vdd-sense=<input>/<divider>[-<volts>]]" +
        "[,vpp-sense=<input>/<divider>[-<volts>]][,file=<file>]]";

    public const string UART_LINE_USAGE = "[--uart-timing] [--break <uart>[@<milliseconds>ms]]..."; // uart-line.mjs's

    /// <summary>uart-line.mjs's UART_LINE_OPTIONS.</summary>
    public static readonly string[] UART_LINE_OPTIONS = ["--uart-timing", "--break"];

    // ---- the devices the options name (their modules' tables, for the parsing) ----------------------------------------
    // devices/padauk-socket.mjs's KINDS: which kinds are flash chips
    private static readonly Dictionary<string, bool> PADAUK_FLASH_KINDS = new(StringComparer.Ordinal)
    {
        ["FLASH_1"] = true, ["FLASH_2"] = true, ["OTP1_2"] = false, ["OTP2_1"] = false, ["OTP2_2"] = false,
    };

    // devices/ws2812-pin.mjs's PIN_DEVICES, devices/lcd-pins.mjs's SIZES
    private static readonly string[] PIN_DEVICES = ["ws2812", "ws2812-classic", "sk6812rgbw"];
    private static readonly string[] LCD_SIZES = ["lcd1602", "lcd2004"];

    private const double MAX_HERTZ = 8_000_000; // devices/pin-waves.mjs's

    // JavaScript's '.' without the s flag: any character but a line terminator
    public const string Dot = @"[^\n\r\u2028\u2029]";

    // ---- the options' values ---------------------------------------------------------------------------------------------

    public sealed record DeviceAnalogOption(double Address, int Channel, double Volts, double? At);

    public sealed record PinOption(int Pin, string Device);

    public sealed record LcdOption(IReadOnlyList<int> Pins, string Device);

    public sealed record WaveOption(int Pin, double Hertz, double At);

    public sealed record LoopOption(int Clock, int Sample, double Hertz, double At);

    public sealed record PadaukSenseOption(double? Address, int? Channel, int? Adc, double Divider, double Offset, string Text);

    public sealed record PadaukSupplyOption(double? Volts, int? Pin, double Gain);

    public sealed record PadaukOption(PadaukChip? Chip, Dictionary<string, int> Pins, double Rc, Dictionary<string, PadaukSenseOption> Senses,
        int? Boost, string? File, PadaukSupplyOption? Vdd, PadaukSupplyOption? Vpp);

    public sealed record BreakOption(int Port, double At);

    /// <summary>uart-line.mjs's uartLineOptions(): --uart-timing, and the --break's.</summary>
    public sealed class UartLineOptions
    {
        public bool Timing { get; set; }

        public List<BreakOption> Breaks { get; } = [];
    }

    // ---- --send's text ---------------------------------------------------------------------------------------------------

    /// <summary>A match's time in milliseconds, or null (run.mjs's timeOf).</summary>
    public static double? TimeOf(Group milliseconds) => milliseconds.Success ? JsNumber(milliseconds.Value) : null;

    /// <summary>The bytes of --send's text: its UTF-8, with \r, \n, \t, \\ and \xHH as those bytes (run.mjs's unescape).</summary>
    public static List<byte> Unescape(string text)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                // Buffer.from(text[i], 'utf8'): one UTF-16 unit, so half a surrogate pair is U+FFFD's bytes
                bytes.AddRange(char.IsSurrogate(text[i]) ? [0xef, 0xbf, 0xbd] : Encoding.UTF8.GetBytes(text[i].ToString()));
                continue;
            }

            var next = text[++i];
            int? simple = next switch { 'r' => 0x0d, 'n' => 0x0a, 't' => 0x09, '\\' => 0x5c, _ => null };
            if (simple is not null)
            {
                bytes.Add((byte)simple.Value);
            }
            else if (next == 'x' && i + 3 <= text.Length && HexPairPattern().IsMatch(text.Substring(i + 1, 2)))
            {
                bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 2;
            }
            else
            {
                throw new UsageException($"--send: '\\{next}' is not one of \\r, \\n, \\t, \\\\ and \\xHH.");
            }
        }

        return bytes;
    }

    /// <summary>The bytes as --send takes them: printable ASCII as it is, the rest escaped (run.mjs's escaped).</summary>
    public static string Escaped(IEnumerable<byte> bytes) => string.Concat(bytes.Select(value => value switch
    {
        0x0d => "\\r",
        0x0a => "\\n",
        0x09 => "\\t",
        0x5c => "\\\\",
        >= 0x20 and < 0x7f => ((char)value).ToString(),
        _ => $"\\x{value.ToString("x2", CultureInfo.InvariantCulture)}",
    }));

    // ---- the options of the devices, parsed as their modules parse them -------------------------------------------

    /// <summary>
    /// devices/buses.mjs's parseBusOption: the device an --i2c or --spi value names, as the shared catalog parses it
    /// (catalog.mjs's parseI2cOption and parseSpiOption, with spi-parts.mjs's parts), for the chip's two buses and its
    /// GPIO0 to GPIO29 (catalog.mjs's pinOf: digits, at most 29); <paramref name="example"/> is the chip select its
    /// messages give (17 for the Pico, 9 for the RP2350-Zero).
    /// </summary>
    public static object ParseBusOption(string option, string value, string example)
    {
        int[] buses = [0, 1];
        return option == "--i2c" ? DeviceCatalog.ParseI2c(value, buses)
            : DeviceCatalog.ParseSpi(value, buses, example, text => DigitsPattern().IsMatch(text) && JsNumber(text) <= 29);
    }

    /// <summary>
    /// devices/catalog.mjs's quietPins: the chip selects whose highs and lows a simulator does not print (devices/spi-parts.mjs
    /// says of which parts: isQuietSpiPart).
    /// </summary>
    public static IEnumerable<int> QuietPins(List<object> options) =>
        options.OfType<BusDevice>().Where(option => option.Kind == "spi" && SpiParts.IsQuiet(option.Device))
            .Select(option => (int)JsNumber(option.Pin!));

    /// <summary>devices/ads1115.mjs's parseDeviceAnalog: null when the value names no device's input.</summary>
    public static DeviceAnalogOption? ParseDeviceAnalog(string? value)
    {
        if (value is null || !DeviceAnalogStartPattern().IsMatch(value))
        {
            return null;
        }

        var match = DeviceAnalogPattern().Match(value);
        var address = match.Success ? JsNumber(match.Groups[1].Value) : double.NaN;
        var volts = match.Success ? JsNumber(match.Groups[3].Value) : double.NaN;
        if (!match.Success || !(address >= 0x48 && address <= 0x4b) || !(volts >= -0.3 && volts <= 5.5))
        {
            throw new UsageException("--adc takes an ADS1115's address (0x48 to 0x4b), an input (A0 to A3) and volts (-0.3 to 5.5) " +
                $"for it, and maybe a time, e.g. 0x48:A0=1.25V or 0x48:A1=0.6V@100ms, not '{value}'.");
        }

        return new DeviceAnalogOption(address, (int)JsNumber(match.Groups[2].Value), volts, TimeOf(match.Groups[4]));
    }

    /// <summary>devices/ws2812-pin.mjs's parsePinOption.</summary>
    public static PinOption ParsePinOption(string? value, int pinCount)
    {
        var match = PinPattern().Match(value ?? "");
        if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || !PIN_DEVICES.Contains(match.Groups[2].Value))
        {
            throw new UsageException($"--pin takes a pin (0 to {pinCount - 1}) and a device on it ({string.Join(", ", PIN_DEVICES)}), " +
                $"e.g. 16=ws2812, not '{Str(value)}'.");
        }

        return new PinOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value);
    }

    /// <summary>devices/lcd-pins.mjs's parseLcdOption.</summary>
    public static LcdOption ParseLcdOption(string? value, Func<string, int?> pinOf)
    {
        var match = LcdPattern().Match(value ?? "");
        var pins = match.Success ? match.Groups[1].Value.Split(',').Select(pinOf).ToList() : [];
        if (!match.Success || !LCD_SIZES.Contains(match.Groups[2].Value) || pins.Count < 6 || pins.Count > 7 || pins.Contains(null) ||
            pins.Distinct().Count() != pins.Count)
        {
            throw new UsageException("--lcd takes the pins of RS, E, D4, D5, D6, D7 and maybe the backlight, all different, and a " +
                $"display ({string.Join(", ", LCD_SIZES)}), e.g. 12,11,5,4,3,2=lcd1602, not '{Str(value)}'.");
        }

        return new LcdOption([.. pins.Select(pin => pin!.Value)], match.Groups[2].Value);
    }

    private static double? HertzOf(string text)
    {
        var hertz = JsNumber(text);
        return double.IsFinite(hertz) && hertz >= 0 && hertz <= MAX_HERTZ ? hertz : null;
    }

    /// <summary>devices/pin-waves.mjs's parseWaveOption.</summary>
    public static WaveOption ParseWaveOption(string? value, int pinCount)
    {
        var match = WavePattern().Match(value ?? "");
        var hertz = match.Success ? HertzOf(match.Groups[2].Value) : null;
        if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || hertz is null)
        {
            throw new UsageException($"--wave takes a pin (0 to {pinCount - 1}), a frequency in hertz up to {JsText.Number(MAX_HERTZ)} " +
                $"and maybe a time, e.g. 16=286000 or 16=1000@10ms (0 stops it), not '{Str(value)}'.");
        }

        return new WaveOption((int)JsNumber(match.Groups[1].Value), hertz.Value, match.Groups[3].Success ? JsNumber(match.Groups[3].Value) : 0);
    }

    /// <summary>devices/pin-waves.mjs's parseLoopOption.</summary>
    public static LoopOption ParseLoopOption(string? value, int pinCount)
    {
        var match = LoopPattern().Match(value ?? "");
        var hertz = match.Success ? HertzOf(match.Groups[3].Value) : null;
        if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || JsNumber(match.Groups[2].Value) >= pinCount || hertz is null)
        {
            throw new UsageException($"--loop takes the clock pin and the sample pin (0 to {pinCount - 1}), the part's clock in hertz " +
                $"up to {JsText.Number(MAX_HERTZ)} and maybe a time, e.g. 16,17=2000000 (0 stops it), not '{Str(value)}'.");
        }

        return new LoopOption((int)JsNumber(match.Groups[1].Value), (int)JsNumber(match.Groups[2].Value), hertz.Value,
            match.Groups[4].Success ? JsNumber(match.Groups[4].Value) : 0);
    }

    /// <summary>devices/padauk-socket.mjs's parsePadaukOption.</summary>
    public static PadaukOption ParsePadaukOption(string? value, Func<string, int?> pinOf, Func<string, int?> adcOf)
    {
        var parts = (value ?? "").Split(',');
        var name = parts[0].ToLowerInvariant();
        UsageException Wrong(string why) => new($"--padauk {why}, e.g. pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,boost=7," +
            $"vdd-sense=26/6,vpp-sense=27/6 (the chips: {string.Join(", ", PadaukSocket.Chips.Keys.Append("empty"))}), not '{Str(value)}'.");
        if (name != "empty" && !PadaukSocket.Chips.ContainsKey(name))
        {
            throw Wrong("takes a chip first");
        }

        var config = new PadaukOption(name == "empty" ? null : PadaukSocket.Chips[name], new Dictionary<string, int>(StringComparer.Ordinal),
            0.47, new Dictionary<string, PadaukSenseOption>(StringComparer.Ordinal), null, null, null, null);
        foreach (var part in parts.Skip(1))
        {
            var match = PadaukKeyPattern().Match(part);
            if (!match.Success)
            {
                throw Wrong($"takes key=value after the chip ('{part}')");
            }

            var key = match.Groups[1].Value;
            var text = match.Groups[2].Value;
            if (key is "pa3" or "pa6" or "pa4" or "boost")
            {
                var pin = pinOf(text) ?? throw Wrong($"has no pin '{text}' for {key}");
                if (key == "boost")
                {
                    config = config with { Boost = pin };
                }
                else
                {
                    config.Pins[key] = pin;
                }
            }
            else if (key is "vdd" or "vpp")
            {
                var fixedVolts = PadaukFixedPattern().Match(text);
                var driven = PadaukDrivenPattern().Match(text);
                var pin = driven.Success ? pinOf(driven.Groups[1].Value) : null;
                PadaukSupplyOption supply;
                if (fixedVolts.Success)
                {
                    supply = new PadaukSupplyOption(JsNumber(fixedVolts.Groups[1].Value), null, 1);
                }
                else if (pin is not null)
                {
                    supply = new PadaukSupplyOption(null, pin, JsNumber(driven.Groups[2].Value));
                }
                else
                {
                    throw Wrong($"takes {key}=<pin>x<gain> or {key}=<volts>V ('{text}')");
                }

                config = key == "vdd" ? config with { Vdd = supply } : config with { Vpp = supply };
            }
            else if (key == "rc")
            {
                var ms = JsNumber(text);
                if (!(ms >= 0 && ms <= 100))
                {
                    throw Wrong($"takes rc=<milliseconds> from 0 to 100 ('{text}')");
                }

                config = config with { Rc = ms };
            }
            else if (key is "vdd-sense" or "vpp-sense")
            {
                var sense = PadaukSensePattern().Match(text);
                var device = sense.Success ? PadaukSenseDevicePattern().Match(sense.Groups[1].Value) : Match.Empty;
                var adc = !sense.Success || device.Success ? null : adcOf(sense.Groups[1].Value);
                if (!sense.Success || (!device.Success && adc is null) || !(JsNumber(sense.Groups[2].Value) > 0))
                {
                    throw Wrong($"takes {key}=<analog input or ADS1115 channel, e.g. 26 or 0x48:A0>/<divider>[-<volts>] ('{text}')");
                }

                config.Senses[key[..3]] = new PadaukSenseOption(
                    device.Success ? JsNumber(device.Groups[1].Value) : null,
                    device.Success ? (int)JsNumber(device.Groups[2].Value) : null,
                    device.Success ? null : adc,
                    JsNumber(sense.Groups[2].Value),
                    sense.Groups[3].Success ? JsNumber(sense.Groups[3].Value) : 0,
                    sense.Groups[1].Value);
            }
            else if (key == "file")
            {
                config = config with { File = text };
            }
            else
            {
                throw Wrong($"has no key '{key}'");
            }
        }

        if (!config.Pins.ContainsKey("pa3") || !config.Pins.ContainsKey("pa6") || config.Vdd is null || config.Vpp is null)
        {
            throw Wrong("needs pa3, pa6, vdd and vpp");
        }

        if (config.Chip is not null && !PADAUK_FLASH_KINDS[config.Chip.Kind] && !config.Pins.ContainsKey("pa4"))
        {
            throw Wrong($"needs pa4 for an OTP chip ({config.Chip.Name})");
        }

        return config;
    }

    /// <summary>uart-line.mjs's parseUartLineOption: an error's text, or null.</summary>
    public static string? ParseUartLineOption(string arg, string? value, UartLineOptions options)
    {
        if (arg == "--uart-timing")
        {
            options.Timing = true;
            return null;
        }

        var match = BreakPattern().Match(value ?? "");
        if (!match.Success)
        {
            return $"--break takes a UART (0 or 1) and maybe a time, e.g. 1 or 1@10ms, not '{Str(value)}'.";
        }

        options.Breaks.Add(new BreakOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Success ? JsNumber(match.Groups[2].Value) : 0));
        return null;
    }

    // ---- the patterns: the modules' regular expressions, as JavaScript reads them ([0-9] for \d, \z for $, Dot for '.'
    // without the s flag) ------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"^[0-9a-fA-F]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexPairPattern();

    /// <summary>/^\d+$/.</summary>
    [GeneratedRegex(@"^[0-9]+\z", RegexOptions.CultureInvariant)]
    public static partial Regex DigitsPattern();

    /// <summary>/^(26|27|28|29)$/: an analog pin.</summary>
    [GeneratedRegex(@"^(26|27|28|29)\z", RegexOptions.CultureInvariant)]
    public static partial Regex AnalogPinPattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceAnalogStartPattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A([0-3])=(-?[0-9]+(?:\.[0-9]+)?)V(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceAnalogPattern();

    [GeneratedRegex(@"^([0-9]+)=([a-z0-9-]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"^([A-Za-z0-9,]+)=([a-z0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex LcdPattern();

    [GeneratedRegex(@"^([0-9]+)=([0-9]+(?:\.[0-9]+)?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex WavePattern();

    [GeneratedRegex(@"^([0-9]+),([0-9]+)=([0-9]+(?:\.[0-9]+)?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoopPattern();

    [GeneratedRegex(@"^([a-z0-9-]+)=(" + Dot + @"+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukKeyPattern();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)V\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukFixedPattern();

    [GeneratedRegex(@"^(" + Dot + @"+)x([0-9]+(?:\.[0-9]+)?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukDrivenPattern();

    [GeneratedRegex(@"^(" + Dot + @"+)/([0-9]+(?:\.[0-9]+)?)(?:-([0-9]+(?:\.[0-9]+)?))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukSensePattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A([0-3])\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukSenseDevicePattern();

    [GeneratedRegex(@"^([01])(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex BreakPattern();
}
