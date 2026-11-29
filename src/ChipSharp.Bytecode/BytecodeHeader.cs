using System.Globalization;
using System.Reflection;
using System.Text;

namespace ChipSharp.Bytecode;

/// <summary>
/// Writes <see cref="FileName"/>, the C VM's view of ChipSharp bytecode, from <see cref="OpcodeTable"/>,
/// <see cref="BytecodeFormat"/> and <see cref="BytecodeAbi"/>: the opcodes as an X-macro list
/// (<c>CHIPSHARP_OPCODES(CHIPSHARP_OPCODE)</c>, each <c>CHIPSHARP_OPCODE(ADD_I32, 0x80, NONE)</c> with its stack effect in a
/// comment), the operand formats with their sizes, <c>CHIPSHARP_OP_&lt;NAME&gt;</c> for each byte, and the image's layout:
/// the header's and info block's offsets, the flags, the table entries and the relocation kinds; then the stable lists of
/// externals and data symbols, each also as an X-macro list. The file in src/ChipSharp.Bytecode is what this writes (a
/// test keeps them the same; with CHIPSHARP_REGENERATE=1 it writes the file).
/// </summary>
public static class BytecodeHeader
{
    /// <summary>The header's file name.</summary>
    public const string FileName = "chipsharp_bytecode.h";

