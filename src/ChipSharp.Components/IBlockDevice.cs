namespace ChipSharp.Components;

/// <summary>
/// A device of 512-byte blocks numbered from 0, which a file system reads and writes: an <c>SdCard</c>, or on
/// .NET (in tests) a disk image. A struct implements it, and code over it takes the device as a type argument
/// (<c>where TDevice : struct, IBlockDevice</c>), so ChipSharp calls the struct's methods directly, with no heap.
/// </summary>
public interface IBlockDevice
{
    /// <summary>How many blocks of 512 bytes the device has; 0 when it is not open or does not say.</summary>
    uint BlockCount { get; }

    /// <summary>
    /// Reads block <paramref name="block"/> into <paramref name="data"/>, which must be 512 bytes long. True when it did;
    /// false when the device failed or is not open, the block is past its end, or the span is not 512 bytes.
    /// </summary>
    bool ReadBlock(uint block, Span<byte> data);

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, to block <paramref name="block"/>. True once the device has it; false as
    /// <see cref="ReadBlock"/> says.
    /// </summary>
    bool WriteBlock(uint block, ReadOnlySpan<byte> data);
}
