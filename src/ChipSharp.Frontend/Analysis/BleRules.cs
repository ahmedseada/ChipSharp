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
/// PC's, a stand-in with a scripted phone), or one whose radio ChipSharp drives in a build of its own (its file's
/// <c>"ble": { "roles": [...], "softDeviceNeeded": ... }</c>: the nRF52840 SuperMini, whose program is linked for the
/// SoftDevice S140 6.1.1 when it uses Ble, <see cref="SoftDeviceBuild"/>). On any other each call is a problem that says
/// why: the target has no Bluetooth radio, or it has one (its file's <c>"ble": { "radio": "..." }</c>: the ESP32s', the
/// Pico W's CYW43439) that ChipSharp does not drive yet. And in a build for the interpreter (<c>host-vm</c>, or
/// <c>--engine interpreter</c>), which keeps the hardware functions it had (the contract's Bluetooth entries say
/// <c>Interpreter = false</c>), each call is a problem that says they are the native code's only. Checked without a
/// target, a program may use them;</item>
/// <item>on a target whose radio is driven in some roles (Bluetooth LE step 3: "beacon"; step 4: "peripheral"; step 6:
/// "serial"): the members of those roles pass (Ble.Advertise and Ble.Stop; every member of Ble; every member of
/// BleSerial) and every other member of Ble and BleSerial is one problem that says what runs so far;
/// on such a target whose file names no SoftDevice, or another one than the port's (rule 2 of the BLE study's 5.4), every
/// call is a problem that says so. Since step 5 what the SoftDevice keeps (the NVMC, TEMP, POWER) is no problem: the
/// runtime goes through its calls for Storage's writes, Adc.Temperature and the USB console's power events;</item>
/// <item>on any target, and without one: a name Ble.Advertise, Ble.Start or BleSerial.Open gets as a constant must have
/// 1 to 26 bytes of UTF-8 (what an advertisement has room for), a UUID Ble.Characteristic gets as a constant must be 4
/// hex digits or 32 in the form 8-4-4-4-12, and its constant maxLength 1 to 20. ChipSharp.Library checks the same when
/// the program runs, constant or not.</item>
/// </list>
/// Since Bluetooth LE step 7 the ESP32-S3's and the ESP32's radio is driven too, in the ESP-IDF build a program that uses
/// Ble or BleSerial is built with (<see cref="EspIdfBuild.Ble"/>: the target's block names the roles it drives,
/// <c>"espIdf.ble.roles"</c>, which play the part the nRF52840's <c>"ble.roles"</c> plays); what that build lacks of the
/// rest of ChipSharp.Hardware is <see cref="EspIdfRules"/>' to say. There a characteristic in a service the radio's stack
/// makes itself (the block's <c>"ble.stackServices"</c>: ESP-IDF's NimBLE adds Generic Access, 1800, and Generic
/// Attribute, 1801; a GATT server has one of each) is a problem too, for a constant UUID.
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
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Ble or BleSerial where the
    /// target does not run it (no capability "ble" and no role that has the member, no SoftDevice), or in a build for the
    /// interpreter (<paramref name="engine"/>, or the target's own), and for each constant name, UUID or maxLength they do
    /// not take. True when there is one of the target's kind.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        var host = target is null || target.HasCapability("ble");
        // the ESP32-S3's and the ESP32's radio, driven in the ESP-IDF build a program that uses Ble is built with (Bluetooth
        // LE step 7: its block's "ble.roles"); the nRF52840's in its build for the SoftDevice ("ble.roles")
        var espIdf = !host && EspIdfRules.Lets(target!, EspIdfBuild.Ble);
        var roles = host ? [] : espIdf ? EspIdfBuild.BleRoles(target!) : SoftDeviceBuild.Roles(target!);
        var driven = roles.Count > 0;
        var refused = !host && !driven;
        var radio = refused ? Radio(target!) : null;
        var whole = driven && !espIdf ? WholeRefusal(target!) : null;
        var stackServices = espIdf ? StackServices(target!) : new Dictionary<string, string>();
        var interpreted = target is not null && !refused && whole is null && !ExceptionFrames.Compiles(target, engine);
        var forTarget = false;
        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        foreach (var method in own)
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
                else if (whole is not null)
                {
                    problems.Add(Problem.At(method, instructions[i], whole(type.FullName)));
                    forTarget = true;
                }
                else if (interpreted)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.BleInterpreted(type.FullName, target!.Name)));
                    forTarget = true;
                }
                else if (driven && !Lets(roles, type.FullName, callee.Name))
                {
                    problems.Add(Problem.At(method, instructions[i], roles.Contains("peripheral")
                        ? Unsupported.BleSerialNotYet(target!.Name)
                        : Unsupported.BleBeaconsSoFar(target!.Name)));
                    forTarget = true;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                foreach (var unsupported in Arguments(method, instructions, i, type.FullName, callee, branches))
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                }

                if (stackServices.Count > 0 && type.FullName == Ble && callee is { Name: "Characteristic", ParameterTypes.Count: 4 }
                    && SerialAnalogRules.ArgumentSource(method, instructions, i, 0, branches) is
                    {
                        OpCode: IlOpCode.Ldstr, Operand: IlStringOperand { Value: var service },
                    }
                    && StackService(service) is { } assigned && stackServices.TryGetValue(assigned, out var name))
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.BleServiceOfTheStack(service, name, target!.Name)));
                    forTarget = true;
                }
            }
        }

        return forTarget;
    }

    /// <summary>
    /// The GATT services the radio's stack makes itself, which a program's characteristic cannot be in: the target's ESP-IDF
    /// block's <c>"ble.stackServices"</c>, each 16-bit UUID (4 hex digits, upper case) with its name (ESP-IDF's NimBLE adds
    /// Generic Access, 1800, and Generic Attribute, 1801: ble_svc_gap_init, ble_svc_gatt_init); none when it names none.
    /// </summary>
    /// <exception cref="ChipSharpException">It is not an object of such UUIDs and names.</exception>
    private static Dictionary<string, string> StackServices(TargetDescription target)
    {
        var services = new Dictionary<string, string>(StringComparer.Ordinal);
        switch (target.Settings[EspIdfBuild.Key]?[EspIdfBuild.Ble.Name]?["stackServices"])
        {
            case null:
                return services;
            case JsonObject map:
                foreach (var (uuid, name) in map)
                {
                    if (uuid.Length != 4 || !IsUuid(uuid) || name is not JsonValue value || !value.TryGetValue(out string? text)
                        || text.Length == 0)
                    {
                        break;
                    }

                    services[uuid.ToUpperInvariant()] = text;
                }

                if (services.Count == map.Count)
                {
                    return services;
                }

                break;
        }

        throw new ChipSharpException($"Target '{target.Name}': '{EspIdfBuild.Key}.{EspIdfBuild.Ble.Name}.stackServices' must " +
            "name the GATT services the radio's stack makes itself, each 16-bit UUID with its name, e.g. " +
            "{ \"1800\": \"Generic Access\" }.");
    }

    /// <summary>
    /// The 16-bit UUID (4 hex digits, upper case) a service's UUID text stands for: itself when it has 4 digits, or the
    /// Bluetooth SIG's form of it in 32 (0000xxxx-0000-1000-8000-00805F9B34FB, the Base UUID: Core v5.4, Vol 3, Part B,
    /// 2.5.1); null for any other.
    /// </summary>
    private static string? StackService(string uuid)
    {
        if (!IsUuid(uuid))
        {
            return null;
        }

        if (uuid.Length == 4)
        {
            return uuid.ToUpperInvariant();
        }

        return uuid.StartsWith("0000", StringComparison.Ordinal)
            && uuid.EndsWith("-0000-1000-8000-00805F9B34FB", StringComparison.OrdinalIgnoreCase)
                ? uuid.Substring(4, 4).ToUpperInvariant()
                : null;
    }

    /// <summary>True for a UUID as Ble.Characteristic takes it: 4 hex digits, or 32 in the form 8-4-4-4-12; any case.</summary>
    internal static bool IsUuid(string text) => UuidText().IsMatch(text);

    /// <summary>True when one of <paramref name="roles"/> lets <paramref name="member"/> of <paramref name="type"/> through.</summary>
    private static bool Lets(IReadOnlyList<string> roles, string type, string member) =>
        roles.Any(role => SoftDeviceBuild.RoleMembers[role].Contains((type, member)));

    /// <summary>
    /// The problem every call of Ble and BleSerial is (by its class's name) on a target whose radio is driven in a build
    /// for its SoftDevice, when that build cannot be: the board has no SoftDevice, or another one; null when the roles
    /// decide.
    /// </summary>
    private static Func<string, Unsupported>? WholeRefusal(TargetDescription target)
    {
        var needed = SoftDeviceBuild.Needed(target);
        var present = SoftDeviceBuild.Present(target);
        return needed is not null && !string.Equals(present, needed, StringComparison.Ordinal)
            ? type => Unsupported.BleWithoutSoftDevice(type, target.Name, needed, present)
            : null;
    }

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
    /// LE"</c>); null when it names none. The setting may say more (the nRF52840's roles, SoftDevice and RAM: see
    /// <see cref="SoftDeviceBuild"/>).
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not an object with the radio as text.</exception>
    private static string? Radio(TargetDescription target) => target.Settings["ble"] switch
    {
        null => null,
        JsonObject ble when ble["radio"] is JsonValue radio && radio.TryGetValue(out string? text) && text.Length > 0 => text,
        _ => throw new ChipSharpException($"Target '{target.Name}': 'ble' must name the Bluetooth LE radio the target " +
            "has, e.g. { \"radio\": \"the chip's own 2.4 GHz radio, Bluetooth 5 LE\" }."),
    };

    [GeneratedRegex(@"^(?:[0-9A-Fa-f]{4}|[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})$")]
    private static partial Regex UuidText();
}
