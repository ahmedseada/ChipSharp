using System.Globalization;
using System.Text.Json.Nodes;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Wokwi circuit of an Arduino example (its diagram.json): the parts, where their pins are and the way each points,
/// and the wires, each checked as Wokwi draws it. The Uno's and the Nano's examples (UnoExampleTests, NanoExampleTests)
/// read theirs with it.
/// </summary>
internal sealed class WokwiCircuit(List<WokwiCircuit.Part> parts, List<WokwiCircuit.Wire> wires)
{
    public List<Part> Parts { get; } = parts;

    public List<Wire> Wires { get; } = wires;

    /// <summary>
    /// Where the pins of the parts the examples use are, from the part's top left corner, and how big each part is, in
    /// Wokwi's pixels (wokwi-elements: arduino-uno-element.ts, arduino-nano-element.ts, led-element.ts,
    /// pushbutton-element.ts, 7segment-element.ts of one digit with its pins drawn from the top, lcd1602-element.ts with
    /// "pins": "i2c", ds1307-element.ts, servo-element.ts, potentiometer-element.ts; 3.78 pixels a mm); and the way each
    /// pin points: a wire leaves it that way.
    /// </summary>
    public static readonly Dictionary<string, (double Width, double Height, Dictionary<string, (double X, double Y, string Exit)> Pins)>
        Geometry = new()
        {
            ["wokwi-arduino-uno"] = (274.3, 201.6, UnoPins()),
            ["wokwi-arduino-nano"] = (169.72, 67.28, NanoPins()),
            ["wokwi-led"] = (40, 50, new() { ["A"] = (25, 42, "down"), ["C"] = (15, 42, "down") }),
            ["wokwi-pushbutton"] = (67.3, 45.4, new()
            {
                ["1.l"] = (0, 13, "left"), ["2.l"] = (0, 32, "left"), ["1.r"] = (67, 13, "right"), ["2.r"] = (67, 32, "right"),
            }),
            ["wokwi-7segment"] = (47.43, 83.15, SevenSegmentPins()),
            ["wokwi-lcd1602"] = (302.36, 136.06, new()
            {
                ["GND"] = (4, 32, "left"), ["VCC"] = (4, 41.5, "left"), ["SDA"] = (4, 51, "left"), ["SCL"] = (4, 60.5, "left"),
            }),
            ["wokwi-ds1307"] = (97.51, 83.95, new()
            {
                ["GND"] = (9.5, 15, "left"), ["5V"] = (9.5, 25, "left"), ["SDA"] = (9.5, 34.5, "left"),
                ["SCL"] = (9.5, 44, "left"), ["SQW"] = (9.5, 54, "left"),
            }),
            ["wokwi-servo"] = (170.08, 119.55, new()
            {
                ["GND"] = (0, 50, "left"), ["V+"] = (0, 59.5, "left"), ["PWM"] = (0, 69, "left"),
            }),
            ["wokwi-potentiometer"] = (75.59, 75.59, new()
            {
                ["GND"] = (29, 68.5, "down"), ["SIG"] = (39, 68.5, "down"), ["VCC"] = (49, 68.5, "down"),
            }),
        };

    /// <summary>The GND pins each board joins inside itself.</summary>
    private static readonly Dictionary<string, string[]> BoardGrounds = new()
    {
        ["wokwi-arduino-uno"] = ["GND.1", "GND.2", "GND.3"],
        ["wokwi-arduino-nano"] = ["GND.1", "GND.2"],
    };

    public static WokwiCircuit Read(string path)
    {
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        static double Number(JsonNode? node) => node?.GetValue<double>() ?? 0;
        return new WokwiCircuit(
            [
                .. json["parts"]!.AsArray().Select(part => new Part(part!["type"]!.GetValue<string>(),
                    part["id"]!.GetValue<string>(), Number(part["left"]), Number(part["top"]), (int)Number(part["rotate"]),
                    part["attrs"]!.AsObject().ToDictionary(attribute => attribute.Key, attribute => attribute.Value!.ToString()))),
            ],
            [
                .. json["connections"]!.AsArray().Select(wire => new Wire(wire![0]!.GetValue<string>(),
                    wire[1]!.GetValue<string>(), [.. wire[3]!.AsArray().Select(move => move!.GetValue<string>())])),
            ]);
    }

    /// <summary>True when a wire joins the two pins, either way round.</summary>
    public bool Joined(string a, string b) => Wires.Any(wire => (wire.From, wire.To) == (a, b) || (wire.From, wire.To) == (b, a));

