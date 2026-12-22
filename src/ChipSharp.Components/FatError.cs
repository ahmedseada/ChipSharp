namespace ChipSharp.Components;

/// <summary>
/// Which FAT a <see cref="Fat{TDevice}"/> found: its kind comes from its number of clusters alone, as fatgen103 rules
/// (below 4085 FAT12, below 65525 FAT16, else FAT32), the number in its name the bits of a FAT entry.
/// </summary>
public enum FatType : byte
{
    /// <summary>Not mounted.</summary>
    None = 0,

    /// <summary>
    /// A FAT12 volume: fewer than 4085 clusters (a floppy's, a small memory's, as <see cref="Fat{TDevice}.Format"/> makes
    /// one up to 2 MB), its entries 12 bits, its root directory a fixed number of entries.
    /// </summary>
    Fat12 = 12,

    /// <summary>A FAT16 volume: 4085 to 65524 clusters, its root directory a fixed number of entries.</summary>
    Fat16 = 16,

    /// <summary>A FAT32 volume: 65525 clusters or more, its root directory a cluster chain like any other.</summary>
    Fat32 = 32,
}

/// <summary>Why the last call of a <see cref="Fat{TDevice}"/> or an <see cref="ExFat{TDevice}"/> failed.</summary>
public enum FatError : byte
{
    /// <summary>It did not fail.</summary>
    None = 0,

    /// <summary>A <see cref="IBlockDevice.ReadBlock"/> or <see cref="IBlockDevice.WriteBlock"/> said false: the device's own error says why.</summary>
    Device,

    /// <summary>Block 0 is neither a boot sector nor an MBR with a partition that holds one (a blank card).</summary>
    NoFileSystem,

    /// <summary>
    /// A volume it does not read: exFAT for a <see cref="Fat{TDevice}"/> (<see cref="ExFat{TDevice}"/> reads it), any other
    /// file system for an <see cref="ExFat{TDevice}"/>, sectors of other than 512 bytes, or a FAT boot sector whose numbers
    /// do not add up (a damaged one); a device <see cref="Fat{TDevice}.Format"/> does not make one on (fewer than 4 blocks,
    /// more than about 2 GB).
    /// </summary>
    Unsupported,

    /// <summary><see cref="Fat{TDevice}.Mount"/> (or <see cref="ExFat{TDevice}.Mount"/>) has not succeeded.</summary>
    NotMounted,

    /// <summary>A name in the path is not there.</summary>
    NotFound,

    /// <summary><see cref="Fat{TDevice}.CreateDirectory"/> of a name that is there.</summary>
    Exists,

    /// <summary>The path names a directory where a file was wanted.</summary>
    NotAFile,

    /// <summary>The path goes through a file, or names one where a directory was wanted.</summary>
    NotADirectory,

    /// <summary>
    /// A name that is no 8.3 name (<see cref="Fat.ShortName"/>), or an empty one: a path that ends in a separator, or has two
    /// in a row. On exFAT, a name of more than 255 chars, or with one that no name has.
    /// </summary>
    BadName,

    /// <summary>No cluster is free: the volume is full.</summary>
    Full,

    /// <summary>No entry is free in the directory: FAT12's or FAT16's root, which has a fixed number, or one of 65536 entries.</summary>
    DirectoryFull,

    /// <summary><see cref="Fat{TDevice}.Delete"/> of a directory that has entries.</summary>
    NotEmpty,

    /// <summary>
    /// The entry is READ_ONLY: it can be read, not written, cut or deleted. On exFAT, every call that would write: an
    /// <see cref="ExFat{TDevice}"/> only reads.
    /// </summary>
    ReadOnly,

    /// <summary>A <see cref="FatFile"/> that is not open: made with <c>default</c>, closed, or whose open failed.</summary>
    Closed,

    /// <summary>
    /// A cluster chain that ends before its file does, or points outside the volume: a damaged volume. On exFAT, also a
    /// chain that goes round, a boot region or a file's entries whose checksum is wrong, or numbers that cannot be.
    /// </summary>
    Damaged,

    /// <summary><see cref="Fat{TDevice}.Seek"/> past the file's end.</summary>
    OutOfRange,
}
