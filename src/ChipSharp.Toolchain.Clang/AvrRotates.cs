using System.Globalization;
using System.Text.RegularExpressions;
using Instruction = ChipSharp.Toolchain.Clang.AvrProducts.Instruction;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// The shifts LLVM 22.1.8 (the one in Zig 0.17.1) gets wrong on an AVR: a number of 32 bits shifted left whose upper part it
/// takes for undefined, as only its lower part counts: <c>x - ((high &lt;&lt; 16) + (a &amp; 0xFFFF) * 2)</c>. The bit that goes from the
/// lower part into the upper one counts all the same. LLVM writes the rotate that takes it, <c>rol r</c>, as <c>adc r, r</c>
/// (AVRISelLowering.cpp, insertMultibyteShift). The lowest bit of r + r + carry is the carry, whatever r holds. But an undefined
/// register is another one each time it is read, so <c>adc r20, r24</c> may come of it, whose lowest bit is anything.
/// <para>
/// The assembly shows such an instruction, not whether its registers are undefined: x + (x &amp; 0xFFFF) looks the same. LLVM's
/// own print of the last form of the code does (<see cref="Last"/>): "undef" stands with both. It has the instructions in
/// the order of the assembly, so the first <c>adc</c> or <c>rol</c> of the one is the first of the other, and so on. It is asked
/// for only when the assembly has an <c>adc</c> of two registers that takes the bit of a shift (<see cref="Suspects"/>), and
/// each that is undefined in it is written as the rotate it was to be (<see cref="Repair"/>), of the same size. Where the two do
/// not agree, the build stops.
/// </para>
/// </summary>
internal static partial class AvrRotates
{
    /// <summary>LLVM's option that prints the last form of the code, which it has written the assembly of.</summary>
    public const string Last = "-print-after=avr-asm-printer";

    /// <summary>
    /// The functions of <paramref name="assembly"/> with an <c>adc</c> of two registers that takes the bit a shift to the left
    /// put out, or whose carry comes from before a label.
    /// </summary>
    public static IReadOnlyCollection<string> Suspects(string assembly)
    {
        var code = AvrProducts.Parse(assembly.Split('\n'));
        var found = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] is { Name: "adc", Operands: [var to, var other] } && to != other && TakesShiftedBit(code, i)
                && AvrProducts.MethodAt(code, i) is { } method)
            {
                found.Add(method);
            }
        }

        return found;
    }

    private static bool TakesShiftedBit(Instruction?[] code, int line)
    {
        var isKept = false;
        for (var i = line - 1; i >= 0; i--)
        {
            switch (code[i])
            {
                case null:
                    break;
                case { RestoresFlags: true }:
                    // an access far in the frame: what set the flags is before it
                    isKept = true;
                    break;
                case { TakesFlags: true }:
                    isKept = false;
                    break;
                case { Label: not null } or { Name: "lsl" or "rol" } when !isKept:
                    return true;
                case { Name: "add" or "adc" or "adiw" or "sub" or "subi" or "sbc" or "sbci" or "sbiw" or "cp" or "cpc" or "cpi" or "neg"
                    or "com" or "lsr" or "ror" or "asr" or "mul" or "muls" or "mulsu" or "call" or "rcall" or "icall" } when !isKept:
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Writes the undefined additions of <paramref name="assembly"/> as rotates, by <paramref name="listing"/>, LLVM's print of
    /// the same code. Returns false when there is none; else the assembly is <paramref name="repaired"/>, or that is null when
    /// the two do not agree, and <paramref name="method"/> is the first function with one.
    /// </summary>
    public static bool Repair(string assembly, string listing, out string? repaired, out string? method)
    {
        (repaired, method) = (null, null);
        var lines = assembly.Split('\n');
        var code = AvrProducts.Parse(lines);
        var isChanged = false;
        foreach (var (function, additions) in Additions(listing))
        {
            if (!additions.Exists(addition => addition.IsUndefined))
            {
                continue;
            }

            method ??= function;
            var start = Array.FindIndex(code, step => step?.Label == function || step?.Label == $"\"{function}\"");
            var places = new List<int>();
            var isInline = false;
            for (var i = start + 1; start >= 0 && i < lines.Length && !lines[i].StartsWith(".Lfunc_end", StringComparison.Ordinal); i++)
            {
                isInline = InlineLine().Match(lines[i]) is { Success: true } inline ? inline.Groups[1].Length == 0 : isInline;
                if (!isInline && code[i]?.Name is "adc" or "rol")
                {
                    places.Add(i);
                }
            }

            if (places.Count != additions.Count || !places.Zip(additions).All(pair => IsSame(code[pair.First]!, pair.Second)))
            {
                return true;
            }

            foreach (var (place, addition) in places.Zip(additions).Where(pair => pair.Second.IsUndefined))
            {
                lines[place] = $"\trol\tr{addition.To}";
                isChanged = true;
            }
        }

        if (isChanged)
        {
            repaired = string.Join('\n', lines);
        }

        return isChanged;
    }

    private static bool IsSame(Instruction step, Addition addition) => Instruction.Register(step.Operands[0]) == addition.To
        && Instruction.Register(step.Operands[^1]) == addition.Other;

    /// <summary>An <c>adc</c>: its registers, and whether both are undefined and two different ones.</summary>
    private sealed record Addition(int To, int Other, bool IsUndefined);

    /// <summary>The <c>adc</c> instructions of each function of <paramref name="listing"/>, in its order.</summary>
    private static List<(string Function, List<Addition> Additions)> Additions(string listing)
    {
        var functions = new List<(string, List<Addition>)>();
        foreach (var line in listing.Split('\n'))
        {
            if (FunctionLine().Match(line) is { Success: true } start)
            {
                functions.Add((start.Groups[1].Value, []));
            }
            else if (functions.Count > 0 && AdditionLine().Match(line) is { Success: true } match)
            {
                var (to, other) = (Register(match.Groups["to"]), Register(match.Groups["other"]));
                functions[^1].Item2.Add(new Addition(to, other, to != other
                    && match.Groups["first"].Value.Contains("undef ", StringComparison.Ordinal)
                    && match.Groups["second"].Value.Contains("undef ", StringComparison.Ordinal)));
            }
        }

        return functions;
    }

    private static int Register(Group number) => int.Parse(number.Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^# Machine code for function ([^:]+):")]
    private static partial Regex FunctionLine();

    [GeneratedRegex(@"^\s+[^=]*= (?:[a-z-]+ )*ADCRdRr (?<first>(?:[a-z-]+ )*)\$r(?<to>\d+)(?:\([^)]*\))?, (?<second>(?:[a-z-]+ )*)\$r(?<other>\d+)")]
    private static partial Regex AdditionLine();

    [GeneratedRegex(@"^\s*[;#]\s*(NO_)?APP\b")]
    private static partial Regex InlineLine();
}
