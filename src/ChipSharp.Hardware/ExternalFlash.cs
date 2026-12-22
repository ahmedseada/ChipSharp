namespace ChipSharp.Hardware;

/// <summary>
/// The board's own flash chip beside the microcontroller, which the chip maps into its memory: on the WeAct
/// MiniSTM32H743 the 8 MB W25Q64 on the STM32H743's QUADSPI, at 0x90000000. A program keeps data there that is too big
/// for the chip's own flash, or that must stay when a new program is flashed (tables, pictures, logs). Offsets count from
/// the flash's start, 0 to <see cref="Size"/>:
/// <code>
/// if (ExternalFlash.Size == 0) { /* no flash answered */ }
/// ExternalFlash.Erase(0, ExternalFlash.EraseSize);       // its first 4096 bytes to ExternalFlash.Erased
/// ExternalFlash.Write(0, "hello"u8);
/// Bytes8 back = default;
/// ExternalFlash.Read(0, back[..5]);                      // "hello"
/// var word = Registers.Read(ExternalFlash.Address);      // the same bytes, read where the flash is mapped: 'h' the lowest
/// </code>
/// ChipSharp.Components' <c>ExternalFlashArea</c> puts it under <c>StorageBlocksCore</c> (a FAT file system) and
/// <c>SettingsCore</c>, as <c>StorageArea</c> puts the chip's own <see cref="Storage"/> there.
/// </summary>
/// <remarks>
/// <para>
/// The first call of any member brings the flash up: the chip's pins to its controller, the flash out of any mode a
/// program before left it in, its ID read (which says its size). From then on the flash reads at <see cref="Address"/>
/// like memory, through <see cref="Registers.Read"/> too, between the calls: a write or an erase takes the controller
/// away for its time, and gives it back. The target's file says <c>"externalFlash": true</c>; <c>chipsharp check</c>
/// refuses ExternalFlash on a target without it. The pins are the flash's alone while a program uses it: on the WeAct
/// board pins 18, 22, 59, 60, 61 and 66 (PB2, PB6, PD11-PD13, PE2), so not I2C bus 0 (its SCL is PB6) and not PWM on
/// pins 60 and 61; a member finds a pin put to another use and stops the program with a message.
/// </para>
/// <para>
/// Flash is erased before it is written: <see cref="Erase"/> sets whole 4096-byte sectors to <see cref="Erased"/>, and
/// <see cref="Write"/> writes only to bytes that read 255, any number of them at any offset. A negative offset or
/// length, a range that runs past the end, or an Erase whose offset or length is not a multiple of
/// <see cref="EraseSize"/> stops the program with an ArgumentOutOfRangeException, as <see cref="Storage"/> does. The
/// methods return false when the memory did not do what was asked, or when no flash answered (<see cref="Size"/> 0).
/// </para>
/// <para>
/// The methods wait until the flash has done its work: a sector's erase about 45 ms (400 at most), 64 KB about 150 ms
/// (2 s at most; Erase takes 64 KB at a time where it can), 256 bytes' write under a millisecond (3 at most). Interrupts
/// run meanwhile, so timer events and serial bytes go on. An interrupt handler never calls these (<c>chipsharp
/// check</c> refuses it). The flash wears after about 100,000 erases of a sector.
/// </para>
/// <para>
/// Code can run from the mapped flash on the STM32H743, but ChipSharp puts none there: a program's code is all in the
/// chip's own flash, which is what <c>chipsharp flash</c> writes.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class ExternalFlash
{
    /// <summary>What a byte of erased flash reads, every bit 1: 255. Only such a byte can be written.</summary>
    public const byte Erased = 255;

    /// <summary>
    /// The flash's bytes, as its ID says: 8388608 (8 MB) on the WeAct MiniSTM32H743. 0 when no flash answers.
    /// </summary>
    public static int Size => throw ChipOnly.Method("ExternalFlash.Size");

    /// <summary>The bytes <see cref="Erase"/> works in: 4096, a sector of every SPI flash.</summary>
    public static int EraseSize => throw ChipOnly.Method("ExternalFlash.EraseSize");

    /// <summary>The bytes <see cref="Write"/> works in: 1, any byte that reads <see cref="Erased"/>.</summary>
    public static int WriteSize => throw ChipOnly.Method("ExternalFlash.WriteSize");

    /// <summary>
    /// Where the flash reads like memory between calls: 0x90000000 on the STM32H743, so that
    /// <c>Registers.Read(ExternalFlash.Address + 4 * n)</c> reads its n-th 32-bit word (little-endian) at once. 0 when no
    /// flash answers.
    /// </summary>
    public static uint Address => throw ChipOnly.Method("ExternalFlash.Address");

    /// <summary>
    /// Copies <paramref name="buffer"/>'s length of bytes from the flash at <paramref name="offset"/> into it. True; false
    /// only when no flash answers.
    /// </summary>
    public static bool Read(int offset, Span<byte> buffer) => throw ChipOnly.Method("ExternalFlash.Read");

    /// <summary>
    /// Writes <paramref name="data"/> into the flash at <paramref name="offset"/>, then reads it back. Every byte there
    /// must read <see cref="Erased"/> first: when one does not, nothing is written and the result is false. False when a byte
    /// did not read back as written; true otherwise.
    /// </summary>
    public static bool Write(int offset, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("ExternalFlash.Write");

    /// <summary>
    /// Erases <paramref name="length"/> bytes of the flash from <paramref name="offset"/> on: every byte becomes 255.
    /// Both are multiples of <see cref="EraseSize"/>. False when a byte did not read 255 after; true otherwise.
    /// </summary>
    public static bool Erase(int offset, int length) => throw ChipOnly.Method("ExternalFlash.Erase");
}
