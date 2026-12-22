namespace ChipSharp.Hardware;

/// <summary>
/// The board as a USB drive: the PC sees a disk of 512-byte blocks, and the program serves each block the PC reads or
/// writes. The console's serial port stays beside it, on the same cable. ChipSharp.Components' <c>UsbDrive</c> does the
/// serving over any block device (RAM, an SD card, the flash the program leaves free): use that, and this class for a
/// disk of your own making.
/// <code>
/// Span&lt;byte&gt; block = stackalloc byte[512];
/// UsbDisk.Open(blockCount: 64, writable: false);      // a read-only disk of 32 KB
/// while (true)
/// {
///     if (UsbDisk.NextRequest(out var number) == UsbDiskRequest.Read)
///     {
///         Fill(block, number);                        // your 512 bytes of block "number"
///         UsbDisk.GiveBlock(block);
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>What a PC may write.</b> With <c>writable: false</c> the PC is told the disk is write-protected, and a write is
/// refused before a byte of it reaches the program. With <c>writable: true</c> the program is asked to store blocks 0 to
/// blockCount - 1 and no other, whatever the PC sends: where they are kept is the program's choice, so give it memory of
/// its own (RAM, a card, <see cref="Storage"/>'s area), never the flash the program runs from.
/// </para>
/// <para>
/// <b>One at a time.</b> A PC keeps what it knows of a disk in its own memory. While it has the disk, a program that
/// changes a block itself is not seen, and may ruin the file system. Close the disk (or wait until the PC ejects it),
/// change it, open it again.
/// </para>
/// <para>
/// The PC's commands are answered in the background; a block waits for the program. Call <see cref="NextRequest"/> often:
/// the PC shows a disk that does not answer as hung, and gives up after some seconds. No call here waits. When the PC gives
/// a request up (the cable pulled, a reset), <see cref="TakeBlock"/> and <see cref="GiveBlock"/> say false and
/// <see cref="Complete"/> does nothing, so that a late block never lands in another's place. When the program ends or fails,
/// the PC sees the disk without its medium.
/// </para>
/// <para>
/// It needs a board whose console is the chip's own USB port, and <c>chipsharp check</c> refuses it on any other:
/// pico-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, weact-h743-usb, nrf52840-supermini-usb. The STM32F411 has
/// endpoints for one function only, so there it does not fit beside a keyboard or MIDI. Native code only; not yet tried on
/// a real board. docs/hardware/usb-devices.md says more, with the USB ids and what they may be used for.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class UsbDisk
{
    /// <summary>The bytes of a block: 512.</summary>
    public const int BlockSize = 512;

    /// <summary>True while a PC has set the USB device up.</summary>
    public static bool IsConnected => throw ChipOnly.Method("UsbDisk.IsConnected");

    /// <summary>
    /// Shows the PC a disk of <paramref name="blockCount"/> blocks of 512 bytes, 1 to 2147483647, which it may write to
    /// when <paramref name="writable"/>. Until then the PC sees a drive with no disk in it. Called again, it is another
    /// disk: the PC reads it afresh, and a request under way fails.
    /// </summary>
    public static void Open(uint blockCount, bool writable) => throw ChipOnly.Method("UsbDisk.Open");

    /// <summary>Takes the disk out: the PC sees an empty drive, and a request under way fails. What the PC had not written yet is lost.</summary>
    public static void Close() => throw ChipOnly.Method("UsbDisk.Close");

    /// <summary>
    /// What the PC waits for now, and the block it is about; <see cref="UsbDiskRequest.None"/> when nothing. The same request
    /// again until it is completed.
    /// </summary>
    public static UsbDiskRequest NextRequest(out uint block) => throw ChipOnly.Method("UsbDisk.NextRequest");

    /// <summary>
    /// The 512 bytes of a <see cref="UsbDiskRequest.Write"/> into <paramref name="block"/>, 512 bytes long: true, and
    /// <see cref="Complete"/> once they are stored; false when the PC gave the request up: store nothing then.
    /// </summary>
    public static bool TakeBlock(Span<byte> block) => throw ChipOnly.Method("UsbDisk.TakeBlock");

    /// <summary>
    /// Answers a <see cref="UsbDiskRequest.Read"/> with <paramref name="block"/>, 512 bytes, and completes it; false when the
    /// PC gave the request up. A block that cannot be read is <see cref="Complete"/> with false instead.
    /// </summary>
    public static bool GiveBlock(ReadOnlySpan<byte> block) => throw ChipOnly.Method("UsbDisk.GiveBlock");

    /// <summary>
    /// Ends a request: <paramref name="done"/> when the block is stored (or, for <see cref="UsbDiskRequest.Flush"/> and
    /// <see cref="UsbDiskRequest.Eject"/>, everything is); false tells the PC that the disk failed.
    /// </summary>
    public static void Complete(bool done) => throw ChipOnly.Method("UsbDisk.Complete");
}

/// <summary>What <see cref="UsbDisk.NextRequest"/> says the PC waits for.</summary>
public enum UsbDiskRequest
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>A block to read: <see cref="UsbDisk.GiveBlock"/>.</summary>
    Read = 1,

    /// <summary>A block to write: <see cref="UsbDisk.TakeBlock"/>, then <see cref="UsbDisk.Complete"/>.</summary>
    Write = 2,

    /// <summary>What the program has not stored yet stored now, if it holds anything back; then <see cref="UsbDisk.Complete"/>.</summary>
    Flush = 3,

    /// <summary>The same, and then the PC lets go of the disk ("Eject"): after <see cref="UsbDisk.Complete"/> it is out.</summary>
    Eject = 4,
}
