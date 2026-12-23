using System.Globalization;
using Instruction = ChipSharp.Toolchain.Clang.AvrProducts.Instruction;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// The additions LLVM 22.1.8 (the one in Zig 0.17.1) carries wrong on an AVR. An AVR adds no constant to a register, so LLVM
/// subtracts its negative: right for a sum by itself, but the subtraction leaves a borrow where the addition's upper part
/// takes a carry, and the borrow of x - (-c) is the opposite of the carry of x + c (c not 0). LLVM's selection patterns
/// (AVRInstrInfo.td, "These patterns convert add (x, -imm) to sub (x, imm)") do so in the middle of an addition too, in two:
/// <list type="bullet">
/// <item><c>addc x, c</c>, the lowest part of an addition of 32 or 64 bits, is <c>subi; sbci</c>. The part above it is an
/// <c>adc</c>, which takes the borrow: always wrong, by one. It takes a number whose lowest 16 bits that are not 0 LLVM
/// knows, and not all above them: <c>x + ((high &lt;&lt; 16) | 1488)</c>. (A number it knows whole is right: LLVM turns that
/// addition into a subtraction before it splits it.)</item>
/// <item><c>adde x, c</c> of 8 bits is <c>sbci</c>, which takes the carry off where it is to be added: wrong whenever there
/// is one. LLVM makes one where only a byte of an upper part is wanted and it knows that byte of the other number, a 0 most
/// often: <c>bytes[i] = (byte)((x + y) >> 16)</c> with a ushort y.</item>
/// </list>
/// <para>
/// Which additions come to that hangs on what LLVM works out about the numbers, so the C# or the .ll does not show it. The
/// assembly does, for certain: the lowest part's subtraction and an 8-bit <c>adde</c> have no other origin. Every
/// <c>adc</c> of LLVM's is the upper part of an addition or of a shift by one (<c>rol</c>), and takes the carry of an
/// addition; one that takes a subtraction's is the first case. Every <c>sbci</c> of a subtraction comes in a pair, for 16 bits;
/// one by itself, or one that takes an addition's carry, is the second. So the toolchain reads the assembly of every source it
/// compiles for an AVR and follows the carry through it, jumps included, and gives each such instruction the right one
/// (<see cref="Repair"/>), for 2 to 8 bytes. Where the ways that lead to one bring both kinds, or none to be seen, the source
/// is compiled without the sharing of code that makes such places (<see cref="WithoutTailMerging"/>), and the build stops if
/// one is left even so.
/// </para>
/// <para>
/// To see whether a later LLVM still needs it: <c>"lostProducts": "ignore"</c> in the target's "clang" leaves the assembly as
/// LLVM writes it. LLVM's issue 240185 is the first case with numbers of 96 and 128 bits.
/// </para>
/// </summary>
internal static class AvrCarries
{
    /// <summary>
    /// Clang's arguments that keep LLVM from sharing the end of two blocks, after which one <c>adc</c> may have the carry of an
    /// addition on one way and the borrow of a subtraction on the other.
    /// </summary>
    public static IReadOnlyList<string> WithoutTailMerging { get; } = ["-mllvm", "-enable-tail-merge=false"];

    /// <summary>What left the carry flag.</summary>
    private enum Source
    {
        /// <summary>Nothing seen yet.</summary>
        None,

        /// <summary>An addition or a shift to the left: the carry.</summary>
        Addition,

        /// <summary>A subtraction or a comparison: the borrow.</summary>
        Subtraction,

        /// <summary>Something else, or one on one way and another on the other.</summary>
        Other,
    }

    /// <summary>
    /// The carry flag at an instruction: what left it, and in <paramref name="Register"/> the register of the
    /// <c>subi</c> or <c>sbci</c> that did, else -1.
    /// </summary>
    private readonly record struct Carry(Source Source, int Register)
    {
        public static Carry Meet(Carry a, Carry b) => a.Source == Source.None ? b : b.Source == Source.None ? a
            : a.Source != b.Source ? new(Source.Other, -1) : a.Register == b.Register ? a : a with { Register = -1 };
    }

