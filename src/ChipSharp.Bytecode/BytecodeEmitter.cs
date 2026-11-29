using System.Buffers.Binary;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>How the emitter writes an image.</summary>
public sealed record BytecodeOptions
{
    /// <summary>Also write the names section (each method's, external's and data symbol's name), for the disassembler.</summary>
    public bool IncludeNames { get; init; } = true;

    /// <summary>Put the small methods that run straight through in their callers (<see cref="Inliner"/>).</summary>
    public bool Inline { get; init; } = true;
}

/// <summary>
/// Turns a whole program in TIR into a ChipSharp bytecode image for a target (see <see cref="BytecodeFormat"/>): the
/// methods the program reaches from its entry and its interrupt handlers (each defined function one method, written by
/// <see cref="MethodWriter"/>), the externals they call, the constant data, the statics and the type descriptors laid
/// out for the target as the native code generators lay them out, so that the runtime's C reads the program's objects
/// and strings as it reads a native program's.
/// </summary>
public static class BytecodeEmitter
{
    public static BytecodeProgram Emit(TirModule module, TargetDescription target, BytecodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);
        options ??= new BytecodeOptions();
        TirVerifier.Verify(module);
        if (!target.HasHeap && module.UsesHeap)
        {
            var allocation = module.Functions.SelectMany(f => f.Blocks).SelectMany(b => b.Instructions)
                .First(i => i is TirNewObject or TirNewArray or TirCall { Callee.MakesObjects: true });
            throw new ChipSharpException($"{allocation.Block!.Function.Name} creates objects " +
                $"('{TirPrinter.Print(allocation)}'), which needs a heap, and the target '{target.Name}' has none (its " +
                "\"heap\" capability is false). Build it for a target with a heap, or use structs and static methods.");
        }

        var context = new EmitContext(module, target);
        context.FindReachable();
        context.LayOutData();
        if (module.EntryPoint!.Parameters.Count > 0
            || module.EntryPoint.ReturnType.Kind is not (TirTypeKind.Void or TirTypeKind.I32))
        {
            throw new ChipSharpException($"The entry point '{module.EntryPoint.Name}' must take nothing and return void or " +
                "i32 (int).");
        }

        var written = context.Methods.Select(function => new MethodWriter(context, function).Write()).ToList();
        if (options.Inline)
        {
            written = Inliner.Run(context, written);
        }

