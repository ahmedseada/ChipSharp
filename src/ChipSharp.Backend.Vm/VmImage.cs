using System.Buffers.Binary;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Bytecode;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// What the glue reads of a bytecode image (<see cref="BytecodeFormat"/>): the sizes the VM's RAM must have for it (the
/// statics, the constant data with addresses, the roots), its interrupt handlers, and the opcodes its code uses, so that
/// the VM is built with only those.
/// </summary>
public sealed class VmImage
{
    private readonly byte[] _image;

    private VmImage(byte[] image)
    {
        _image = image;
    }

    /// <summary>The image's bytes.</summary>
    public ReadOnlySpan<byte> Bytes => _image;

    /// <summary>The header's flags.</summary>
    public BytecodeFlags Flags => (BytecodeFlags)U16(BytecodeFormat.FlagsOffset);

    /// <summary>Whether the program uses the heap.</summary>
    public bool UsesHeap => (Flags & BytecodeFlags.UsesHeap) != 0;

    /// <summary>The entry method.</summary>
    public int Entry => U16(BytecodeFormat.EntryOffset);

    /// <summary>How many methods.</summary>
    public int MethodCount => U16(BytecodeFormat.Info.MethodCount);

    /// <summary>How many externals the externals table lists.</summary>
    public int ExternalCount => U16(BytecodeFormat.Info.ExternalCount);

    /// <summary>How many data symbols the data-symbol table lists.</summary>
    public int DataSymbolCount => U16(BytecodeFormat.Info.DataSymbolCount);

    /// <summary>The bytes of the statics, in RAM.</summary>
    public long StaticsSize => U32(BytecodeFormat.Info.StaticsSize);

    /// <summary>The bytes of the constant data that holds addresses, which the VM copies to RAM to write them in.</summary>
    public long RelocatedConstSize => U32(BytecodeFormat.Info.ConstSize) - U32(BytecodeFormat.Info.ConstRelocatedStart);

    /// <summary>How many runs of references the statics have: the collector's roots.</summary>
    public long RootCount => U32(BytecodeFormat.Info.RootCount);

    /// <summary>An external's index in the stable list (<see cref="BytecodeAbi.Externals"/>), or <see cref="BytecodeFormat.NotInAbi"/>.</summary>
    public int ExternalAbiIndex(int external) => U16((int)U32(BytecodeFormat.Info.ExternalOffset) +
        external * BytecodeFormat.ExternalEntrySize + BytecodeFormat.ExternalEntry.AbiIndex);

    /// <summary>A data symbol's index in <see cref="BytecodeAbi.DataSymbols"/>, or <see cref="BytecodeFormat.NotInAbi"/>.</summary>
    public int DataSymbolAbiIndex(int symbol) => U16((int)U32(BytecodeFormat.Info.DataSymbolOffset) +
        symbol * BytecodeFormat.DataSymbolEntrySize);

    /// <summary>A method's most operand cells, and its frame's cells: what a call of it takes of the VM's stack.</summary>
    public (int FrameCells, int MaxStack) MethodCells(int method)
    {
        var entry = (int)U32(BytecodeFormat.Info.MethodOffset) + method * BytecodeFormat.MethodEntrySize;
        return (U16(entry + BytecodeFormat.MethodEntry.FrameCells), U16(entry + BytecodeFormat.MethodEntry.MaxStack));
    }

    /// <summary>The interrupt handlers: each one's method and the symbol the runtime calls.</summary>
    public IReadOnlyList<VmInterrupt> Interrupts()
    {
        var list = new List<VmInterrupt>();
        var table = (int)U32(BytecodeFormat.Info.InterruptOffset);
        for (var i = 0; i < U16(BytecodeFormat.Info.InterruptCount); i++)
        {
            var entry = table + i * BytecodeFormat.InterruptEntrySize;
            var symbol = (int)U32(entry + BytecodeFormat.InterruptEntry.SymbolOffset);
            var end = Array.IndexOf(_image, (byte)0, symbol);
            if (end < 0)
            {
                throw Broken("an interrupt's symbol has no end");
            }

            list.Add(new VmInterrupt(U16(entry + BytecodeFormat.InterruptEntry.Method),
                Encoding.ASCII.GetString(_image, symbol, end - symbol)));
        }

        return list;
    }

    /// <summary>Every opcode the code uses, read instruction by instruction with the opcode table.</summary>
    public IReadOnlySet<Opcode> UsedOpcodes()
    {
        var used = new HashSet<Opcode> { Opcode.Ret };
        var start = (int)U32(BytecodeFormat.Info.CodeOffset);
        var end = start + (int)U32(BytecodeFormat.Info.CodeSize);
        for (var at = start; at < end;)
        {
            var info = OpcodeTable.Find(_image[at])
                ?? throw Broken($"the byte 0x{_image[at]:X2} at {at} of its code is no opcode");
            used.Add(info.Opcode);
            at += info.Size;
        }

        return used;
    }

    /// <summary>Reads an image, checking its header (the magic, the version, the length and the CRC-32).</summary>
    /// <exception cref="ChipSharpException">It is not a whole image of this version.</exception>
    public static VmImage Read(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var read = new VmImage(image);
        if (image.Length < BytecodeFormat.HeaderSize + BytecodeFormat.Info.Size
            || !image.AsSpan(0, 4).SequenceEqual(BytecodeFormat.Magic))
        {
            throw Broken("it does not start with CSBC and its info block");
        }

        if (read.U16(BytecodeFormat.VersionOffset) != BytecodeFormat.Version)
        {
            throw Broken($"it is of version {read.U16(BytecodeFormat.VersionOffset)}, not {BytecodeFormat.Version}");
        }

        if (read.U32(BytecodeFormat.LengthOffset) != image.Length)
        {
            throw Broken($"its header gives {read.U32(BytecodeFormat.LengthOffset)} bytes, not its {image.Length}");
        }

        if (Crc32(image.AsSpan(BytecodeFormat.HeaderSize)) != read.U32(BytecodeFormat.CrcOffset))
        {
            throw Broken("its CRC-32 is wrong");
        }

        return read;
    }

    /// <summary>The CRC-32 of zlib (IEEE 802.3), as the VM computes it.</summary>
    public static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1u)));
            }
        }

        return ~crc;
    }

    private int U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_image.AsSpan(offset));

    private long U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_image.AsSpan(offset));

    private static ChipSharpException Broken(string what) =>
        new($"The bytecode image is broken, which is a bug in ChipSharp (please report it): {what}.");
}
