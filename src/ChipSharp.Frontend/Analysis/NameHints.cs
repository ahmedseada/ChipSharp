using System.Globalization;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The hints of a program: the places where it passes a number, or a UUID as text, that ChipSharp has a name for, so
/// that the name would say what it is: an I2C part's address (0x27 to <c>Lcd.Open</c> is <c>LcdAddress.Pcf8574</c>,
/// 0x21 to <c>new Pcf8574</c> is A0 high: <c>AddressPins.A0</c>), a colour (255, 165, 0 is <c>Color.Orange</c>), a
/// Bluetooth company or UUID (<c>"180F"</c> is <c>BleService.Battery</c>, manufacturer data that starts FF FF is
/// <c>BleCompany.Testing</c>). <c>chipsharp check</c> prints them as "hint: ..." unless told <c>--quiet-hints</c>; a
/// hint is no problem, and nothing the build makes changes (<c>build</c> does not print them).
/// </summary>
/// <remarks>
/// <para>
/// Only what the IL tells apart from a name: a constant the program gives a part's overload that takes a number where
/// an overload that takes the name exists (a name is a constant too, so the hint goes where the number's overload is
/// called). A value that overload has by default gets none, as the IL of <c>new Bme280(bus)</c> is that of
/// <c>new Bme280(bus, 0x76)</c>; <c>Lcd.Open</c>'s number overload has no default, so 0x27 there gets one. The
/// manufacturer data of <c>Ble.Advertise(name, data)</c> gets one when the program fills its first two bytes with
/// constants where the call can see them (a <c>stackalloc</c> or an array of constants put in a local before it).
/// </para>
/// <para>
/// The names come from the enums themselves, so a member added there is hinted with no change here: ChipSharp.Components'
/// (<c>LcdAddress</c>, <c>Bme280Address</c>, ..., <c>Color</c>), read from the assembly the program references, and
/// ChipSharp.Library's copies of ChipSharp.Hardware's (<c>BleCompany</c>, <c>BleService</c>, <c>BleCharacteristic</c>).
/// A program that references no ChipSharp.Components gets no hint of its parts. The program's own methods are looked at,
/// not the parts' or the library's.
/// </para>
/// </remarks>
internal static class NameHints
{
    private const string Components = "ChipSharp.Components.";
    private const string Ble = "ChipSharp.Hardware.Ble";

    /// <summary>
    /// The I2C parts whose addresses an enum of theirs names: the part (its class in ChipSharp.Components), the enum, and
    /// the address its number overload has by default (no hint for it; -1: none).
    /// </summary>
    private static readonly Dictionary<string, (string Enum, int Default)> NamedAddresses = new(StringComparer.Ordinal)
    {
        ["Lcd"] = ("LcdAddress", -1),
        ["Ads1115"] = ("Ads1115Address", 0x48),
        ["Bme280"] = ("Bme280Address", 0x76),
        ["Mpu6050"] = ("Mpu6050Address", 0x68),
        ["Sht31"] = ("Sht31Address", 0x44),
        ["Bh1750"] = ("Bh1750Address", 0x23),
        ["Ssd1306"] = ("Ssd1306Address", 0x3C),
        ["Ssd1309"] = ("Ssd1306Address", 0x3C),
        ["Ssd1327"] = ("Ssd1306Address", 0x3C),
        ["Adxl345"] = ("Adxl345Address", 0x53),
        ["Mpr121"] = ("Mpr121Address", 0x5A),
        ["Sht4x"] = ("Sht4xAddress", 0x44),
        ["Bno055"] = ("Bno055Address", 0x28),
        ["Ens160"] = ("Ens160Address", 0x52),
        ["Mpu9250"] = ("Mpu9250Address", 0x68),
    };

