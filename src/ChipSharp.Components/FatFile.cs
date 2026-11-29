using System.Buffers.Binary;

namespace ChipSharp.Components;

/// <summary>
/// A file a <see cref="Fat{TDevice}"/> has open: where it is on the volume and in the file, plain numbers (24 bytes);
/// its data goes through the volume's sector buffer. Pass it by <c>ref</c>: a copy is a second view of the file that
/// does not see what the first one writes.
/// </summary>
public struct FatFile
{
    // the bits of Flags: ReadOnly is the entry's attribute bit
    internal const byte ReadOnly = 0x01;
    internal const byte Open = 0x02;
    internal const byte Changed = 0x04;      // its size or first cluster differs from its entry's

    internal uint First;                     // its first cluster; 0 for none (an empty file)
    internal uint Cluster;                   // the cluster of its byte at Position - 1 (when Position is not 0)
    internal uint Entry;                     // the block of its directory entry
    internal byte Index;                     // its entry's number in that block, 0 to 15
    internal byte Flags;

    /// <summary>Its length in bytes.</summary>
    public uint Size { readonly get; internal set; }

    /// <summary>Where the next <see cref="Fat{TDevice}.Read"/> or <see cref="Fat{TDevice}.Write"/> starts, 0 to <see cref="Size"/>.</summary>
    public uint Position { readonly get; internal set; }

    /// <summary>Whether it is open: false for one made with <c>default</c>, closed, or whose open failed.</summary>
    public readonly bool IsOpen => (Flags & Open) != 0;
}

/// <summary>
/// A directory being listed by <see cref="Fat{TDevice}.Next"/>: where it is in the directory, plain numbers. A
/// <c>default</c> one is the root directory, from its first entry.
/// </summary>
public struct FatDirectory
{
    internal uint Start;                     // its first cluster; 0 for the root (FAT16's, which is no chain, and FAT32's)
    internal uint Cluster;                   // the cluster of its entry number Seen - 1
    internal uint Seen;                      // its entries looked at so far: the number of the one it is at, + 1
    internal uint RunCluster;                // where the long name's entries before that entry start (that entry, when none)
    internal uint RunSeen;
}

/// <summary>
/// A directory entry, as <see cref="Fat{TDevice}.Find"/> and <see cref="Fat{TDevice}.Next"/> give it: a file's or a
/// directory's 8.3 name, attributes, size, first cluster and last write time.
/// </summary>
public readonly struct FatEntry
{
    // the 11 bytes of the name, four to a number (an array in a struct needs a heap); _name2 has bytes 8 to 10 and the
    // case bits (NTRes) in its top byte
    private readonly uint _name0, _name1, _name2;

    internal FatEntry(ReadOnlySpan<byte> entry, uint cluster)
    {
        _name0 = BinaryPrimitives.ReadUInt32LittleEndian(entry);
        _name1 = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4));
        _name2 = (BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8)) & 0xFFFFFF) | (uint)entry[12] << 24;
        Attributes = entry[11];
        FirstCluster = cluster;
        Modified = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(22));
        Size = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(28));
    }

    /// <summary>A file's length in bytes; 0 for a directory.</summary>
    public uint Size { get; }

    /// <summary>
    /// The attribute bits: 0x01 READ_ONLY, 0x02 HIDDEN, 0x04 SYSTEM, 0x10 DIRECTORY, 0x20 ARCHIVE (set when it was
    /// written).
    /// </summary>
    public byte Attributes { get; }

    /// <summary>Whether it is a directory.</summary>
    public bool IsDirectory => (Attributes & 0x10) != 0;

    /// <summary>The first cluster of its data; 0 for an empty file.</summary>
    public uint FirstCluster { get; }

    /// <summary>When it was last written, as <see cref="Fat.Stamp"/> encodes a time: the date in the top 16 bits.</summary>
    public uint Modified { get; }

    /// <summary>
    /// Writes its name into <paramref name="into"/>, the 8.3 name with a dot when it has an extension ("HELLO.TXT",
    /// "DATA"), in lower case where the entry says so (as Windows keeps "lower.txt": no long name, the case in NTRes);
    /// its length, up to 12; 0 when it does not fit. A byte above 127 (a letter of the card's code page) is the char of
    /// that number. A long name on the card is not read: its 8.3 alias is the name ("LONGFI~1.TXT").
    /// </summary>
    public int Name(Span<char> into)
    {
        int stem = 8;
        while (stem > 0 && Byte(stem - 1) == ' ')
        {
            stem--;
        }

        int extension = 3;
        while (extension > 0 && Byte(7 + extension) == ' ')
        {
            extension--;
        }

        int length = extension == 0 ? stem : stem + 1 + extension;
        if (length > into.Length)
        {
            return 0;
        }

        // NTRes: 0x08 the stem in lower case, 0x10 the extension
        uint cases = _name2 >> 24;
        for (int i = 0; i < stem; i++)
        {
            into[i] = Char(i == 0 && Byte(0) == 0x05 ? 0xE5 : Byte(i), (cases & 0x08) != 0);
        }

        if (extension > 0)
        {
            into[stem] = '.';
            for (int i = 0; i < extension; i++)
            {
                into[stem + 1 + i] = Char(Byte(8 + i), (cases & 0x10) != 0);
            }
        }

        return length;
    }

    /// <summary>Byte <paramref name="index"/> (0 to 10) of the name.</summary>
    private uint Byte(int index) => ((index < 4 ? _name0 : index < 8 ? _name1 : _name2) >> ((index & 3) << 3)) & 0xFF;

    private static char Char(uint value, bool lower) => (char)(lower && value - 'A' < 26 ? value + 32 : value);
}
