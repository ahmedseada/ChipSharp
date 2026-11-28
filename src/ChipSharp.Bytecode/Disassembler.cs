using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChipSharp.Bytecode;

/// <summary>Reads a method's code back into instructions, and writes an image as text (<c>chipsharp disasm</c>).</summary>
public static class Disassembler
{
    /// <summary>Each instruction of <paramref name="code"/>: its opcode, its operands and where it starts.</summary>
    public static List<(Opcode Op, long[] Operands, int Offset)> Instructions(ReadOnlySpan<byte> code)
    {
        var list = new List<(Opcode, long[], int)>();
        for (var at = 0; at < code.Length;)
        {
            var info = OpcodeTable.Find(code[at]) ?? throw new InvalidDataException(
                $"The byte 0x{code[at]:X2} at {at} is no opcode.");
            var operands = Operands(code[(at + 1)..], info.Operands);
            list.Add((info.Opcode, operands, at));
            at += info.Size;
        }

        return list;
    }

    /// <summary>The operands of an instruction, from the bytes after its opcode.</summary>
    public static long[] Operands(ReadOnlySpan<byte> bytes, OperandFormat format) => format switch
    {
        OperandFormat.None => [],
        OperandFormat.U8 => [bytes[0]],
        OperandFormat.I8 => [(sbyte)bytes[0]],
        OperandFormat.U16 => [BinaryPrimitives.ReadUInt16LittleEndian(bytes)],
        OperandFormat.I16 => [BinaryPrimitives.ReadInt16LittleEndian(bytes)],
        OperandFormat.U32 => [BinaryPrimitives.ReadUInt32LittleEndian(bytes)],
        OperandFormat.I32 => [BinaryPrimitives.ReadInt32LittleEndian(bytes)],
        OperandFormat.I64 => [BinaryPrimitives.ReadInt64LittleEndian(bytes)],
        OperandFormat.U8I8 => [bytes[0], (sbyte)bytes[1]],
        OperandFormat.U8U8 => [bytes[0], bytes[1]],
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>The image as text: what it holds, then each method's instructions, calls and branches named.</summary>
    public static string Text(BytecodeImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var text = new StringBuilder();
        var invariant = CultureInfo.InvariantCulture;
        text.Append(invariant, $"; ChipSharp bytecode version {BytecodeFormat.Version}, {image.Bytes.Length} bytes, " +
            $"{image.PointerSize}-byte pointers{(image.BigEndian ? ", big-endian" : "")}{(image.UsesHeap ? ", uses the heap" : "")}\n");
        text.Append(invariant, $"; code {image.CodeSize} bytes, constant data {image.ConstSize} bytes " +
            $"({image.Relocations.Count} relocations), pool {image.PoolCount} entries, statics {image.StaticsSize} bytes " +
            $"({image.StaticsInitSize} with initial values, {image.Roots.Count} root runs)\n");
        text.Append(invariant, $"; {image.Methods.Count} methods, {image.Externals.Count} externals (stable list " +
            $"version {image.Abi}), {image.DataSymbols.Count} data symbols, entry {image.MethodName(image.Entry)}\n");
        for (var i = 0; i < image.Externals.Count; i++)
        {
            var external = image.Externals[i];
            text.Append(invariant, $"; external {i}: {image.ExternalName(i)} ({external.ArgumentCells} -> " +
                $"{external.ReturnCells} cells{(external.AbiIndex == BytecodeFormat.NotInAbi ? ", not in the stable list" : $", stable {external.AbiIndex}")})\n");
        }

        for (var i = 0; i < image.DataSymbols.Count; i++)
        {
            text.Append(invariant, $"; data symbol {i}: {image.DataSymbolName(i)}\n");
        }

        foreach (var (method, symbol) in image.Interrupts)
        {
            text.Append(invariant, $"; interrupt {symbol}: {image.MethodName(method)}\n");
        }

        for (var m = 0; m < image.Methods.Count; m++)
        {
            var entry = image.Methods[m];
            text.Append(invariant, $"\nmethod {m} {image.MethodName(m)} (parameters {entry.ParameterCells}, frame " +
                $"{entry.FrameCells}, stack {entry.MaxStack}, returns {entry.ReturnCells} cells)\n");
            var code = image.MethodCode(m);
            foreach (var (op, operands, offset) in Instructions(code))
            {
                var info = OpcodeTable.Of(op);
                var line = new StringBuilder(string.Create(invariant, $"  {entry.CodeOffset + offset,6:X4}  {info.Name}"));
                if (operands.Length > 0)
                {
                    line.Append(' ').Append(string.Join(", ", operands.Select(o => o.ToString(invariant))));
                }

                var end = offset + info.Size;
                var note = op switch
                {
                    Opcode.Call or Opcode.CallW or Opcode.LdFn => image.MethodName((int)operands[0]),
                    Opcode.CallExt or Opcode.CallExtW => image.ExternalName((int)operands[0]),
                    Opcode.LdSym => image.DataSymbolName((int)operands[0]),
                    _ when info.IsBranch => string.Create(invariant, $"-> {entry.CodeOffset + end + operands[0]:X4}"),
                    _ => null,
                };
                if (note is not null)
                {
                    line.Append("    ; ").Append(note);
                }

                text.Append(line).Append('\n');
            }
        }

        return text.ToString();
    }
}
