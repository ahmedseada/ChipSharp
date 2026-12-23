using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What ChipSharp's own Padauk back end does not build yet, refused for a target built with it (backend
/// <see cref="PadaukBackends.OwnName"/>; docs/contributing/padauk-backend.md), each place with a message that names
/// <c>--backend sdcc</c>, which builds it as before:
/// <list type="bullet">
/// <item>Recursion: a method in a cycle of calls (itself, or through others). Every method has fixed cells in RAM, so it
/// cannot run twice at once; without recursion the stack holds only return addresses, whose depth the build knows.</item>
/// <item>float: a literal, a conversion to it, a parameter, a result, a local or a field of that type, a call of a method
/// that takes or returns one, in the program's own methods (as <see cref="DoubleRules"/> finds the double; the code
/// generator refuses a float that ChipSharp's library brings).</item>
/// <item>Registers.Write to the stack pointer's address: the build bounds the stack from the program's words, and a
/// program that moves its own stack pointer would leave that bound behind (PdkStackBound's assumptions).</item>
/// </list>
/// A function's address is refused already: a delegate is an object, and Padauk has no heap.
/// </summary>
internal static class PadaukOwnRules
{
    /// <summary>
    /// Adds a problem to <paramref name="problems"/> for each place in <paramref name="methods"/> that the own back end
    /// does not build, when <paramref name="target"/> builds with it. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (!PadaukBackends.IsOwn(target))
        {
            return false;
        }

