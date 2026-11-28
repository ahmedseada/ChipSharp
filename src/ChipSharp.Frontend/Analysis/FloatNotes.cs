using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The notes of a program that computes with floats for a target built with SDCC that keeps SDCC's own float routines
/// (<c>"c": { "floatRoutines": "sdcc" }</c>), which are not IEEE 754's: one in each of the program's own methods, at
/// the first place that makes, reads or writes a float (a literal, a conversion to it, a field, an element, a call
/// that takes or returns one; a signature or local of floats, at the method's first instruction). With the default,
/// ChipSharp's IEEE 754 routines (<c>"floatRoutines": "ieee"</c>), floats are .NET's, bit for bit, and there is no note.
/// </summary>
internal static class FloatNotes
{
    /// <summary>The setting of the target's "c" that says whose float routines a program has, and its value for SDCC's.</summary>
    private const string Key = "floatRoutines", SdccRoutines = "sdcc";

    /// <summary>The notes of <paramref name="methods"/>, the program's in <paramref name="assembly"/>, on <paramref name="target"/>.</summary>
    public static IReadOnlyList<Note> Find(TargetDescription? target, IlAssembly assembly, IReadOnlyList<IlMethod> methods)
    {
        if (target is null || !KeepsSdccRoutines(target))
        {
            return [];
        }

        var difference = new Difference("float arithmetic",
            $"floats on target '{target.Name}' are computed by SDCC's own routines (its \"c.{Key}\" is \"{SdccRoutines}\"), " +
            "which are not IEEE 754's as .NET's are: they do not round to nearest, make subnormal numbers 0 and lose NaN " +
            "and infinity, so a result can differ from .NET's in its last bits, and a NaN come out as a number",
            $"Leave out \"{Key}\" (ChipSharp's IEEE 754 routines, the default, which take more flash in a program " +
            "that uses few operations) to get .NET's results.");
        var notes = new List<Note>();
        foreach (var method in methods.Where(method => method.Body is { Instructions.Count: > 0 }
            && ReferenceEquals(method.DeclaringType.Assembly, assembly)))
        {
            var instructions = method.Body!.Instructions;
            var first = IsFloat(method.Signature.ReturnType) || method.Parameters.Any(parameter => IsFloat(parameter.Type))
                || method.Body.Locals.Any(local => IsFloat(local.Type))
                    ? instructions[0]
                    : instructions.FirstOrDefault(UsesFloat);
            if (first is not null)
            {
                notes.Add(new Note(method, first, difference));
            }
        }

        return notes;
    }

    /// <summary>True when the target is built with SDCC and keeps SDCC's own float routines.</summary>
    private static bool KeepsSdccRoutines(TargetDescription target) =>
        string.Equals(target.Toolchain, "sdcc", StringComparison.OrdinalIgnoreCase)
        && target.Settings["c"]?[Key] is JsonValue value && value.TryGetValue(out string? routines) && routines == SdccRoutines;

    private static bool UsesFloat(IlInstruction instruction) => instruction switch
    {
        { OpCode: IlOpCode.Ldc_R4 or IlOpCode.Conv_R4 or IlOpCode.Conv_R_Un or IlOpCode.Ldelem_R4 or IlOpCode.Stelem_R4
            or IlOpCode.Ldind_R4 or IlOpCode.Stind_R4 } => true,
        { Operand: IlMethodOperand { Method: var callee } } => IsFloat(callee.ReturnType) || callee.ParameterTypes.Any(IsFloat),
        { Operand: IlFieldOperand { Field: var field } } => IsFloat(field.FieldType),
        _ => false,
    };

    private static bool IsFloat(IlType type) => type is IlPrimitiveType { Kind: IlPrimitiveKind.Float32 }
        or IlArrayType { ElementType: IlPrimitiveType { Kind: IlPrimitiveKind.Float32 } };
}
