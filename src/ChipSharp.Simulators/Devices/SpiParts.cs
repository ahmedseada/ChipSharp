using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The simulated SPI parts whose --spi options take more than a chip select: values that change with time, or more pins (a
/// display's DC, an e-paper's BUSY, a touch controller's PENIRQ), as tools/rp2040-sim/devices/spi-parts.mjs has them.
/// <see cref="DeviceCatalog"/> hands an --spi value to <see cref="Parse"/> first and attaches the device with
/// <see cref="Attach"/>:
/// <code>
/// --spi &lt;bus&gt;=max6675@&lt;cs&gt;[=&lt;temperature&gt;]     a thermocouple converter (Thermocouples.cs): 25.75, or open
/// --spi &lt;bus&gt;=max31855@&lt;cs&gt;[=&lt;temperature&gt;]    the same: -0.25, or 100.75/25.0625 with the chip's own temperature
///                                              after the /, or open, gnd or vcc for the thermocouple
/// --spi &lt;bus&gt;=xpt2046@&lt;cs&gt;[,&lt;irq&gt;][=&lt;touch&gt;]   a resistive touch screen (Xpt2046.cs): pressed at 1200/3000/400
///                                              (x, y, the contact's ohms), or up
/// --spi &lt;bus&gt;=pcd8544@&lt;cs&gt;,&lt;dc&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   the Nokia 5110's 84x48 LCD (Pcd8544.cs), and a file for
///                                              its picture at the end of the run
/// --spi &lt;bus&gt;=ssd1680-213@&lt;cs&gt;,&lt;dc&gt;,&lt;reset&gt;,&lt;busy&gt;[=&lt;file.png&gt;]   an e-paper panel behind an SSD1680
///                                              (Ssd1680.cs), the 2.13-inch one (ssd1680-290: the 2.9-inch one), and a
///                                              file for what it shows, written at each refresh
/// --spi &lt;bus&gt;=gc9a01@&lt;cs&gt;,&lt;dc&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   a round 240x240 colour TFT (Gc9a01.cs), and a file for its
///                                              picture at the end of the run
/// --spi &lt;bus&gt;=pn532@&lt;ss&gt;[=&lt;card&gt;]              an NFC reader (Pn532.cs), and what it is held to: ntag, none, classic,
///                                              bank, long, blank, evil, records, badsum or mute
/// --spi &lt;bus&gt;=w5500@&lt;cs&gt;[,&lt;reset&gt;][=&lt;word&gt;,...]   an Ethernet chip whose sockets are sockets of the PC (W5500.cs),
///                                              with its words: 80:8080,lease:20,unplug@2000ms,...
/// --spi &lt;bus&gt;=ili9488@&lt;cs&gt;,&lt;dc&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   a 320x480 colour TFT (LargeTft.cs), three bytes a pixel,
///                                              and a file for its picture at the end of the run (ili9488-ips: an IPS panel)
/// --spi &lt;bus&gt;=st7796@&lt;cs&gt;,&lt;dc&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   the same behind an ST7796S, two bytes a pixel (st7796-ips:
///                                              an IPS panel; st7796-mirrored: one whose columns run the other way too)
/// --spi &lt;bus&gt;=ili9341@&lt;cs&gt;,&lt;dc&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   a smaller colour TFT (LargeTft.cs, whose Panels has them
///                                              all: ili9341, st7789 and st7735, and their other glasses)
/// --spi &lt;bus&gt;=ili9341-3wire@&lt;cs&gt;[,&lt;reset&gt;][=&lt;file.png&gt;]   the same by its 3-wire interface, with no D/C pin
///                                              (ThreeWire.cs): each of those panels, with -3wire after its name
/// --spi &lt;bus&gt;=sx1262@&lt;cs&gt;,&lt;busy&gt;[,&lt;reset&gt;[,&lt;dio1&gt;]]=&lt;hertz&gt;[,&lt;spreading factor&gt;,&lt;kHz&gt;][,tcxo&lt;millivolts&gt;]   a
///                                              LoRa radio and a second one in the air (Sx1262.cs): each packet a line
/// </code>
/// A value is a list, each from its simulated time on: 25,open@500ms,30@1200ms. Each model is written from the part's
/// datasheet, by the same hand as the driver it is for: it shows that the program and the driver work together on the
/// chip's bus, not that the datasheet was read right. Only a real board shows that. A quiet part's chip select is not
/// printed (<see cref="IsQuiet"/>, <see cref="GpioPort.Quiet"/>): a program asks the W5500 many thousand times a second.
/// </summary>
public static partial class SpiParts
{
    /// <summary>
    /// Each part: its pins after '@' in order (one that ends with '?' may be left out), whether its value is a timeline (else
    /// a file's name, or words of the part's own), the value it starts from, its usage; whether it takes its words (given
    /// what follows '=', or null for nothing), and whether its chip select goes unprinted.
    /// </summary>
    private sealed record Part(string[] Pins, Func<string, bool>? Valid, string Initial, string Usage, Func<string?, bool>? Words = null,
        bool Quiet = false);

    private static readonly Dictionary<string, Part> Parts = WithPanels(new(StringComparer.Ordinal)
    {
        ["max6675"] = new(["cs"], text => Timeline.Parse(text, Max6675.Parse) is not null, "25",
            "max6675@<cs>[=<celsius|open>[@<ms>ms],...]"),
        ["max31855"] = new(["cs"], text => Timeline.Parse(text, Max31855.Parse) is not null, "25",
            "max31855@<cs>[=<celsius|open|gnd|vcc>[/<chip celsius>][@<ms>ms],...]"),
        ["xpt2046"] = new(["cs", "irq?"], text => Timeline.Parse(text, Xpt2046.ParseTouch) is not null, "up",
            "xpt2046@<cs>[,<irq>][=<x>/<y>/<ohms>|up[@<ms>ms],...]"),
        ["pcd8544"] = new(["cs", "dc", "reset?"], null, "", "pcd8544@<cs>,<dc>[,<reset>][=<file.png>]"),
        ["gc9a01"] = new(["cs", "dc", "reset?"], null, "", "gc9a01@<cs>,<dc>[,<reset>][=<file.png>]"),
        ["pn532"] = new(["ss"], text => Timeline.Parse(text, Pn532Card) is not null, "ntag",
            $"pn532@<ss>[=<ntag|{string.Join('|', Pn532.Options)}>]"),
        ["w5500"] = new(["cs", "reset?"], null, "",
            "w5500@<cs>[,<reset>][=<port>:<PC port>|lease:<s>|nodhcp|dhcp|taken|unplug|plug|restart|any[@<ms>ms],...]",
            words => W5500.ParseWords(words) is not null, Quiet: true),
        ["ili9488"] = Tft("ili9488"),
        ["ili9488-ips"] = Tft("ili9488-ips"),
        ["st7796"] = Tft("st7796"),
        ["st7796-ips"] = Tft("st7796-ips"),
        ["st7796-mirrored"] = Tft("st7796-mirrored"),
        ["sx1262"] = new(["cs", "busy", "reset?", "dio1?"], null, "",
            "sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<factor>,<kHz>][,tcxo<millivolts>]", words => Sx1262.ParseOther(words) is not null),
        ["ssd1680-213"] = new(["cs", "dc", "reset", "busy"], null, "", "ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>]"),
        ["ssd1680-290"] = new(["cs", "dc", "reset", "busy"], null, "", "ssd1680-290@<cs>,<dc>,<reset>,<busy>[=<file.png>]"),
    });

    /// <summary>
    /// The parts' usages, as the option's usage lists them: each once (the panels of LargeTft.cs share two), in the
    /// parts' order (spi-parts.mjs's SPI_PARTS_USAGE).
    /// </summary>
    public static string Usage { get; } = string.Join('|', Once(Parts.Values.Select(part => part.Usage)));

    /// <summary>The parts by the names the option takes.</summary>
    public static IReadOnlyCollection<string> Names => Parts.Keys;

    public static bool IsPart(string device) => Parts.ContainsKey(device);

    /// <summary>
    /// Whether the part's chip select goes unprinted (spi-parts.mjs's isQuietSpiPart): a part that a program asks many
    /// thousand times a second would leave nothing else to see.
    /// </summary>
    public static bool IsQuiet(string device) => Parts.TryGetValue(device, out var part) && part.Quiet;

    /// <summary>
    /// What an --spi value names when it is one of these parts: its pins (as the chip names them, the first the chip
    /// select) and its file or values (in <see cref="BusDevice.File"/>); null when it is another device's; a
    /// <see cref="UsageException"/> when it is one of them and not valid.
    /// </summary>
    public static BusDevice? Parse(string value) => Parse(value, null, null);

    /// <summary>
    /// What an --spi value names when it is one of these parts, for a chip with the SPI buses <paramref name="buses"/> and
    /// the pins <paramref name="isPin"/> takes (when the chip is known), as spi-parts.mjs's parseSpiPart checks them: null
    /// when it is another device's; a <see cref="UsageException"/> when it is one of them and not valid.
    /// </summary>
    public static BusDevice? Parse(string value, IReadOnlyList<int>? buses, Func<string, bool>? isPin)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = PartPattern().Match(value);
        if (!match.Success || !Parts.TryGetValue(match.Groups[2].Value, out var part))
        {
            return null;
        }

        var name = match.Groups[2].Value;
        var pins = (match.Groups[3].Success ? match.Groups[3].Value : "").Split(',')
            .Select(text => PinPattern().IsMatch(text) && (isPin is null || isPin(text)) ? text.ToUpperInvariant() : null).ToList();
        var needed = part.Pins.Count(role => !role.EndsWith('?'));
        var text = match.Groups[4].Success ? match.Groups[4].Value : null;
        if (!int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var bus) || (buses is not null && !buses.Contains(bus)) ||
            pins.Count < needed ||
            pins.Count > part.Pins.Length || pins.Contains(null) || (part.Valid is { } valid && !valid(text ?? part.Initial)) ||
            (part.Words is { } words && !words(text)))
        {
            throw new UsageException($"--spi takes for a {name} <bus>={part.Usage}, not '{value}'.");
        }

        while (pins.Count < part.Pins.Length)
        {
            pins.Add(null);
        }

        return new BusDevice("spi", bus, name, Pin: pins[0], File: text, Pins: pins);
    }

    /// <summary>Puts the part an option of <see cref="Parse"/>'s names on the bus, selected by its first pin, told when that pin goes high.</summary>
    public static void Attach(SimulatedChip chip, SpiBus bus, BusDevice option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(pin);
        var part = Parts[option.Device];
        var pins = (option.Pins ?? [option.Pin]).Select(name => name is null ? ((GpioPort Port, int Bit)?)null : pin(name)).ToList();
        var cs = pins[0]!.Value;
        (GpioPort Port, int Bit)? Role(string role) => pins[Array.FindIndex(part.Pins, name => name.TrimEnd('?') == role)];
        var values = option.File ?? part.Initial;
        ISpiDevice device = option.Device switch
        {
            "max6675" => new Max6675(Timeline.Parse(values, Max6675.Parse)!, chip, bus.Report),
            "max31855" => new Max31855(Timeline.Parse(values, Max31855.Parse)!, chip, bus.Report),
            "xpt2046" => new Xpt2046(Timeline.Parse(values, Xpt2046.ParseTouch)!, Role("irq"), chip, bus.Report),
            "pcd8544" => new Pcd8544(Role("dc")!.Value, Role("reset"), option.File, chip, bus.Report),
            "gc9a01" => new Gc9a01(Role("dc")!.Value, Role("reset"), option.File, chip, bus.Report),
            "pn532" => new Pn532OnSpi(chip, bus.Report, Timeline.Parse(values, Pn532Card)![0].Value),
            "w5500" => new W5500(W5500.ParseWords(option.File)!, Role("reset"), chip, bus.Report),
            "ili9488" or "ili9488-ips" => new LargeTft("ILI9488", new(Inverted: option.Device == "ili9488-ips"), DcLevel(Role("dc")!.Value),
                Role("reset"), option.File, chip, bus.Report),
            "st7796" or "st7796-ips" or "st7796-mirrored" => new LargeTft("ST7796",
                new(Inverted: option.Device != "st7796", Mirrored: option.Device == "st7796-mirrored"), DcLevel(Role("dc")!.Value), Role("reset"),
                option.File, chip, bus.Report),
            var name when Panel(name) is { } panel => name.EndsWith("-3wire", StringComparison.Ordinal)
                ? new ThreeWire(dc => new LargeTft(panel.Chip, panel.Glass, dc, Role("reset"), option.File, chip, bus.Report), bus.Report)
                : new LargeTft(panel.Chip, panel.Glass, DcLevel(Role("dc")!.Value), Role("reset"), option.File, chip, bus.Report),
            "sx1262" => new Sx1262(Sx1262.ParseOther(option.File)!, Role("busy")!.Value, Role("reset"), Role("dio1"), chip, bus.Report),
            _ => new Ssd1680(option.Device == "ssd1680-213" ? (122, 250) : (128, 296), Role("dc")!.Value, Role("reset")!.Value,
                Role("busy")!.Value, option.File, chip, bus.Report),
        };
        DeviceCatalog.WatchLatch(chip, cs, device.Deselect);
        bus.Add(device, cs);
        if (part.Quiet)
        {
            // its chip select's highs and lows go unprinted (run.mjs's quietPins), on a chip that prints its pins through GpioPort
            cs.Port.Quiet |= (byte)(1 << cs.Bit);
        }
    }

    // A 320x480 TFT (LargeTft.cs): its pins and its usage, as spi-parts.mjs makes the five.
    private static Part Tft(string name) => new(["cs", "dc", "reset?"], null, "", $"{name}@<cs>,<dc>[,<reset>][=<file.png>]");

    // The table with LargeTft.cs's panels after the 320x480 TFTs, each by its name with a D/C pin and by its name and -3wire
    // with none (ThreeWire.cs), their usages naming them all (spi-parts.mjs's TFT_NAMES), as spi-parts.mjs makes them.
    private static Dictionary<string, Part> WithPanels(Dictionary<string, Part> parts)
    {
        var names = $"<{string.Join('|', LargeTft.Panels.Select(panel => panel.Name))}>";
        var all = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var (name, part) in parts)
        {
            all.Add(name, part);
            if (name == "st7796-mirrored")
            {
                foreach (var panel in LargeTft.Panels)
                {
                    all.Add(panel.Name, new(["cs", "dc", "reset?"], null, "", $"{names}@<cs>,<dc>[,<reset>][=<file.png>]"));
                    all.Add($"{panel.Name}-3wire", new(["cs", "reset?"], null, "", $"{names}-3wire@<cs>[,<reset>][=<file.png>]"));
                }
            }
        }

        return all;
    }

    // The panel of LargeTft.cs a part's name is, with or without -3wire; null for another part.
    private static (string Name, string Chip, TftGlass Glass)? Panel(string device)
    {
        var name = device.EndsWith("-3wire", StringComparison.Ordinal) ? device[..^"-3wire".Length] : device;
        foreach (var panel in LargeTft.Panels)
        {
            if (panel.Name == name)
            {
                return panel;
            }
        }

        return null;
    }

    // Each text once, where it first comes.
    private static IEnumerable<string> Once(IEnumerable<string> texts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return texts.Where(seen.Add);
    }

    // What a display reads as its D/C pin's level: whether the program drives the pin high.
    private static Func<bool> DcLevel((GpioPort Port, int Bit) pin) => () => Level(pin);

    // A card the PN532 on SPI may be held to (spi-parts.mjs's parse for it: ntag or one of PN532_OPTIONS); null for another.
    private static string? Pn532Card(string text) => text == "ntag" || Pn532.Options.Contains(text) ? text : null;

    /// <summary>Whether the program drives a pin high (spi-parts.mjs's pins.level).</summary>
    internal static bool Level((GpioPort Port, int Bit) pin) => pin.Port.Chip.DrivenHigh(pin.Port, pin.Bit);

    /// <summary>Drives a pin from outside, as an --input does (spi-parts.mjs's pins.drive).</summary>
    internal static void Drive((GpioPort Port, int Bit) pin, bool high) => pin.Port.DriveFromOutside(pin.Bit, high);

    // the bus's digits ASCII only, as JavaScript's \d is
    [GeneratedRegex(@"^([0-9]+)=([a-z0-9-]+)(?:@([A-Za-z0-9,]+))?(?:=(.+))?\z")]
    private static partial Regex PartPattern();

    [GeneratedRegex(@"^[A-Za-z]*\d+\z")]
    private static partial Regex PinPattern();
}
