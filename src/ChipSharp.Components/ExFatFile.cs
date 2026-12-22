namespace ChipSharp.Components;

/// <summary>
/// The clusters of a file or a directory on an exFAT volume, and how far along them the last block was: what lets a file
/// be read on from where it is without following its chain from the start.
/// </summary>
internal struct ExFatChain
{
    internal uint First;                     // its first cluster; 0 for none
    internal uint Cluster;                   // its cluster number Index, counted from 0 (not used when Contiguous)
    internal uint Index;
    internal uint Mark;                      // an earlier cluster of it: meeting it again is a chain that goes round
    internal bool Contiguous;                // NoFatChain: one run of clusters, with nothing of it in the FAT

    internal ExFatChain(uint first, bool contiguous)
    {
        First = first;
        Cluster = first;
        Index = 0;
        Mark = first;
        Contiguous = contiguous;
    }
}

/// <summary>
/// A file an <see cref="ExFat{TDevice}"/> has open, to read: where it is on the volume and in the file, plain numbers (48
/// bytes); its data goes through the volume's sector buffer. Pass it by <c>ref</c>: a copy is a second view of the
/// file, at a place of its own. Its numbers are 64-bit: an exFAT file can be longer than 4 GB.
/// </summary>
public struct ExFatFile
{
    internal ExFatChain Chain;

    /// <summary>Whether it is open: false for one made with <c>default</c>, closed, or whose open failed.</summary>
    public bool IsOpen { readonly get; internal set; }

    /// <summary>Its length in bytes (DataLength).</summary>
    public ulong Size { readonly get; internal set; }

    /// <summary>
    /// How much of it was ever written (ValidDataLength), 0 to <see cref="Size"/>: the bytes after it read as zeros,
    /// whatever the card holds there.
    /// </summary>
    public ulong ValidSize { readonly get; internal set; }

    /// <summary>Where the next <see cref="ExFat{TDevice}.Read"/> starts, 0 to <see cref="Size"/>.</summary>
    public ulong Position { readonly get; internal set; }
}

/// <summary>
/// A directory being listed by <see cref="ExFat{TDevice}.Next"/>: where it is in the directory, plain numbers. A
/// <c>default</c> one is the root directory, from its first entry.
/// </summary>
public struct ExFatDirectory
{
    internal ExFatChain Chain;
    internal uint Entries;                   // how many entries it can have
    internal uint Seen;                      // the entry the next look starts at
    internal bool Opened;                    // false: the root directory, not started
}

/// <summary>
/// A file or a directory of an exFAT volume, as <see cref="ExFat{TDevice}.Find"/> and <see cref="ExFat{TDevice}.Next"/>
/// give it: its size, attributes, last write time and first cluster. Its name, up to 255 chars, stays on the card:
/// <see cref="ExFat{TDevice}.Name"/> reads it.
/// </summary>
public struct ExFatEntry
{
    internal uint Cluster;                   // the cluster its directory entries start in
    internal uint Number;                    // the number of the first of them in that cluster
    internal bool InRun;                     // whether that directory is contiguous
    internal bool Contiguous;                // whether its own data is

    /// <summary>A file's length in bytes (DataLength); a directory's, its clusters' bytes.</summary>
    public ulong Size { readonly get; internal set; }

    /// <summary>How much of a file was ever written (ValidDataLength): the rest reads as zeros.</summary>
    public ulong ValidSize { readonly get; internal set; }

    /// <summary>The first cluster of its data; 0 for none (an empty file).</summary>
    public uint FirstCluster { readonly get; internal set; }

    /// <summary>
    /// When it was last written, as <see cref="Fat.Stamp"/> encodes a time (the date in the top 16 bits), in the local
    /// time of what wrote it.
    /// </summary>
    public uint Modified { readonly get; internal set; }

    /// <summary>
    /// The attribute bits, as a <see cref="FatEntry"/>'s: 0x01 READ_ONLY, 0x02 HIDDEN, 0x04 SYSTEM, 0x10 DIRECTORY, 0x20
    /// ARCHIVE.
    /// </summary>
    public byte Attributes { readonly get; internal set; }

    /// <summary>How many chars its name has, 1 to 255.</summary>
    public byte NameLength { readonly get; internal set; }

    /// <summary>Whether it is a directory.</summary>
    public readonly bool IsDirectory => (Attributes & 0x10) != 0;
}
