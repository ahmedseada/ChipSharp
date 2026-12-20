using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Ble and BleSerial in a program:
/// <list type="bullet">
/// <item>on a target: a call of either needs a target whose file says <c>"ble": true</c> among its capabilities (the
/// PC's, a stand-in with a scripted phone). On any other each call is a problem that says why: the target has no
/// Bluetooth radio, or it has one (its file's <c>"ble": { "radio": "..." }</c>: the nRF52840's, the ESP32s', the Pico
/// W's CYW43439) that ChipSharp does not drive yet. And in a build for the interpreter (<c>host-vm</c>, or
/// <c>--engine interpreter</c>), which keeps the hardware functions it had (the contract's Bluetooth entries say
/// <c>Interpreter = false</c>), each call is a problem that says they are the native code's only. Checked without a
/// target, a program may use them;</item>
/// <item>on any target, and without one: a name Ble.Advertise, Ble.Start or BleSerial.Open gets as a constant must have
/// 1 to 26 bytes of UTF-8 (what an advertisement has room for), a UUID Ble.Characteristic gets as a constant must be 4
/// hex digits or 32 in the form 8-4-4-4-12, and its constant maxLength 1 to 20. ChipSharp.Library checks the same when
/// the program runs, constant or not.</item>
/// </list>
/// The rule that a handler does not wait covers the members that wait for the radio (see
/// <see cref="Unsupported.BleInHandler"/>). The whole-program pass applies them.
/// </summary>
internal static partial class BleRules
{
    private const string Ble = "ChipSharp.Hardware.Ble";
    private const string BleSerial = "ChipSharp.Hardware.BleSerial";

    /// <summary>The most bytes of UTF-8 a name has: an advertisement's 31, less its flags (3) and the name's header (2).</summary>
    public const int NameBytes = 26;

    /// <summary>The most bytes a characteristic's value has: the default MTU (23) less ATT's header (3).</summary>
    public const int ValueBytes = 20;

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Ble or BleSerial on a
    /// target without the capability "ble", or in a build for the interpreter (<paramref name="engine"/>, or the
    /// target's own), and for each constant name, UUID or maxLength they do not take. True when there is one of the
    /// first kind (the target's own rule).
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        var refused = target is not null && !target.HasCapability("ble");
        var radio = refused ? Radio(target!) : null;
        var interpreted = target is not null && !refused && !ExceptionFrames.Compiles(target, engine);
        var forTarget = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand
                        {
                            Method: { DeclaringType: IlNamedType { FullName: Ble or BleSerial } type } callee,
                        },
                    })
                {
                    continue;
                }

                if (refused)
                {
                    problems.Add(Problem.At(method, instructions[i], radio is null
                        ? Unsupported.NoBle(type.FullName, target!.Name)
                        : Unsupported.BleRadioNotSupported(type.FullName, target!.Name, radio)));
                    forTarget = true;
                }
                else if (interpreted)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.BleInterpreted(type.FullName, target!.Name)));
                    forTarget = true;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                foreach (var unsupported in Arguments(method, instructions, i, type.FullName, callee, branches))
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                }
            }
        }

        return forTarget;
    }

    /// <summary>True for a UUID as Ble.Characteristic takes it: 4 hex digits, or 32 in the form 8-4-4-4-12; any case.</summary>
    internal static bool IsUuid(string text) => UuidText().IsMatch(text);

    /// <summary>
    /// What is wrong with the constants the call at <paramref name="at"/> of <paramref name="callee"/>, a member of
    /// <paramref name="type"/>, gets: a name, UUIDs, a maxLength.
    /// </summary>
    private static List<Unsupported> Arguments(IlMethod method, IReadOnlyList<IlInstruction> instructions, int at,
        string type, IlMethodReference callee, HashSet<int> branches)
    {
        string? Text(int index) => SerialAnalogRules.ArgumentSource(method, instructions, at, index, branches) is
        {
            OpCode: IlOpCode.Ldstr, Operand: IlStringOperand { Value: var text },
        }
            ? text
            : null;

        List<Unsupported> wrong = [];
        if ((type, callee.Name) is (Ble, "Advertise" or "Start") or (BleSerial, "Open"))
        {
            if (Text(0) is { } name && Encoding.UTF8.GetByteCount(name) is var bytes and (0 or > NameBytes))
            {
                wrong.Add(Unsupported.BadBleName(name, bytes));
            }
        }
        else if (type == Ble && callee is { Name: "Characteristic", ParameterTypes.Count: 4 })
        {
            foreach (var index in (int[])[0, 1])
            {
                if (Text(index) is { } uuid && !IsUuid(uuid))
                {
                    wrong.Add(Unsupported.BadBleUuid(uuid));
                }
            }

            if (SerialAnalogRules.ConstantArgument(method, instructions, at, 3, branches) is { } maxLength
                and (< 1 or > ValueBytes))
            {
                wrong.Add(Unsupported.BadBleMaxLength(maxLength));
            }
        }

        return wrong;
    }

    /// <summary>
    /// The radio the target's <c>"ble"</c> setting names (<c>"radio": "the chip's own 2.4 GHz radio, Bluetooth 5
    /// LE"</c>); null when it names none.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not an object with the radio as text.</exception>
    private static string? Radio(TargetDescription target) => target.Settings["ble"] switch
    {
        null => null,
        JsonObject { Count: 1 } ble when ble["radio"] is JsonValue radio && radio.TryGetValue(out string? text)
            && text.Length > 0 => text,
        _ => throw new ChipSharpException($"Target '{target.Name}': 'ble' must name the Bluetooth LE radio the target " +
            "has, e.g. { \"radio\": \"the chip's own 2.4 GHz radio, Bluetooth 5 LE\" }."),
    };

    [GeneratedRegex(@"^(?:[0-9A-Fa-f]{4}|[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})$")]
    private static partial Regex UuidText();
}
