using System.Globalization;
using System.Text.RegularExpressions;
using Instruction = ChipSharp.Toolchain.Clang.AvrProducts.Instruction;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// The instructions LLVM 22.1.8 (the one in Zig 0.17.1) writes for an AVR that the chip does not have, because an operand is
/// out of the instruction's reach. An AVR's instructions with a constant take the registers r16 to r31 only; in a method with
/// many variables LLVM may give one a lower register (seen: <c>ldi r5, 3</c>, from its register allocator, and
/// <c>cpi r1, 0</c>). It says nothing: the four bits the instruction has for the register name another one, r21 for r5, and the
/// program computes with whatever is there. The same goes for a load or store further than 63 bytes from Y or Z.
/// <para>
/// So the toolchain reads the assembly of every source it compiles for an AVR (<see cref="Repair"/>), and does what the
/// instruction was to do through r16, which is kept and put back, 6 bytes more: neither <c>push</c>, <c>pop</c>, <c>ldi</c>
/// nor <c>mov</c> touches the flags, and the instruction with a register in place of the constant leaves the same ones. What it
/// cannot put right so, the build stops for.
/// </para>
/// </summary>
internal static partial class AvrOperands
{
    /// <summary>
    /// The instructions with a constant, which take r16 to r31, and what does the same with a register for the constant
    /// (AVR Instruction Set Manual, DS40002198B, each instruction's "Operands": 16 ≤ d ≤ 31). SER is LDI with 255.
    /// </summary>
    private static readonly Dictionary<string, string> WithRegister = new(StringComparer.Ordinal)
    {
        ["ldi"] = "mov", ["ser"] = "mov", ["cpi"] = "cp", ["subi"] = "sub", ["sbci"] = "sbc", ["andi"] = "and", ["ori"] = "or", ["sbr"] = "or",
    };

    /// <summary>
    /// Puts the instructions of <paramref name="assembly"/> that the chip does not have right. Returns false when there is
    /// none; else the assembly without them is <paramref name="repaired"/>, or that is null when it cannot do it, and then
    /// <paramref name="line"/> is the first it cannot, and <paramref name="method"/> the symbol of the function it is in.
    /// </summary>
    public static bool Repair(string assembly, out string? repaired, out string? line, out string? method)
    {
        var lines = assembly.Split('\n');
        var code = AvrProducts.Parse(lines);
        (repaired, line, method) = (null, null, null);
        var wrong = Enumerable.Range(0, code.Length).Where(i => code[i] is { Label: null } step && !Exists(step)).ToHashSet();
        if (wrong.Count == 0)
        {
            return false;
        }

        var result = new List<string>(lines.Length + wrong.Count * 3);
        var isSkipped = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var step = code[i];
            if (wrong.Contains(i))
            {
                // one instruction can be jumped over, four cannot
                if (isSkipped || !WithRegister.TryGetValue(step!.Name, out var other) || Register(step, 0) is not < 16)
                {
                    (line, method) = (lines[i].Trim().Replace('\t', ' '), AvrProducts.MethodAt(code, i));
                    return true;
                }

                result.AddRange(["\tpush\tr16", $"\tldi\tr16, {(step.Name == "ser" ? "255" : step.Operands[1])}",
                    $"\t{other}\t{step.Operands[0]}, r16", "\tpop\tr16"]);
            }
            else
            {
                result.Add(lines[i]);
            }

            isSkipped = step?.Skips ?? isSkipped;
        }

        repaired = string.Join('\n', result);
        return true;
    }

    /// <summary>
    /// True when the chip has <paramref name="step"/> with its operands: the limits of the AVR Instruction Set Manual,
    /// DS40002198B, for each instruction LLVM writes that has any. (The reach of the branches is not among them: LLVM's object
    /// writer and the linker say so when one is too far.)
    /// </summary>
    private static bool Exists(Instruction step) => step.Name switch
    {
        _ when WithRegister.ContainsKey(step.Name) || step.Name == "cbr" => IsIn(Register(step, 0), 16, 31),
        "muls" => IsIn(Register(step, 0), 16, 31) && IsIn(Register(step, 1), 16, 31),
        "mulsu" or "fmul" or "fmuls" or "fmulsu" => IsIn(Register(step, 0), 16, 23) && IsIn(Register(step, 1), 16, 23),
        "adiw" or "sbiw" => Register(step, 0) is null or 24 or 26 or 28 or 30 && IsIn(Number(step, 1), 0, 63),
        "movw" => (Register(step, 0) ?? 0) % 2 == 0 && (Register(step, 1) ?? 0) % 2 == 0,
        "ldd" => IsIn(Displacement(step, 1), 0, 63),
        "std" => IsIn(Displacement(step, 0), 0, 63),
        "in" => IsIn(Number(step, 1), 0, 63),
        "out" => IsIn(Number(step, 0), 0, 63),
        "sbi" or "cbi" or "sbic" or "sbis" => IsIn(Number(step, 0), 0, 31) && IsIn(Number(step, 1), 0, 7),
        "bst" or "bld" or "sbrc" or "sbrs" => IsIn(Number(step, 1), 0, 7),
        _ => true,
    };

    /// <summary>True when <paramref name="value"/> is in the instruction's reach, or is no plain number or register.</summary>
    private static bool IsIn(int? value, int least, int most) => value is not { } number || (number >= least && number <= most);

    private static int? Register(Instruction step, int operand) =>
        operand < step.Operands.Length ? Instruction.Register(step.Operands[operand]) : null;

    private static int? Number(Instruction step, int operand) => operand < step.Operands.Length
        && int.TryParse(step.Operands[operand], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>The 62 of <c>Y+62</c>.</summary>
    private static int? Displacement(Instruction step, int operand) =>
        operand < step.Operands.Length && Far().Match(step.Operands[operand]) is { Success: true } far
            ? int.Parse(far.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"^[YZ]\+(\d+)$")]
    private static partial Regex Far();
}
