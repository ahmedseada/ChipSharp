using System.Buffers.Binary;
using System.Text;

namespace ChipSharp.Bytecode;

/// <summary>A method table entry, as an image has it.</summary>
public sealed record MethodEntry(int CodeOffset, int ParameterCells, int FrameCells, int MaxStack, int ReturnCells,
    MethodFlags Flags);

/// <summary>An externals table entry, as an image has it: its stable index and its signature, unpacked.</summary>
public sealed record ExternalEntry(int AbiIndex, uint Signature, ExternalSignature Returns,
    IReadOnlyList<ExternalSignature> Parameters)
{
    /// <summary>The cells of its arguments, with pointers of <paramref name="pointerSize"/> bytes.</summary>
    public int ArgumentCells(int pointerSize) => Parameters.Sum(p => Cells(p, pointerSize));

    /// <summary>The cells of its result.</summary>
    public int ReturnCells(int pointerSize) => Cells(Returns, pointerSize);

    private static int Cells(ExternalSignature value, int pointerSize) => value switch
    {
        ExternalSignature.Void => 0,
        ExternalSignature.Int64 or ExternalSignature.Float64 => 2,
        ExternalSignature.Pointer or ExternalSignature.NativeInt => pointerSize == 8 ? 2 : 1,
        _ => 1,
    };
}

/// <summary>
/// A bytecode image read and checked (<see cref="BytecodeFormat"/>): its magic, version, length and CRC-32, and every
/// section inside it, found one after another; with the tables as lists and the sections as offsets into
/// <see cref="Bytes"/>.
/// </summary>
public sealed class BytecodeImage
{
    private BytecodeImage(byte[] bytes)
    {
        Bytes = bytes;
    }

    public byte[] Bytes { get; }

    public BytecodeFlags Flags { get; private init; }

    public int PointerSize { get; private init; }

    public bool BigEndian => (Flags & BytecodeFlags.BigEndian) != 0;

    public bool UsesHeap => (Flags & BytecodeFlags.UsesHeap) != 0;

    public bool Small => (Flags & BytecodeFlags.Small) != 0;

    public int Entry { get; private init; }

    public int Abi { get; private init; }

    public int MaxAlignment { get; private init; }

    public IReadOnlyList<MethodEntry> Methods { get; private init; } = [];

    public IReadOnlyList<ExternalEntry> Externals { get; private init; } = [];

    public IReadOnlyList<int> DataSymbols { get; private init; } = [];

    public IReadOnlyList<(int Method, int Interrupt)> Interrupts { get; private init; } = [];

    public IReadOnlyList<(long Offset, RelocationKind Kind)> Relocations { get; private init; } = [];

    public IReadOnlyList<(long Offset, long Count)> Roots { get; private init; } = [];

    /// <summary>Where the tables end (the header, the info block and the tables before the statics' initial values).</summary>
    public int TablesEnd { get; private init; }

    public int CodeOffset { get; private init; }

    public int CodeSize { get; private init; }

    public int ConstOffset { get; private init; }

    public int ConstSize { get; private init; }

    public int ConstRelocatedStart { get; private init; }

    public int PoolOffset { get; private init; }

    public int PoolCount { get; private init; }

    public int StaticsSize { get; private init; }

    public int StaticsInitOffset { get; private init; }

    public int StaticsInitSize { get; private init; }

    /// <summary>The names section: each method's, then each external's, then each data symbol's; empty without it.</summary>
    public IReadOnlyList<string> Names { get; private init; } = [];

    /// <summary>The method's name from the names section, or <c>m&lt;index&gt;</c>.</summary>
    public string MethodName(int index) => index < Names.Count ? Names[index] : $"m{index}";

    /// <summary>The external's C symbol from the names section, else from the stable list, else <c>x&lt;index&gt;</c>.</summary>
    public string ExternalName(int index) => Methods.Count + index < Names.Count
        ? Names[Methods.Count + index]
        : Externals[index].AbiIndex < BytecodeAbi.Externals.Count ? BytecodeAbi.Externals[Externals[index].AbiIndex] : $"x{index}";

