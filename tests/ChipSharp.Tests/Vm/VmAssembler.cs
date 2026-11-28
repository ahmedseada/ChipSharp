using System.Buffers.Binary;
using ChipSharp.Backend.Vm;
using ChipSharp.Bytecode;
using ChipSharp.Ir;

namespace ChipSharp.Tests.Vm;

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
    private readonly List<(int Method, string Symbol)> _interrupts = [];
    private readonly List<uint> _relocations = [];
    private readonly List<(uint Offset, uint Count)> _roots = [];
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

    public void Interrupt(int method, string symbol) => _interrupts.Add((method, symbol));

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

        _relocations.Add((uint)offset | ((uint)kind << BytecodeFormat.RelocationKindShift));
    }

    /// <summary>Starting values of the statics' first bytes.</summary>
    public void Statics(params byte[] values)
    {
        _statics.Clear();
        _statics.AddRange(values);
        StaticsSize = Math.Max(StaticsSize, values.Length);
    }

    public void Root(int offset, int count) => _roots.Add(((uint)offset, (uint)count));

    public int Pool(long value)
    {
        _pool.Add(value);
        return _pool.Count - 1;
    }

    /// <summary>The image and its description, as the "vm" code generator takes them.</summary>
    public VmProgram Build(string name = "Test")
    {
        var image = new List<byte>(new byte[BytecodeFormat.HeaderSize + BytecodeFormat.Info.Size]);
        void Align(int to)
        {
            while (image.Count % to != 0)
            {
                image.Add(0);
            }
        }

        var info = new Dictionary<int, long>();
        var code = new List<byte>();
        var methodOffsets = new List<int>();
        foreach (var method in _methods)
        {
            methodOffsets.Add(code.Count);
            code.AddRange(method.Code.Bytes);
        }

        Align(4);
        info[BytecodeFormat.Info.MethodOffset] = image.Count;
        for (var i = 0; i < _methods.Count; i++)
        {
            var m = _methods[i];
            image.AddRange(U32(methodOffsets[i]));
            image.AddRange(U16(m.ParameterCells));
            image.AddRange(U16(m.FrameCells));
            image.AddRange(U16(m.MaxStack));
            image.Add((byte)m.ReturnCells);
            image.Add(0);
        }

        info[BytecodeFormat.Info.ExternalOffset] = image.Count;
        var layout = new TirLayout(pointerSize);
        var target = new Abstractions.TargetDescription
        {
            Name = "test", InheritanceChain = ["test"], Backend = "vm", PointerSize = pointerSize,
            Endian = Abstractions.Endianness.Little, Settings = new System.Text.Json.Nodes.JsonObject(),
        };
        foreach (var (external, abi) in _externals)
        {
            image.AddRange(U16(abi));
            image.Add((byte)external.Parameters.Sum(p => VmGlue.Cells(p, target, layout)));
            image.Add((byte)VmGlue.Cells(external.Result, target, layout));
        }

        info[BytecodeFormat.Info.DataSymbolOffset] = image.Count;
        foreach (var symbol in _dataSymbols)
        {
            image.AddRange(U16(BytecodeAbi.DataSymbolIndex(symbol) ?? BytecodeFormat.NotInAbi));
        }

        Align(4);
        info[BytecodeFormat.Info.InterruptOffset] = image.Count;
        var names = image.Count + _interrupts.Count * BytecodeFormat.InterruptEntrySize;
        var nameBytes = new List<byte>();
        foreach (var (method, symbol) in _interrupts)
        {
            image.AddRange(U16(method));
            image.AddRange(U16(0));
            image.AddRange(U32(names + nameBytes.Count));
            nameBytes.AddRange(System.Text.Encoding.ASCII.GetBytes(symbol));
            nameBytes.Add(0);
        }

        image.AddRange(nameBytes);
        Align(4);
        info[BytecodeFormat.Info.RelocationOffset] = image.Count;
        foreach (var relocation in _relocations)
        {
            image.AddRange(U32((int)relocation));
        }

        info[BytecodeFormat.Info.RootOffset] = image.Count;
        foreach (var (offset, count) in _roots)
        {
            image.AddRange(U32((int)offset));
            image.AddRange(U32((int)count));
        }

        info[BytecodeFormat.Info.StaticsInitOffset] = image.Count;
        image.AddRange(_statics);
        Align(8);
        info[BytecodeFormat.Info.PoolOffset] = image.Count;
        foreach (var value in _pool)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
            image.AddRange(bytes);
        }

        Align(8);
        info[BytecodeFormat.Info.ConstOffset] = image.Count;
        image.AddRange(_const);
        info[BytecodeFormat.Info.CodeOffset] = image.Count;
        image.AddRange(code);

        var bytesOut = image.ToArray();
        void Put16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(bytesOut.AsSpan(at), (ushort)value);
        void Put32(int at, long value) => BinaryPrimitives.WriteUInt32LittleEndian(bytesOut.AsSpan(at), (uint)value);
        "CSBC"u8.CopyTo(bytesOut);
        Put16(BytecodeFormat.VersionOffset, BytecodeFormat.Version);
        Put16(BytecodeFormat.FlagsOffset, (int)(BytecodeFlagsExtensions.ForPointerSize(pointerSize)
            | (UsesHeap ? BytecodeFlags.UsesHeap : BytecodeFlags.None)));
        Put32(BytecodeFormat.LengthOffset, bytesOut.Length);
        Put16(BytecodeFormat.EntryOffset, Entry);
        Put16(BytecodeFormat.Info.InfoSize, BytecodeFormat.Info.Size);
        Put16(BytecodeFormat.Info.Abi, BytecodeAbi.Version);
        bytesOut[BytecodeFormat.Info.PointerSize] = (byte)pointerSize;
        Put16(BytecodeFormat.Info.MethodCount, _methods.Count);
        Put16(BytecodeFormat.Info.ExternalCount, _externals.Count);
        Put16(BytecodeFormat.Info.DataSymbolCount, _dataSymbols.Count);
        Put16(BytecodeFormat.Info.InterruptCount, _interrupts.Count);
        Put32(BytecodeFormat.Info.CodeSize, code.Count);
        Put32(BytecodeFormat.Info.ConstSize, _const.Count);
        Put32(BytecodeFormat.Info.ConstRelocatedStart, ConstRelocatedStart ?? _const.Count);
        Put32(BytecodeFormat.Info.PoolCount, _pool.Count);
        Put32(BytecodeFormat.Info.StaticsSize, StaticsSize);
        Put32(BytecodeFormat.Info.StaticsInitSize, _statics.Count);
        Put32(BytecodeFormat.Info.RelocationCount, _relocations.Count);
        Put32(BytecodeFormat.Info.RootCount, _roots.Count);
        foreach (var (field, value) in info)
        {
            Put32(field, value);
        }

        Put32(BytecodeFormat.CrcOffset, VmImage.Crc32(bytesOut.AsSpan(BytecodeFormat.HeaderSize)));
        return new VmProgram(bytesOut, [.. _externals.Select(e => e.External)], [.. _dataSymbols],
            [.. _interrupts.Select(i => new VmInterrupt(i.Method, i.Symbol))]) { Name = name };
    }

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
