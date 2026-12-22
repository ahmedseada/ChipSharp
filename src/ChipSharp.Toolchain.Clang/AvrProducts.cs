using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// The products LLVM 22.1.8 (the one in Zig 0.17.1) loses on an AVR. MUL and its kin leave their product in r1:r0. LLVM's
/// register coalescer may leave the low byte there, in r0, until it is used; but r0 is also the scratch register of a load or
/// store in the frame beyond Y+63, which takes the flags aside: <c>in r0, 63; adiw r28, n; ldd r24, Y+62; sbiw r28, n;
/// out 63, r0</c>. One of these between a product and its use, and the program computes with the flags instead: a wrong
/// number, with no message. It takes a frame of more than 63 bytes and a multiplication, no more.
/// <para>
/// Whether a program has it shows only in the assembly LLVM made of it, and there it shows surely: r0 is the scratch of
/// those accesses, or it is a product, and nothing else (every use of it in the assembly of the examples and of the runtime
/// is one of the two). So the toolchain reads the assembly of every source it compiles for an AVR (<see cref="Repair"/>):
/// from each read of a product back along every way that leads there, to what set r0. Where that is the flags, the accesses
/// that took them get a push of r0 before and a pop after: 4 bytes. A source without that is compiled as ever.
/// </para>
/// </summary>
internal static partial class AvrProducts
{
    /// <summary>
    /// Clang's arguments that keep LLVM from it altogether, for assembly <see cref="Repair"/> cannot put right: without the
    /// coalescer, every product goes to a register of its own. The code is some 13% bigger.
    /// </summary>
    public static IReadOnlyList<string> WithoutCoalescer { get; } = ["-mllvm", "-join-liveintervals=false"];

    /// <summary>Part of the build cache's key: objects of builds that did not look for lost products are not taken.</summary>
    public const string CacheKey = "avr products 1";

    /// <summary>
    /// Puts the lost products of <paramref name="assembly"/> right. Returns null when it has none; the assembly with them
    /// right in <paramref name="repaired"/>, or null there when it cannot do that.
    /// </summary>
    public static bool Repair(string assembly, out string? repaired)
    {
        var lines = assembly.Split('\n');
        var code = Parse(lines);
        var lost = Lost(code);
        repaired = null;
        if (lost.Count == 0)
        {
            return false;
        }

        // each access that takes the flags in r0: from there to the line that puts them back, with nothing in between that
        // reads r0 (the store of the product itself) or moves the stack pointer
        var ends = new Dictionary<int, int>();
        foreach (var start in lost)
        {
            var end = start + 1;
            while (end < code.Length && (code[end] is null || code[end]!.LeavesR0Alone))
            {
                end++;
            }

            if (end >= code.Length || !code[end]!.RestoresFlags)
            {
                return true;
            }

            ends.Add(start, end);
        }

        // accesses in a row, with nothing in between that needs r0, the stack or another way in, share a push and a pop
        var (before, after) = (new HashSet<int>(), new HashSet<int>());
        int? open = null;
        foreach (var start in lost.Order())
        {
            if (open is { } last && Enumerable.Range(last + 1, start - last - 1)
                .All(i => code[i] is null || code[i]!.LeavesR0Alone))
            {
                after.Remove(last);
            }
            else
            {
                before.Add(start);
            }

            open = ends[start];
            after.Add(ends[start]);
        }

        var result = new List<string>(lines.Length + before.Count * 2);
        for (var i = 0; i < lines.Length; i++)
        {
            if (before.Contains(i))
            {
                result.Add("\tpush\tr0");
            }

            result.Add(lines[i]);
            if (after.Contains(i))
            {
                result.Add("\tpop\tr0");
            }
        }

        // the proof that it is right: no read of a product is left that the flags reach
        if (Lost(Parse(result)).Count == 0)
        {
            repaired = string.Join('\n', result);
        }

        return true;
    }

    /// <summary>True when <paramref name="assembly"/> loses a product.</summary>
    public static bool Loses(string assembly) => Lost(Parse(assembly.Split('\n'))).Count > 0;