    /// <summary>The header's text.</summary>
    public static string Text()
    {
        var text = new StringBuilder();
        text.Append($$"""
            /* {{FileName}}: ChipSharp bytecode for the C VM, version {{BytecodeFormat.Version}}, with the stable lists of
               externals and data symbols of version {{BytecodeAbi.Version}}.
               Written by ChipSharp.Bytecode.BytecodeHeader from src/ChipSharp.Bytecode (OpcodeTable, BytecodeFormat,
               BytecodeAbi), whose XML docs say what everything means; do not edit: a test keeps it the same as what those
               write (CHIPSHARP_REGENERATE=1 writes it). */
            #ifndef CHIPSHARP_BYTECODE_H
            #define CHIPSHARP_BYTECODE_H

            /* ---- the image ---- */

            #define CHIPSHARP_BYTECODE_VERSION {{BytecodeFormat.Version}}
            #define CHIPSHARP_BYTECODE_ABI {{BytecodeAbi.Version}}
            #define CHIPSHARP_BYTECODE_MAGIC_0 'C'
            #define CHIPSHARP_BYTECODE_MAGIC_1 'S'
            #define CHIPSHARP_BYTECODE_MAGIC_2 'B'
            #define CHIPSHARP_BYTECODE_MAGIC_3 'C'

            """);

        text.Append("\n/* the header (all little-endian, read byte by byte) */\n");
        Constants(text, "CHIPSHARP_BC_HEADER_", typeof(BytecodeFormat), "Offset", ["InfoOffset"]);
        Define(text, "CHIPSHARP_BC_HEADER_SIZE", BytecodeFormat.HeaderSize);
        text.Append('\n');

        text.Append("/* the info block: CHIPSHARP_BC_INFO_FIELDS fields from CHIPSHARP_BC_INFO_OFFSET, each u16 in a SMALL image, else\n" +
            "   u32; field i is at CHIPSHARP_BC_INFO_OFFSET + i * (SMALL ? 2 : 4). The sections follow it one after another:\n" +
            "   methods, externals, data symbols, interrupts, relocations, roots, statics' initial values, then at the next\n" +
            "   multiple of 8 the pool, at the next multiple of 8 the constant data, then the code and the names. */\n");
        Define(text, "CHIPSHARP_BC_INFO_OFFSET", BytecodeFormat.InfoOffset);
        Define(text, "CHIPSHARP_BC_INFO_FIELDS", BytecodeFormat.InfoFieldCount);
        Constants(text, "CHIPSHARP_BC_INFO_", typeof(BytecodeFormat.InfoField), null, []);
        text.Append('\n');

        text.Append("/* the header's flags */\n");
        foreach (var flag in Enum.GetValues<BytecodeFlags>().Where(flag => flag != BytecodeFlags.None))
        {
            Define(text, "CHIPSHARP_BC_FLAG_" + Upper(flag.ToString()), (int)flag, hex: true);
        }

        Define(text, "CHIPSHARP_BC_POINTER_SIZE_2", 0);
        Define(text, "CHIPSHARP_BC_POINTER_SIZE_4", 1);
        Define(text, "CHIPSHARP_BC_POINTER_SIZE_8", 2);
        text.Append('\n');

        text.Append("""
            /* a method entry: SMALL, 6 bytes: u16 code offset, u8 parameter cells, u8 frame cells, u8 stack cells, u8 return
               cells (bits 0-6) and exported (bit 7); else 12 bytes: u32 code offset, u16 parameter cells, u16 frame cells,
               u16 stack cells, u8 return cells, u8 flags */

            """);
        Define(text, "CHIPSHARP_BC_SMALL_METHOD_ENTRY_SIZE", BytecodeFormat.SmallMethodEntrySize);
        Define(text, "CHIPSHARP_BC_WIDE_METHOD_ENTRY_SIZE", BytecodeFormat.WideMethodEntrySize);
        Define(text, "CHIPSHARP_BC_SMALL_METHOD_EXPORTED", BytecodeFormat.SmallMethodExported, hex: true);
        foreach (var flag in Enum.GetValues<MethodFlags>().Where(flag => flag != MethodFlags.None))
        {
            Define(text, "CHIPSHARP_BC_METHOD_FLAG_" + Upper(flag.ToString()), (int)flag, hex: true);
        }

        text.Append("""

            /* an external: u16 its index in the stable list (or CHIPSHARP_BC_NOT_IN_ABI), u32 its signature: 3 bits a value,
               the result in bits 0-2, then each parameter's until a 0 (CHIPSHARP_BC_SIG_...) */

            """);
        Define(text, "CHIPSHARP_BC_EXTERNAL_ENTRY_SIZE", BytecodeFormat.ExternalEntrySize);
        Define(text, "CHIPSHARP_BC_SIGNATURE_PARAMETERS", BytecodeFormat.MostSignatureParameters);
        foreach (var value in Enum.GetValues<ExternalSignature>())
        {
            Define(text, "CHIPSHARP_BC_SIG_" + Upper(value.ToString()), (int)value);
        }

        text.Append("\n/* a data symbol: u16 its index in the stable list; an interrupt: u16 the method, u16 its number */\n");
        Define(text, "CHIPSHARP_BC_DATA_SYMBOL_ENTRY_SIZE", BytecodeFormat.DataSymbolEntrySize);
        Define(text, "CHIPSHARP_BC_INTERRUPT_ENTRY_SIZE", BytecodeFormat.InterruptEntrySize);
        Define(text, "CHIPSHARP_BC_POOL_ENTRY_SIZE", BytecodeFormat.PoolEntrySize);
        Define(text, "CHIPSHARP_BC_NOT_IN_ABI", BytecodeFormat.NotInAbi, hex: true);
        text.Append('\n');

        text.Append("""
            /* a relocation: SMALL a u16, bits 0-13 the field's offset in the constant data in pointer-sized words (in bytes
               where a pointer has 2 bytes: the layout aligns nothing there), bits 14-15
               its kind; else a u32, bits 0-29 the offset in bytes, bits 30-31 the kind. A root: the offset of the first ref
               in the statics, then the count, each u16 (SMALL) or u32 */

            """);
        Define(text, "CHIPSHARP_BC_SMALL_RELOCATION_OFFSET_MASK", BytecodeFormat.SmallRelocationOffsetMask, hex: true);
        Define(text, "CHIPSHARP_BC_SMALL_RELOCATION_KIND_SHIFT", BytecodeFormat.SmallRelocationKindShift);
        Define(text, "CHIPSHARP_BC_WIDE_RELOCATION_OFFSET_MASK", (long)BytecodeFormat.WideRelocationOffsetMask, hex: true);
        Define(text, "CHIPSHARP_BC_WIDE_RELOCATION_KIND_SHIFT", BytecodeFormat.WideRelocationKindShift);
        foreach (var kind in Enum.GetValues<RelocationKind>())
        {
            Define(text, "CHIPSHARP_BC_RELOCATION_" + Upper(kind.ToString()), (int)kind);
        }

        text.Append("""

            /* ---- the code ---- */

            /* The operand formats: CHIPSHARP_OPERAND_FORMAT(NAME, BYTES), the bytes that follow an opcode. U8I8 is a u8, then
               an i8; U8U8 two u8s. A branch's offset counts from the end of the branch instruction. */
            #define CHIPSHARP_OPERAND_FORMATS(CHIPSHARP_OPERAND_FORMAT) \

            """);
        foreach (var format in Enum.GetValues<OperandFormat>())
        {
            text.Append(CultureInfo.InvariantCulture,
                $"    CHIPSHARP_OPERAND_FORMAT({Upper(format.ToString())}, {OpcodeTable.SizeOf(format)}) \\\n");
        }

        text.Append("""


            /* The opcodes: CHIPSHARP_OPCODE(NAME, BYTE, OPERANDS), in byte order. The comment is the stack effect, deepest
               first: i one cell (i32; bool, i8, i16 sign-extended; nint and ptr with 2- or 4-byte pointers), l two cells
               (i64; nint with 8-byte pointers), f an f32, d an f64, p a ptr or ref (one cell, two with 8-byte pointers),
               a an aggregate's cells, ... a call's arguments or result (see OpcodeTable's XML docs). */
            #define CHIPSHARP_OPCODES(CHIPSHARP_OPCODE) \

            """);
        foreach (var info in OpcodeTable.All)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"    CHIPSHARP_OPCODE({info.Name}, 0x{(int)info.Opcode:X2}, {Upper(info.Operands.ToString())}) " +
                $"/* {Effect(info)} */ \\\n");
        }

        text.Append("\n\n/* each opcode's byte */\n");
        foreach (var info in OpcodeTable.All)
        {
            text.Append(CultureInfo.InvariantCulture, $"#define CHIPSHARP_OP_{info.Name} 0x{(int)info.Opcode:X2}\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"""

            /* ---- the stable lists (version {BytecodeAbi.Version}) ---- */

            /* The runtime functions an image's externals table indexes, by their index: CHIPSHARP_ABI_EXTERNAL(INDEX, SYMBOL). */
            #define CHIPSHARP_ABI_EXTERNALS(CHIPSHARP_ABI_EXTERNAL) \

            """);
        for (var i = 0; i < BytecodeAbi.Externals.Count; i++)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"    CHIPSHARP_ABI_EXTERNAL({i}, {BytecodeAbi.Externals[i]}) \\\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"""

            #define CHIPSHARP_ABI_EXTERNAL_COUNT {BytecodeAbi.Externals.Count}

            /* The runtime's data an image's data-symbol table indexes: CHIPSHARP_ABI_DATA_SYMBOL(INDEX, SYMBOL). */
            #define CHIPSHARP_ABI_DATA_SYMBOLS(CHIPSHARP_ABI_DATA_SYMBOL) \

            """);
        for (var i = 0; i < BytecodeAbi.DataSymbols.Count; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    CHIPSHARP_ABI_DATA_SYMBOL({i}, {BytecodeAbi.DataSymbols[i]}) \\\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"""

            #define CHIPSHARP_ABI_DATA_SYMBOL_COUNT {BytecodeAbi.DataSymbols.Count}

            #endif

            """);
        return text.ToString();
    }

    private static string Effect(OpcodeInfo info) =>
        $"{(info.Pops.Length == 0 ? "" : info.Pops + " ")}->{(info.Pushes.Length == 0 ? "" : " " + info.Pushes)}";

    /// <summary>A #define for each public const int field of <paramref name="type"/>, by its name in upper snake case.</summary>
    private static void Constants(StringBuilder text, string prefix, Type type, string? suffix, string[] leaveOut)
    {
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(int))
                     .Where(field => suffix is null || field.Name.EndsWith(suffix, StringComparison.Ordinal))
                     .Where(field => !leaveOut.Contains(field.Name))
                     .OrderBy(field => (int)field.GetRawConstantValue()!))
        {
            var name = suffix is null ? field.Name : field.Name[..^suffix.Length];
            Define(text, prefix + Upper(name), (int)field.GetRawConstantValue()!);
        }
    }

    private static void Define(StringBuilder text, string name, long value, bool hex = false) =>
        text.Append(CultureInfo.InvariantCulture, $"#define {name} {(hex ? $"0x{value:X}" : value.ToString(CultureInfo.InvariantCulture))}\n");

    /// <summary>"ConstRelocatedStart" as "CONST_RELOCATED_START"; "UsesHeap" as "USES_HEAP"; "U8I8" as "U8I8".</summary>
    private static string Upper(string name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1]))
            {
                text.Append('_');
            }

            text.Append(char.ToUpperInvariant(name[i]));
        }

        return text.ToString();
    }
}