    /// <summary>
    /// The I2C parts whose address pins <c>AddressPins</c> names: the part, its chip as the datasheet names it, its first
    /// address (every pin low, its number overload's default: no hint for it) and how many pins it has.
    /// </summary>
    private static readonly Dictionary<string, (string Chip, int First, int Pins)> PinAddresses = new(StringComparer.Ordinal)
    {
        ["Pcf8574"] = ("PCF8574", 0x20, 3),
        ["Mcp23017"] = ("MCP23017", 0x20, 3),
        ["Pca9685"] = ("PCA9685", 0x40, 6),
        ["At24c"] = ("AT24C", 0x50, 3),
        ["I2cMux"] = ("TCA9548A", 0x70, 3),
        ["Lm75"] = ("LM75", 0x48, 3),
        ["Mcp4725"] = ("MCP4725A0", 0x60, 1),
        ["Mcp9808"] = ("MCP9808", 0x18, 3),
        ["Pcf8575"] = ("PCF8575", 0x20, 3),
        ["Ht16k33"] = ("HT16K33", 0x70, 3),
    };

    /// <summary>The PCF8574A's first address (<c>Pcf8574Chip.Pcf8574A</c>), which <c>new Pcf8574</c> takes too.</summary>
    private const int Pcf8574A = 0x38;

    /// <summary>The last address an MCP4725 can have: the A1, A2 and A3 (<c>Mcp4725Chip</c>) follow the A0's two.</summary>
    private const int LastMcp4725 = 0x67;

    /// <summary>The INA219's and the INA226's first address, both pins on GND (their number overloads' default).</summary>
    private const int Ina219 = 0x40;

    /// <summary>What an INA219's (and an INA226's) address pin is wired to, by <c>Ina219Pin</c>'s value, as the datasheet writes it.</summary>
    private static readonly string[] Ina219Pins = ["GND", "VS+", "SDA", "SCL"];

    /// <summary>
    /// The 16-bit UUIDs of the Bluetooth SIG's base UUID, 0000xxxx-0000-1000-8000-00805F9B34FB (Core Specification, Vol 3,
    /// Part B, 2.5.1): the text after the 16 bits.
    /// </summary>
    private const string BaseUuidTail = "-0000-1000-8000-00805F9B34FB";