        var methods = written.Select(method => (method.Function, Code: Encode(context, method))).ToList();
        return Write(context, methods, options);
    }

    private static MethodCode Encode(EmitContext context, WrittenMethod method) => new(
        CodeEncoder.Encode(CodeEncoder.Peephole(method.Code, context.PointerSize), bits => context.Data.PoolIndex(bits)),
        method.ParameterCells, method.FrameCells, method.MaxStack, method.ReturnCells);

    /// <summary>A method's code, encoded, and what the method table says of it.</summary>
    private sealed record MethodCode(byte[] Code, int ParameterCells, int FrameCells, int MaxStack, int ReturnCells);

    private static BytecodeProgram Write(EmitContext context, List<(TirFunction Function, MethodCode Code)> methods,
        BytecodeOptions options)
    {
        foreach (var (function, method) in methods)
        {
            Check(function, "parameter cells", method.ParameterCells, ushort.MaxValue);
            Check(function, "frame cells", method.FrameCells, ushort.MaxValue);
            Check(function, "operand stack cells", method.MaxStack, ushort.MaxValue);
            Check(function, "return cells", method.ReturnCells, byte.MaxValue);
        }

        Checked(methods.Count, "methods");
        Checked(context.Externals.Count, "externals");
        var interrupts = methods.Select((m, i) => (m.Function, Index: i)).Where(m => m.Function.ExportName is not null)
            .Select(m => new BytecodeInterrupt(m.Index, m.Function.ExportName!)).ToList();
        var externals = context.Externals.Select(function => new BytecodeExternal(function.Name, EmitContext.Symbol(function),
            BytecodeAbi.ExternalIndex(EmitContext.Symbol(function)), function.ReturnType,
            [.. function.Parameters.Select(p => p.Type)], function.Parameters.Sum(p => context.CellsOf(p.Type)),
            context.CellsOf(function.ReturnType)) { MakesObjects = function.MakesObjects }).ToList();

        var (bytes, sizes) = Image(context, methods, externals, interrupts, options, small: true)
            ?? Image(context, methods, externals, interrupts, options, small: false)!.Value;

        var described = new List<BytecodeMethod>();
        var codeOffset = 0;
        foreach (var (function, method) in methods)
        {
            described.Add(new BytecodeMethod(function.Name, codeOffset, method.Code.Length, method.ParameterCells,
                method.FrameCells, method.MaxStack, method.ReturnCells));
            codeOffset += method.Code.Length;
        }

        var used = new HashSet<Opcode>();
        foreach (var (_, method) in methods)
        {
            foreach (var (op, _, _) in Disassembler.Instructions(method.Code))
            {
                used.Add(op);
            }
        }

        return new BytecodeProgram(bytes, described, externals, [.. context.DataSymbols], interrupts, used, sizes)
        {
            UsesHeap = context.Module.UsesHeap,
        };
    }

    /// <summary>
    /// The image in its small form (<paramref name="small"/>: 16-bit fields), or null when the program does not fit it;
    /// or in its wide form.
    /// </summary>
    private static (byte[] Bytes, BytecodeSizes Sizes)? Image(EmitContext context,
        List<(TirFunction Function, MethodCode Code)> methods, List<BytecodeExternal> externals,
        List<BytecodeInterrupt> interrupts, BytecodeOptions options, bool small)
    {
        var data = context.Data;
        // a small relocation counts its offset in the pointer's alignment (a byte on a 2-byte-pointer chip: a field
        // that holds an address may start at any byte there)
        var unit = BytecodeFormat.SmallRelocationUnit(context.PointerSize);
        if (small && (methods.Any(m => m.Code.ParameterCells > 255 || m.Code.FrameCells > 255 || m.Code.MaxStack > 255
                || m.Code.ReturnCells > 127)
            || data.Relocations.Any(r => r.Offset % unit != 0 || r.Offset / unit > BytecodeFormat.SmallRelocationOffsetMask)
            || data.Roots.Any(r => r.Offset > ushort.MaxValue || r.Count > ushort.MaxValue)))
        {
            return null;
        }

        var image = new ImageBuilder(small);
        var code = methods.SelectMany(m => m.Code.Code).ToArray();
        var names = new List<byte>();
        if (options.IncludeNames)
        {
            foreach (var name in methods.Select(m => m.Function.Name).Concat(externals.Select(e => e.Symbol))
                         .Concat(context.DataSymbols))
            {
                names.AddRange([.. Encoding.UTF8.GetBytes(name), 0]);
            }
        }

        // the header, then the info block
        image.Bytes(new byte[BytecodeFormat.HeaderSize]);
        foreach (var field in new long[]
                 {
                     BytecodeAbi.VersionNeeded(externals.Select(e => e.AbiIndex)), context.Layout.MaxAlignment ?? 0,
                     methods.Count, externals.Count,
                     context.DataSymbols.Count, interrupts.Count, data.Relocations.Count, data.Roots.Count, data.Pool.Count,
                     data.StaticsSize, data.StaticsInit.Length, data.Const.Length, data.ConstRelocatedStart, code.Length,
                     names.Count,
                 })
        {
            if (!image.Field(field))
            {
                return null;
            }
        }

        // the methods
        var codeOffset = 0;
        foreach (var (function, method) in methods)
        {
            var exported = function.ExportName is not null;
            if (small)
            {
                image.U16(codeOffset);
                image.U8(method.ParameterCells);
                image.U8(method.FrameCells);
                image.U8(method.MaxStack);
                image.U8(method.ReturnCells | (exported ? BytecodeFormat.SmallMethodExported : 0));
            }
            else
            {
                image.U32(codeOffset);
                image.U16(method.ParameterCells);
                image.U16(method.FrameCells);
                image.U16(method.MaxStack);
                image.U8(method.ReturnCells);
                image.U8(exported ? (int)MethodFlags.Exported : 0);
            }

            codeOffset += method.Code.Length;
        }

        // the externals, the data symbols, the interrupts
        for (var i = 0; i < externals.Count; i++)
        {
            var function = context.Externals[i];
            image.U16(externals[i].AbiIndex ?? BytecodeFormat.NotInAbi);
            image.U32(ExternalSignatures.Pack(Value(function.ReturnType), [.. function.Parameters.Select(p => Value(p.Type))]));
        }

        foreach (var symbol in context.DataSymbols)
        {
            image.U16(BytecodeAbi.DataSymbolIndex(symbol) ?? BytecodeFormat.NotInAbi);
        }

        foreach (var interrupt in interrupts)
        {
            image.U16(interrupt.Method);
            image.U16(InterruptNumber(interrupt.Symbol));
        }

        // the relocations and the roots
        foreach (var relocation in data.Relocations)
        {
            if (small)
            {
                image.U16((int)(relocation.Offset / unit) | ((int)relocation.Kind << BytecodeFormat.SmallRelocationKindShift));
            }
            else
            {
                image.U32((uint)relocation.Offset | ((uint)relocation.Kind << BytecodeFormat.WideRelocationKindShift));
            }
        }

        foreach (var (offset, count) in data.Roots)
        {
            image.Field(offset);
            image.Field(count);
        }

        // the statics' initial values, the pool and the constant data (both 8-byte aligned), the code, the names
        image.Bytes(data.StaticsInit);
        var tables = image.Position - BytecodeFormat.HeaderSize - data.StaticsInit.Length;
        image.Align(8);
        var entry = new byte[8];
        foreach (var bits in data.Pool)
        {
            context.Write(entry, bits, 8);
            image.Bytes(entry);
        }

        image.Align(8);
        image.Bytes(data.Const);
        var constStart = image.Position - data.Const.Length;
        image.Bytes(code);
        image.Bytes([.. names]);

        var bytes = image.ToArray();
        if (small && bytes.Length > ushort.MaxValue)
        {
            return null;
        }

        var flags = BytecodeFlagsExtensions.ForPointerSize(context.PointerSize)
            | (context.BigEndian ? BytecodeFlags.BigEndian : 0)
            | (context.Module.UsesHeap ? BytecodeFlags.UsesHeap : 0)
            | (options.IncludeNames ? BytecodeFlags.HasNames : 0)
            | (small ? BytecodeFlags.Small : 0);
        var header = bytes.AsSpan();
        BytecodeFormat.Magic.CopyTo(header);
        Put16(header, BytecodeFormat.VersionOffset, BytecodeFormat.Version);
        Put16(header, BytecodeFormat.FlagsOffset, (int)flags);
        Put32(header, BytecodeFormat.LengthOffset, bytes.Length);
        Put16(header, BytecodeFormat.EntryOffset, context.MethodIndex[context.Module.EntryPoint!]);
        Put32(header, BytecodeFormat.CrcOffset, Crc32.Compute(bytes.AsSpan(BytecodeFormat.HeaderSize)));

        // the header and the padding before the pool and the constant data count as tables
        var padding = constStart - data.Pool.Count * 8 - (BytecodeFormat.HeaderSize + tables + data.StaticsInit.Length);
        var sizes = new BytecodeSizes(code.Length, data.Const.Length + data.Pool.Count * 8,
            BytecodeFormat.HeaderSize + tables + (int)padding, data.StaticsInit.Length, names.Count, (int)data.StaticsSize);
        return (bytes, sizes);
    }

    /// <summary>The 3-bit value of a type in an external's signature.</summary>
    private static ExternalSignature Value(TirType type) => type.Kind switch
    {
        TirTypeKind.Void => ExternalSignature.Void,
        TirTypeKind.Bool or TirTypeKind.I8 or TirTypeKind.I16 or TirTypeKind.I32 => ExternalSignature.Int32,
        TirTypeKind.I64 => ExternalSignature.Int64,
        TirTypeKind.F32 => ExternalSignature.Float32,
        TirTypeKind.F64 => ExternalSignature.Float64,
        TirTypeKind.NativeInt => ExternalSignature.NativeInt,
        TirTypeKind.Ptr or TirTypeKind.Ref => ExternalSignature.Pointer,
        _ => ExternalSignature.Aggregate,
    };

    /// <summary>The number of an interrupt handler's symbol, <c>chipsharp_isr_irq&lt;number&gt;</c>.</summary>
    private static int InterruptNumber(string symbol)
    {
        const string Prefix = "chipsharp_isr_irq";
        return symbol.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(symbol.AsSpan(Prefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number) && number <= ushort.MaxValue
            ? number
            : throw new ChipSharpException($"The handler {symbol} is not one bytecode can name: an exported function's " +
                "symbol must be chipsharp_isr_irq<number>.");
    }

    private static void Check(TirFunction function, string what, int value, int most)
    {
        if (value > most)
        {
            throw new ChipSharpException($"{function.Name} needs {value} {what}; bytecode gives a method at most {most}. " +
                "Split it, or keep large structs and arrays out of its locals.");
        }
    }

    private static void Checked(int count, string what)
    {
        if (count > ushort.MaxValue)
        {
            throw new ChipSharpException($"The program has {count} {what}; a bytecode image holds at most {ushort.MaxValue}.");
        }
    }

    private static void Put16(Span<byte> bytes, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[offset..], checked((ushort)value));

    private static void Put32(Span<byte> bytes, int offset, long value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], checked((uint)value));

    /// <summary>The image's bytes as they are written.</summary>
    private sealed class ImageBuilder(bool small)
    {
        private readonly List<byte> _bytes = [];

        public int Position => _bytes.Count;

        public void Bytes(ReadOnlySpan<byte> bytes) => _bytes.AddRange(bytes);

        public void U8(int value) => _bytes.Add(checked((byte)value));

        public void U16(int value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, checked((ushort)value));
            _bytes.AddRange(bytes);
        }

        public void U32(long value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, checked((uint)value));
            _bytes.AddRange(bytes);
        }

        /// <summary>A field of the image's width; false when it does not fit (the small form's 16 bits).</summary>
        public bool Field(long value)
        {
            if (small)
            {
                if (value is < 0 or > ushort.MaxValue)
                {
                    return false;
                }

                U16((int)value);
            }
            else
            {
                U32(value);
            }

            return true;
        }

        public void Align(int alignment)
        {
            while (_bytes.Count % alignment != 0)
            {
                _bytes.Add(0);
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}

/// <summary>CRC-32 as IEEE 802.3 and zlib compute it (reflected, polynomial 0xEDB88320, starting and ending inverted).</summary>
public static class Crc32
{
    private static readonly uint[] Table = MakeTable();

    public static uint Compute(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFF_FFFFu;
        foreach (var b in bytes)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB8_8320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
