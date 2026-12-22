using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The board's external flash, ChipSharp.Hardware's <see cref="ExternalFlash"/>, as an <see cref="IStorageArea"/>: so
/// <see cref="StorageBlocksCore{TArea}"/> puts a FAT volume there and <see cref="SettingsCore{TArea}"/> keeps numbered
/// values at its end, as they do in the chip's own <see cref="Storage"/> through <see cref="StorageArea"/>:
/// <code>
/// var blocks = new StorageBlocksCore&lt;ExternalFlashArea&gt;(default, blocks: 16384);   // 8 MB of 512-byte blocks
/// var disk = new Fat&lt;StorageBlocksCore&lt;ExternalFlashArea&gt;&gt;(blocks, stackalloc byte[512]);
/// var settings = new SettingsCore&lt;ExternalFlashArea&gt;(default);
/// </code>
/// The volume ends where the settings' two sectors begin, at the flash's end. On a board without an external flash
/// (no <c>"externalFlash": true</c> in its target's file) <c>chipsharp check</c> refuses it, as it refuses ExternalFlash.
/// </summary>
/// <remarks>
/// How it is tested so far: on the WeAct MiniSTM32H743 in Renode, whose QUADSPI has a flash model behind it (a FAT
/// volume formatted, a file written and read back, a setting kept: tests/ChipSharp.Tests/Renode/H743ExternalFlashRenodeTests.cs).
/// Not yet on a real board.
/// </remarks>
public struct ExternalFlashArea : IStorageArea
{
    /// <inheritdoc cref="ExternalFlash.Size"/>
    public readonly int Size => ExternalFlash.Size;

    /// <inheritdoc cref="ExternalFlash.EraseSize"/>
    public readonly int EraseSize => ExternalFlash.EraseSize;

    /// <inheritdoc cref="ExternalFlash.WriteSize"/>
    public readonly int WriteSize => ExternalFlash.WriteSize;

    /// <inheritdoc cref="ExternalFlash.Read"/>
    public readonly bool Read(int offset, Span<byte> buffer) => ExternalFlash.Read(offset, buffer);

    /// <inheritdoc cref="ExternalFlash.Write"/>
    public readonly bool Write(int offset, params ReadOnlySpan<byte> data) => ExternalFlash.Write(offset, data);

    /// <inheritdoc cref="ExternalFlash.Erase"/>
    public readonly bool Erase(int offset, int length) => ExternalFlash.Erase(offset, length);
}