    /// <summary>The carry flag, and the one kept in r0 by an access far in the frame (<c>in r0, 63</c>).</summary>
    private readonly record struct State(Carry Now, Carry Kept)
    {
        public static State Meet(State a, State b) => new(Carry.Meet(a.Now, b.Now), Carry.Meet(a.Kept, b.Kept));
    }

    /// <summary>What is wrong with an instruction.</summary>
    private enum Fault
    {
        /// <summary>An <c>adc</c> takes a borrow.</summary>
        TakesBorrow,

        /// <summary>An <c>sbci</c> takes the carry off, where it is to be added.</summary>
        SubtractsCarry,

        /// <summary>The same with a borrow, which is 0 where the carry is 1.</summary>
        SubtractsBorrow,

        /// <summary>It cannot be told what it takes.</summary>
        Unknown,
    }

    /// <summary>
    /// Puts the additions of <paramref name="assembly"/> right. Returns false when none is wrong; else the assembly with
    /// them right is <paramref name="repaired"/>, or that is null when it cannot do it, and <paramref name="method"/> is the
    /// symbol of the function with the first one.
    /// </summary>
    public static bool Repair(string assembly, out string? repaired, out string? method)
    {
        var lines = assembly.Split('\n');
        var code = AvrProducts.Parse(lines);
        var faults = Faults(code);
        (repaired, method) = (null, null);
        if (faults.Count == 0)
        {
            return false;
        }

        method = AvrProducts.MethodAt(code, faults.Keys.Min());
        var known = faults.All(fault => fault.Value != Fault.Unknown
            && (fault.Value == Fault.TakesBorrow || Constant(code[fault.Key]!) is not null));
        if (!known)
        {
            return true;
        }

        var result = new List<string>(lines.Length + faults.Count * 6);
        var labels = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!faults.TryGetValue(i, out var fault))
            {
                result.Add(lines[i]);
                continue;
            }

            var (first, second) = ($".LChipSharp_carry{labels++}", $".LChipSharp_carry{labels++}");
            if (fault == Fault.TakesBorrow)
            {
                // the carry for the borrow, its opposite; no instruction of the AVR's turns it round
                result.AddRange([$"\tbrcs\t{first}", "\tsec", $"\trjmp\t{second}", $"{first}:", "\tclc", $"{second}:", lines[i]]);
                continue;
            }

