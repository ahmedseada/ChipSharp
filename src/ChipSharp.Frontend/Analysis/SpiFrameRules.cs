using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The size of the frames of ChipSharp.Hardware's SpiFrames: a constant one must be 1 to 16 bits, on every target and without
/// one. A size known only when the program runs is SpiFrames's to check, and it stops the program on a mistake.
/// </summary>
internal static class SpiFrameRules
{
    private const string SpiFrames = "ChipSharp.Hardware.SpiFrames";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that makes a SpiFrames, or calls its Pack,
    /// with a constant size it does not have.
    /// </summary>
    public static void Apply(IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is
                    {
                        OpCode: IlOpCode.Call or IlOpCode.Newobj,
                        Operand: IlMethodOperand { Method: { Name: ".ctor" or "Pack", DeclaringType: IlNamedType { FullName: SpiFrames } } callee },
                    }
                    && SerialAnalogRules.ConstantArgument(method, instructions, i, callee.Name == "Pack" ? 0 : 1,
                        targets ??= SerialAnalogRules.BranchTargets(instructions)) is { } bits and (< 1 or > 16))
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.SpiFrameBits(bits,
                        callee.Name == "Pack" ? "SpiFrames.Pack's bits" : "SpiFrames's bits")));
                }
            }
        }
    }
}