    /// <summary>The hints of <paramref name="methods"/>, the program's in <paramref name="assembly"/>, method by method.</summary>
    public static IReadOnlyList<Note> Find(IlAssembly assembly, IReadOnlyList<IlMethod> methods)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(methods);
        var names = new Names(assembly);
        var hints = new List<Note>();
        foreach (var method in methods.Where(method => method.Body is { Instructions.Count: > 0 }
            && ReferenceEquals(method.DeclaringType.Assembly, assembly)))
        {
            var instructions = method.Body!.Instructions;
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is not
                    {
                        OpCode: IlOpCode.Call or IlOpCode.Callvirt or IlOpCode.Newobj,
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType { FullName: var type } } callee },
                    })
                {
                    continue;
                }

                targets ??= SerialAnalogRules.BranchTargets(instructions);
                List<Difference> found;
                try
                {
                    found = [.. For(names, method, instructions, i, type, callee, targets)];
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or IndexOutOfRangeException
                    or BadImageFormatException)
                {
                    continue; // a hint never stops a check or a build: a call it cannot read gets none
                }

                foreach (var difference in found)
                {
                    hints.Add(new Note(method, instructions[i], difference));
                }
            }
        }

        return hints;
    }

    /// <summary>The hints of the call at <paramref name="at"/> of <paramref name="callee"/>, a member of <paramref name="type"/>.</summary>
    private static IEnumerable<Difference> For(Names names, IlMethod method, IReadOnlyList<IlInstruction> instructions,
        int at, string type, IlMethodReference callee, HashSet<int> targets)
    {
        int? Constant(int index) => SerialAnalogRules.ConstantArgument(method, instructions, at, index, targets);

        string? Text(int index) => SerialAnalogRules.ArgumentSource(method, instructions, at, index, targets) is
        {
            OpCode: IlOpCode.Ldstr, Operand: IlStringOperand { Value: var text },
        }
            ? text
            : null;

        // Bluetooth: ChipSharp.Hardware.Ble, and its forms in ChipSharp.Components (BleRadio, IBlePeripheral)
        if (type is Ble or Components + "BleRadio" or Components + "IBlePeripheral")
        {
            if (callee is { Name: "Characteristic", ParameterTypes: [var service, var uuid, ..] }
                && service == IlType.String && uuid == IlType.String)
            {
                // a SIG's characteristic has an overload whatever the service; a SIG's service only beside one
                var characteristic = Text(1) is { } uuidText ? Assigned(uuidText) : null;
                var characteristicName = characteristic is { } c ? names.Ble("BleCharacteristic", c) : null;
                if (characteristicName is not null && Text(0) is { } serviceText && Assigned(serviceText) is { } s
                    && names.Ble("BleService", s) is { } serviceName)
                {
                    yield return Uuid(serviceText, serviceName);
                }

                if (characteristicName is not null)
                {
                    yield return Uuid(Text(1)!, characteristicName);
                }
            }
            else if (callee is { Name: "Advertise", ParameterTypes: [var name, var data] } && name == IlType.String
                && data is IlGenericInstanceType { Definition: IlNamedType { FullName: "System.ReadOnlySpan`1" } }
                && FirstTwoBytes(method, instructions, at, targets) is { } bytes
                && names.Ble("BleCompany", bytes[0] | bytes[1] << 8) is { } company)
            {
                yield return Company(bytes, company);
            }

            yield break;
        }

        if (!type.StartsWith(Components, StringComparison.Ordinal) || callee.Definition is not { } definition)
        {
            yield break;
        }

        var part = type[Components.Length..];
        var parameters = definition.Parameters;
        var address = parameters.FirstOrDefault(p => p.Name == "address" && p.Type == IlType.Int32);
        if (address is not null && Constant(address.Index) is { } value)
        {
            if (NamedAddresses.TryGetValue(part, out var named) && value != named.Default
                && names.Member(named.Enum, value) is { } member)
            {
                yield return NamedAddress(part, value, $"{named.Enum}.{member}");
            }
            else if (PinAddresses.TryGetValue(part, out var pins))
            {
                if (value > pins.First && value < pins.First + (1 << pins.Pins))
                {
                    yield return PinAddress(part, pins.Chip, value, value - pins.First, pins.Pins, "");
                }
                else if (part == "Pcf8574" && value >= Pcf8574A && value < Pcf8574A + 8)
                {
                    yield return PinAddress(part, "PCF8574A", value, value - Pcf8574A, 3, ", Pcf8574Chip.Pcf8574A");
                }
                else if (part == "Mcp4725" && value > pins.First + 1 && value <= LastMcp4725)
                {
                    var chip = $"A{(value - pins.First) >> 1}";
                    yield return PinAddress(part, $"MCP4725{chip}", value, value & 1, 1, $", Mcp4725Chip.Mcp4725{chip}");
                }
            }
            else if (part is "Ina219" or "Ina226" && value > Ina219 && value < Ina219 + 16)
            {
                yield return InaAddress(part, value);
            }
        }

        // a colour as three numbers: red, green and blue in a row, with no white after them (no overload takes it)
        if (parameters.All(p => p.Name != "white"))
        {
            for (var i = 0; i + 2 < parameters.Count; i++)
            {
                if ((parameters[i].Name, parameters[i + 1].Name, parameters[i + 2].Name) is ("red", "green", "blue")
                    or ("r", "g", "b")
                    && Constant(i) is { } red && Constant(i + 1) is { } green && Constant(i + 2) is { } blue
                    && red is >= 0 and <= 255 && green is >= 0 and <= 255 && blue is >= 0 and <= 255
                    && names.Member("Color", red << 16 | green << 8 | blue) is { } color)
                {
                    yield return Colour(red, green, blue, $"Color.{color}");
                }
            }
        }
    }

    private static Difference NamedAddress(string part, int value, string name) => new($"{part}'s address",
        $"{Hex(value)} is {name}",
        part == "Lcd" && name == "LcdAddress.Pcf8574"
            ? $"Pass {name} in its place, or leave it out: Lcd.Open(bus, columns: 16, rows: 2) takes it."
            : $"Pass {name} in its place.");

    private static Difference PinAddress(string part, string chip, int value, int high, int count, string after)
    {
        var named = Enumerable.Range(0, count).Where(pin => (high >> pin & 1) != 0).Select(pin => $"A{pin}").ToList();
        var pins = named.Count == 0 ? $"{Join([.. Enumerable.Range(0, count).Select(pin => $"A{pin}")])} low"
            : $"{Join(named)} high";
        var argument = named.Count == 0 ? "AddressPins.None" : string.Join(" | ", named.Select(pin => $"AddressPins.{pin}"));
        return new($"{part}'s address", $"{Hex(value)} is the {chip}'s address with {pins}",
            $"Pass {argument}{after} in its place.");
    }

    /// <summary>"A0", "A0 and A2", "A0, A1 and A2": every item, the last after "and".</summary>
    private static string Join(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    private static Difference InaAddress(string part, int value)
    {
        var a0 = value & 3;
        var a1 = (value >> 2) & 3;
        string[] names = ["Gnd", "Vs", "Sda", "Scl"];
        string Pin(int wiring) => part == "Ina226" && wiring == 1 ? "VS" : Ina219Pins[wiring];   // the INA226 has no VS+
        return new($"{part}'s address",
            $"{Hex(value)} is the {part.ToUpperInvariant()}'s address with A0 to {Pin(a0)} and A1 to {Pin(a1)}",
            $"Pass a0: Ina219Pin.{names[a0]}, a1: Ina219Pin.{names[a1]} in its place.");
    }

    private static Difference Colour(int red, int green, int blue, string name) => new("a colour",
        string.Create(CultureInfo.InvariantCulture, $"{red}, {green}, {blue} is {name}"),
        $"Pass {name} in their place: a part that takes a colour takes its name.");

    private static Difference Uuid(string text, string name) => new("a Bluetooth UUID", $"\"{text}\" is {name}",
        $"Pass {name} in its place: Ble.Characteristic takes the Bluetooth SIG's names.");

    private static Difference Company(byte[] bytes, string name) => new("a Bluetooth company",
        string.Create(CultureInfo.InvariantCulture,
            $"{Hex(bytes[0] | bytes[1] << 8, 4)}, the manufacturer data's first two bytes ({bytes[0]:X2} {bytes[1]:X2}), is {name}"),
        $"Pass {name} and the rest of the data: Ble.Advertise(name, {name}, data) puts the company's identifier in front.");

    private static string Hex(int value, int digits = 2) =>
        "0x" + value.ToString(digits == 4 ? "X4" : "X2", CultureInfo.InvariantCulture);

    /// <summary>
    /// The 16-bit UUID a UUID as text is when the Bluetooth SIG assigns it: 4 hex digits, or the SIG's base UUID with them
    /// (any case); null for any other text.
    /// </summary>
    private static int? Assigned(string text)
    {
        var digits = text.Length == 4 ? text
            : text.Length == 36 && text.StartsWith("0000", StringComparison.Ordinal)
                && text.EndsWith(BaseUuidTail, StringComparison.OrdinalIgnoreCase) ? text.Substring(4, 4)
            : null;
        return digits is not null && int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
            out var value) ? value : null;
    }

    /// <summary>
    /// The first two bytes of the manufacturer data the call at <paramref name="at"/> gets as its second argument, when
    /// the method puts constants there where the call can see them: a span of a local made from a <c>stackalloc</c> with
    /// an initializer, or from an array of constants (C#'s data in &lt;PrivateImplementationDetails&gt;); null otherwise.
    /// </summary>
    private static byte[]? FirstTwoBytes(IlMethod method, IReadOnlyList<IlInstruction> instructions, int at,
        HashSet<int> targets)
    {
        var source = SerialAnalogRules.ArgumentSource(method, instructions, at, 1, targets);
        if (source is { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method.Name: "op_Implicit" } })
        {
            // a Span<byte> made a ReadOnlySpan<byte>: its own argument
            source = SerialAnalogRules.ArgumentSource(method, instructions, IndexOf(instructions, source), 0, targets);
        }

        if (source is null || Local(source) is not { } local)
        {
            return null;
        }

        // the store of the local nearest before the call, and the span made just before it
        for (var i = IndexOf(instructions, source) - 1; i > 0; i--)
        {
            if (Stored(instructions[i]) != local)
            {
                continue;
            }

            if (instructions[i - 1] is not
                {
                    OpCode: IlOpCode.Newobj,
                    Operand: IlMethodOperand
                    {
                        Method:
                        {
                            Name: ".ctor", ParameterTypes: [IlPointerType, _],
                            DeclaringType: IlGenericInstanceType
                            {
                                Definition: IlNamedType { FullName: "System.Span`1" or "System.ReadOnlySpan`1" },
                            },
                        },
                    },
                })
            {
                return null;
            }

            return Initialized(method, instructions, i - 1);
        }

        return null;
    }

    /// <summary>
    /// The first two bytes the memory the span made at <paramref name="made"/> (its constructor of a pointer and a
    /// length) starts with, when C# put constants there: copied from its data (<c>ldsflda</c> of
    /// &lt;PrivateImplementationDetails&gt;, then <c>cpblk</c> into a <c>localloc</c>, or the data itself), or stored
    /// one by one into a <c>localloc</c>; null otherwise.
    /// </summary>
    private static byte[]? Initialized(IlMethod method, IReadOnlyList<IlInstruction> instructions, int made)
    {
        // a ReadOnlySpan<byte> of C#'s data: ldsflda, its length, then the constructor
        if (made >= 2 && Data(method, instructions[made - 2]) is { } data)
        {
            return data;
        }

        // else the localloc the span is made of: back to it, through nothing that makes or stores another value
        var start = made - 1;
        while (start >= 0 && instructions[start].OpCode is not (IlOpCode.Localloc or IlOpCode.Newobj)
            && Stored(instructions[start]) is null)
        {
            start--;
        }

        if (start < 0 || instructions[start].OpCode != IlOpCode.Localloc)
        {
            return null;
        }

        var bytes = new int?[2];
        for (var i = start + 1; i < made; i++)
        {
            if (Data(method, instructions[i]) is { } copied
                && instructions.Skip(i + 1).Take(made - i - 1).Any(instruction => instruction.OpCode == IlOpCode.Cpblk))
            {
                return copied;
            }

            // dup, [ldc.i4.1, add,] ldc.i4 value, stind.i1: the byte at 0 (or 1)
            if (instructions[i].OpCode == IlOpCode.Stind_I1 && i >= 2 && LoadedInt(instructions[i - 1]) is { } value)
            {
                var offset = instructions[i - 2].OpCode == IlOpCode.Dup ? 0
                    : i >= 4 && instructions[i - 2].OpCode == IlOpCode.Add && LoadedInt(instructions[i - 3]) == 1
                        && instructions[i - 4].OpCode == IlOpCode.Dup ? 1
                    : -1;
                if (offset >= 0)
                {
                    bytes[offset] = value & 255;
                }
            }
        }

        return bytes[0] is { } first && bytes[1] is { } second ? [(byte)first, (byte)second] : null;
    }

    /// <summary>The first two bytes of C#'s data that an ldsflda of &lt;PrivateImplementationDetails&gt; loads; null for any other instruction.</summary>
    private static byte[]? Data(IlMethod method, IlInstruction instruction) =>
        instruction is { OpCode: IlOpCode.Ldsflda, Operand: IlFieldOperand { Field.Definition: { } field } }
            ? method.DeclaringType.Assembly.ReadFieldData(field, 2)
            : null;

    private static int IndexOf(IReadOnlyList<IlInstruction> instructions, IlInstruction instruction)
    {
        for (var i = 0; i < instructions.Count; i++)
        {
            if (ReferenceEquals(instructions[i], instruction))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The local an ldloc loads; null for any other instruction.</summary>
    private static int? Local(IlInstruction instruction) => instruction switch
    {
        { OpCode: >= IlOpCode.Ldloc_0 and <= IlOpCode.Ldloc_3 } => instruction.OpCode - IlOpCode.Ldloc_0,
        { OpCode: IlOpCode.Ldloc_S or IlOpCode.Ldloc, Operand: IlLocalOperand { Index: var index } } => index,
        _ => null,
    };

    /// <summary>The local an stloc stores; null for any other instruction.</summary>
    private static int? Stored(IlInstruction instruction) => instruction switch
    {
        { OpCode: >= IlOpCode.Stloc_0 and <= IlOpCode.Stloc_3 } => instruction.OpCode - IlOpCode.Stloc_0,
        { OpCode: IlOpCode.Stloc_S or IlOpCode.Stloc, Operand: IlLocalOperand { Index: var index } } => index,
        _ => null,
    };

    /// <summary>The int an ldc.i4 loads; null for any other instruction.</summary>
    private static int? LoadedInt(IlInstruction instruction) => instruction.OpCode switch
    {
        >= IlOpCode.Ldc_I4_M1 and <= IlOpCode.Ldc_I4_8 => (int)instruction.OpCode - (int)IlOpCode.Ldc_I4_0,
        IlOpCode.Ldc_I4_S or IlOpCode.Ldc_I4 when instruction.Operand is IlInt32Operand { Value: var value } => value,
        _ => null,
    };

    /// <summary>
    /// The names a hint can give, read once a check: the members of ChipSharp.Components' enums, as the program's
    /// assembly finds them, and of ChipSharp.Library's copies of the Bluetooth SIG's numbers.
    /// </summary>
    private sealed class Names(IlAssembly assembly)
    {
        private readonly Dictionary<string, Dictionary<ulong, string>?> _enums = new(StringComparer.Ordinal);

        /// <summary>The member of ChipSharp.Components' enum <paramref name="type"/> whose value is <paramref name="value"/>; null for none.</summary>
        public string? Member(string type, int value) =>
            Members(Components + type, assembly)?.GetValueOrDefault((ulong)(uint)value);

        /// <summary>The name, e.g. "BleService.Battery", of the member of <paramref name="type"/> (BleCompany, ...) whose value is <paramref name="value"/>.</summary>
        public string? Ble(string type, int value) =>
            Members("ChipSharp.Library." + type, LibrarySubstitutes.Assembly)?.GetValueOrDefault((ulong)(ushort)value)
                is { } member ? $"{type}.{member}" : null;

        private Dictionary<ulong, string>? Members(string fullName, IlAssembly owner)
        {
            if (!_enums.TryGetValue(fullName, out var members))
            {
                members = owner.FindType(fullName) is { } type && ValueTypes.IsEnum(type)
                    ? type.Fields.Where(field => field.IsStatic)
                        .Select(field => (Field: field, Value: owner.FieldConstant(field)))
                        .Where(member => member.Value is not null)
                        .GroupBy(member => member.Value!.Value)
                        .ToDictionary(group => group.Key, group => group.First().Field.Name)
                    : null;
                _enums[fullName] = members;
            }

            return members;
        }
    }
}
