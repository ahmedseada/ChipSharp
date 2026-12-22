using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The size of the frames of ChipSharp.Hardware's SpiFrames and of Spi's WriteFrames and TransferFrames: a constant one must be
/// 1 to 16 bits, on every target and without one. A size known only when the program runs is theirs to check, and it stops the
/// program on a mistake.
/// </summary>
internal static class SpiFrameRules
{
    private const string SpiFrames = "ChipSharp.Hardware.SpiFrames";
    private const string Spi = "ChipSharp.Hardware.Spi";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that makes a SpiFrames, or calls its Pack
    /// or Spi's WriteFrames or TransferFrames, with a constant size no frame has.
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
                        Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType type } callee },
                    }
                    && BitsOf(type.FullName, callee.Name) is var (argument, where)
                    && SerialAnalogRules.ConstantArgument(method, instructions, i, argument,
                        targets ??= SerialAnalogRules.BranchTargets(instructions)) is { } bits and (< 1 or > 16))
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.SpiFrameBits(bits, where)));
                }
            }
        }
    }

    /// <summary>Which argument of a method is a frame's size, and what a message calls it; null for any other method.</summary>
    private static (int Argument, string Where)? BitsOf(string type, string method) => (type, method) switch
    {
        (SpiFrames, ".ctor") => (1, "SpiFrames's bits"),
        (SpiFrames, "Pack") => (0, "SpiFrames.Pack's bits"),
        (Spi, "WriteFrames" or "TransferFrames") => (1, $"Spi.{method}'s bits"),
        _ => null,
    };
}
