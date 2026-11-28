using System.Buffers.Binary;
using System.Text;

namespace ChipSharp.Bytecode;

/// <summary>A method table entry, as an image has it.</summary>
public sealed record MethodEntry(int CodeOffset, int ParameterCells, int FrameCells, int MaxStack, int ReturnCells,
    MethodFlags Flags);

/// <summary>An externals table entry, as an image has it.</summary>
public sealed record ExternalEntry(int AbiIndex, int ArgumentCells, int ReturnCells);

/// <summary>
/// A bytecode image read and checked (<see cref="BytecodeFormat"/>): its magic, version, length and CRC-32, and every
/// section inside it; with the tables as lists and the sections as offsets into <see cref="Bytes"/>.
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

    public int Entry { get; private init; }

    public int Abi { get; private init; }

    public IReadOnlyList<MethodEntry> Methods { get; private init; } = [];

    public IReadOnlyList<ExternalEntry> Externals { get; private init; } = [];

    /// <summary>Each external's signature (see <see cref="ExternalSignature"/>), e.g. <c>vpi</c>; empty without them.</summary>
    public IReadOnlyList<string> Signatures { get; private init; } = [];

    public IReadOnlyList<int> DataSymbols { get; private init; } = [];

    public IReadOnlyList<(int Method, string Symbol)> Interrupts { get; private init; } = [];

    public IReadOnlyList<(long Offset, RelocationKind Kind)> Relocations { get; private init; } = [];

    public IReadOnlyList<(long Offset, long Count)> Roots { get; private init; } = [];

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

    /// <summary>The external's C symbol from the names section, or <c>x&lt;index&gt;</c> (with its stable index when it has one).</summary>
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

        var length = U32(bytes, BytecodeFormat.LengthOffset);
        if (length != bytes.Length)
        {
            throw new InvalidDataException($"The image says it has {length} bytes, but it has {bytes.Length}: it is cut short " +
                "or has more after it.");
        }

        var crc = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(BytecodeFormat.CrcOffset));
        if (crc != Crc32.Compute(bytes.AsSpan(BytecodeFormat.HeaderSize)))
        {
            throw new InvalidDataException("The image's CRC-32 does not match its bytes: it is damaged.");
        }

        var methodCount = U16(bytes, BytecodeFormat.Info.MethodCount);
        var methodOffset = U32(bytes, BytecodeFormat.Info.MethodOffset);
        var methods = new List<MethodEntry>();
        for (var i = 0; i < methodCount; i++)
        {
            var at = methodOffset + i * BytecodeFormat.MethodEntrySize;
            methods.Add(new MethodEntry(U32(bytes, at), U16(bytes, at + 4), U16(bytes, at + 6), U16(bytes, at + 8),
                bytes[at + 10], (MethodFlags)bytes[at + 11]));
        }

        var externalCount = U16(bytes, BytecodeFormat.Info.ExternalCount);
        var externalOffset = U32(bytes, BytecodeFormat.Info.ExternalOffset);
        var externals = new List<ExternalEntry>();
        for (var i = 0; i < externalCount; i++)
        {
            var at = externalOffset + i * BytecodeFormat.ExternalEntrySize;
            externals.Add(new ExternalEntry(U16(bytes, at), bytes[at + 2], bytes[at + 3]));
        }

        var symbolCount = U16(bytes, BytecodeFormat.Info.DataSymbolCount);
        var symbolOffset = U32(bytes, BytecodeFormat.Info.DataSymbolOffset);
        var symbols = Enumerable.Range(0, symbolCount).Select(i => U16(bytes, symbolOffset + i * 2)).ToList();

        var interruptCount = U16(bytes, BytecodeFormat.Info.InterruptCount);
        var interruptOffset = U32(bytes, BytecodeFormat.Info.InterruptOffset);
        var interrupts = new List<(int, string)>();
        for (var i = 0; i < interruptCount; i++)
        {
            var at = interruptOffset + i * BytecodeFormat.InterruptEntrySize;
            interrupts.Add((U16(bytes, at), Text(bytes, U32(bytes, at + 4))));
        }

        var relocationCount = U32(bytes, BytecodeFormat.Info.RelocationCount);
        var relocationOffset = U32(bytes, BytecodeFormat.Info.RelocationOffset);
        var relocations = new List<(long, RelocationKind)>();
        for (var i = 0; i < relocationCount; i++)
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(relocationOffset + i * 4));
            relocations.Add((value & BytecodeFormat.RelocationOffsetMask, (RelocationKind)(value >> BytecodeFormat.RelocationKindShift)));
        }

        var rootCount = U32(bytes, BytecodeFormat.Info.RootCount);
        var rootOffset = U32(bytes, BytecodeFormat.Info.RootOffset);
        var roots = new List<(long, long)>();
        for (var i = 0; i < rootCount; i++)
        {
            roots.Add(((uint)U32(bytes, rootOffset + i * 8), (uint)U32(bytes, rootOffset + i * 8 + 4)));
        }

        var names = new List<string>();
        var namesOffset = U32(bytes, BytecodeFormat.Info.NamesOffset);
        var namesSize = U32(bytes, BytecodeFormat.Info.NamesSize);
        for (var at = namesOffset; namesOffset != 0 && at < namesOffset + namesSize;)
        {
            var name = Text(bytes, at);
            names.Add(name);
            at += Encoding.UTF8.GetByteCount(name) + 1;
        }

        var signatures = new List<string>();
        var signaturesOffset = U32(bytes, BytecodeFormat.Info.SignaturesOffset);
        for (var i = 0; signaturesOffset != 0 && i < externalCount; i++)
        {
            var signature = Text(bytes, signaturesOffset);
            signatures.Add(signature);
            signaturesOffset += signature.Length + 1;
        }

        var flags = (BytecodeFlags)U16(bytes, BytecodeFormat.FlagsOffset);
        return new BytecodeImage(bytes)
        {
            Flags = flags,
            PointerSize = flags.PointerSize(),
            Entry = U16(bytes, BytecodeFormat.EntryOffset),
            Abi = U16(bytes, BytecodeFormat.Info.Abi),
            Methods = methods,
            Externals = externals,
            Signatures = signatures,
            DataSymbols = symbols,
            Interrupts = interrupts,
            Relocations = relocations,
            Roots = roots,
            CodeOffset = U32(bytes, BytecodeFormat.Info.CodeOffset),
            CodeSize = U32(bytes, BytecodeFormat.Info.CodeSize),
            ConstOffset = U32(bytes, BytecodeFormat.Info.ConstOffset),
            ConstSize = U32(bytes, BytecodeFormat.Info.ConstSize),
            ConstRelocatedStart = U32(bytes, BytecodeFormat.Info.ConstRelocatedStart),
            PoolOffset = U32(bytes, BytecodeFormat.Info.PoolOffset),
            PoolCount = U32(bytes, BytecodeFormat.Info.PoolCount),
            StaticsSize = U32(bytes, BytecodeFormat.Info.StaticsSize),
            StaticsInitOffset = U32(bytes, BytecodeFormat.Info.StaticsInitOffset),
            StaticsInitSize = U32(bytes, BytecodeFormat.Info.StaticsInitSize),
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

    private static int U32(byte[] bytes, int at) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)));

    private static string Text(byte[] bytes, int at)
    {
        var end = Array.IndexOf(bytes, (byte)0, at);
        return Encoding.UTF8.GetString(bytes, at, (end < 0 ? bytes.Length : end) - at);
    }
}
