using System.Buffers.Binary;
using ChipSharp.Backend.Vm;
using ChipSharp.Bytecode;
using ChipSharp.Ir;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// Hand-assembled bytecode for the VM's tests: methods of instructions, externals with their TIR signatures, constant
/// data with relocations, statics with starting values, the pool and interrupt handlers, written as an image of
/// ChipSharp.Bytecode's format (<see cref="BytecodeFormat"/>) for a little-endian target of the pointer size given.
/// </summary>
internal sealed class VmAssembler(int pointerSize = 8)
{
    private readonly List<MethodBody> _methods = [];
    private readonly List<(VmExternal External, int AbiIndex)> _externals = [];
    private readonly List<string> _dataSymbols = [];
    private readonly List<(int Method, int Irq)> _interrupts = [];
    private readonly List<(int Offset, RelocationKind Kind)> _relocations = [];
    private readonly List<(int Offset, int Count)> _roots = [];
    private readonly List<byte> _const = [];
    private readonly List<byte> _statics = [];
    private readonly List<long> _pool = [];

    public int PointerSize => pointerSize;

    /// <summary>The cells of a pointer on the target.</summary>
    public int PointerCells => pointerSize == 8 ? 2 : 1;

    public int Entry { get; set; }

    public bool UsesHeap { get; set; }

    /// <summary>Where the constant data with addresses starts (the part the VM copies to RAM).</summary>
    public int? ConstRelocatedStart { get; set; }

    /// <summary>The bytes of the statics, at least their starting values.</summary>
    public int StaticsSize { get; set; }

    /// <summary>A new method; its code is written with the <see cref="Code"/> it returns.</summary>
    public Code Method(int parameterCells = 0, int frameCells = 0, int maxStack = 16, int returnCells = 0)
    {
        var method = new MethodBody(parameterCells, Math.Max(frameCells, parameterCells), maxStack, returnCells);
        _methods.Add(method);
        return method.Code;
    }

    /// <summary>The index of the external with this symbol and signature, added the first time.</summary>
    public int External(string symbol, TirType result, params TirType[] parameters)
    {
        var index = _externals.FindIndex(e => e.External.Symbol == symbol);
        if (index >= 0)
        {
            return index;
        }

        _externals.Add((new VmExternal(symbol, parameters, result), BytecodeAbi.ExternalIndex(symbol) ?? BytecodeFormat.NotInAbi));
        return _externals.Count - 1;
    }

    public int DataSymbol(string symbol)
    {
        var index = _dataSymbols.IndexOf(symbol);
        if (index >= 0)
        {
            return index;
        }

        _dataSymbols.Add(symbol);
        return _dataSymbols.Count - 1;
    }

    public void Interrupt(int method, int irq) => _interrupts.Add((method, irq));

    /// <summary>Adds bytes to the constant data (aligned to <paramref name="alignment"/>); returns their offset.</summary>
    public int Constant(byte[] bytes, int alignment = 8)
    {
        while (_const.Count % alignment != 0)
        {
            _const.Add(0);
        }

        var offset = _const.Count;
        _const.AddRange(bytes);
        return offset;
    }

