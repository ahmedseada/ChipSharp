using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A device of 512-byte blocks (<see cref="IBlockDevice"/>) as a USB drive on the PC (ChipSharp.Hardware's
/// <see cref="UsbDisk"/>): an SD card (<c>SdCard</c>), an FRAM, the flash the program leaves free
/// (<see cref="StorageBlocks"/>), or memory of the program's own. The PC formats it, or finds the FAT volume that
/// <see cref="Fat{TDevice}"/> made there, and the program can read the files the PC left.
/// <code>
/// var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);
/// card.Open();
/// Span&lt;byte&gt; sector = stackalloc byte[512];
/// var drive = new UsbDrive&lt;SdCard&gt;(card, sector);
/// drive.Open(writable: false);                        // the PC may read the card, not change it
/// while (true)
/// {
///     drive.Poll();                                   // one block at most: call it often
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>What a PC can reach</b> is the device's blocks and nothing else: 0 to <see cref="IBlockDevice.BlockCount"/> - 1,
/// checked in the USB code, and by the device again. Open it for writing only over memory that is there to be written.
/// </para>
/// <para>
/// <b>The PC or the program, not both.</b> While the drive is open, leave the device's files alone: the PC does not see a
/// change, and overwrites it from what it remembers. When <see cref="Poll"/> says <see cref="UsbDriveEvent.Ejected"/>, or
/// after <see cref="Close"/>, the program mounts the volume (a new <see cref="Fat{TDevice}"/>, so that nothing old is in its
/// buffer), and <see cref="Open"/> gives it back to the PC.
/// </para>
/// <para>
/// <b>Flush.</b> A device that keeps written blocks in RAM (<see cref="StorageBlocks"/>, <c>W25qBlocks</c>) is to be flushed
/// when <see cref="Poll"/> says <see cref="UsbDriveEvent.Flush"/>: when the PC asks for it, before an eject, and half a
/// second after the last block written, since most PCs never ask. The PC's request is answered at the next Poll, so what the
/// program stores in between is there when the PC hears so; <see cref="FlushFailed"/> tells it otherwise. Other devices need
/// nothing done.
/// </para>
/// <para>
/// A <c>ref struct</c> over the program's buffer of 512 bytes, no heap. How fast it is depends on how often it is polled:
/// each block takes one call.
/// </para>
/// </remarks>
public ref struct UsbDrive<TDevice> where TDevice : struct, IBlockDevice
{
    private const int FlushAfter = 500;            // milliseconds without a block written

    private readonly Span<byte> _sector;
    private TDevice _device;
    private UsbDiskRequest _waiting;               // a Flush or an Eject the program has been told of
    private bool _failed;
    private bool _written;                         // blocks were written and no Flush said yet
    private int _last;                             // when the last one was: Environment.TickCount

    /// <summary>
    /// A drive over <paramref name="device"/>, which is open (a copy is kept), with <paramref name="sector"/>, 512 bytes, as
    /// its buffer. The PC sees nothing of it before <see cref="Open"/>.
    /// </summary>
    public UsbDrive(TDevice device, Span<byte> sector)
    {
        _device = device;
        _sector = sector;
        _waiting = UsbDiskRequest.None;
        _failed = false;
        _written = false;
        _last = 0;
    }

    /// <summary>
    /// Shows the PC the device as a drive, which it may write to when <paramref name="writable"/>. False when the device has
    /// no blocks (it is not open, or its memory does not hold them) or the buffer is not 512 bytes.
    /// </summary>
    public bool Open(bool writable)
    {
        var blocks = _device.BlockCount;
        if (_sector.Length != UsbDisk.BlockSize || blocks == 0 || blocks > int.MaxValue)
        {
            return false;
        }

        _waiting = UsbDiskRequest.None;
        _failed = false;
        _written = false;
        UsbDisk.Open(blocks, writable);
        return true;
    }

    /// <summary>
    /// Takes the drive's disk out: the PC sees an empty drive. Eject it on the PC first when it was writable, or what the PC
    /// had not written yet is lost.
    /// </summary>
    public void Close()
    {
        _waiting = UsbDiskRequest.None;
        UsbDisk.Close();
    }

    /// <summary>The PC's last request to store everything did not work: called after a <see cref="UsbDriveEvent.Flush"/>, before the next <see cref="Poll"/>.</summary>
    public void FlushFailed() => _failed = true;

    /// <summary>
    /// Does what the PC waits for, one block at most, and says what it was. It waits for nothing but the device.
    /// </summary>
    public UsbDriveEvent Poll()
    {
        if (_waiting != UsbDiskRequest.None)
        {
            var ejected = _waiting == UsbDiskRequest.Eject && !_failed;
            _waiting = UsbDiskRequest.None;
            UsbDisk.Complete(!_failed);
            _failed = false;
            if (ejected)
            {
                UsbDisk.Close();                   // also when the PC was reset meanwhile, and has the disk still
                return UsbDriveEvent.Ejected;
            }
        }

        switch (UsbDisk.NextRequest(out var block))
        {
            case UsbDiskRequest.Read:
                if (_device.ReadBlock(block, _sector))
                {
                    UsbDisk.GiveBlock(_sector);
                }
                else
                {
                    UsbDisk.Complete(false);
                }

                return UsbDriveEvent.Read;

            case UsbDiskRequest.Write:
                if (UsbDisk.TakeBlock(_sector))
                {
                    var stored = _device.WriteBlock(block, _sector);
                    _written = true;
                    _last = Environment.TickCount;
                    UsbDisk.Complete(stored);
                    return UsbDriveEvent.Written;
                }

                return UsbDriveEvent.None;

            case UsbDiskRequest.Flush:
                _waiting = UsbDiskRequest.Flush;
                break;

            case UsbDiskRequest.Eject:
                _waiting = UsbDiskRequest.Eject;
                break;

            default:
                if (!_written || Environment.TickCount - _last < FlushAfter)
                {
                    return UsbDriveEvent.None;
                }

                break;
        }

        _written = false;
        _failed = false;
        return UsbDriveEvent.Flush;
    }
}

/// <summary>What <see cref="UsbDrive{TDevice}.Poll"/> did or found.</summary>
public enum UsbDriveEvent
{
    /// <summary>Nothing: the PC wants nothing now.</summary>
    None = 0,

    /// <summary>The PC read a block.</summary>
    Read = 1,

    /// <summary>The PC wrote a block.</summary>
    Written = 2,

    /// <summary>What the device holds back is to be stored now (<c>blocks.Flush()</c>), when it is one that does.</summary>
    Flush = 3,

    /// <summary>The PC ejected the drive: the device is the program's until the next <see cref="UsbDrive{TDevice}.Open"/>.</summary>
    Ejected = 4,
}
