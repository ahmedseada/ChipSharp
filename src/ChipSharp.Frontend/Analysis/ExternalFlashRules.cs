using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's ExternalFlash on a target: a program that calls it needs a target whose file says
/// <c>"externalFlash": true</c> among its capabilities (a board with a flash chip its microcontroller maps into memory,
/// the WeAct MiniSTM32H743). On any other a call is a problem, which says so; so is a call from a part of
/// ChipSharp.Components that keeps its data there (ExternalFlashArea), as the program's own code. The whole-program pass
/// applies it when it checks a program for a target; checked without one, a program may use ExternalFlash.
/// </summary>
internal static class ExternalFlashRules
{
    private const string ExternalFlash = "ChipSharp.Hardware.ExternalFlash";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls ExternalFlash, on a target
    /// without the capability "externalFlash". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("externalFlash"))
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
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: ExternalFlash } },
                    })
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.NoExternalFlash(target.Name)));
                    found = true;
                }
            }
        }

        return found;
    }
}