        var found = Recursion(target!.Name, methods, problems);
        found |= Floats(target.Name, methods, problems);
        found |= StackPointerWrites(target.Name, methods, problems);
        return found;
    }

    /// <summary>
    /// The stack pointer's I/O address, the same on the PDK13, PDK14 and PDK15. Sources: PFS154 datasheet V1.07, 6 (IO
    /// registers: SP at 0x02); free-pdk's instruction sets, https://free-pdk.github.io/instruction-sets/ (SP at I/O 0x02 on
    /// every core).
    /// </summary>
    private const int StackPointerAddress = 0x02;

    /// <summary>
    /// Each call of Registers.Write whose address is the stack pointer's, as a constant. A computed address is not known
    /// here; the runtime's write reaches sp only with exactly this one.
    /// </summary>
    private static bool StackPointerWrites(string target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i].Operand is not IlMethodOperand
                    { Method: { Name: "Write", DeclaringType: IlNamedType { FullName: "ChipSharp.Hardware.Registers" } } })
                {
                    continue;
                }

                branches ??= SerialAnalogRules.BranchTargets(instructions);
                if (SerialAnalogRules.ConstantArgument(method, instructions, i, 0, branches) == StackPointerAddress)
                {
                    problems.Add(Problem.At(method, instructions[i], Unsupported.PadaukOwnStackPointerWrite(target)));
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>Each call from a method to one in the same cycle of calls (a strongly connected part of the call graph).</summary>
    private static bool Recursion(string target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        var known = methods.ToHashSet();
        var calls = methods.ToDictionary(method => method, method => Calls(method, known));
        var cycle = Cycles(methods, calls);
        var rule = Unsupported.PadaukOwnRecursion(target);
        var found = false;
        foreach (var method in methods.Where(cycle.ContainsKey))
        {
            foreach (var (instruction, callee) in calls[method])
            {
                if (cycle.TryGetValue(callee, out var part) && part == cycle[method])
                {
                    problems.Add(Problem.At(method, instruction, rule));
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>The calls in <paramref name="method"/> of methods in <paramref name="known"/>, with their instructions.</summary>
    private static List<(IlInstruction Instruction, IlMethod Callee)> Calls(IlMethod method, HashSet<IlMethod> known) =>
        [.. (method.Body?.Instructions ?? []).Select(instruction => (instruction, ValueTypes.CalledMethod(instruction)))
            .Where(call => call.Item2 is { } callee && known.Contains(callee)).Select(call => (call.instruction, call.Item2!))];

    /// <summary>
    /// The methods that are in a cycle of calls, each with the number of its cycle: Tarjan's strongly connected
    /// components (R. Tarjan, "Depth-first search and linear graph algorithms", 1972), a part of more than one method, or
    /// one method that calls itself. Iterative, so a long chain of calls takes no deep recursion here.
    /// </summary>
    private static Dictionary<IlMethod, int> Cycles(IReadOnlyList<IlMethod> methods,
        Dictionary<IlMethod, List<(IlInstruction Instruction, IlMethod Callee)>> calls)
    {
        var index = new Dictionary<IlMethod, int>();
        var low = new Dictionary<IlMethod, int>();
        var onStack = new HashSet<IlMethod>();
        var stack = new Stack<IlMethod>();
        var cycles = new Dictionary<IlMethod, int>();
        var next = 0;
        var parts = 0;
        foreach (var root in methods.Where(method => !index.ContainsKey(method)))
        {
            var work = new Stack<(IlMethod Method, int Call)>();
            work.Push((root, 0));
            index[root] = low[root] = next++;
            stack.Push(root);
            onStack.Add(root);
            while (work.Count > 0)
            {
                var (method, call) = work.Pop();
                var callees = calls[method];
                if (call < callees.Count)
                {
                    work.Push((method, call + 1));
                    var callee = callees[call].Callee;
                    if (!index.ContainsKey(callee))
                    {
                        index[callee] = low[callee] = next++;
                        stack.Push(callee);
                        onStack.Add(callee);
                        work.Push((callee, 0));
                    }
                    else if (onStack.Contains(callee))
                    {
                        low[method] = Math.Min(low[method], index[callee]);
                    }

                    continue;
                }

                // every call of method is done: its part is complete when it is the part's first, and its caller learns its low
                if (low[method] == index[method])
                {
                    var part = new List<IlMethod>();
                    IlMethod member;
                    do
                    {
                        member = stack.Pop();
                        onStack.Remove(member);
                        part.Add(member);
                    }
                    while (member != method);

                    if (part.Count > 1 || callees.Any(c => c.Callee == method))
                    {
                        parts++;
                        part.ForEach(m => cycles[m] = parts);
                    }
                }

                if (work.Count > 0)
                {
                    var caller = work.Peek().Method;
                    low[caller] = Math.Min(low[caller], low[method]);
                }
            }
        }

        return cycles;
    }

    private static bool Floats(string target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        var rule = Unsupported.PadaukOwnFloat(target);
        var found = false;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            if (instructions.Count == 0)
            {
                continue;
            }

            // a signature or a local with a float: the first instruction stands for it
            if (IsFloat(method.Signature.ReturnType) || method.Parameters.Any(parameter => IsFloat(parameter.Type))
                || method.Body!.Locals.Any(local => IsFloat(local.Type)))
            {
                problems.Add(Problem.At(method, instructions[0], rule));
                found = true;
            }

            foreach (var instruction in instructions.Where(UsesFloat))
            {
                problems.Add(Problem.At(method, instruction, rule));
                found = true;
            }
        }

        return found;
    }

    private static bool UsesFloat(IlInstruction instruction) => instruction switch
    {
        { OpCode: IlOpCode.Ldc_R4 or IlOpCode.Conv_R4 or IlOpCode.Conv_R_Un or IlOpCode.Ldelem_R4 or IlOpCode.Stelem_R4
            or IlOpCode.Ldind_R4 or IlOpCode.Stind_R4 } => true,
        { Operand: IlMethodOperand { Method: var callee } } => IsFloat(callee.ReturnType) || callee.ParameterTypes.Any(IsFloat),
        { Operand: IlFieldOperand { Field: var field } } => IsFloat(field.FieldType),
        _ => false,
    };

    private static bool IsFloat(IlType type) => type is IlPrimitiveType { Kind: IlPrimitiveKind.Float32 };
}
