using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.Avrdude.Fuses;

/// <summary>One of an AVR's three fuse bytes.</summary>
public enum AvrFuseByte
{
    Low,
    High,
    Extended,
}

/// <summary>
/// A value of a fuse field of several bits, by name: its bits (most significant first, '0' a programmed bit), what
/// <c>chipsharp fuses --read</c> calls it, and what writing it means for reaching the chip again, if anything.
/// </summary>
public sealed record AvrFuseValue(string Name, int Code, string Text, string? Warning);

/// <summary>
/// One field of a chip's fuses, as its target's "fuseFields" gives it: its byte, its bits (most significant first), its
/// name for --read, its factory value (a flag's true when programmed, else a value's name) and, for a field that
/// chipsharp fuses never changes, why ("keep").
/// </summary>
public sealed record AvrFuseField(string Key, AvrFuseByte Byte, IReadOnlyList<int> Bits, string Name, bool IsFlag,
    int FactoryCode, IReadOnlyList<AvrFuseValue> Values, string? Keep)
{
    /// <summary>The field's bits read from <paramref name="value"/>, its byte, as a code: most significant first, a 1 for each unprogrammed bit.</summary>
    public int Read(byte value)
    {
        var code = 0;
        foreach (var bit in Bits)
        {
            code = code << 1 | (value >> bit & 1);
        }

        return code;
    }

    /// <summary><paramref name="value"/>, its byte, with the field's bits set to <paramref name="code"/>.</summary>
    public byte Write(byte value, int code)
    {
        for (var i = 0; i < Bits.Count; i++)
        {
            var bit = Bits[Bits.Count - 1 - i];
            value = (code >> i & 1) != 0 ? (byte)(value | 1 << bit) : (byte)(value & ~(1 << bit));
        }

        return value;
    }

    /// <summary>The field's code for a flag: 0 (the bit programmed) for true.</summary>
    public static int FlagCode(bool programmed) => programmed ? 0 : 1;

    /// <summary>What --read says of <paramref name="code"/>: "CKDIV8 on", "BOD 2.7 V", "clock: internal RC 8 MHz".</summary>
    public string Describe(int code) => Name == Key ? $"{Name}: {Text(code)}" : $"{Name} {Text(code)}";

    /// <summary>What a change from <paramref name="from"/> to <paramref name="to"/> says: "CKDIV8 on -> off".</summary>
    public string Change(int from, int to) =>
        Name == Key ? $"{Name}: {Text(from)} -> {Text(to)}" : $"{Name} {Text(from)} -> {Text(to)}";

    /// <summary><paramref name="code"/> without the field's name: "on", "2.7 V", "internal RC 8 MHz".</summary>
    public string Text(int code) => IsFlag
        ? code == 0 ? "on" : "off"
        : ValueOf(code)?.Text ?? $"bits {Convert.ToString(code, 2).PadLeft(Bits.Count, '0')} (not a value ChipSharp names)";

    /// <summary>The value named <paramref name="code"/> has, if one.</summary>
    public AvrFuseValue? ValueOf(int code) => Values.FirstOrDefault(value => value.Code == code);
}

/// <summary>
/// An AVR chip's fuses as its target file gives them ("fuseFields"), and a board's wanted fuses ("fuses") read against
/// them: the bytes to write, and what --read says of the bytes a chip has (src/ChipSharp.Flasher.Avrdude/Fuses).
/// </summary>
public sealed class AvrFuseLayout
{
    /// <summary>The fields chipsharp fuses must find marked as kept in every layout: ISP itself and the reset pin's two.</summary>
    public static readonly IReadOnlyList<string> AlwaysKept = ["spien", "rstdisbl", "dwen"];

    private AvrFuseLayout(string target, IReadOnlyList<AvrFuseField> fields)
    {
        Target = target;
        Fields = fields;
    }

    /// <summary>The target the layout was read from, for messages.</summary>
    public string Target { get; }

    /// <summary>The fields, in the target file's order.</summary>
    public IReadOnlyList<AvrFuseField> Fields { get; }

    /// <summary>The bytes the layout has fields in, low first.</summary>
    public IEnumerable<AvrFuseByte> Bytes => Enum.GetValues<AvrFuseByte>().Where(b => Fields.Any(entry => entry.Byte == b));

    /// <summary>The bits of <paramref name="fuse"/> that some field has: the others are unused, written 1 and not compared.</summary>
    public byte Used(AvrFuseByte fuse) =>
        (byte)Fields.Where(field => field.Byte == fuse).SelectMany(field => field.Bits).Aggregate(0, (mask, bit) => mask | 1 << bit);

