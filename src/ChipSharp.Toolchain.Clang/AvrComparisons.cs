using System.Globalization;
using System.Text.RegularExpressions;
using Instruction = ChipSharp.Toolchain.Clang.AvrProducts.Instruction;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// The comparisons LLVM 22.1.8 (the one in Zig 0.17.1) gets wrong on an AVR, most of them of 64 bits. To choose a number of
/// 8 or 16 bits by a comparison of 64, it compares the halves: x &gt; c is high(x) == high(c) ? low(x) &gt; low(c) :
/// high(x) &gt; high(c). It then writes each "x &gt; constant" as "x &gt;= constant + 1" (AVRISelLowering.cpp, getAVRCmp),
/// which for the largest number of 32 bits is "x &gt;= the smallest": true for every x where it is to be false for every x.
/// So it takes a constant whose lower half is all ones, <c>(byte)(v &gt; uint.MaxValue ? 1 : 2)</c> with a long v, which
/// was 1 for 5; or one whose upper half is the largest, <c>v &gt; long.MaxValue - 5</c>. LLVM leaves out a half's
/// comparison that is always false where the half is a number the chip has, of 8 or 16 bits; so comparisons of 32 bits are
/// right, and a branch on 64 bits, which it compares whole. Not so the three-way ones it makes of <c>x &lt; y ? -1 : x &gt;
/// y ? 1 : 0</c>: those it takes apart after that, so an int with int.MaxValue as y goes wrong too, where LLVM learns only
/// late that y is it, as by unrolling a loop.
/// <para>
/// The .ll does not show it: LLVM makes such constants itself, of <c>v &gt;= 4294967296</c>, <c>v + 5 &lt; v</c> or a checked sum,
/// and writes a comparison we put otherwise back into this form. The instructions it selects do (<see cref="Selected"/>): they
/// have a comparison "&gt;=" with the smallest number. To print them for every file would take up to twice the time, so they are
/// asked for only when the assembly has a comparison by order whose constant may be that number (<see cref="Suspects"/>).
/// </para>
/// <para>
/// A right comparison may look the same: of x &gt;= y, where LLVM knows that the upper half of y is 0, the upper half's "&gt;= 0" is
/// true and is to be. So the comparison is not corrected where it stands. The file is compiled in two steps instead: in LLVM's
/// optimized form of it, whose constants are the last ones, the functions with such a comparison get every 64-bit one by order,
/// with those in a minimum, a maximum and a checked or saturating sum, written with 32-bit ones of the halves
/// (<see cref="Rewrite"/>). LLVM compiles that without optimizing it again, and its instructions are looked at once more: neither
/// kind can be left, and if one is, the build stops.
/// </para>
/// </summary>
internal static partial class AvrComparisons
{
    /// <summary>LLVM's option that prints the instructions it has selected.</summary>
    public const string Selected = "-print-before=finalize-isel";

    /// <summary>Clang's argument that makes LLVM compile its optimized form as it is.</summary>
    public static IReadOnlyList<string> AsItIs { get; } = ["-Xclang", "-disable-llvm-passes"];

