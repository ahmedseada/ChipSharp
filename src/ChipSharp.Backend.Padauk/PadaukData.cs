using System.Globalization;
using System.Text;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>What the program's code uses besides itself: the runtime's symbols, the helpers, its own small routines.</summary>
internal sealed class PadaukNeeds
{
    /// <summary>The symbols the file names but does not define, for its .globl lines.</summary>
    public SortedSet<string> Externals { get; } = new(StringComparer.Ordinal);

    /// <summary>The constant tables read at an offset the program works out: each gets a reader (pcadd) in front.</summary>
    public HashSet<TirGlobal> Readers { get; } = [];

    /// <summary>
    /// The bytes of the widest arithmetic helper the program calls, 0 for none: the size of the helpers' cells
    /// (<c>__cs_x</c>, <c>__cs_y</c>, <c>__cs_t</c>), which the program's file defines, as a helper of W bits touches only
    /// their low W / 8 bytes (the runtime's own definition, 8 bytes each, is then never linked).
    /// </summary>
    public int HelperBytes { get; set; }

    /// <summary>True when the code reads through a generic pointer (<see cref="GenericReadSymbol"/>).</summary>
    public bool UsesGenericRead { get; private set; }

    public const string GenericReadSymbol = "cs_gread";

    /// <summary>The symbol of the runtime's C name <paramref name="name"/>, with SDCC's underscore.</summary>
    public string External(string name)
    {
        var symbol = "_" + name;
        Externals.Add(symbol);
        return symbol;
    }

    /// <summary>A helper's (or its cells') symbol, as the helpers' ABI names it: <c>__cs_mul16</c>.</summary>
    public string Helper(string name)
    {
        Externals.Add(name);
        return name;
    }

    public string GenericRead()
    {
        UsesGenericRead = true;
        return GenericReadSymbol;
    }

    /// <summary>The reader of <paramref name="global"/>'s table, whose symbol is <paramref name="symbol"/>.</summary>
    public string Reader(TirGlobal global, string symbol)
    {
        Readers.Add(global);
        return ReaderSymbol(symbol);
    }

    public static string ReaderSymbol(string symbol) => symbol + "_r";
}

/// <summary>
/// The program's data: the fields in RAM (<c>.ds</c>, their starting values written by GSINIT code, after the startup
/// has cleared RAM), the constants in program memory as tables of <c>ret k</c> (one word a byte, which a call reads:
/// SDCC's own form, which the runtime's console reads strings in), and the frames' overlay.
/// </summary>
internal static class PadaukData
{
    /// <summary>The bytes a global holds; a constant object's are its header, length and elements (TIR's layout).</summary>
    public static int Size(PadaukProgram program, TirGlobal global) => global.ObjectType is not null
        ? program.Layout.ArrayDataOffset + global.Data!.Count
        : program.SizeOf(global.Type);

    /// <summary>
    /// The bytes <paramref name="global"/> starts with: numbers, and the bytes of addresses (another global's, a type
    /// descriptor's), which the linker fills in.
    /// </summary>
    public static B[] Initial(PadaukProgram program, TirGlobal global)
    {
        var bytes = new B[Size(program, global)];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = new BConst(0);
        }

        void Put(int offset, long value, int size)
        {
            for (var i = 0; i < size; i++)
            {
                bytes[offset + i] = new BConst((int)((value >> (8 * Math.Min(i, 7))) & 0xff));
            }
        }

        void PutAddress(int offset, TirValue? value)
        {
            switch (value)
            {
                case TirGlobalAddress { Global: { IsConstant: true } target }:
                    bytes[offset] = new BImm(Imm.Low(program.GlobalSymbols[target]));
                    bytes[offset + 1] = new BImm(Imm.HighOf(program.GlobalSymbols[target] + "+0x8000"));
                    break;
                case TirGlobalAddress address:
                    bytes[offset] = new BImm(Imm.Ram(program.GlobalSymbols[address.Global]));
                    break;
                case TirTypeAddress type when type.TypeDescriptor.ExternalSymbol is { } symbol:
                    // as SDCC writes a string's header: the descriptor's low byte, the high byte 0 (the runtime tells
                    // the two string types apart by their low bytes, padauk_console_text.s)
                    bytes[offset] = new BImm(Imm.Low("_" + symbol));
                    break;
                case TirConst constant:
                    Put(offset, constant.IntegerValue, 2);
                    break;
            }
        }

        if (global.ObjectType is { } objectType)
        {
            bytes[0] = new BImm(Imm.Low("_" + (objectType.ExternalSymbol ?? throw new ChipSharp.Abstractions.ChipSharpException(
                $"The constant {global.Name} is an object of {objectType.Name}: ChipSharp's own Padauk back end has strings " +
                "only. " + PadaukProgram.SdccAdvice))));
            Put(program.Layout.ArrayLengthOffset, global.ObjectLength, 4);
            for (var i = 0; i < global.Data!.Count; i++)
            {
                bytes[program.Layout.ArrayDataOffset + i] = new BConst(global.Data[i]);
            }

            return bytes;
        }

        if (global.Data is { } data)
        {
            for (var i = 0; i < data.Count && i < bytes.Length; i++)
            {
                bytes[i] = new BConst(data[i]);
            }

            return bytes;
        }

