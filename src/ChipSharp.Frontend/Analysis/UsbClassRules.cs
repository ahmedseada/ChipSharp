using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's USB device classes (<see cref="UsbClassRuntime.Classes"/>: UsbKeyboard, UsbMouse, UsbGamepad) on a
/// target: a program that calls one needs a board whose console is the chip's own USB port, whose file says
/// <c>"usbClasses": true</c> among its capabilities; a build to native code (the interpreter has none of them); and a chip
/// with endpoints enough for all of them together beside the console's serial port (<see cref="UsbClassRuntime.Layout"/>:
/// the STM32F411 has room for one function). Each call that breaks one is a problem, which says so; of classes that do
/// not fit together, the calls of those after the ones that do. A call from a part of ChipSharp.Components counts as the
/// program's own. The whole-program pass applies it when it checks a program for a target; checked without one, a program
/// may use them all.
/// </summary>
internal static class UsbClassRules
{
    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls a USB class
    /// <paramref name="target"/> does not have, a build with <paramref name="engine"/> does not have, or that finds no
    /// endpoint left. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var calls = Calls(methods).ToList();
        if (calls.Count == 0)
        {
            return false;
        }

        var has = target.HasCapability(UsbClassRuntime.Capability);
        var native = ExceptionFrames.Compiles(target, engine);
        var fitting = UsbClassSet.None;
        if (has && native)
        {
            foreach (var kind in calls.Select(call => call.Class).Distinct().Order())
            {
                fitting |= UsbClassRuntime.Layout(target, fitting | kind) is null ? UsbClassSet.None : kind;
            }
        }

        var found = false;
        foreach (var (method, instruction, kind, name) in calls)
        {
            var unsupported = !has ? Unsupported.NoUsbClasses(name, target.Name, UsbClassRuntime.BoardWithThem(target))
                : !native ? Unsupported.UsbClassesInterpreted(name, target.Name)
                : (fitting & kind) == 0 ? Unsupported.TooFewUsbEndpoints(name, Names(fitting), target.Name,
                    UsbClassRuntime.Endpoints(target))
                : null;
            if (unsupported is not null)
            {
                problems.Add(Problem.At(method, instruction, unsupported));
                found = true;
            }
        }

        return found;
    }

    private static IEnumerable<(IlMethod Method, IlInstruction Instruction, UsbClassSet Class, string Name)> Calls(
        IReadOnlyList<IlMethod> methods)
    {
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var type } },
                    })
                {
                    foreach (var (kind, hardware, _) in UsbClassRuntime.Classes)
                    {
                        if (hardware == type)
                        {
                            yield return (method, instruction, kind, Short(hardware));
                        }
                    }
                }
            }
        }
    }

    /// <summary>"UsbKeyboard and UsbMouse": the types of <paramref name="classes"/>.</summary>
    private static string Names(UsbClassSet classes) => string.Join(" and ", UsbClassRuntime.Classes
        .Where(entry => (entry.Class & classes) != 0).Select(entry => Short(entry.Hardware)));

    private static string Short(string type) => type[(type.LastIndexOf('.') + 1)..];
}
