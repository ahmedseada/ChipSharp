using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's ThreadNetwork in a program:
/// <list type="bullet">
/// <item>on a target: a call needs a target whose file says <c>"thread": true</c> among its capabilities (the PC, host.json: a
/// stand-in with a scripted network, on Windows and on Linux). On any other target each call is a problem that says so, and in
/// a build for the interpreter (<c>host-vm</c>, or <c>--engine interpreter</c>), which keeps the hardware functions it had (the
/// contract's Thread entries say <c>Interpreter = false</c>), each is a problem that says they are the native code's only.
/// Checked without a target, a program may use them. ChipSharp.Hardware's Ipv6Address alone is no problem anywhere;</item>
/// <item>on any target, and without one: a warning where Import or JoinWithCode gets a text written in the program
/// (<see cref="WrittenKeys"/>): a network's key and a joining code do not belong in a program's source.</item>
/// </list>
/// The rule that a handler does not wait covers every member (<see cref="Unsupported.ThreadInHandler"/>). The whole-program pass
/// applies them.
/// </summary>
internal static class ThreadRules
{
    private const string ThreadNetwork = "ChipSharp.Hardware.ThreadNetwork";

    /// <summary>The capability of a target whose runtime has the contract's Thread functions.</summary>
    private const string Capability = "thread";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls ThreadNetwork, on a target
    /// without the capability "thread" or in a build for the interpreter (<paramref name="engine"/>, or the target's own). True
    /// when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        if (!target.HasCapability(Capability))
        {
            return NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.NoThread(target.Name));
        }

        return !ExceptionFrames.Compiles(target, engine)
            && NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.ThreadInterpreted(target.Name));
    }

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that gives ThreadNetwork.Import or
    /// JoinWithCode a text written in the program: a literal or a constant, a local that gets one and nothing else, or a static
    /// field that does. The text itself is not in the warning. Text that comes in at run time gives none.
    /// </summary>
    public static IReadOnlyList<Note> WrittenKeys(IReadOnlyList<IlMethod> methods)
    {
        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        List<Note>? warnings = null;
        foreach (var method in own)
        {
            var instructions = method.Body?.Instructions ?? [];
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand
                        {
                            Method: { DeclaringType: IlNamedType { FullName: ThreadNetwork }, Name: "Import" or "JoinWithCode" } callee,
                        },
                    }
                    && Source(method, instructions, i) is { } source && IsWritten(own, method, source, 0))
                {
                    (warnings ??= []).Add(new Note(method, instructions[i], callee.Name == "Import" ? Credentials : Code));
                }
            }
        }

        return warnings ?? [];
    }

    private static readonly Difference Credentials = new("ThreadNetwork.Import",
        "ThreadNetwork.Import gets a network's credentials written in the program",
        "Whoever has the program, its source or a copy of the board's flash then has the network's key. Type or paste them in " +
        "once at the console instead (the board keeps them: ThreadNetwork.HasNetwork), or make the network on the board " +
        "with ThreadNetwork.Create.");

    private static readonly Difference Code = new("ThreadNetwork.JoinWithCode",
        "ThreadNetwork.JoinWithCode gets a joining code written in the program",
        "Every board with this program then has the same code, and whoever has the program knows it. Give each board its own, " +
        "typed in once at the console (after that the board keeps the network: ThreadNetwork.HasNetwork).");

    /// <summary>
    /// True when the value <paramref name="source"/> pushes is a text written in the program, through the conversions to a span
    /// on the way (<paramref name="depth"/> steps back so far, a few at most).
    /// </summary>
    private static bool IsWritten(List<IlMethod> own, IlMethod method, IlInstruction source, int depth)
    {
        if (depth == 6)
        {
            return false;
        }

        var instructions = method.Body!.Instructions;
        switch (source)
        {
            case { OpCode: IlOpCode.Ldstr }:
                return true;

            // a string as a span: string's conversion, AsSpan
            case
            {
                OpCode: IlOpCode.Call,
                Operand: IlMethodOperand { Method: { Name: "op_Implicit" or "AsSpan", ParameterTypes.Count: 1 } },
            }:
                return Source(method, instructions, IndexOf(instructions, source)) is { } text && IsWritten(own, method, text, depth + 1);

            // a local that one place gives a value, and whose address goes to nothing that could change it
            case { LocalIndex: { } local } when IsLoad(source.OpCode):
            {
                var uses = Enumerable.Range(0, instructions.Count).Where(i => instructions[i].LocalIndex == local
                    && !IsLoad(instructions[i].OpCode) && !OnlyReads(instructions, i)).ToList();
                return uses is [> 0 and var at] && IsStore(instructions[at].OpCode)
                    && IsWritten(own, method, instructions[at - 1], depth + 1);
            }

            // a static field that one place gives a value: a static readonly one's initializer
            case { OpCode: IlOpCode.Ldsfld, Operand: IlFieldOperand { Field: var field } }:
            {
                var stores = own.SelectMany(other => (other.Body?.Instructions ?? []).Select((instruction, at) => (other, instruction, at)))
                    .Where(place => place.instruction is { OpCode: IlOpCode.Stsfld or IlOpCode.Ldsflda, Operand: IlFieldOperand stored }
                        && stored.Field.Equals(field)).Take(2).ToList();
                return stores is [(var writer, { OpCode: IlOpCode.Stsfld }, > 0 and var at)]
                    && IsWritten(own, writer, writer.Body!.Instructions[at - 1], depth + 1);
            }

            default:
                return false;
        }
    }

    /// <summary>The instruction the first argument of the call at <paramref name="at"/> comes from, through a copy of it.</summary>
    private static IlInstruction? Source(IlMethod method, IReadOnlyList<IlInstruction> instructions, int at) =>
        SerialAnalogRules.ArgumentSource(method, instructions, at, 0, SerialAnalogRules.BranchTargets(instructions), copies: true);

    /// <summary>
    /// True when the instruction takes a local's address for a member of ReadOnlySpan, which does not change it (its Length:
    /// the call comes next).
    /// </summary>
    private static bool OnlyReads(IReadOnlyList<IlInstruction> instructions, int at) =>
        instructions[at].OpCode is IlOpCode.Ldloca or IlOpCode.Ldloca_S && at + 1 < instructions.Count
        && instructions[at + 1] is { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: { HasThis: true, Name: not ".ctor", DeclaringType: { } type } } }
        && Spans.IsSpan(type, out _, out var isReadOnly) && isReadOnly;

    private static bool IsLoad(IlOpCode code) =>
        code is IlOpCode.Ldloc or IlOpCode.Ldloc_S or IlOpCode.Ldloc_0 or IlOpCode.Ldloc_1 or IlOpCode.Ldloc_2 or IlOpCode.Ldloc_3;

    private static bool IsStore(IlOpCode code) =>
        code is IlOpCode.Stloc or IlOpCode.Stloc_S or IlOpCode.Stloc_0 or IlOpCode.Stloc_1 or IlOpCode.Stloc_2 or IlOpCode.Stloc_3;

    private static int IndexOf(IReadOnlyList<IlInstruction> instructions, IlInstruction instruction)
    {
        for (var i = 0; i < instructions.Count; i++)
        {
            if (ReferenceEquals(instructions[i], instruction))
            {
                return i;
            }
        }

        return -1;
    }
}
