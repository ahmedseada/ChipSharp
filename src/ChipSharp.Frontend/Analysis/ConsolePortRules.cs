using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's ConsolePort in a program: it needs a target with a console (<c>"console": true</c> among its
/// capabilities: every chip's, unless a board file turns it off), built to native code by the llvm or c code generator, which give such a
/// program the runtime's part that keeps the runtime's own text off the port (ConsolePortRuntime; the interpreter has
/// none: <see cref="ExceptionFrames.Compiles"/> says which builds are native); and a program that owns the console's
/// port with it cannot write text there too, nor read it, with System.Console: on any target (and checked without one)
/// each call of Console in such a program is a problem, as text and bytes would mix on one port. The whole-program pass
/// applies it.
/// </summary>
internal static class ConsolePortRules
{
    private const string ConsolePort = "ChipSharp.Hardware.ConsolePort";
    private const string Console = "System.Console";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls ConsolePort on a target
    /// without a console, or in a build for the interpreter (<paramref name="engine"/>, or the target's own), and for
    /// each that calls Console in a program that calls ConsolePort. True when there is one of the first kind (the
    /// target's own rule).
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        var ports = Calls(own, ConsolePort).ToList();
        if (ports.Count == 0)
        {
            return false;
        }

        var forTarget = false;
        if (target is not null && (!target.HasConsole || !ExceptionFrames.Compiles(target, engine)))
        {
            var unsupported = target.HasConsole ? Unsupported.ConsolePortInterpreted(target.Name)
                : Unsupported.NoConsolePort(target.Name);
            foreach (var (method, instruction) in ports)
            {
                problems.Add(Problem.At(method, instruction, unsupported));
            }

            forTarget = true;
        }

        // on a target without a console, Console's own rule says so already (TargetRules)
        foreach (var (method, instruction) in target is { HasConsole: false } ? [] : Calls(own, Console).ToList())
        {
            problems.Add(Problem.At(method, instruction, Unsupported.ConsoleWithConsolePort));
        }

        return forTarget;
    }

    /// <summary>Each call in <paramref name="methods"/> of a method of the type <paramref name="type"/>.</summary>
    private static IEnumerable<(IlMethod Method, IlInstruction Instruction)> Calls(IEnumerable<IlMethod> methods, string type) =>
        from method in methods
        from instruction in method.Body?.Instructions ?? []
        where instruction is
        {
            OpCode: IlOpCode.Call,
            Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var name } },
        } && name == type
        select (method, instruction);
}
