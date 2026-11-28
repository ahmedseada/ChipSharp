using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Live;

/// <summary>
/// A program in ChipSharp's bytecode, as the live loader takes it (src/ChipSharp.Bytecode's format,
/// chipsharp_bytecode.h): the 20-byte header (little-endian: "CSBC", the format version u16, flags u16, the whole
/// length u32, the CRC-32 of everything after the header u32, the entry method u16, reserved u16), then the info block,
/// whose ABI version (u16 at 22) says which firmware runs it. <see cref="Read"/> checks what the loader checks, before
/// anything is sent.
/// </summary>
public sealed class BytecodeImage
{
    /// <summary>The header's size (CHIPSHARP_BC_HEADER_SIZE).</summary>
    public const int HeaderSize = 20;

    /// <summary>Where the info block's ABI version is (CHIPSHARP_BC_INFO_ABI), and where the info block ends.</summary>
    public const int AbiOffset = 22, InfoEnd = 124;

    private BytecodeImage(byte[] bytes)
    {
        Bytes = bytes;
    }

    /// <summary>The whole image.</summary>
    public byte[] Bytes { get; }

    public int Length => Bytes.Length;

    /// <summary>The format version (the header's u16 at 4).</summary>
    public ushort Version => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(4));

    /// <summary>The CRC-32 in the header, of everything after it.</summary>
    public uint Crc => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(12));

    /// <summary>The ABI version the image was compiled for; null for an image too short for its info block.</summary>
    public ushort? Abi => Bytes.Length >= InfoEnd ? BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(AbiOffset)) : null;

    /// <summary>
    /// The image in <paramref name="bytes"/> (<paramref name="name"/> for messages: its file), once its magic, length and
    /// CRC are right; else a <see cref="ChipSharpException"/> that says which is not.
    /// </summary>
    public static BytecodeImage Read(byte[] bytes, string name)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < HeaderSize || bytes[0] != 'C' || bytes[1] != 'S' || bytes[2] != 'B' || bytes[3] != 'C')
        {
            throw new ChipSharpException(
                $"'{name}' is not a ChipSharp bytecode image: it does not start with \"CSBC\" and a {HeaderSize}-byte header.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8));
        if (length != (uint)bytes.Length)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{name}' is {bytes.Length} bytes long, but its header says {length}: it is cut short or has bytes after it."));
        }

        var crc = Crc32.Of(bytes.AsSpan(HeaderSize));
        var header = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        if (crc != header)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{name}' is damaged: its CRC is 0x{crc:x8}, but its header says 0x{header:x8}."));
        }

        return new BytecodeImage(bytes);
    }
}
