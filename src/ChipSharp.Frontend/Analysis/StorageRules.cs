using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Storage on a target: a program that calls it needs a target whose file says
/// <c>"storage": true</c> among its capabilities (a chip that writes its own flash, or has a data EEPROM). On any other
/// (the PFS154, whose program memory the chip cannot write; the PC) a call is a problem, which says so; so is a call
/// from a part of ChipSharp.Components that keeps its data there (Settings, StorageBlocks), as the program's own code. The
/// whole-program pass applies it when it checks a program for a target; checked without one, a program may use Storage.
/// </summary>
internal static class StorageRules
{
    private const string Storage = "ChipSharp.Hardware.Storage";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Storage, on a target
    /// without the capability "storage". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("storage"))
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
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: Storage } },
                    })
                {
                    problems.Add(Problem.At(method, instruction, Unsupported.NoStorage(target.Name)));
                    found = true;
                }
            }
        }

        return found;
    }
}
