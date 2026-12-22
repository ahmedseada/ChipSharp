using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>An --lcd: the pins of RS, E, D4 to D7 and maybe the backlight, as the chip names them, and the display (lcd1602, lcd2004).</summary>
public sealed record LcdPinsOption(IReadOnlyList<string> Pins, string Device);

/// <summary>
/// A character LCD wired straight to a chip's pins, with no I2C backpack: the HD44780 of <see cref="Lcd"/> (Hitachi
/// ADE-207-272) with RS, E and D4 to D7 on six pins, RW on GND, and maybe a pin that lights the backlight when high, as
/// tools/rp2040-sim/devices/lcd-pins.mjs models it, for the --lcd option:
/// <code>
/// --lcd &lt;rs&gt;,&lt;e&gt;,&lt;d4&gt;,&lt;d5&gt;,&lt;d6&gt;,&lt;d7&gt;[,&lt;backlight&gt;]=&lt;lcd1602|lcd2004&gt;     e.g. --lcd PD2,PD3,PC4,PC5,PC6,PC7=lcd1602
/// </code>
/// It prints what <see cref="Lcd"/> prints ("LCD pins" for its name: its rows once it settles, the backlight, the display
/// off, a write lost because it came while the display was busy), and holds each pulse of E to the datasheet's "Bus
/// Timing Characteristics", write operation, at 2.7 to 4.5 V (the slower of its two tables), a line once for each kind it
/// finds too short:
/// <code>
/// LCD pins E high 125 ns: PWEH is at least 450 ns
/// </code>
/// RS set before E rises, tAS 60 ns; E high, PWEH 450 ns; from one rise of E to the next, tcycE 1000 ns; the data set
/// before E falls, tDSW 195 ns; RS held after E falls, tAH 20 ns; the data held after it, tH 10 ns. With no backlight pin
/// the backlight is on, wired to the supply. Each pin's changes are the display's, not printed (<see cref="GpioPort.Quiet"/>),
/// as the Node.js simulators leave a pin with a device unprinted.
/// </summary>
public sealed partial class LcdOnPins : Lcd
{
    private static readonly Dictionary<string, (int Columns, int Rows)> Sizes = new(StringComparer.Ordinal)
    {
        ["lcd1602"] = (16, 2),
        ["lcd2004"] = (20, 4),
    };

    private static readonly string[] Roles = ["rs", "e", "d4", "d5", "d6", "d7", "light"];

    // each role's output of the PCF8574 that Lcd has in front of its HD44780: P0 RS, P2 E, P3 the backlight, P4 to P7 D4
    // to D7 (P1, RW, stays 0)
    private static readonly Dictionary<string, int> Bits = new(StringComparer.Ordinal)
    {
        ["rs"] = 0x01,
        ["e"] = 0x04,
        ["light"] = 0x08,
        ["d4"] = 0x10,
        ["d5"] = 0x20,
        ["d6"] = 0x40,
        ["d7"] = 0x80,
    };

    private readonly HashSet<string> _said = [];
    private double _rsChanged = double.NegativeInfinity;
    private double _dataChanged = double.NegativeInfinity;
    private double _rose = double.NegativeInfinity;
    private double _fell = double.NegativeInfinity;

    /// <summary>A display of the size <paramref name="device"/> names, on <paramref name="pins"/> pins (7: with the backlight's).</summary>
    public LcdOnPins(int pins, string device, SimulatedChip chip, Action<string> log)
        : base("LCD pins", Sizes[device].Columns, Sizes[device].Rows, chip, log) => Port = pins < 7 ? Bits["light"] : 0;

    /// <summary>The usage of the option.</summary>
    public static string Usage { get; } = $"[--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<{string.Join('|', Sizes.Keys)}>]";

    /// <summary>What an --lcd value names, e.g. "PD2,PD3,PC4,PC5,PC6,PC7=lcd1602"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static LcdPinsOption Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = LcdPattern().Match(value);
        var pins = match.Success ? match.Groups[1].Value.Split(',').Select(text => PinPattern().IsMatch(text) ? text.ToUpperInvariant() : null).ToList() : [];
        if (!match.Success || !Sizes.ContainsKey(match.Groups[2].Value) || pins.Count is < 6 or > 7 || pins.Contains(null) ||
            pins.Distinct().Count() != pins.Count)
        {
            throw Wrong(value);
        }

        return new LcdPinsOption(pins!, match.Groups[2].Value);
    }

    /// <summary>
    /// Puts the display of <paramref name="option"/> (none: nothing) on its pins of <paramref name="chip"/>; returns what the
    /// run calls at its end, which prints what has not settled yet.
    /// </summary>
    public static Action Attach(SimulatedChip chip, LcdPinsOption? option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(pin);
        if (option is null)
        {
            return () => { };
        }

        var pins = option.Pins.Select(pin).ToList();
        if (pins.Distinct().Count() != pins.Count)
        {
            throw Wrong($"{string.Join(',', option.Pins)}={option.Device}");
        }

        var lcd = new LcdOnPins(pins.Count, option.Device, chip, chip.Print);
        for (var i = 0; i < pins.Count; i++)
        {
            var (port, bit) = pins[i];
            var role = Roles[i];
            port.Quiet |= (byte)(1 << bit);
            chip.PinLevelChanged += (changed, changedBit, high) =>
            {
                if (changed == port && changedBit == bit)
                {
                    lcd.Pin(role, high);
                }
            };
        }

        return lcd.Finish;
    }

    /// <summary>A pin's level changed: the outputs it stands for on the backpack, after the times of E's edges.</summary>
    public void Pin(string role, bool high)
    {
        var now = Chip.Nanoseconds;
        var port = high ? Port | Bits[role] : Port & ~Bits[role];
        if (port == Port)
        {
            return;
        }

        if (role == "e" && high)
        {
            Hold("RS set", now - _rsChanged, "tAS", 60);
            Hold("E up again after", now - _rose, "tcycE", 1000);
            _rose = now;
        }
        else if (role == "e")
        {
            Hold("E high", now - _rose, "PWEH", 450);
            Hold("the data set", now - _dataChanged, "tDSW", 195);
            _fell = now;
        }
        else if (role == "rs")
        {
            Hold("RS held", now - _fell, "tAH", 20);
            _rsChanged = now;
        }
        else if (role != "light")
        {
            Hold("the data held", now - _fell, "tH", 10);
            _dataChanged = now;
        }

        Write((byte)port);
    }

    private static UsageException Wrong(string value) =>
        new($"--lcd takes the pins of RS, E, D4, D5, D6, D7 and maybe the backlight, all different, and a display " +
            $"({string.Join(", ", Sizes.Keys)}), e.g. 12,11,5,4,3,2=lcd1602, not '{value}'.");

    // A line for a time shorter than the datasheet's, once for each kind.
    private void Hold(string what, double nanoseconds, string name, int least)
    {
        if (nanoseconds < least && _said.Add(name))
        {
            Log(string.Create(CultureInfo.InvariantCulture,
                $"{Label} {what} {JsText.Number(JsText.Round(nanoseconds))} ns: {name} is at least {least} ns"));
        }
    }

    [GeneratedRegex(@"^([A-Za-z0-9,]+)=([a-z0-9]+)\z")]
    private static partial Regex LcdPattern();

    [GeneratedRegex(@"^[A-Za-z]*\d+\z")]
    private static partial Regex PinPattern();
}