    /// <summary>The data symbol's name.</summary>
    public string DataSymbolName(int index) => Methods.Count + Externals.Count + index < Names.Count
        ? Names[Methods.Count + Externals.Count + index]
        : DataSymbols[index] < BytecodeAbi.DataSymbols.Count ? BytecodeAbi.DataSymbols[DataSymbols[index]] : $"d{index}";

    /// <summary>Reads an image; an image that is not one, or is damaged, is an <see cref="InvalidDataException"/> saying why.</summary>
    public static BytecodeImage Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < BytecodeFormat.HeaderSize + 2 || !bytes.AsSpan(0, 4).SequenceEqual(BytecodeFormat.Magic))
        {
            throw new InvalidDataException("This is not a ChipSharp bytecode image: it does not start with CSBC.");
        }

        var version = U16(bytes, BytecodeFormat.VersionOffset);
        if (version != BytecodeFormat.Version)
        {
            throw new InvalidDataException($"The image is of bytecode version {version}; this ChipSharp reads version " +
                $"{BytecodeFormat.Version}.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(BytecodeFormat.LengthOffset));
        if (length != bytes.Length)
        {
            throw new InvalidDataException($"The image says it has {length} bytes, but it has {bytes.Length}: it is cut short " +
                "or has more after it.");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(BytecodeFormat.CrcOffset))
            != Crc32.Compute(bytes.AsSpan(BytecodeFormat.HeaderSize)))
        {
            throw new InvalidDataException("The image's CRC-32 does not match its bytes: it is damaged.");
        }

        var flags = (BytecodeFlags)U16(bytes, BytecodeFormat.FlagsOffset);
        var small = (flags & BytecodeFlags.Small) != 0;
        var word = flags.PointerSize();
        var reader = new Reader(bytes, BytecodeFormat.InfoOffset, small);
        var info = new long[BytecodeFormat.InfoFieldCount];
        for (var i = 0; i < info.Length; i++)
        {
            info[i] = reader.Field();
        }

        int Info(int field) => checked((int)info[field]);

        var methods = new List<MethodEntry>();
        for (var i = 0; i < Info(BytecodeFormat.InfoField.MethodCount); i++)
        {
            if (small)
            {
                var (code, parameters, frame, stack, last) = (reader.U16(), reader.U8(), reader.U8(), reader.U8(), reader.U8());
                methods.Add(new MethodEntry(code, parameters, frame, stack, last & ~BytecodeFormat.SmallMethodExported,
                    (last & BytecodeFormat.SmallMethodExported) != 0 ? MethodFlags.Exported : MethodFlags.None));
            }
            else
            {
                methods.Add(new MethodEntry(checked((int)reader.U32()), reader.U16(), reader.U16(), reader.U16(), reader.U8(),
                    (MethodFlags)reader.U8()));
            }
        }

        var externals = new List<ExternalEntry>();
        for (var i = 0; i < Info(BytecodeFormat.InfoField.ExternalCount); i++)
        {
            var abi = reader.U16();
            var signature = (uint)reader.U32();
            var (returns, parameters) = ExternalSignatures.Unpack(signature);
            externals.Add(new ExternalEntry(abi, signature, returns, parameters));
        }

        var symbols = Enumerable.Range(0, Info(BytecodeFormat.InfoField.DataSymbolCount)).Select(_ => reader.U16()).ToList();
        var interrupts = Enumerable.Range(0, Info(BytecodeFormat.InfoField.InterruptCount))
            .Select(_ => (reader.U16(), reader.U16())).ToList();
        var relocations = new List<(long, RelocationKind)>();
        var unit = BytecodeFormat.SmallRelocationUnit(word);
        for (var i = 0; i < Info(BytecodeFormat.InfoField.RelocationCount); i++)
        {
            if (small)
            {
                var value = reader.U16();
                relocations.Add(((long)(value & BytecodeFormat.SmallRelocationOffsetMask) * unit,
                    (RelocationKind)(value >> BytecodeFormat.SmallRelocationKindShift)));
            }
            else
            {
                var value = (uint)reader.U32();
                relocations.Add((value & BytecodeFormat.WideRelocationOffsetMask,
                    (RelocationKind)(value >> BytecodeFormat.WideRelocationKindShift)));
            }
        }

        var roots = Enumerable.Range(0, Info(BytecodeFormat.InfoField.RootCount)).Select(_ => (reader.Field(), reader.Field()))
            .ToList();
        var tablesEnd = reader.At;
        var staticsInit = reader.Skip(Info(BytecodeFormat.InfoField.StaticsInitSize));
        reader.Align(8);
        var pool = reader.Skip(Info(BytecodeFormat.InfoField.PoolCount) * BytecodeFormat.PoolEntrySize);
        reader.Align(8);
        var constant = reader.Skip(Info(BytecodeFormat.InfoField.ConstSize));
        var codeStart = reader.Skip(Info(BytecodeFormat.InfoField.CodeSize));
        var namesStart = reader.Skip(Info(BytecodeFormat.InfoField.NamesSize));
        if (reader.At != bytes.Length)
        {
            throw new InvalidDataException($"The image's sections end at {reader.At}, but it has {bytes.Length} bytes.");
        }

        var names = new List<string>();
        for (var at = namesStart; at < namesStart + Info(BytecodeFormat.InfoField.NamesSize);)
        {
            var name = Text(bytes, at);
            names.Add(name);
            at += Encoding.UTF8.GetByteCount(name) + 1;
        }

        return new BytecodeImage(bytes)
        {
            Flags = flags,
            PointerSize = word,
            Entry = U16(bytes, BytecodeFormat.EntryOffset),
            Abi = Info(BytecodeFormat.InfoField.Abi),
            MaxAlignment = Info(BytecodeFormat.InfoField.MaxAlignment),
            Methods = methods,
            Externals = externals,
            DataSymbols = symbols,
            Interrupts = interrupts,
            Relocations = relocations,
            Roots = roots,
            TablesEnd = tablesEnd,
            CodeOffset = codeStart,
            CodeSize = Info(BytecodeFormat.InfoField.CodeSize),
            ConstOffset = constant,
            ConstSize = Info(BytecodeFormat.InfoField.ConstSize),
            ConstRelocatedStart = Info(BytecodeFormat.InfoField.ConstRelocatedStart),
            PoolOffset = pool,
            PoolCount = Info(BytecodeFormat.InfoField.PoolCount),
            StaticsSize = Info(BytecodeFormat.InfoField.StaticsSize),
            StaticsInitOffset = staticsInit,
            StaticsInitSize = Info(BytecodeFormat.InfoField.StaticsInitSize),
            Names = names,
        };
    }

    /// <summary>The bytes of method <paramref name="index"/>'s code: up to the next method's, or the end of the code.</summary>
    public ReadOnlySpan<byte> MethodCode(int index)
    {
        var start = Methods[index].CodeOffset;
        var end = Methods.Select(m => m.CodeOffset).Where(o => o > start).DefaultIfEmpty(CodeSize).Min();
        return Bytes.AsSpan(CodeOffset + start, end - start);
    }

    private static int U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    private static string Text(byte[] bytes, int at)
    {
        var end = Array.IndexOf(bytes, (byte)0, at);
        return Encoding.UTF8.GetString(bytes, at, (end < 0 ? bytes.Length : end) - at);
    }

    /// <summary>Reads the sections one after another.</summary>
    private sealed class Reader(byte[] bytes, int at, bool small)
    {
        public int At { get; private set; } = at;

        public int U8()
        {
            Need(1);
            return bytes[At++];
        }

        public int U16()
        {
            Need(2);
            var value = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(At));
            At += 2;
            return value;
        }

        public long U32()
        {
            Need(4);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(At));
            At += 4;
            return value;
        }

        /// <summary>A field of the image's width: 16 bits small, 32 wide.</summary>
        public long Field() => small ? U16() : U32();

        /// <summary>Where <paramref name="count"/> bytes start, which it then passes.</summary>
        public int Skip(int count)
        {
            Need(count);
            var start = At;
            At += count;
            return start;
        }

        public void Align(int alignment) => At = (At + alignment - 1) / alignment * alignment;

        private void Need(int count)
        {
            if (At + count > bytes.Length)
            {
                throw new InvalidDataException($"The image ends at {bytes.Length}, inside a section that needs {count} bytes at {At}.");
            }
        }
    }
}