            // x + c + carry as x + carry - (-c), where sbci has x - (-c) - carry
            var register = code[i]!.Operands[0];
            result.AddRange([$"\t{(fault == Fault.SubtractsCarry ? "brcc" : "brcs")}\t{first}", $"\tinc\t{register}", $"{first}:"]);
            if (Constant(code[i]!) != 0)
            {
                result.Add($"\tsubi\t{register}, {Constant(code[i]!)}");
            }
        }

        // the proof that it is right: no instruction is left that takes the wrong one
        if (Faults(AvrProducts.Parse(result)).Count == 0)
        {
            repaired = string.Join('\n', result);
        }

        return true;
    }

    /// <summary>The instructions of <paramref name="code"/> that take the wrong carry, by their line.</summary>
    private static Dictionary<int, Fault> Faults(Instruction?[] code)
    {
        var faults = new Dictionary<int, Fault>();
        var takers = Enumerable.Range(0, code.Length).Where(i => code[i]?.Name is "adc" or "rol" or "sbci").ToArray();
        if (takers.Length == 0)
        {
            return faults;
        }

        var before = Follow(code, out var next);
        foreach (var i in takers)
        {
            var step = code[i]!;
            var carry = before[i].Now;
            var register = AvrProducts.Instruction.Register(step.Operands[0]);
            var after = next[i] is [var only] ? code[only] : null;
            if (step.Name != "sbci")
            {
                // "rol r24; clr r24; rol r24", LLVM's shift by 15: what the first one takes is cleared
                var isCleared = (step.Name == "rol" || step.Operands[0] == step.Operands[1])
                    && after is { Name: "clr" or "eor" } && after.Operands.All(operand => operand == step.Operands[0]);
                if (carry.Source != Source.Addition && !isCleared)
                {
                    faults.Add(i, carry.Source == Source.Subtraction ? Fault.TakesBorrow : Fault.Unknown);
                }

                continue;
            }

            var isLow = register % 2 == 0 && after?.Name == "sbci" && AvrProducts.Instruction.Register(after.Operands[0]) == register + 1;
            var isHigh = register % 2 == 1 && carry.Register == register - 1;
            if (carry.Source is Source.None or Source.Other || (carry.Source == Source.Addition && isLow))
            {
                faults.Add(i, Fault.Unknown);
            }
            else if (carry.Source == Source.Addition)
            {
                faults.Add(i, Fault.SubtractsCarry);
            }
            else if (!isLow && !isHigh)
            {
                faults.Add(i, Fault.SubtractsBorrow);
            }
        }

        return faults;
    }

    /// <summary>
    /// The carry flag before each line of <paramref name="code"/>, on all the ways that lead there, and in
    /// <paramref name="next"/> the instructions that may follow each, past labels.
    /// </summary>
    private static State[] Follow(Instruction?[] code, out int[][] next)
    {
        var lines = Enumerable.Range(0, code.Length).Where(i => code[i] is not null).ToArray();
        var labels = lines.Where(i => code[i]!.Label is not null).ToLookup(i => code[i]!.Label!);
        var following = new int[code.Length][];
        for (var at = 0; at < lines.Length; at++)
        {
            var step = code[lines[at]]!;
            var ways = new List<int>();
            if (!step.Ends && at + 1 < lines.Length)
            {
                ways.Add(lines[at + 1]);
            }

            if (step.Skips && at + 2 < lines.Length)
            {
                ways.Add(lines[at + 2]);
            }

            if (step.Target is { } target)
            {
                ways.AddRange(labels[target]);
            }

            following[lines[at]] = [.. ways];
        }

        var before = new State[code.Length];
        var work = new Queue<int>(lines);
        var waiting = new HashSet<int>(lines);
        while (work.TryDequeue(out var line))
        {
            waiting.Remove(line);
            var after = After(code[line]!, before[line]);
            foreach (var way in following[line])
            {
                var met = State.Meet(before[way], after);
                if (met != before[way])
                {
                    before[way] = met;
                    if (waiting.Add(way))
                    {
                        work.Enqueue(way);
                    }
                }
            }
        }

        next = [.. following.Select(ways => ways is null ? [] : ways.Select(way => PastLabels(code, following, way)).Distinct().ToArray())];
        return before;
    }

    /// <summary>The first instruction from <paramref name="line"/> on that is no label and no jump.</summary>
    private static int PastLabels(Instruction?[] code, int[][] following, int line)
    {
        for (var steps = 0; steps < code.Length && (code[line]!.Label is not null || code[line]!.Name is "rjmp" or "jmp")
            && following[line] is [var only]; steps++)
        {
            line = only;
        }

        return line;
    }

    /// <summary>The carry flag after <paramref name="step"/> (AVR Instruction Set Manual, DS40002198, each instruction's "SREG").</summary>
    private static State After(Instruction step, State before)
    {
        if (step.Label is not null)
        {
            return before;
        }

        switch (step.Name)
        {
            case "add" or "adc" or "lsl" or "rol" or "adiw" or "sec" or "clc":
                return before with { Now = new(Source.Addition, -1) };
            case "subi" or "sbci":
                return before with { Now = new(Source.Subtraction, AvrProducts.Instruction.Register(step.Operands[0]) ?? -1) };
            case "sub" or "sbc" or "sbiw" or "cp" or "cpc" or "cpi" or "neg":
                return before with { Now = new(Source.Subtraction, -1) };
            case "in" when step.TakesFlags:
                return before with { Kept = before.Now };
            case "out" when step.RestoresFlags:
                return before with { Now = before.Kept };
            case "out" when step.Operands[0] == "63":
            case "com" or "lsr" or "ror" or "asr" or "mul" or "muls" or "mulsu" or "fmul" or "fmuls" or "fmulsu" or "bset" or "bclr"
                or "des" or "call" or "rcall" or "icall" or "eicall":
                return before with { Now = new(Source.Other, -1) };
            default:
                return before;
        }
    }

    /// <summary>The number <paramref name="step"/> subtracts, 0 to 255; null for one that is no number.</summary>
    private static int? Constant(Instruction step) =>
        int.TryParse(step.Operands[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number & 0xFF : null;
}