        if (global.Elements is { } elements && global.Type is TirArrayType array)
        {
            var size = program.SizeOf(array.Element);
            for (var i = 0; i < elements.Count; i++)
            {
                Put(i * size, elements[i].IntegerValue, size);
            }

            return bytes;
        }

        if (global.Header is { } header && global.Type is TirStructType structType)
        {
            var offsets = program.Layout.OffsetsOf(structType);
            PutAddress(0, new TirTypeAddress(header));
            for (var i = 1; i < structType.Fields.Count; i++)
            {
                var value = global.FieldValues?[i - 1];
                var offset = checked((int)offsets[i]);
                if (value is TirConst constant)
                {
                    Put(offset, constant.IntegerValue, program.SizeOf(structType.Fields[i].Type));
                }
                else
                {
                    PutAddress(offset, value);
                }
            }

            return bytes;
        }

        if (global.InitialValue is { } initial)
        {
            Put(0, initial.IntegerValue, bytes.Length);
        }

        return bytes;
    }

    /// <summary>The fields (RAM) and the frames' overlay, in the area DATA.</summary>
    public static void WriteRam(StringBuilder text, PadaukProgram program, int frames, int helperBytes)
    {
        var fields = program.Module.Globals.Where(g => program.Globals.Contains(g) && !g.IsConstant).ToList();
        if (fields.Count == 0 && frames == 0 && helperBytes == 0)
        {
            return;
        }

        text.Append("\n    .area DATA\n");
        if (helperBytes > 0)
        {
            text.Append("; the arithmetic helpers' cells, as wide as the widest helper the program calls\n");
            foreach (var cell in PadaukCodeGenerator.HelperCells)
            {
                text.Append(cell).Append("::\n    .ds ").Append(helperBytes.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        if (frames > 0)
        {
            text.Append("; the functions' frames, overlaid where they never run at once (see the comment on each)\n")
                .Append(PadaukFrames.Symbol).Append(":\n    .ds ").Append(frames.ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }

        foreach (var global in fields)
        {
            text.Append("; ").Append(global.Name).Append('\n')
                .Append(program.GlobalSymbols[global]).Append("::\n    .ds ")
                .Append(Size(program, global).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }

    /// <summary>The fields' starting values: GSINIT code, after the startup has cleared RAM, so only bytes that are not 0.</summary>
    public static void WriteStart(StringBuilder text, PadaukProgram program)
    {
        var lines = new List<string>();
        int? a = null;
        foreach (var global in program.Module.Globals.Where(g => program.Globals.Contains(g) && !g.IsConstant))
        {
            var bytes = Initial(program, global);
            for (var i = 0; i < bytes.Length; i++)
            {
                var cell = program.GlobalSymbols[global] + (i == 0 ? "" : "+" + i.ToString(CultureInfo.InvariantCulture));
                switch (bytes[i])
                {
                    case BConst { Value: 0 }:
                        continue;
                    case BConst constant:
                        if (a != constant.Value)
                        {
                            lines.Add(string.Create(CultureInfo.InvariantCulture, $"    mov a, #0x{constant.Value:x2}"));
                            a = constant.Value;
                        }

                        break;
                    case BImm imm:
                        lines.Add("    mov a, " + Ins.Immediate(imm.Imm, c => c.ToString()));
                        a = null;
                        break;
                }

                lines.Add($"    mov {cell}, a");
            }
        }

        if (lines.Count == 0)
        {
            return;
        }

        text.Append("\n; the fields' starting values\n    .area GSINIT\n");
        foreach (var line in lines)
        {
            text.Append(line).Append('\n');
        }
    }

    /// <summary>The constants: a table of ret k each, a reader in front of those read at a worked-out offset.</summary>
    public static void WriteRom(StringBuilder text, PadaukProgram program, PadaukNeeds needs)
    {
        foreach (var global in program.Module.Globals.Where(g => program.Globals.Contains(g) && g.IsConstant))
        {
            var symbol = program.GlobalSymbols[global];
            text.Append("; ").Append(global.Name);
            if (global.Data is { } data && TextOf(data) is { } spelled)
            {
                text.Append(": \"").Append(spelled).Append('"');
            }

            text.Append('\n');
            if (needs.Readers.Contains(global))
            {
                text.Append(PadaukNeeds.ReaderSymbol(symbol)).Append(":\n    pcadd a\n");
            }

            text.Append(symbol).Append(":\n");
            foreach (var b in Initial(program, global))
            {
                text.Append(b switch
                {
                    BConst constant => string.Create(CultureInfo.InvariantCulture, $"    ret #0x{constant.Value:x2}\n"),
                    BImm imm => "    ret " + Ins.Immediate(imm.Imm, c => c.ToString()) + "\n",
                    _ => throw new InvalidOperationException(),
                });
            }
        }
    }

    /// <summary>The text bytes spell when they are printable ASCII (for a comment), else null.</summary>
    private static string? TextOf(IReadOnlyList<byte> bytes)
    {
        if (bytes.Count == 0 || bytes.Any(b => b < 0x20 || b > 0x7e || b == '"' || b == ';'))
        {
            return null;
        }

        return Encoding.ASCII.GetString([.. bytes]);
    }
}