    /// <summary>
    /// True when the two pins are on one net: joined by a wire, through other pins (a chain of wires), or inside a part,
    /// as a board's GND pins are and a push button's two legs of a contact (1.l and 1.r, 2.l and 2.r).
    /// </summary>
    public bool Connected(string a, string b)
    {
        var parent = new Dictionary<string, string>();
        string Find(string pin)
        {
            while (parent.TryGetValue(pin, out var up) && up != pin)
            {
                pin = up;
            }

            return pin;
        }

        var inside = Parts.Where(part => BoardGrounds.ContainsKey(part.Type))
            .SelectMany(part => BoardGrounds[part.Type].Skip(1).Select(ground => ($"{part.Id}:{BoardGrounds[part.Type][0]}", $"{part.Id}:{ground}")))
            .Concat(Parts.Where(part => part.Type == "wokwi-pushbutton")
                .SelectMany(part => new[] { ($"{part.Id}:1.l", $"{part.Id}:1.r"), ($"{part.Id}:2.l", $"{part.Id}:2.r") }));
        foreach (var (from, to) in Wires.Select(wire => (wire.From, wire.To)).Concat(inside))
        {
            parent[Find(from)] = Find(to);
        }

        return Find(a) == Find(b);
    }

    /// <summary>True when the pin is on the net of the board's GND pins (the board: the circuit's first part).</summary>
    public bool Grounded(string pin) => Connected(pin, $"{Parts[0].Id}:GND.1");

    public PinAt Pin(string end)
    {
        var (id, name) = (end[..end.IndexOf(':')], end[(end.IndexOf(':') + 1)..]);
        var part = Parts.Single(part => part.Id == id);
        Assert.True(Geometry[part.Type].Pins.TryGetValue(name, out var pin), $"{part.Type} has no pin '{name}'");
        return new PinAt(id, (part.Left + pin.X, part.Top + pin.Y), pin.Exit);
    }

    public (double Left, double Top, double Right, double Bottom) Box(Part part)
    {
        var (width, height, _) = Geometry[part.Type];
        return (part.Left, part.Top, part.Left + width, part.Top + height);
    }

    /// <summary>
    /// A wire goes from its first pin by its instructions (h and v: across and down, in pixels), straight to where the
    /// instructions after "*" (taken back from its second pin) start; that straight piece must be across or down, so
    /// that Wokwi draws it as given. Each end leaves its pin the way the pin points (a board's top header up, an LED's
    /// legs down, a button's left pins left); no piece of it may cross a part, but for the first piece in the part it
    /// starts from and the last in the part it ends at.
    /// </summary>
    public void CheckWire(string example, Wire wire)
    {
        var (from, to) = (Pin(wire.From), Pin(wire.To));
        var star = Array.IndexOf(wire.Path, "*");
        var sourceMoves = star < 0 ? wire.Path : wire.Path[..star];
        var targetMoves = star < 0 ? [] : wire.Path[(star + 1)..];
        var points = new List<(double X, double Y)> { from.At };
        foreach (var move in sourceMoves)
        {
            points.Add(Moved(points[^1], move, +1));
        }

        var back = new List<(double X, double Y)> { to.At };
        foreach (var move in Enumerable.Reverse(targetMoves))
        {
            back.Add(Moved(back[^1], move, -1));
        }

        var (a, b) = (points[^1], back[^1]);
        Assert.True(Math.Abs(a.X - b.X) <= 1 || Math.Abs(a.Y - b.Y) <= 1,
            $"{example}: {wire.From} to {wire.To}: Wokwi would choose how to draw ({a.X}, {a.Y}) to ({b.X}, {b.Y})");
        points.AddRange(Enumerable.Reverse(back));
        points = [.. points.Where((point, i) => i == 0 || point != points[i - 1])];

        Assert.True(Leaves(from, points[0], points[1]), $"{example}: {wire.From} must leave {from.Exit}");
        Assert.True(Leaves(to, points[^1], points[^2]), $"{example}: {wire.To} must be reached from {to.Exit}");
        for (var i = 1; i < points.Count; i++)
        {
            foreach (var part in Parts)
            {
                var own = (i == 1 && part.Id == from.Part) || (i == points.Count - 1 && part.Id == to.Part);
                Assert.False(!own && Crosses(points[i - 1], points[i], Box(part)),
                    $"{example}: the wire {wire.From} to {wire.To} crosses {part.Id}");
            }
        }
    }

    private static (double X, double Y) Moved((double X, double Y) at, string move, int sign)
    {
        var distance = sign * double.Parse(move[1..], CultureInfo.InvariantCulture);
        return move[0] switch
        {
            'h' => (at.X + distance, at.Y),
            'v' => (at.X, at.Y + distance),
            _ => throw new InvalidOperationException($"Unknown wire instruction '{move}'."),
        };
    }