    /// <summary>A pointer-sized field of the constant data, at offset, that holds what kind says of value.</summary>
    public void Relocation(int offset, RelocationKind kind, long value)
    {
        var bytes = new byte[pointerSize];
        if (pointerSize == 8)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        }
        else if (pointerSize == 4)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes, (int)value);
        }
        else
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)value);
        }

        for (var i = 0; i < pointerSize; i++)
        {
            _const[offset + i] = bytes[i];
        }

        _relocations.Add((offset, kind));
    }

    /// <summary>Starting values of the statics' first bytes.</summary>
    public void Statics(params byte[] values)
    {
        _statics.Clear();
        _statics.AddRange(values);
        StaticsSize = Math.Max(StaticsSize, values.Length);
    }

    public void Root(int offset, int count) => _roots.Add((offset, count));

    public int Pool(long value)
    {
        _pool.Add(value);
        return _pool.Count - 1;
    }

    /// <summary>Whether the image's tables are the small ones (CHIPSHARP_BC_FLAG_SMALL), as the emitter writes them when they fit.</summary>
    public bool Small { get; set; } = true;

    /// <summary>The image (format 2) and its description, as the "vm" code generator takes them.</summary>
    public VmProgram Build(string name = "Test")
    {
        var code = new List<byte>();
        var methodOffsets = new List<int>();
        foreach (var method in _methods)
        {
            methodOffsets.Add(code.Count);
            code.AddRange(method.Code.Bytes);
        }

        var layout = new TirLayout(pointerSize);
        var target = new Abstractions.TargetDescription
        {
            Name = "test", InheritanceChain = ["test"], Backend = "vm", PointerSize = pointerSize,
            Endian = Abstractions.Endianness.Little, Settings = new System.Text.Json.Nodes.JsonObject(),
        };
        long[] info = new long[BytecodeFormat.InfoFieldCount];
        info[BytecodeFormat.InfoField.Abi] = BytecodeAbi.Version;
        info[BytecodeFormat.InfoField.MethodCount] = _methods.Count;
        info[BytecodeFormat.InfoField.ExternalCount] = _externals.Count;
        info[BytecodeFormat.InfoField.DataSymbolCount] = _dataSymbols.Count;
        info[BytecodeFormat.InfoField.InterruptCount] = _interrupts.Count;
        info[BytecodeFormat.InfoField.RelocationCount] = _relocations.Count;
        info[BytecodeFormat.InfoField.RootCount] = _roots.Count;
        info[BytecodeFormat.InfoField.PoolCount] = _pool.Count;
        info[BytecodeFormat.InfoField.StaticsSize] = StaticsSize;
        info[BytecodeFormat.InfoField.StaticsInitSize] = _statics.Count;
        info[BytecodeFormat.InfoField.ConstSize] = _const.Count;
        info[BytecodeFormat.InfoField.ConstRelocatedStart] = ConstRelocatedStart ?? _const.Count;
        info[BytecodeFormat.InfoField.CodeSize] = code.Count;

        var image = new List<byte>(new byte[BytecodeFormat.HeaderSize]);
        void Field(long value) => image.AddRange(Small ? U16((int)value) : U32((int)value));
        foreach (var value in info)
        {
            Field(value);
        }

        for (var i = 0; i < _methods.Count; i++)
        {
            var m = _methods[i];
            if (Small)
            {
                image.AddRange(U16(methodOffsets[i]));
                image.AddRange([(byte)m.ParameterCells, (byte)m.FrameCells, (byte)m.MaxStack, (byte)m.ReturnCells]);
            }
            else
            {
                image.AddRange(U32(methodOffsets[i]));
                image.AddRange(U16(m.ParameterCells));
                image.AddRange(U16(m.FrameCells));
                image.AddRange(U16(m.MaxStack));
                image.Add((byte)m.ReturnCells);
                image.Add(0);
            }
        }

        foreach (var (external, abi) in _externals)
        {
            image.AddRange(U16(abi));
            image.AddRange(U32((int)ExternalSignatures.Pack(Signature(external.Result),
                [.. external.Parameters.Select(Signature)])));
        }

        foreach (var symbol in _dataSymbols)
        {
            image.AddRange(U16(BytecodeAbi.DataSymbolIndex(symbol) ?? BytecodeFormat.NotInAbi));
        }

        foreach (var (method, irq) in _interrupts)
        {
            image.AddRange(U16(method));
            image.AddRange(U16(irq));
        }

        foreach (var (offset, kind) in _relocations)
        {
            image.AddRange(Small
                ? U16((offset / pointerSize) | ((int)kind << BytecodeFormat.SmallRelocationKindShift))
                : U32(offset | ((int)kind << BytecodeFormat.WideRelocationKindShift)));
        }

        foreach (var (offset, count) in _roots)
        {
            Field(offset);
            Field(count);
        }

        image.AddRange(_statics);
        while (image.Count % 8 != 0)
        {
            image.Add(0);
        }

        foreach (var value in _pool)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
            image.AddRange(bytes);
        }

        while (image.Count % 8 != 0)
        {
            image.Add(0);
        }

        image.AddRange(_const);
        image.AddRange(code);

        var bytesOut = image.ToArray();
        void Put16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(bytesOut.AsSpan(at), (ushort)value);
        void Put32(int at, long value) => BinaryPrimitives.WriteUInt32LittleEndian(bytesOut.AsSpan(at), (uint)value);
        "CSBC"u8.CopyTo(bytesOut);
        Put16(BytecodeFormat.VersionOffset, BytecodeFormat.Version);
        Put16(BytecodeFormat.FlagsOffset, (int)(BytecodeFlagsExtensions.ForPointerSize(pointerSize)
            | (UsesHeap ? BytecodeFlags.UsesHeap : BytecodeFlags.None) | (Small ? BytecodeFlags.Small : BytecodeFlags.None)));
        Put32(BytecodeFormat.LengthOffset, bytesOut.Length);
        Put16(BytecodeFormat.EntryOffset, Entry);
        Put32(BytecodeFormat.CrcOffset, VmImage.Crc32(bytesOut.AsSpan(BytecodeFormat.HeaderSize)));
        return new VmProgram(bytesOut, [.. _externals.Select(e => e.External)], [.. _dataSymbols],
            [.. _interrupts.Select(i => new VmInterrupt(i.Method, $"chipsharp_isr_irq{i.Irq}"))]) { Name = name };
    }

    private static ExternalSignature Signature(TirType type) => type.Kind switch
    {
        TirTypeKind.Void => ExternalSignature.Void,
        TirTypeKind.I64 => ExternalSignature.Int64,
        TirTypeKind.F32 => ExternalSignature.Float32,
        TirTypeKind.F64 => ExternalSignature.Float64,
        TirTypeKind.Ptr or TirTypeKind.Ref => ExternalSignature.Pointer,
        TirTypeKind.NativeInt => ExternalSignature.NativeInt,
        TirTypeKind.Struct or TirTypeKind.Array => ExternalSignature.Aggregate,
        _ => ExternalSignature.Int32,
    };

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] U32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
        return bytes;
    }

    private sealed record MethodBody(int ParameterCells, int FrameCells, int MaxStack, int ReturnCells)
    {
        public Code Code { get; } = new();
    }

    /// <summary>A method's instructions, with labels for jumps and branches (8- and 16-bit offsets).</summary>
    public sealed class Code
    {
        private readonly List<byte> _bytes = [];
        private readonly Dictionary<string, int> _labels = [];
        private readonly List<(int At, int End, string Label, bool Wide)> _fixups = [];

        public byte[] Bytes
        {
            get
            {
                var bytes = _bytes.ToArray();
                foreach (var (at, end, label, wide) in _fixups)
                {
                    var offset = _labels[label] - end;
                    if (wide)
                    {
                        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), checked((short)offset));
                    }
                    else
                    {
                        bytes[at] = (byte)checked((sbyte)offset);
                    }
                }

                return bytes;
            }
        }

        /// <summary>An instruction and its operand bytes (little-endian).</summary>
        public Code Op(Opcode opcode, params byte[] operands)
        {
            var info = OpcodeTable.Of(opcode);
            if (operands.Length != info.OperandBytes)
            {
                throw new ArgumentException($"{info.Name} takes {info.OperandBytes} operand bytes, not {operands.Length}.");
            }

            _bytes.Add((byte)opcode);
            _bytes.AddRange(operands);
            return this;
        }

        public Code Op8(Opcode opcode, int operand) => Op(opcode, (byte)operand);

        public Code Op16(Opcode opcode, int operand) => Op(opcode, (byte)operand, (byte)(operand >> 8));

        public Code Op32(Opcode opcode, long operand) =>
            Op(opcode, (byte)operand, (byte)(operand >> 8), (byte)(operand >> 16), (byte)(operand >> 24));

        public Code Op64(Opcode opcode, long operand)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, operand);
            return Op(opcode, bytes);
        }

        public Code I32(int value) => Op32(Opcode.LdcI32, value);

        public Code I64(long value) => Op64(Opcode.LdcI64, value);

        public Code F32(float value) => Op32(Opcode.LdcF32, BitConverter.SingleToInt32Bits(value));

        public Code F64(double value) => Op64(Opcode.LdcF64, BitConverter.DoubleToInt64Bits(value));

        public Code Label(string name)
        {
            _labels[name] = _bytes.Count;
            return this;
        }

        /// <summary>A jump or branch to a label: its operand is filled in once the label is known.</summary>
        public Code Branch(Opcode opcode, string label)
        {
            var wide = OpcodeTable.Of(opcode).Operands == OperandFormat.I16;
            _bytes.Add((byte)opcode);
            var at = _bytes.Count;
            _bytes.AddRange(wide ? [0, 0] : [0]);
            _fixups.Add((at, _bytes.Count, label, wide));
            return this;
        }
    }
}
