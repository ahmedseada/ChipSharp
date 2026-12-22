using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The places in a program that give a secret written in the program to a member that takes one: a Thread network's
/// credentials or joining code (<see cref="ThreadRules"/>), a Zigbee install code (<see cref="ZigbeeRules"/>).
/// </summary>
internal static class WrittenTexts
{
    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that calls a member of
    /// <paramref name="declaringType"/> for which <paramref name="warning"/> has one, with a first argument written in the
    /// program: a literal or a constant, a local that gets one and nothing else, or a static field that does. The text itself is
    /// not in the warning. Text that comes in at run time gives none.
    /// </summary>
    public static IReadOnlyList<Note> Find(IReadOnlyList<IlMethod> methods, string declaringType, Func<string, Difference?> warning)
    {
        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        List<Note>? warnings = null;
        foreach (var method in own)
        {
            var instructions = method.Body?.Instructions ?? [];
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is { OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method: { DeclaringType: IlNamedType type } callee } }
                    && type.FullName == declaringType && warning(callee.Name) is { } difference
                    && Source(method, instructions, i) is { } source && IsWritten(own, method, source, 0))
                {
                    (warnings ??= []).Add(new Note(method, instructions[i], difference));
                }
            }
        }

        return warnings ?? [];
    }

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
