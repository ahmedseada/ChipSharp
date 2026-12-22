using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's I2s on a target: a program that calls it needs a target whose file says <c>"i2s"</c> (how many
/// buses, above 0) among its capabilities (the ESP32's, the ESP32-S3's, the RP2040's and the RP2350's); on any other each
/// call is a problem, which says so. And where the target's file has an <c>"i2s"</c> table, the constant arguments of
/// I2s.Open must be ones it has:
/// <list type="bullet">
/// <item>the bus, one of <c>"buses"</c>, and each pin one of its bus's lists (<c>"sck"</c>, <c>"ws"</c>,
/// <c>"dataIn"</c>, <c>"dataOut"</c>; a data pin may be -1, for none, but not both), no pin given twice;</item>
/// <item>with <c>"wsAfterSck": true</c> (the RP2040's and RP2350's PIO, which drives the two as a pair of side-set
/// pins), WS the pin right after SCK;</item>
/// <item>the sample rate within <c>"sampleRate": [lowest, highest]</c>, the slot's width one of <c>"bits"</c>, and the
/// channels an I2sChannels (0 to 3).</item>
/// </list>
/// An argument known only when the program runs is the runtime's to check: it stops the program on a mistake. The
/// whole-program pass applies these when it checks a program for a target; checked without one, a program may use I2s.
/// The interpreter's builds have no I2S: host-vm's file has no "i2s", and the contract's I2S functions are the native
/// code's only (HardwareContract's Interpreter).
/// </summary>
internal static class I2sRules
{
    private const string I2s = "ChipSharp.Hardware.I2s";

    /// <summary>I2s.Open's parameters, in order, and those of them that are pins (as the target's bus table names them).</summary>
    private static readonly string[] Parameters = ["bus", "sck", "ws", "dataIn", "dataOut", "sampleRate", "bits", "channels"];

    private static readonly string[] Pins = ["sck", "ws", "dataIn", "dataOut"];

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls I2s on a target without
    /// it, and for each constant argument of I2s.Open the target does not have. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var has = HardwareContract.Has(target, "i2s");
        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: I2s } } callee },
                    })
                {
                    continue;
                }

                if (!has)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.NoI2s(target.Name)));
                    found = true;
                    continue;
                }

                if (callee.Name != "Open" || callee.ParameterTypes.Count != Parameters.Length)
                {
                    continue;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                var arguments = new int?[Parameters.Length];
                for (var a = 0; a < arguments.Length; a++)
                {
                    arguments[a] = SerialAnalogRules.ConstantArgument(method, instructions, i, a, branches);
                }

                foreach (var unsupported in Check(target, arguments))
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// What is wrong with the constant arguments of a call of I2s.Open (null where an argument is not a constant) for
    /// <paramref name="target"/>; of the pins and the numbers, nothing when its file gives no "i2s" table.
    /// </summary>
    private static IEnumerable<Unsupported> Check(TargetDescription target, int?[] arguments)
    {
        int? Argument(string name) => arguments[Array.IndexOf(Parameters, name)];

        if (Argument("dataIn") == -1 && Argument("dataOut") == -1)
        {
            yield return Unsupported.I2sWithoutData;
        }

        if (Argument("channels") is { } channels && channels is < 0 or > 3)
        {
            yield return Unsupported.BusArgument($"I2S channels {Text(channels)} (I2s.Open's channels) do not exist",
                "Give an I2sChannels: Stereo, Left, Right or Mono.");
        }

        if (target.Settings["i2s"] is not JsonObject settings)
        {
            yield break;
        }

        var where = $"on target '{target.Name}'";
        var buses = settings["buses"] as JsonArray ?? [];
        if (Argument("bus") is { } number && (number < 0 || number >= buses.Count))
        {
            yield return Unsupported.BusArgument($"I2S bus {Text(number)} (I2s.Open's bus) does not exist {where}",
                buses.Count == 1
                    ? "It has one I2S bus, bus 0."
                    : $"Its I2S buses are {string.Join(", ", Enumerable.Range(0, buses.Count - 1).Select(Text))} and " +
                      $"{Text(buses.Count - 1)}.");
        }
        else if (Argument("bus") is { } index && buses[index] is JsonObject pins)
        {
            foreach (var name in Pins)
            {
                var allowed = Integers(pins[name]);
                var optional = name.StartsWith("data", StringComparison.Ordinal);
                if (Argument(name) is { } pin && allowed.Count > 0 && !allowed.Contains(pin) && !(optional && pin == -1))
                {
                    var role = Role(name);
                    yield return Unsupported.BusArgument(
                        $"{PinNames.Of(target, pin)} is not {Article(role)} {role} pin of I2S bus {Text(index)} (I2s.Open's " +
                        $"{name}) {where}",
                        PinNames.Why(target, pin) +
                        $"Its {role} {(allowed.Count == 1 ? "pin is" : "pins are")} {PinNames.List(target, allowed, "and")}" +
                        $"{(optional ? " (-1 for none)" : "")}.");
                }
            }
        }

        // a pin given twice
        var given = Pins.Select(name => (Name: name, Pin: Argument(name))).Where(p => p.Pin is >= 0).ToList();
        foreach (var group in given.GroupBy(p => p.Pin!.Value).Where(group => group.Count() > 1))
        {
            var names = group.Select(p => p.Name).ToList();
            yield return Unsupported.BusArgument(
                $"{PinNames.Of(target, group.Key)} is both I2s.Open's {names[0]} and its {names[1]}",
                "SCK, WS and each data line need a pin of their own.");
        }

        if (settings["wsAfterSck"] is JsonValue after && after.TryGetValue(out bool paired) && paired
            && Argument("sck") is { } sck && Argument("ws") is { } ws && ws != sck + 1)
        {
            yield return Unsupported.BusArgument(
                $"WS on {PinNames.Of(target, ws)} is not the pin after SCK ({PinNames.Of(target, sck)}) (I2s.Open's ws) {where}",
                $"This chip's PIO drives SCK and WS as a pair of side-set pins, so WS is the GPIO right after SCK: " +
                $"{PinNames.Of(target, sck + 1)} here.");
        }

        if (Argument("sampleRate") is { } rate && Integers(settings["sampleRate"]) is [var lowest, var highest]
            && (rate < lowest || rate > highest))
        {
            yield return Unsupported.BusArgument(
                $"an I2S sample rate of {Text(rate)} Hz (I2s.Open's sampleRate) is not one target '{target.Name}' makes",
                $"It makes {Text(lowest)} to {Text(highest)} Hz: 16000 suits speech, 44100 or 48000 music.");
        }

        if (Argument("bits") is { } bits && Integers(settings["bits"]) is { Count: > 0 } widths && !widths.Contains(bits))
        {
            yield return Unsupported.BusArgument(
                $"{Text(bits)}-bit I2S slots (I2s.Open's bits) are not ones target '{target.Name}' has",
                $"Its slots are {string.Join(" or ", widths.Select(Text))} bits wide; a 24-bit part (an INMP441) sends its " +
                "samples in 32-bit slots.");
        }
    }

    /// <summary>A pin's role as a message names it: "SCK", "WS", "data-in", "data-out".</summary>
    private static string Role(string name) => name switch
    {
        "dataIn" => "data-in",
        "dataOut" => "data-out",
        _ => name.ToUpperInvariant(),
    };

    private static string Article(string role) => role is "SCK" ? "an" : "a";

    private static List<int> Integers(JsonNode? node) =>
        node is JsonArray array
            ? [.. array.Select(item => item is JsonValue value && value.TryGetValue(out int number) ? number : int.MinValue)]
            : [];

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
