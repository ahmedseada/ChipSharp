using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Bitstream on a target: a program that calls it needs a target whose file says
/// <c>"bitstream": true</c> among its capabilities, a chip with hardware that times a pin by its own clock (today the
/// RP2040's and the RP2350's PIO, and the RMT of the ESP32, S3, C3, C5 and C6). On any other a call is a problem, which says so. The whole-program pass applies it
/// when it checks a program for a target; checked without one, a program may use Bitstream.
/// </summary>
internal static class BitstreamRules
{
    private const string Bitstream = "ChipSharp.Hardware.Bitstream";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Bitstream, on a target
    /// without the capability "bitstream". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("bitstream"))
        {
            return false;
        }

        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: Bitstream } },
                    })
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.NoBitstream(target.Name)));
                    found = true;
                }
            }
        }

        return found;
    }
}
