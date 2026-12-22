using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend;

/// <summary>
/// Pictures drawn as text, worked out while the program builds: a call of ChipSharp.Components'
/// <c>Picture.Row(string)</c> on a string literal (<c>Picture.Row(".##..##.")</c>, a row of an LED matrix's picture or
/// of an LCD's character) becomes the byte it returns, so the program holds the constant and neither the string nor
/// the method. In IL that is <c>ldstr ".##..##."</c> then <c>call uint8 Picture::Row(string)</c>, which
/// <see cref="Fold"/> makes one <c>ldc.i4 102</c> over both instructions' bytes, before anything else reads the method
/// (<see cref="IlMethod.Body"/>): every other instruction keeps its offset, and the whole-program pass, the checks and
/// both code generators see a number, as if the program had written it. So a static table of rows
/// (<c>static readonly byte[] Heart = { Picture.Row("........"), ... };</c>) is a constant table in flash, as one of
/// numbers is.
/// </summary>
/// <remarks>
/// The byte is <see cref="Row"/>'s, the same rule as Picture.Row's C# (src/ChipSharp.Components/Picture.cs), which runs
/// when the row is not a literal (a string variable, a literal the IL reaches by a branch between the two
/// instructions): each char a bit, the first the most significant; '.', ' ' and '0' are 0, any other char 1; the bits
/// past 8 drop off the left. A program that never calls it has its IL as it was.
/// </remarks>
internal static class Pictures
{
    /// <summary>The class whose method folds: ChipSharp.Components.Picture.</summary>
    private const string PictureType = "ChipSharp.Components.Picture";

    /// <summary>
    /// <paramref name="body"/> with each <c>ldstr</c> right before a call of <c>Picture.Row(string)</c> and the call made
    /// one <c>ldc.i4</c> of the byte it returns, as long as both; <paramref name="body"/> itself when it has none.
    /// </summary>
    public static IlMethodBody Fold(IlMethodBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var instructions = body.Instructions;
        List<IlInstruction>? folded = null;
        HashSet<int>? targets = null;
        for (var i = 1; i < instructions.Count; i++)
        {
            if (!IsRow(instructions[i]) || instructions[i - 1] is not { OpCode: IlOpCode.Ldstr, Operand: IlStringOperand { Value: var text } })
            {
                continue;
            }

            // a branch to the call would reach it with another string: the call stays
            targets ??= Targets(body);
            if (targets.Contains(instructions[i].Offset))
            {
                continue;
            }

            // one ldc.i4 over both instructions' bytes: the call is gone, so what reads a constant and what comes after
            // it (a static table's dup, index, constant, stelem) sees the two side by side
            folded ??= [.. instructions];
            var literal = instructions[i - 1];
            folded[i - 1] = new IlInstruction(literal.Offset, IlOpCode.Ldc_I4, new IlInt32Operand(Row(text)),
                literal.Size + instructions[i].Size);
            folded[i] = null!;
        }

        return folded is null ? body
            : new IlMethodBody(body.Method, body.MaxStack, body.InitLocals, body.CodeSize, body.Locals,
                [.. folded.Where(instruction => instruction is not null)], body.ExceptionRegions, body.Frames);
    }

    /// <summary>
    /// The byte of a row drawn as text: each char a bit, the first the most significant; '.', ' ' and '0' are 0, any
    /// other char 1; only the last 8 bits are kept. Picture.Row's rule.
    /// </summary>
    public static byte Row(string row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var bits = 0;
        foreach (var dot in row)
        {
            bits = (bits << 1) | (dot is '.' or ' ' or '0' ? 0 : 1);
        }

        return (byte)bits;
    }

    /// <summary>True for <c>call uint8 ChipSharp.Components.Picture::Row(string)</c>.</summary>
    private static bool IsRow(IlInstruction instruction) =>
        instruction is
        {
            OpCode: IlOpCode.Call,
            Operand: IlMethodOperand
            {
                Method:
                {
                    Name: "Row", HasThis: false, DeclaringType: IlNamedType { FullName: PictureType },
                    ParameterTypes: [IlPrimitiveType { Kind: IlPrimitiveKind.String }],
                    ReturnType: IlPrimitiveType { Kind: IlPrimitiveKind.UInt8 },
                },
            },
        };

    /// <summary>Every offset control reaches other than from the instruction before: branch targets and handler starts.</summary>
    private static HashSet<int> Targets(IlMethodBody body)
    {
        var targets = new HashSet<int>();
        foreach (var instruction in body.Instructions)
        {
            switch (instruction.Operand)
            {
                case IlBranchOperand branch:
                    targets.Add(branch.Target);
                    break;
                case IlSwitchOperand table:
                    targets.UnionWith(table.Targets);
                    break;
            }
        }

        foreach (var region in body.ExceptionRegions)
        {
            targets.Add(region.TryOffset);
            targets.Add(region.HandlerOffset);
            if (region.FilterOffset is { } filter)
            {
                targets.Add(filter);
            }
        }

        return targets;
    }
}
