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
        var data = context.Data;
        var image = new ImageBuilder();
        image.Bytes(new byte[BytecodeFormat.HeaderSize + BytecodeFormat.Info.Size]);

        // the method table
        var methodOffset = image.Position;
        var codeOffsets = new List<int>();
        var code = new List<byte>();
        var described = new List<BytecodeMethod>();
        foreach (var (function, method) in methods)
        {
            codeOffsets.Add(code.Count);
            described.Add(new BytecodeMethod(function.Name, code.Count, method.Code.Length, method.ParameterCells,
                method.FrameCells, method.MaxStack, method.ReturnCells));
            code.AddRange(method.Code);
            Check(function, "parameter cells", method.ParameterCells, ushort.MaxValue);
            Check(function, "frame cells", method.FrameCells, ushort.MaxValue);
            Check(function, "operand stack cells", method.MaxStack, ushort.MaxValue);
            Check(function, "return cells", method.ReturnCells, byte.MaxValue);
            image.U32(codeOffsets[^1]);
            image.U16(method.ParameterCells);
            image.U16(method.FrameCells);
            image.U16(method.MaxStack);
            image.U8(method.ReturnCells);
            image.U8(function.ExportName is null ? 0 : (int)MethodFlags.Exported);
        }

        // the externals
        var externalOffset = image.Position;
        var externals = new List<BytecodeExternal>();
        foreach (var function in context.Externals)
        {
            var symbol = EmitContext.Symbol(function);
            var abi = BytecodeAbi.ExternalIndex(symbol);
            var argumentCells = function.Parameters.Sum(p => context.CellsOf(p.Type));
            var returnCells = context.CellsOf(function.ReturnType);
            externals.Add(new BytecodeExternal(function.Name, symbol, abi, function.ReturnType,
                [.. function.Parameters.Select(p => p.Type)], argumentCells, returnCells) { MakesObjects = function.MakesObjects });
            image.U16(abi ?? BytecodeFormat.NotInAbi);
            image.U8(checked((byte)argumentCells));
            image.U8(checked((byte)returnCells));
        }

        // the data symbols
        var symbolOffset = image.Position;
        foreach (var symbol in context.DataSymbols)
        {
            image.U16(BytecodeAbi.DataSymbolIndex(symbol) ?? BytecodeFormat.NotInAbi);
        }

        // the interrupts, then their symbols
        var interrupts = methods.Select((m, i) => (m.Function, Index: i)).Where(m => m.Function.ExportName is not null)
            .Select(m => new BytecodeInterrupt(m.Index, m.Function.ExportName!)).ToList();
        var interruptOffset = image.Position;
        var symbolFixups = new List<int>();
        foreach (var interrupt in interrupts)
        {
            image.U16(interrupt.Method);
            image.U16(0);
            symbolFixups.Add(image.Position);
            image.U32(0);
        }

        for (var i = 0; i < interrupts.Count; i++)
        {
            image.Patch32(symbolFixups[i], image.Position);
            image.Bytes([.. Encoding.ASCII.GetBytes(interrupts[i].Symbol), 0]);
        }

        // the relocations and the roots
        var relocationOffset = image.Position;
        foreach (var relocation in data.Relocations)
        {
            image.U32((uint)relocation.Offset | ((uint)relocation.Kind << BytecodeFormat.RelocationKindShift));
        }

        var rootOffset = image.Position;
        foreach (var (offset, count) in data.Roots)
        {
            image.U32(checked((uint)offset));
            image.U32(checked((uint)count));
        }

        // the statics' initial values
        var staticsInitOffset = image.Position;
        image.Bytes(data.StaticsInit);

        // the pool and the constant data, 8-byte aligned; the code needs the pool filled, which writing the methods did
        image.Align(8);
        var poolOffset = image.Position;
        var entry = new byte[8];
        foreach (var bits in data.Pool)
        {
            context.Write(entry, bits, 8);
            image.Bytes(entry);
        }

        image.Align(8);
        var constOffset = image.Position;
        image.Bytes(data.Const);

        var codeStart = image.Position;
        image.Bytes([.. code]);

        var signaturesOffset = image.Position;
        foreach (var function in context.Externals)
        {
            image.Bytes([(byte)Letter(context, function.ReturnType), .. function.Parameters.Select(p => (byte)Letter(context, p.Type)), 0]);
        }

        var signaturesSize = image.Position - signaturesOffset;
        var tablesEnd = image.Position;

        var namesOffset = 0;
        if (options.IncludeNames)
        {
            namesOffset = image.Position;
            foreach (var name in methods.Select(m => m.Function.Name).Concat(externals.Select(e => e.Symbol))
                         .Concat(context.DataSymbols))
            {
                image.Bytes([.. Encoding.UTF8.GetBytes(name), 0]);
            }
        }

        var bytes = image.ToArray();
        var flags = BytecodeFlagsExtensions.ForPointerSize(context.PointerSize)
            | (context.BigEndian ? BytecodeFlags.BigEndian : 0)
            | (context.Module.UsesHeap ? BytecodeFlags.UsesHeap : 0)
            | (options.IncludeNames ? BytecodeFlags.HasNames : 0);
        var header = bytes.AsSpan();
        BytecodeFormat.Magic.CopyTo(header);
        Put16(header, BytecodeFormat.VersionOffset, BytecodeFormat.Version);
        Put16(header, BytecodeFormat.FlagsOffset, (int)flags);
        Put32(header, BytecodeFormat.LengthOffset, bytes.Length);
        Put16(header, BytecodeFormat.EntryOffset, context.MethodIndex[context.Module.EntryPoint!]);
        Put16(header, BytecodeFormat.Info.InfoSize, BytecodeFormat.Info.Size);
        Put16(header, BytecodeFormat.Info.Abi, BytecodeAbi.Version);
        header[BytecodeFormat.Info.PointerSize] = (byte)context.PointerSize;
        header[BytecodeFormat.Info.MaxAlignment] = (byte)(context.Layout.MaxAlignment ?? 0);
        Put16(header, BytecodeFormat.Info.MethodCount, Checked(methods.Count, "methods"));
        Put16(header, BytecodeFormat.Info.ExternalCount, Checked(externals.Count, "externals"));
        Put16(header, BytecodeFormat.Info.DataSymbolCount, context.DataSymbols.Count);
        Put16(header, BytecodeFormat.Info.InterruptCount, interrupts.Count);
        Put32(header, BytecodeFormat.Info.CodeOffset, code.Count == 0 ? 0 : codeStart);
        Put32(header, BytecodeFormat.Info.CodeSize, code.Count);
        Put32(header, BytecodeFormat.Info.ConstOffset, data.Const.Length == 0 ? 0 : constOffset);
        Put32(header, BytecodeFormat.Info.ConstSize, data.Const.Length);
        Put32(header, BytecodeFormat.Info.ConstRelocatedStart, data.ConstRelocatedStart);
        Put32(header, BytecodeFormat.Info.PoolOffset, data.Pool.Count == 0 ? 0 : poolOffset);
        Put32(header, BytecodeFormat.Info.PoolCount, data.Pool.Count);
        Put32(header, BytecodeFormat.Info.StaticsSize, data.StaticsSize);
        Put32(header, BytecodeFormat.Info.StaticsInitOffset, data.StaticsInit.Length == 0 ? 0 : staticsInitOffset);
        Put32(header, BytecodeFormat.Info.StaticsInitSize, data.StaticsInit.Length);
        Put32(header, BytecodeFormat.Info.RelocationOffset, data.Relocations.Count == 0 ? 0 : relocationOffset);
        Put32(header, BytecodeFormat.Info.RelocationCount, data.Relocations.Count);
        Put32(header, BytecodeFormat.Info.RootOffset, data.Roots.Count == 0 ? 0 : rootOffset);
        Put32(header, BytecodeFormat.Info.RootCount, data.Roots.Count);
        Put32(header, BytecodeFormat.Info.MethodOffset, methods.Count == 0 ? 0 : methodOffset);
        Put32(header, BytecodeFormat.Info.ExternalOffset, externals.Count == 0 ? 0 : externalOffset);
        Put32(header, BytecodeFormat.Info.DataSymbolOffset, context.DataSymbols.Count == 0 ? 0 : symbolOffset);
        Put32(header, BytecodeFormat.Info.InterruptOffset, interrupts.Count == 0 ? 0 : interruptOffset);
        Put32(header, BytecodeFormat.Info.NamesOffset, namesOffset);
        Put32(header, BytecodeFormat.Info.NamesSize, options.IncludeNames ? bytes.Length - namesOffset : 0);
        Put32(header, BytecodeFormat.Info.SignaturesOffset, signaturesSize == 0 ? 0 : signaturesOffset);
        Put32(header, BytecodeFormat.Info.SignaturesSize, signaturesSize);
        Put32(header, BytecodeFormat.CrcOffset, (long)Crc32.Compute(bytes.AsSpan(BytecodeFormat.HeaderSize)));

        var used = new HashSet<Opcode>();
        foreach (var method in described)
        {
            foreach (var (op, _, _) in Disassembler.Instructions(bytes.AsSpan(codeStart + method.CodeOffset, method.CodeSize)))
            {
                used.Add(op);
            }
        }

        var sizes = new BytecodeSizes(code.Count, data.Const.Length + data.Pool.Count * 8,
            tablesEnd - code.Count - data.Const.Length - data.Pool.Count * 8 - data.StaticsInit.Length,
            data.StaticsInit.Length, options.IncludeNames ? bytes.Length - namesOffset : 0, (int)data.StaticsSize);
        return new BytecodeProgram(bytes, described, externals, [.. context.DataSymbols], interrupts, used, sizes)
        {
            UsesHeap = context.Module.UsesHeap,
        };
    }

    /// <summary>The letter of a type in an external's signature.</summary>
    private static char Letter(EmitContext context, TirType type) => type.Kind switch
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

    private static void Check(TirFunction function, string what, int value, int most)
    {
        if (value > most)
        {
            throw new ChipSharpException($"{function.Name} needs {value} {what}; bytecode gives a method at most {most}. " +
                "Split it, or keep large structs and arrays out of its locals.");
        }
    }

    private static int Checked(int count, string what) => count <= ushort.MaxValue
        ? count
        : throw new ChipSharpException($"The program has {count} {what}; a bytecode image holds at most {ushort.MaxValue}.");

    private static void Put16(Span<byte> bytes, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[offset..], checked((ushort)value));

    private static void Put32(Span<byte> bytes, int offset, long value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], checked((uint)value));

    /// <summary>The image's bytes as they are written.</summary>
    private sealed class ImageBuilder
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

        public void Patch32(int at, long value)
        {
            for (var i = 0; i < 4; i++)
            {
                _bytes[at + i] = (byte)(value >> (8 * i));
            }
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
