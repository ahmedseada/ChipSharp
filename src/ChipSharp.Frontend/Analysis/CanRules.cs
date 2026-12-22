using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware.Can on a target: a program that calls it needs a target whose file gives it CAN buses (the
/// capability <c>"can"</c>: how many, the chip's own CAN controllers), and the constant arguments of its calls must be
/// ones the target has, as its <c>"can"</c> settings say:
/// <list type="bullet">
/// <item>the buses there are, and each bus's TX and RX pins (<c>"buses": [{ "tx": [...], "rx": [...] }]</c>), narrowed to
/// the pins the board leaves a program (its <c>"pinFunctions.pin"</c>, when it says), and, where the controller's pins go
/// in pairs (the STM32F103's AFIO remap moves TX and RX together), the pairs (<c>"pairs": [[12, 11], [25, 24]]</c>);
/// Can.Open's RX is not held to them in <c>CanMode.Loopback</c>, where it is not used;</item>
/// <item>the bitrates the chip's clock makes (<c>"bitrates": [...]</c>: the standard ones it makes exactly, as
/// src/ChipSharp.Runtime.Shared/chipsharp_can.h finds them);</item>
/// <item>a mode of CanMode's, a filter number of 0 to 7, and an id or a mask that fits its kind's bits (Send and Filter 11,
/// SendExtended and FilterExtended 29).</item>
/// </list>
/// A target whose console is its USB port, on a chip whose CAN controller shares its memory with the USB peripheral (its
/// <c>"can"</c> settings' <c>"usbConsole"</c>: the STM32F103's bxCAN, the board "bluepill-usb"), has none of it, and its
/// file's text says why. An argument known only when the program runs is the chip's runtime's to check, and it stops the
/// program on a mistake. The whole-program pass applies it when it checks a program for a target; checked without one, a
/// program may use Can.
/// </summary>
internal static class CanRules
{
    private const string Can = "ChipSharp.Hardware.Can";
    private const int MaxStandard = 2047;
    private const int MaxExtended = 536_870_911;
    private const int Loopback = 1;

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Can on a target without
    /// it, and for each constant argument of a call that the target does not take. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var buses = Count(target);
        var usb = buses > 0 && target.Setting("consolePort") == "usb" ? target.Setting("can.usbConsole") : null;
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
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: Can } } callee },
                    })
                {
                    continue;
                }

                if (buses == 0)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.NoCan(target.Name)));
                    found = true;
                    continue;
                }

                if (usb is not null)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.CanWithUsbConsole(target.Name, usb)));
                    found = true;
                    continue;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                int? Constant(int index) => SerialAnalogRules.ConstantArgument(method, instructions, i, index, branches);
                foreach (var unsupported in Check(target, buses, callee, Constant))
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>What is wrong with the constant arguments of a call of Can's <paramref name="callee"/>.</summary>
    private static IEnumerable<Unsupported> Check(TargetDescription target, int buses, IlMethodReference callee,
        Func<int, int?> constant)
    {
        var parameters = callee.ParameterTypes.Count;
        if (parameters == 0)
        {
            yield break;
        }

        var where = $"on target '{target.Name}'";
        var method = $"Can.{callee.Name}";
        if (constant(0) is { } bus && (bus < 0 || bus >= buses))
        {
            yield return Unsupported.CanArgument($"CAN bus {Text(bus)} ({method}'s bus) does not exist {where}",
                buses == 1 ? "It has one CAN bus, bus 0." : $"Its CAN buses are {Numbers([.. Enumerable.Range(0, buses)])}.");
            yield break;
        }

        switch (callee.Name)
        {
            case "Open" when parameters is 4 or 5:
                foreach (var unsupported in CheckOpen(target, constant, parameters == 5 ? constant(4) : 0))
                {
                    yield return unsupported;
                }

                break;
            case "Send" or "SendExtended" when parameters == 3: // (bus, id, data); Send(bus, in frame) has two
                if (constant(1) is { } id && !Fits(id, callee.Name == "SendExtended"))
                {
                    yield return IdProblem($"{method}'s id", id, callee.Name == "SendExtended");
                }

                break;
            case "Filter" or "FilterExtended" when parameters == 4:
                var extended = callee.Name == "FilterExtended";
                if (constant(1) is { } filter && filter is < 0 or > 7)
                {
                    yield return Unsupported.CanArgument($"CAN filter {Text(filter)} ({method}'s filter) does not exist",
                        "A bus has filters 0 to 7 (Can.FilterCount).");
                }

                if (constant(2) is { } filterId && !Fits(filterId, extended))
                {
                    yield return IdProblem($"{method}'s id", filterId, extended);
                }

                if (constant(3) is { } mask && !Fits(mask, extended))
                {
                    yield return Unsupported.CanArgument(
                        $"a CAN filter mask of {Text(mask)} ({method}'s mask) is not {(extended ? "an extended" : "a standard")} id's",
                        $"The mask has a 1 for each bit of the id that must match: 0 to {Text(extended ? MaxExtended : MaxStandard)} " +
                        $"(CanFrame.{(extended ? "MaxExtendedId" : "MaxStandardId")}, every bit, for one id).");
                }

                break;
        }
    }

    /// <summary>What is wrong with Can.Open's constant pins, bitrate and mode.</summary>
    private static IEnumerable<Unsupported> CheckOpen(TargetDescription target, Func<int, int?> constant, int? mode)
    {
        var where = $"on target '{target.Name}'";
        if (mode is { } given && given is < 0 or > 2)
        {
            yield return Unsupported.CanArgument($"CAN mode {Text(given)} (Can.Open's mode) does not exist",
                "The mode is CanMode.Normal, CanMode.Loopback or CanMode.ListenOnly.");
        }

        var settings = target.Settings["can"] as JsonObject;
        if (constant(3) is { } bitrate && Integers(settings?["bitrates"]) is { Count: > 0 } bitrates && !bitrates.Contains(bitrate))
        {
            yield return Unsupported.CanArgument(
                $"a CAN bitrate of {Text(bitrate)} bits per second (Can.Open's bitrate) is not one target '{target.Name}' makes",
                $"It makes {Numbers(bitrates)}: the standard bitrates its clock makes exactly.");
        }

        if (constant(0) is not { } bus || (settings?["buses"] as JsonArray)?.ElementAtOrDefault(bus) is not JsonObject pins)
        {
            yield break;
        }

        var board = Integers(target.Settings["pinFunctions"]?["pin"]);
        var tx = Narrowed(Integers(pins["tx"]), board);
        var rx = Narrowed(Integers(pins["rx"]), board);
        var loopback = mode == Loopback;
        var txPin = constant(1);
        var rxPin = loopback ? null : constant(2);
        if (txPin is { } t && tx.Count > 0 && !tx.Contains(t))
        {
            yield return Unsupported.CanArgument(
                $"{PinNames.Number(target, t)} is not a TX pin of CAN bus {Text(bus)} (Can.Open's tx) {where}",
                PinNames.Why(target, t) + $"Its TX {(tx.Count == 1 ? "pin is" : "pins are")} {PinNames.List(target, tx, "and")}.");
            txPin = null;
        }

        if (rxPin is { } r && rx.Count > 0 && (!rx.Contains(r) || r == txPin))
        {
            yield return Unsupported.CanArgument(
                $"{PinNames.Number(target, r)} is not an RX pin of CAN bus {Text(bus)} (Can.Open's rx) {where}",
                PinNames.Why(target, r) + $"Its RX {(rx.Count == 1 ? "pin is" : "pins are")} {PinNames.List(target, rx, "and")}" +
                (r == txPin ? ", not the TX pin" : "") + ".");
            rxPin = null;
        }

        if (txPin is { } pairTx && rxPin is { } pairRx && pins["pairs"] is JsonArray pairs
            && !pairs.Any(pair => Integers(pair) is [var a, var b] && a == pairTx && b == pairRx))
        {
            var allowed = pairs.Select(pair => Integers(pair)).Where(pair => pair.Count == 2)
                .Select(pair => $"TX {PinNames.Of(target, pair[0])} with RX {PinNames.Of(target, pair[1])}").ToList();
            yield return Unsupported.CanArgument(
                $"{PinNames.Of(target, pairTx)} and {PinNames.Of(target, pairRx)} are not a pair of CAN bus {Text(bus)}'s pins " +
                $"(Can.Open's tx and rx) {where}",
                $"Its TX and RX go in pairs: {string.Join(", or ", allowed)}{(pins["pairsWhy"] is JsonValue why ? $" ({why})" : "")}.");
        }
    }

    private static Unsupported IdProblem(string what, int id, bool extended) => Unsupported.CanArgument(
        $"CAN id {Text(id)} ({what}) is not {(extended ? "an extended" : "a standard")} frame's",
        extended
            ? "An extended id has 29 bits: 0 to 536870911 (CanFrame.MaxExtendedId)."
            : "A standard id has 11 bits: 0 to 2047 (CanFrame.MaxStandardId); Can.SendExtended and Can.FilterExtended take a 29-bit id.");

    private static bool Fits(int value, bool extended) => value >= 0 && value <= (extended ? MaxExtended : MaxStandard);

    /// <summary>The bus's pins that the board leaves a program, when it says which.</summary>
    private static List<int> Narrowed(List<int> pins, List<int> board) =>
        board.Count == 0 ? pins : [.. pins.Where(board.Contains)];

    /// <summary>The capability "can": how many buses (true is one); 0 when false or missing.</summary>
    private static int Count(TargetDescription target) =>
        !target.Capabilities.TryGetValue("can", out var value) ? 0
        : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count
        : target.HasCapability("can") ? 1
        : 0;

    private static List<int> Integers(JsonNode? node) =>
        node is JsonArray array
            ? [.. array.Select(item => item is JsonValue value && value.TryGetValue(out int number) ? number : int.MinValue)]
            : [];

    /// <summary>"0, 4, 8 and 12".</summary>
    private static string Numbers(List<int> numbers) => numbers.Count switch
    {
        0 => "none",
        1 => Text(numbers[0]),
        _ => $"{string.Join(", ", numbers.Take(numbers.Count - 1).Select(Text))} and {Text(numbers[^1])}",
    };

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