    /// <summary>
    /// The functions of <paramref name="assembly"/> with a comparison that may be with the smallest number, by its order: 0 in
    /// all bytes, or 0x80 in the highest and a sign.
    /// </summary>
    public static IReadOnlyCollection<string> Suspects(string assembly)
    {
        var code = AvrProducts.Parse(assembly.Split('\n'));
        var found = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] is { Name: "cp" or "cpi", Operands: [_, _] } && MayBeWrong(code, i) && AvrProducts.MethodAt(code, i) is { } method)
            {
                found.Add(method);
            }
        }

        return found;
    }

    /// <summary>
    /// False when the comparison at <paramref name="start"/> and what follows it show that it is none of these: by a byte of
    /// the constant, or as no branch by its order follows. LLVM compares a 0 in the lowest 16 bits of a constant with r1, so
    /// another register there is a variable. A label or a jump in the middle, which LLVM's sharing of code makes, shows nothing.
    /// </summary>
    private static bool MayBeWrong(Instruction?[] code, int start)
    {
        var (last, bytes) = (Constant(code, start), 1);
        if (last is null)
        {
            return false;
        }

        for (var i = start + 1; i < code.Length; i++)
        {
            switch (code[i])
            {
                case null:
                    break;
                case { Name: "cpc" }:
                    if (last is not (null or 0) || (last is null && bytes == 2))
                    {
                        return false;
                    }

                    (last, bytes) = (Constant(code, i), bytes + 1);
                    break;
                case { Name: "brge" or "brlt" }:
                    return last is null or 0x80;
                case { Name: "brsh" or "brlo" or "brcc" or "brcs" }:
                    return last is null or 0;
                case { Label: not null } or { Name: "rjmp" or "jmp" }:
                    return last is null or 0 or 0x80;
                case { Name: "in" or "out" or "mov" or "movw" or "ldi" or "ser" or "ldd" or "ld" or "lds" or "lpm" or "elpm" or "std"
                    or "st" or "sts" or "push" or "pop" or "adiw" or "sbiw" or "subi" or "sbci" }:
                    // moves, and an access far in the frame, which keeps the flags
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// The number the comparison at <paramref name="line"/> compares a byte with, where the lines before it show it: r1, which
    /// is 0, the number in <c>cpi</c>, or what <c>ldi</c> put into the register; else null.
    /// </summary>
    private static int? Constant(Instruction?[] code, int line)
    {
        var step = code[line]!;
        if (step.Name == "cpi")
        {
            return Number(step.Operands[1]);
        }

        if (Instruction.Register(step.Operands[1]) is not { } register || register == 1)
        {
            return Instruction.Register(step.Operands[1]) == 1 ? 0 : null;
        }

        for (var i = line - 1; i >= 0 && code[i]?.Label is null; i--)
        {
            if (code[i] is { } before && Writes(before, register))
            {
                return before.Name == "ldi" ? Number(before.Operands[1]) : null;
            }
        }

        return null;

        static int? Number(string text) =>
            int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number & 0xFF : null;
    }

    /// <summary>True when <paramref name="step"/> may change <paramref name="register"/>.</summary>
    private static bool Writes(Instruction step, int register) => step.IsCall || step.Name is "mul" or "muls" or "mulsu"
        || (step.Operands.Length > 0 && Instruction.Register(step.Operands[0]) is { } first
            && (first == register || (first + 1 == register && step.Name is "movw" or "adiw" or "sbiw")));

    /// <summary>
    /// The functions of <paramref name="listing"/>, LLVM's print of the instructions it selected, with a comparison "&gt;=" with
    /// the smallest number.
    /// </summary>
    public static IReadOnlyCollection<string> Faulty(string listing)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        string? function = null;
        var definitions = new Dictionary<string, (string Name, string[] Operands)>(StringComparer.Ordinal);
        var compared = new List<string>();
        foreach (var line in listing.Split('\n'))
        {
            if (FunctionLine().Match(line) is { Success: true } start)
            {
                (function, compared) = (start.Groups[1].Value, []);
                definitions.Clear();
                continue;
            }

            if (InstructionLine().Match(line) is not { Success: true } match)
            {
                continue;
            }

            var name = match.Groups["name"].Value;
            string[] operands = [.. match.Groups["operands"].Value.Split(',').Select(Operand)];
            if (match.Groups["result"].Success)
            {
                definitions[Operand(match.Groups["result"].Value)] = (name, operands);
            }

            if (name.StartsWith("CP", StringComparison.Ordinal) && operands.Length >= 2)
            {
                if (!name.StartsWith("CPC", StringComparison.Ordinal))
                {
                    compared = [];
                }

                compared.Add(operands[1]);
                if (name.Contains("CW", StringComparison.Ordinal) || name.Contains("PW", StringComparison.Ordinal))
                {
                    // a comparison of 16 bits: the constant's two bytes
                    compared[^1] = $"{operands[1]}.sub_lo";
                    compared.Add($"{operands[1]}.sub_hi");
                }
            }
            else if (function is not null && compared.Count > 0 && Order(name, operands) is { } isSigned
                && compared.Select((operand, i) => Byte(operand, definitions, 0) == (isSigned && i == compared.Count - 1 ? 0x80 : 0))
                    .All(isSmallest => isSmallest))
            {
                found.Add(function);
            }
        }

        return found;
    }

    /// <summary>True for a "&gt;=" with a sign, false for one without, null for any other use of a comparison.</summary>
    private static bool? Order(string name, string[] operands) => name switch
    {
        "BRGEk" => true,
        "BRSHk" => false,
        "Select8" or "Select16" when operands.Length >= 3 => operands[2] switch { "2" => true, "4" => false, _ => null },
        _ => null,
    };

    /// <summary>The byte <paramref name="operand"/> holds when it is a constant's, or null.</summary>
    private static int? Byte(string operand, Dictionary<string, (string Name, string[] Operands)> definitions, int depth)
    {
        if (operand == "$r1")
        {
            return 0;
        }

        if (int.TryParse(operand, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var constant))
        {
            return constant & 0xFF;
        }

        var dot = operand.IndexOf('.', StringComparison.Ordinal);
        var (register, part) = dot < 0 ? (operand, "") : (operand[..dot], operand[(dot + 1)..]);
        if (depth > 8 || !definitions.TryGetValue(register, out var definition))
        {
            return null;
        }

        var (name, operands) = definition;
        switch (name)
        {
            case "LDIRdK" or "LDIWRdK" when int.TryParse(operands[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number):
                return (part == "sub_hi" ? number >> 8 : number) & 0xFF;
            case "CopyZero":
                return 0;
            case "COPY":
                return Byte(part.Length == 0 ? operands[0] : $"{operands[0]}.{part}", definitions, depth + 1);
            case "REG_SEQUENCE":
                var at = Array.IndexOf(operands, $"%subreg.{part}");
                return at < 1 ? null : Byte(operands[at - 1], definitions, depth + 1);
            default:
                return null;
        }
    }

    /// <summary>An operand without its flags and its class: "%12" of "killed %12:dldregs", "%12.sub_lo" of "%12.sub_lo:dldregs".</summary>
    private static string Operand(string text)
    {
        var name = text.Trim();
        name = name[(name.LastIndexOf(' ') + 1)..];
        var end = name.IndexOfAny([':', '(']);
        return end < 0 ? name : name[..end];
    }

    /// <summary>
    /// <paramref name="code"/>, LLVM's optimized form of a file, with the 64-bit comparisons by order in
    /// <paramref name="functions"/> written with 32-bit ones of the halves, and the operations LLVM makes such comparisons of
    /// written out.
    /// </summary>
    public static string Rewrite(string code, IReadOnlyCollection<string> functions)
    {
        var writer = new Writer();
        var isIn = false;
        foreach (var line in code.Split('\n'))
        {
            if (Definition().Match(line) is { Success: true } start)
            {
                isIn = functions.Contains(start.Groups[1].Value.Trim('"'));
            }

            if (isIn && Comparison().Match(line) is { Success: true } comparison)
            {
                writer.Compare(comparison.Groups["result"].Value, comparison.Groups["order"].Value, comparison.Groups["x"].Value,
                    comparison.Groups["y"].Value);
            }
            else if (isIn && Operation().Match(line) is { Success: true } operation)
            {
                var (result, x, y) = (operation.Groups["result"].Value, operation.Groups["x"].Value, operation.Groups["y"].Value);
                writer.Operate(result, operation.Groups["name"].Value, x, y, operation.Groups["overflow"].Success);
            }
            else if (isIn && ThreeWay().Match(line) is { Success: true } threeWay)
            {
                writer.CompareThreeWays(threeWay.Groups["result"].Value, threeWay.Groups["sign"].Value, threeWay.Groups["type"].Value,
                    threeWay.Groups["of"].Value, threeWay.Groups["x"].Value, threeWay.Groups["y"].Value);
            }
            else
            {
                writer.Lines.Add(line);
            }
        }

        return string.Join('\n', writer.Lines);
    }

    /// <summary>Writes LLVM's language: operations on 64 bits whose comparisons are of 32.</summary>
    private sealed class Writer
    {
        private int _count;

        public List<string> Lines { get; } = [];

        /// <summary><paramref name="result"/> = x <paramref name="order"/> y: "sgt", "ule", ...</summary>
        public void Compare(string result, string order, string x, string y)
        {
            var sign = order[0];
            var isGreater = order[1] == 'g';
            var isEqualToo = order[2] == 'e';
            var (highX, lowX) = Halves(x);
            var (highY, lowY) = Halves(y);
            var strict = isGreater ? "gt" : "lt";

            // the lower halves decide where the upper ones are the same, but for a constant half that decides by itself
            if (lowY == (isGreater == isEqualToo ? "0" : "-1"))
            {
                Lines.Add($"  {result} = icmp {sign}{(isEqualToo ? isGreater ? "ge" : "le" : strict)} i32 {highX}, {highY}");
                return;
            }

            var (same, low, high) = (New($"icmp eq i32 {highX}, {highY}"), New($"icmp u{strict[0]}{order[2]} i32 {lowX}, {lowY}"),
                New($"icmp {sign}{strict} i32 {highX}, {highY}"));
            Lines.Add($"  {result} = select i1 {same}, i1 {low}, i1 {high}");
        }

        /// <summary>
        /// <paramref name="result"/>, of <paramref name="type"/>, = -1, 0 or 1 where x is less than, equal to or more than y, with a
        /// <paramref name="sign"/> "s" or without, "u": LLVM's scmp and ucmp, which it takes apart too late to leave a
        /// comparison out that is always false. So it takes numbers of 16 and 32 bits too, x and y of type <paramref name="of"/>.
        /// </summary>
        public void CompareThreeWays(string result, string sign, string type, string of, string x, string y)
        {
            var (isLess, isGreater) = (Name(), Name());
            if (of == "i64")
            {
                Compare(isLess, sign + "lt", x, y);
                Compare(isGreater, sign + "gt", x, y);
            }
            else
            {
                Lines.Add($"  {isLess} = icmp {sign}lt {of} {x}, {y}");
                Lines.Add($"  {isGreater} = icmp {sign}gt {of} {x}, {y}");
            }

            Lines.Add($"  {result} = select i1 {isLess}, {type} -1, {type} {New($"zext i1 {isGreater} to {type}")}");
        }

        /// <summary>
        /// <paramref name="result"/> = one of LLVM's operations on x and y ("umax", "sadd.sat"); with
        /// <paramref name="hasOverflow"/> the number and whether it is out of range.
        /// </summary>
        public void Operate(string result, string name, string x, string y, bool hasOverflow)
        {
            if (name is "umax" or "umin" or "smax" or "smin")
            {
                var isGreater = Name();
                Compare(isGreater, name[0] + "gt", x, y);
                Lines.Add($"  {result} = select i1 {isGreater}, i64 {(name.EndsWith("max", StringComparison.Ordinal) ? $"{x}, i64 {y}" : $"{y}, i64 {x}")}");
                return;
            }

            var isAddition = name.Contains("add", StringComparison.Ordinal);
            var number = New($"{(isAddition ? "add" : "sub")} i64 {x}, {y}");
            var isOut = Name();
            if (name[0] == 'u')
            {
                // x + y < x, x - y with x < y
                Compare(isOut, "ult", isAddition ? number : x, isAddition ? x : y);
            }
            else
            {
                // the sign is not that of both numbers added, or not that of x where y has the other
                var first = New($"xor i64 {x}, {(isAddition ? number : y)}");
                var second = New($"xor i64 {(isAddition ? y : x)}, {number}");
                Compare(isOut, "slt", New($"and i64 {first}, {second}"), "0");
            }

            if (hasOverflow)
            {
                Lines.Add($"  {result} = insertvalue {{ i64, i1 }} {New($"insertvalue {{ i64, i1 }} poison, i64 {number}, 0")}, i1 {isOut}, 1");
                return;
            }

            var most = name[0] == 'u' ? isAddition ? "-1" : "0"
                : New($"xor i64 {New($"ashr i64 {number}, 63")}, {long.MinValue.ToString(CultureInfo.InvariantCulture)}");
            Lines.Add($"  {result} = select i1 {isOut}, i64 {most}, i64 {number}");
        }

        private (string High, string Low) Halves(string x)
        {
            if (long.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                return (Number((int)(number >> 32)), Number(unchecked((int)number)));
            }

            return (New($"trunc i64 {New($"lshr i64 {x}, 32")} to i32"), New($"trunc i64 {x} to i32"));
        }

        /// <summary>The name of a new value, <paramref name="value"/>.</summary>
        private string New(string value)
        {
            var name = Name();
            Lines.Add($"  {name} = {value}");
            return name;
        }

        private string Name() => $"%ChipSharp.{_count++}";

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^# Machine code for function ([^:]+):")]
    private static partial Regex FunctionLine();

    [GeneratedRegex(@"^\s+(?:(?<result>(?:[a-z-]+ )*[%$][^=,]+) = )?(?:[a-z-]+ )*(?<name>[A-Z]\w*)(?: (?<operands>.*?))?\r?$")]
    private static partial Regex InstructionLine();

    private const string Value = """%(?:[\w.$-]+|"[^"]*")|-?\d+""";

    [GeneratedRegex("""^define .*?@("[^"]*"|[\w.$-]+)\(""")]
    private static partial Regex Definition();

    [GeneratedRegex($"^\\s+(?<result>{Value}) = icmp (?:samesign )?(?<order>[su][gl][te]) i64 (?<x>{Value}), (?<y>{Value})")]
    private static partial Regex Comparison();

    /// <summary>What LLVM knows of an argument, before it: "noundef ", "range(i64 0, 5) ".</summary>
    private const string Attributes = @"(?:[a-z]\w*(?:\([^()]*\))? )*";

    [GeneratedRegex($"^\\s+(?<result>{Value}) = [^@]*call [^@]*@llvm\\.(?<name>[us](?:max|min|add\\.sat|sub\\.sat|(?:add|sub)(?<overflow>\\.with\\.overflow)))\\.i64\\(i64 {Attributes}(?<x>{Value}), i64 {Attributes}(?<y>{Value})\\)")]
    private static partial Regex Operation();

    [GeneratedRegex($"^\\s+(?<result>{Value}) = [^@]*call [^@]*@llvm\\.(?<sign>[us])cmp\\.(?<type>i\\d+)\\.(?<of>i\\d+)\\(i\\d+ {Attributes}(?<x>{Value}), i\\d+ {Attributes}(?<y>{Value})\\)")]
    private static partial Regex ThreeWay();
}