    private static bool Leaves(PinAt pin, (double X, double Y) at, (double X, double Y) next) => pin.Exit switch
    {
        "up" => next.Y < at.Y && Math.Abs(next.X - at.X) <= 1,
        "down" => next.Y > at.Y && Math.Abs(next.X - at.X) <= 1,
        "left" => next.X < at.X && Math.Abs(next.Y - at.Y) <= 1,
        _ => next.X > at.X && Math.Abs(next.Y - at.Y) <= 1,
    };

    /// <summary>True when the piece from a to b (across or down) runs inside the box, its edges left out.</summary>
    private static bool Crosses((double X, double Y) a, (double X, double Y) b, (double Left, double Top, double Right, double Bottom) box) =>
        Math.Min(a.X, b.X) < box.Right - 1 && Math.Max(a.X, b.X) > box.Left + 1
        && Math.Min(a.Y, b.Y) < box.Bottom - 1 && Math.Max(a.Y, b.Y) > box.Top + 1;

    /// <summary>
    /// A one-digit 7-segment display's pins, as a real one has them: G, F, COM, A and B along the top, pointing up; E,
    /// D, COM, C and DP along the bottom, pointing down; 2.54 mm apart.
    /// </summary>
    private static Dictionary<string, (double X, double Y, string Exit)> SevenSegmentPins()
    {
        static double X(int column) => Math.Round((-0.075 + 1.27 + column * 2.54) * 3.78, 2);
        string[] top = ["G", "F", "COM.2", "A", "B"];
        string[] bottom = ["E", "D", "COM.1", "C", "DP"];
        var pins = new Dictionary<string, (double X, double Y, string Exit)>();
        for (var column = 0; column < 5; column++)
        {
            pins[top[column]] = (X(column), 3.78, "up");
            pins[bottom[column]] = (X(column), 71.82, "down");
        }

        return pins;
    }

    private static Dictionary<string, (double X, double Y, string Exit)> UnoPins()
    {
        var pins = new Dictionary<string, (double X, double Y, string Exit)>();
        (string Name, double X)[] top =
        [
            ("AREF", 106), ("GND.1", 115.5), ("13", 125), ("12", 134.5), ("11", 144), ("10", 153.5), ("9", 163), ("8", 173),
            ("7", 189), ("6", 198.5), ("5", 208), ("4", 217.5), ("3", 227), ("2", 236.5), ("1", 246), ("0", 255.5),
        ];
        (string Name, double X)[] bottom =
        [
            ("IOREF", 131), ("RESET", 140.5), ("3.3V", 150), ("5V", 160), ("GND.2", 169.5), ("GND.3", 179), ("VIN", 188.5),
            ("A0", 208), ("A1", 217.5), ("A2", 227), ("A3", 236.5), ("A4", 246), ("A5", 255.5),
        ];
        foreach (var (name, x) in top)
        {
            pins[name] = (x, 9, "up");
        }

        foreach (var (name, x) in bottom)
        {
            pins[name] = (x, 191.5, "down");
        }

        return pins;
    }

    /// <summary>
    /// The Nano's two headers (arduino-nano-element.ts, 44.9 mm by 17.8 mm): D12 to D2, GND.2, RESET.2, D0 and D1 along
    /// the top, pointing up; D13, 3.3V, AREF, A0 to A7, 5V, RESET, GND.1 and VIN along the bottom, pointing down; 9.6
    /// pixels apart. (The element's own metadata names D0 TX and D1 RX, the other way round from the board's: the
    /// circuits wire neither.) The ICSP header's pins in the middle of the board are left out: no circuit uses them.
    /// </summary>
    private static Dictionary<string, (double X, double Y, string Exit)> NanoPins()
    {
        string[] top = ["12", "11", "10", "9", "8", "7", "6", "5", "4", "3", "2", "GND.2", "RESET.2", "0", "1"];
        string[] bottom = ["13", "3.3V", "AREF", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "5V", "RESET", "GND.1", "VIN"];
        var pins = new Dictionary<string, (double X, double Y, string Exit)>();
        for (var i = 0; i < top.Length; i++)
        {
            pins[top[i]] = (Math.Round(19.7 + i * 9.6, 1), 4.8, "up");
            pins[bottom[i]] = (Math.Round(19.7 + i * 9.6, 1), 62.4, "down");
        }

        return pins;
    }

    public sealed record Part(string Type, string Id, double Left, double Top, int Rotate, Dictionary<string, string> Attributes);

    public sealed record Wire(string From, string To, string[] Path);

    public sealed record PinAt(string Part, (double X, double Y) At, string Exit);
}
