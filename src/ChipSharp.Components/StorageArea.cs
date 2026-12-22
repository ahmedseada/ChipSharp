using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A storage area as <see cref="SettingsCore{TArea}"/> and <see cref="StorageBlocksCore{TArea}"/> use it: the chip's own
/// (<see cref="StorageArea"/>, ChipSharp.Hardware's <see cref="Storage"/>), or on .NET (in tests) a model of one. The
/// members are <see cref="Storage"/>'s: offsets from the area's start, erase units of <see cref="EraseSize"/> bytes, write
/// units of <see cref="WriteSize"/>, and on flash a write only to erased bytes (0xFF). A struct implements it, and code
/// over it takes the area as a type argument (<c>where TArea : struct, IStorageArea</c>), so no heap is needed.
/// </summary>
public interface IStorageArea
{
    /// <summary>The area's bytes, a multiple of <see cref="EraseSize"/>.</summary>
    int Size { get; }

    /// <summary>The bytes an erase works in, a power of two: 1 on an EEPROM.</summary>
    int EraseSize { get; }

    /// <summary>The bytes a write works in, a power of two.</summary>
    int WriteSize { get; }

    /// <summary>Copies bytes from the area at <paramref name="offset"/>; false when the memory did not answer.</summary>
    bool Read(int offset, Span<byte> buffer);

    /// <summary>
    /// Writes whole write units at <paramref name="offset"/> (on flash only to bytes that read 0xFF) and reads them back;
    /// false when it could not.
    /// </summary>
    bool Write(int offset, params ReadOnlySpan<byte> data);

    /// <summary>Sets whole erase units to 0xFF; false when a byte did not read 0xFF after.</summary>
    bool Erase(int offset, int length);
}

/// <summary>The chip's own storage area, ChipSharp.Hardware's <see cref="Storage"/>, as an <see cref="IStorageArea"/>.</summary>
public struct StorageArea : IStorageArea
{
    /// <inheritdoc cref="Storage.Size"/>
    public readonly int Size => Storage.Size;

    /// <inheritdoc cref="Storage.EraseSize"/>
    public readonly int EraseSize => Storage.EraseSize;

    /// <inheritdoc cref="Storage.WriteSize"/>
    public readonly int WriteSize => Storage.WriteSize;

    /// <inheritdoc cref="Storage.Read"/>
    public readonly bool Read(int offset, Span<byte> buffer) => Storage.Read(offset, buffer);

    /// <inheritdoc cref="Storage.Write"/>
    public readonly bool Write(int offset, params ReadOnlySpan<byte> data) => Storage.Write(offset, data);

    /// <inheritdoc cref="Storage.Erase"/>
    public readonly bool Erase(int offset, int length) => Storage.Erase(offset, length);
}