    /// <summary>
    /// The instructions of <paramref name="lines"/>, and the labels something jumps to: a local label nothing names (one of
    /// the debug information's) is no way in.
    /// </summary>
    private static Instruction?[] Parse(IEnumerable<string> lines)
    {
        Instruction?[] code = [.. lines.Select(Instruction.Parse)];
        if (!code.Any(step => step is { JumpsAnywhere: true }))
        {
            var targets = code.Select(step => step?.Target).OfType<string>().ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < code.Length; i++)
            {
                if (code[i]?.Label is { } label && label.StartsWith(".L", StringComparison.Ordinal) && !targets.Contains(label))
                {
                    code[i] = null;
                }
            }
        }

        return code;
    }

    /// <summary>The lines that take the flags in r0 where a product still to be read may be.</summary>
    private static HashSet<int> Lost(Instruction?[] code)
    {
        var lines = Enumerable.Range(0, code.Length).Where(i => code[i] is not null).ToArray();
        var place = lines.Select((line, i) => (line, i)).ToDictionary(pair => pair.line, pair => pair.i);
        var labels = lines.Where(line => code[line]!.Label is not null).ToLookup(line => code[line]!.Label!);

        // the lines a line may be reached from
        var from = lines.ToDictionary(line => line, _ => new List<int>());
        foreach (var line in lines)
        {
            var step = code[line]!;
            if (!step.Ends && place[line] + 1 < lines.Length)
            {
                from[lines[place[line] + 1]].Add(line);
            }

            if (step.Skips && place[line] + 2 < lines.Length)
            {
                from[lines[place[line] + 2]].Add(line);
            }

            foreach (var target in step.JumpsAnywhere ? labels.SelectMany(label => label)
                : step.Target is { } name ? labels[name] : [])
            {
                from[target].Add(line);
            }
        }

        var lost = new HashSet<int>();
        foreach (var read in lines.Where(line => code[line]!.ReadsProduct))
        {
            var seen = new HashSet<int>();
            var ways = new Stack<int>(from[read]);
            while (ways.TryPop(out var line))
            {
                if (!seen.Add(line))
                {
                    continue;
                }

                var step = code[line]!;
                if (step.TakesFlags)
                {
                    // and on: each of them between the product and its use has to leave it alone
                    lost.Add(line);
                }

                if (step.Pops && Pushed(code, lines, place[line]) is { } push)
                {
                    // what r0 was when it was pushed
                    foreach (var way in from[push])
                    {
                        ways.Push(way);
                    }
                }
                else if (step.TakesFlags || !step.Sets)
                {
                    foreach (var way in from[line])
                    {
                        ways.Push(way);
                    }
                }
            }
        }

        return lost;
    }

    /// <summary>
    /// The push of r0 that the pop at <paramref name="pop"/> undoes, in the same run of lines; null when there is none.
    /// </summary>
    private static int? Pushed(Instruction?[] code, int[] lines, int pop)
    {
        for (var i = pop - 1; i >= 0; i--)
        {
            var step = code[lines[i]]!;
            if (step.Pushes)
            {
                return lines[i];
            }

            if (step.Label is not null || step.Leaves || step.MovesStack)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>One line of assembly that is an instruction or a label.</summary>
    private sealed partial record Instruction(string? Label, string Name, string[] Operands)
    {
        private static readonly HashSet<string> Products =
            new(StringComparer.Ordinal) { "mul", "muls", "mulsu", "fmul", "fmuls", "fmulsu" };

        /// <summary>The instructions that only write their first operand.</summary>
        private static readonly HashSet<string> Writes =
            new(StringComparer.Ordinal) { "mov", "movw", "ldi", "ld", "ldd", "lds", "lpm", "elpm", "in", "pop", "clr", "ser" };

        /// <summary>The instructions that jump over the next one or not.</summary>
        private static readonly HashSet<string> SkipNames =
            new(StringComparer.Ordinal) { "cpse", "sbrc", "sbrs", "sbic", "sbis" };

        public static Instruction? Parse(string line)
        {
            var text = line.Contains(';', StringComparison.Ordinal) ? line[..line.IndexOf(';', StringComparison.Ordinal)] : line;
            text = text.Trim();
            if (LabelLine().Match(text) is { Success: true } label)
            {
                return new Instruction(label.Groups[1].Value, "", []);
            }

            if (text.Length == 0 || text[0] is '.' or '"' or '#' || Assignment().IsMatch(text))
            {
                return null;
            }

            var space = text.IndexOfAny([' ', '\t']);
            return space < 0
                ? new Instruction(null, text.ToLowerInvariant(), [])
                : new Instruction(null, text[..space].ToLowerInvariant(),
                    [.. text[space..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)]);
        }

        /// <summary><c>in r0, 63</c>: the flags (SREG, I/O address 63) to r0.</summary>
        public bool TakesFlags => Name == "in" && Is(0, 0) && Number(1) == 63;

        /// <summary><c>out 63, r0</c>: the flags back.</summary>
        public bool RestoresFlags => Name == "out" && Number(0) == 63 && Is(1, 0);

        /// <summary>True when it writes r0.</summary>
        public bool Sets => Products.Contains(Name) || IsCall || (Name is "lpm" or "elpm" && Operands.Length == 0)
            || (Name is "clr" or "eor" && Is(0, 0)) || (Writes.Contains(Name) && Is(0, 0));

        /// <summary>
        /// True when it reads r0 for more than to put the flags back or to keep it on the stack: a multiplication too, one
        /// of whose factors may be the product before (<c>mul r0, r18</c>).
        /// </summary>
        public bool ReadsProduct => !RestoresFlags && !Pushes && !(Name == "eor" && Is(0, 0) && Is(1, 0))
            && Operands.Skip(Writes.Contains(Name) ? 1 : 0).Any(operand => Register(operand) == 0);

        public bool Pushes => Name == "push" && Is(0, 0);

        public bool Pops => Name == "pop" && Is(0, 0);

        /// <summary>True when it neither touches r0 nor moves the stack pointer, and only the next line follows it.</summary>
        public bool LeavesR0Alone => !TouchesR0 && !MovesStack && !Leaves && Label is null;

        /// <summary>True when it reads or writes r0.</summary>
        public bool TouchesR0 => Products.Contains(Name) || Operands.Any(operand => Register(operand) == 0);

        /// <summary>True when it moves the stack pointer (I/O addresses 61 and 62), or a call, which does too.</summary>
        public bool MovesStack => Name is "push" or "pop" || IsCall || (Name == "out" && Number(0) is 61 or 62);

        public bool IsCall => Name is "call" or "rcall" or "icall" or "eicall";

        /// <summary>True when the next line does not follow it.</summary>
        public bool Ends => Name is "ret" or "reti" or "rjmp" or "jmp" or "ijmp" or "eijmp";

        /// <summary>A jump through an address: to any label.</summary>
        public bool JumpsAnywhere => Name is "ijmp" or "eijmp";

        public bool Skips => SkipNames.Contains(Name);

        /// <summary>True when what follows may not be the next line.</summary>
        public bool Leaves => Ends || Skips || Target is not null;

        /// <summary>The label a jump or a branch goes to.</summary>
        public string? Target => Name is "rjmp" or "jmp" || (Name.StartsWith("br", StringComparison.Ordinal) && Name != "break")
            ? Operands[^1]
            : null;

        private bool Is(int operand, int register) => operand < Operands.Length && Register(Operands[operand]) == register;

        private int? Number(int operand) => operand < Operands.Length
            && int.TryParse(Operands[operand], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

        private static int? Register(string operand) => RegisterName().Match(operand) is { Success: true } name
            ? int.Parse(name.Groups[1].Value, CultureInfo.InvariantCulture)
            : operand == "__tmp_reg__" ? 0 : null;

        [GeneratedRegex("^([A-Za-z_.$][A-Za-z0-9_.$]*|\"[^\"]+\"):")]
        private static partial Regex LabelLine();

        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*\\s*=")]
        private static partial Regex Assignment();

        [GeneratedRegex("^r([0-9]+)$")]
        private static partial Regex RegisterName();
    }
}