    /// <summary>The layout of <paramref name="target"/>'s chip ("fuseFields"); null when it has none.</summary>
    /// <exception cref="ChipSharpException">"fuseFields" is not a layout chipsharp fuses can use, and why.</exception>
    public static AvrFuseLayout? Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings["fuseFields"] is not { } node)
        {
            return null;
        }

        string Wrong(string what) => $"Target '{target.Name}': \"fuseFields\" {what}";
        if (node is not JsonObject fieldsObject)
        {
            throw new ChipSharpException(Wrong("must be an object of the chip's fuse fields."));
        }

        var fields = new List<AvrFuseField>();
        foreach (var (key, value) in fieldsObject)
        {
            if (value is not JsonObject field)
            {
                throw new ChipSharpException(Wrong($"has \"{key}\", which is not an object."));
            }

            var fuse = field["byte"]?.GetValue<string>() switch
            {
                "low" => AvrFuseByte.Low,
                "high" => AvrFuseByte.High,
                "extended" => AvrFuseByte.Extended,
                var other => throw new ChipSharpException(Wrong($"\"{key}\": \"byte\" must be low, high or extended, not '{other}'.")),
            };
            if (field["bits"] is not JsonArray bitsArray || bitsArray.Count == 0)
            {
                throw new ChipSharpException(Wrong($"\"{key}\": \"bits\" must list the field's bits, most significant first."));
            }

            var bits = bitsArray.Select(bit => bit?.GetValue<int>() ?? -1).ToList();
            if (bits.Any(bit => bit is < 0 or > 7) || bits.Distinct().Count() != bits.Count)
            {
                throw new ChipSharpException(Wrong($"\"{key}\": \"bits\" must be different bits from 0 to 7."));
            }

            var values = new List<AvrFuseValue>();
            var isFlag = field["values"] is null;
            if (isFlag && bits.Count != 1)
            {
                throw new ChipSharpException(Wrong($"\"{key}\": a field of {bits.Count} bits needs \"values\", by name."));
            }

            if (field["values"] is { } valuesNode)
            {
                if (valuesNode is not JsonObject valuesObject || valuesObject.Count == 0)
                {
                    throw new ChipSharpException(Wrong($"\"{key}\": \"values\" must name the field's values."));
                }

                foreach (var (name, entry) in valuesObject)
                {
                    if (entry is not JsonArray parts || parts.Count is < 2 or > 3)
                    {
                        throw new ChipSharpException(Wrong($"\"{key}\": the value \"{name}\" must be [bits, text] or [bits, text, warning]."));
                    }

                    var codeText = parts[0]?.GetValue<string>() ?? "";
                    if (codeText.Length != bits.Count || codeText.Any(c => c is not ('0' or '1')))
                    {
                        throw new ChipSharpException(Wrong($"\"{key}\": the value \"{name}\" must give {bits.Count} bits of 0 and 1, " +
                            $"not '{codeText}'."));
                    }

                    var code = Convert.ToInt32(codeText, 2);
                    if (values.Any(known => known.Code == code))
                    {
                        throw new ChipSharpException(Wrong($"\"{key}\": two values have the bits {codeText}."));
                    }

                    values.Add(new AvrFuseValue(name, code, parts[1]?.GetValue<string>() ?? name,
                        parts.Count == 3 ? parts[2]?.GetValue<string>() : null));
                }
            }

            var factory = field["factory"];
            int factoryCode;
            if (isFlag)
            {
                factoryCode = factory is JsonValue flag && flag.TryGetValue<bool>(out var programmed)
                    ? AvrFuseField.FlagCode(programmed)
                    : throw new ChipSharpException(Wrong($"\"{key}\": \"factory\" must be true (programmed) or false."));
            }
            else
            {
                var factoryName = factory is JsonValue named && named.TryGetValue<string>(out var text) ? text : null;
                factoryCode = values.FirstOrDefault(v => v.Name == factoryName)?.Code
                    ?? throw new ChipSharpException(Wrong($"\"{key}\": \"factory\" must be one of its values' names."));
            }

            fields.Add(new AvrFuseField(key, fuse, bits, field["name"]?.GetValue<string>() ?? key, isFlag, factoryCode, values,
                field["keep"]?.GetValue<string>()));
        }

        foreach (var fuse in Enum.GetValues<AvrFuseByte>())
        {
            var inByte = fields.Where(field => field.Byte == fuse).SelectMany(field => field.Bits).ToList();
            if (inByte.Distinct().Count() != inByte.Count)
            {
                throw new ChipSharpException(Wrong($"has two fields on one bit of the {fuse.ToString().ToLowerInvariant()} byte."));
            }
        }

        foreach (var kept in AlwaysKept)
        {
            if (fields.FirstOrDefault(field => field.Key == kept) is not { IsFlag: true, Keep: not null })
            {
                throw new ChipSharpException(Wrong($"must have \"{kept}\" as a flag with \"keep\": chipsharp fuses never " +
                    "writes a layout that does not say where ISP's own fuses are."));
            }
        }

        return new AvrFuseLayout(target.Name, fields);
    }

    /// <summary>The factory's bytes: every field at its factory value, the unused bits 1.</summary>
    public IReadOnlyDictionary<AvrFuseByte, byte> Factory() => BytesOf(Fields.ToDictionary(field => field.Key, field => field.FactoryCode));

    /// <summary>The bytes of <paramref name="codes"/>, a code for every field, the unused bits 1.</summary>
    public IReadOnlyDictionary<AvrFuseByte, byte> BytesOf(IReadOnlyDictionary<string, int> codes)
    {
        var bytes = Bytes.ToDictionary(fuse => fuse, _ => (byte)0xFF);
        foreach (var field in Fields)
        {
            bytes[field.Byte] = field.Write(bytes[field.Byte], codes[field.Key]);
        }

        return bytes;
    }

    /// <summary>
    /// The codes <paramref name="board"/>'s "fuses" asks for, a code for every field: the factory's where it names none.
    /// </summary>
    /// <exception cref="ChipSharpException">The board names no fuses, or a field or value the chip does not have, or asks
    /// to change a field chipsharp fuses keeps.</exception>
    public IReadOnlyDictionary<string, int> Wanted(TargetDescription board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board.Settings["fuses"] is not JsonObject settings)
        {
            throw new ChipSharpException($"chipsharp fuses -t {board.Name}: the board file says no fuses (\"fuses\"), so " +
                $"there is nothing to write: its chip runs with the fuses it has. chipsharp fuses -t {board.Name} --read " +
                "shows them.");
        }

        var codes = Fields.ToDictionary(field => field.Key, field => field.FactoryCode);
        foreach (var (key, value) in settings)
        {
            var field = Fields.FirstOrDefault(known => known.Key == key) ?? throw new ChipSharpException(
                $"Target '{board.Name}': \"fuses\" names \"{key}\", which the {Target}'s fuses do not have (it has " +
                $"{string.Join(", ", Fields.Select(known => known.Key))}).");
            int code;
            if (field.IsFlag)
            {
                code = value is JsonValue flag && flag.TryGetValue<bool>(out var programmed)
                    ? AvrFuseField.FlagCode(programmed)
                    : throw new ChipSharpException($"Target '{board.Name}': \"fuses\".\"{key}\" must be true (programmed) or false.");
            }
            else
            {
                var name = value is JsonValue named && named.TryGetValue<string>(out var text) ? text : null;
                code = field.Values.FirstOrDefault(known => known.Name == name)?.Code ?? throw new ChipSharpException(
                    $"Target '{board.Name}': \"fuses\".\"{key}\" must be one of {string.Join(", ", field.Values.Select(v => v.Name))}, " +
                    $"not '{name ?? value?.ToJsonString()}'.");
            }

            if (field.Keep is { } why && code != field.FactoryCode)
            {
                throw new ChipSharpException($"Target '{board.Name}' asks for {field.Describe(code)}, which chipsharp fuses never " +
                    $"writes: {why}. Nothing was written.");
            }

            codes[key] = code;
        }

        return codes;
    }

    /// <summary>The codes of <paramref name="bytes"/>, a code for every field.</summary>
    public IReadOnlyDictionary<string, int> Codes(IReadOnlyDictionary<AvrFuseByte, byte> bytes) =>
        Fields.ToDictionary(field => field.Key, field => field.Read(bytes[field.Byte]));

    /// <summary>What --read says of <paramref name="codes"/>: "clock: internal RC 8 MHz, CKDIV8 off, BOD 2.7 V, SPIEN on, ...".</summary>
    public string Describe(IReadOnlyDictionary<string, int> codes) =>
        string.Join(", ", Fields.Select(field => field.Describe(codes[field.Key])));

    /// <summary>The bytes as tool output, beside the names: "low 0x62, high 0xD9, extended 0xFF".</summary>
    public string Show(IReadOnlyDictionary<AvrFuseByte, byte> bytes) =>
        string.Join(", ", Bytes.Select(fuse => string.Create(CultureInfo.InvariantCulture,
            $"{fuse.ToString().ToLowerInvariant()} 0x{bytes[fuse]:X2}")));

    /// <summary>
    /// Refuses <paramref name="bytes"/> when a field chipsharp fuses keeps is not at its factory value: the last check
    /// before anything is written, whatever built the bytes.
    /// </summary>
    public void CheckSafe(IReadOnlyDictionary<AvrFuseByte, byte> bytes)
    {
        foreach (var field in Fields.Where(field => field.Keep is not null))
        {
            if (field.Read(bytes[field.Byte]) != field.FactoryCode)
            {
                throw new ChipSharpException($"chipsharp fuses would write {field.Describe(field.Read(bytes[field.Byte]))}, " +
                    $"which it never writes: {field.Keep}. Nothing was written.");
            }
        }
    }
}
