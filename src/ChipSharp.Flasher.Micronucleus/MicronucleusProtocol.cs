using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.Micronucleus;

/// <summary>
/// What a micronucleus bootloader says of itself: its firmware's version (from its device descriptor's bcdDevice) and
/// its info reply (vendor request 0), read as micronucleus's host library reads them
/// (https://github.com/micronucleus/micronucleus, commandline/library/micronucleus_lib.c, micronucleus_connect; MIT
/// licence, the file's header). The reply's bytes, as the bootloader's firmware fills them (firmware/main.c,
/// configurationReply; GPL, used for the facts only): 0 and 1 the room for the program (high byte first), 2 the page
/// size, 3 the time a page write takes in milliseconds (bit 7 set: a page erase takes a quarter of it), 4 and 5 the chip's
/// signature bytes 1 and 2; firmware 2.5 and later add 6 (its entry and exit modes) and 7 (an application version).
/// </summary>
/// <param name="Major">The firmware's major version, which is its protocol's: 2 for firmware 2.x.</param>
/// <param name="Minor">The firmware's minor version (6 for 2.6).</param>
/// <param name="FlashSize">
/// The room for the program, in bytes: the flash below the bootloader less the bytes the bootloader keeps at its end
/// (the "postscript": the program's reset vector, 4 bytes, and with OSCCAL_SAVE_CALIB the oscillator's calibration, 2
/// more; firmware/main.c, PROGMEM_SIZE). 6650 on a Digispark with micronucleus 2.6 (firmware/configuration/t85_default:
/// BOOTLOADER_ADDRESS 0x1A00, OSCCAL_SAVE_CALIB 1).
/// </param>
/// <param name="PageSize">The flash's page in bytes, what one write takes (64 on the ATtiny85).</param>
/// <param name="WriteSleep">
/// How long the host waits after each page, in milliseconds: the reply's time plus 2, as the library does unless its
/// "fast mode" is on ("firmware v2 reports more aggressive write times"). The chip stops while it writes a page, and
/// answers nothing on the USB.
/// </param>
/// <param name="EraseSleep">How long the host waits after the erase, in milliseconds: <see cref="WriteSleep"/> for each page (a quarter of that with bit 7).</param>
/// <param name="Signature1">The chip's signature byte 1 (0x93 on the ATtiny85; 0 from firmware 1.x).</param>
/// <param name="Signature2">The chip's signature byte 2 (0x0B on the ATtiny85).</param>
internal sealed record MicronucleusInfo(int Major, int Minor, int FlashSize, int PageSize, int WriteSleep, int EraseSleep,
    byte Signature1, byte Signature2)
{
    /// <summary>The bytes before the bootloader that hold the program's reset vector (its "tiny vector table"), at its end.</summary>
    public const int TinyTableSize = 4;

    /// <summary>The pages below the bootloader: the room for the program, in whole pages (the library's "pages").</summary>
    public int Pages => (FlashSize + PageSize - 1) / PageSize;

    /// <summary>Where the bootloader starts, in bytes: the end of the last page below it (the library's "bootloader_start").</summary>
    public int BootloaderStart => Pages * PageSize;

    /// <summary>
    /// The most bytes a program may have: <see cref="FlashSize"/>, which the micronucleus tool checks a file against
    /// (commandline/micronucleus.c: "Program file is ... bytes too big for the bootloader"), and never into the tiny table.
    /// </summary>
    public int Room => Math.Min(FlashSize, BootloaderStart - TinyTableSize);

    /// <summary>"2.6".</summary>
    public string Version => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}");

    /// <summary>
    /// True when ChipSharp can write through it: pages of a power of two bytes, 4 at least (a write request carries 4
    /// bytes), room for the jump at address 0 and the tiny table apart, and a bootloader within the 64 KB a request's
    /// address reaches.
    /// </summary>
    public bool IsUsable => PageSize >= 4 && (PageSize & (PageSize - 1)) == 0 && FlashSize > 0
        && BootloaderStart >= 2 * TinyTableSize && BootloaderStart <= 65536;

    /// <summary>The info reply <paramref name="reply"/> (6 or 8 bytes) of a bootloader of version <paramref name="major"/>.<paramref name="minor"/>.</summary>
    public static MicronucleusInfo Parse(int major, int minor, ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 6)
        {
            throw new ArgumentException("A micronucleus info reply has 6 bytes at least.", nameof(reply));
        }

        var flashSize = reply[0] << 8 | reply[1];
        var pageSize = reply[2];
        var writeSleep = (reply[3] & 127) + 2;
        var pages = pageSize == 0 ? 0 : (flashSize + pageSize - 1) / pageSize;
        var eraseSleep = (reply[3] & 128) != 0 ? writeSleep * pages / 4 : writeSleep * pages;
        return new MicronucleusInfo(major, minor, flashSize, pageSize, writeSleep, eraseSleep, reply[4], reply[5]);
    }
}

/// <summary>
/// The requests of micronucleus's protocol 2 (firmware 2.x), every one a vendor control request to the device on
/// endpoint 0 (the bootloader has no other endpoint), as micronucleus's host library sends them
/// (commandline/library/micronucleus_lib.c and micronucleus_lib.h; MIT licence, the files' headers):
/// <list type="bullet">
/// <item>0, IN, 8 bytes asked: the info reply (<see cref="MicronucleusInfo"/>).</item>
/// <item>2, OUT, no data: erase the flash below the bootloader. The chip stops while it erases, page after page.</item>
/// <item>1, OUT, no data, wValue the page's length and wIndex its address: the page the next words go to. The first page
/// after an erase goes to address 0 whatever the address says ("Address zero always has to be written first to ensure
/// reset vector patching": firmware/main.c, the facts only).</item>
/// <item>3, OUT, no data, wValue and wIndex two words (each byte pair low byte first): the page's next 4 bytes. When the
/// page is full the bootloader writes it.</item>
/// <item>4, OUT, no data: leave the bootloader and start the program.</item>
/// </list>
/// The version comes from the standard GET_DESCRIPTOR request for the device descriptor (USB 2.0, 9.4.3 and Table 9-8:
/// bcdDevice is its bytes 12 and 13), which the bootloader fills with its minor version, then its major one
/// (firmware/usbconfig.h, USB_CFG_DEVICE_VERSION); the library reads the major one from bcdDevice's high byte.
/// </summary>
internal static class MicronucleusProtocol
{
    /// <summary>Each request's timeout in milliseconds: the library's MICRONUCLEUS_USB_TIMEOUT (10240).</summary>
    public const int TransferTimeout = 10240;

    /// <summary>The vendor requests (bRequest).</summary>
    public const byte InfoRequest = 0, PageRequest = 1, EraseRequest = 2, WordsRequest = 3, RunRequest = 4;

    /// <summary>The device descriptor's length (USB 2.0, Table 9-8).</summary>
    public const int DescriptorLength = 18;

    /// <summary>GET_DESCRIPTOR (6) for the device descriptor (type 1, in wValue's high byte, index 0).</summary>
    public static readonly UsbRequest DeviceDescriptor = UsbRequest.StandardIn(6, 0x0100);

    /// <summary>The firmware's version, from the device descriptor's bcdDevice: (2, 6) for micronucleus 2.6.</summary>
    /// <exception cref="UsbException">The request failed, or the descriptor came too short to hold bcdDevice.</exception>
    public static (int Major, int Minor) Version(IUsbLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        Span<byte> descriptor = stackalloc byte[DescriptorLength];
        var count = link.ControlIn(DeviceDescriptor, descriptor, TransferTimeout);
        return count >= 14
            ? (descriptor[13], descriptor[12])
            : throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                $"its device descriptor came with {count} bytes, too few to say its version"));
    }

    /// <summary>The info reply of a bootloader of version <paramref name="major"/>.<paramref name="minor"/>.</summary>
    /// <exception cref="UsbException">
    /// The request failed, or fewer than 6 bytes came: the library has seen that on Windows, from a bootloader that no
    /// longer listens though it is still on the USB ("Please unplug and replug or reset the device").
    /// </exception>
    public static MicronucleusInfo Info(IUsbLink link, int major, int minor)
    {
        ArgumentNullException.ThrowIfNull(link);
        Span<byte> reply = stackalloc byte[8];
        var count = link.ControlIn(UsbRequest.VendorIn(InfoRequest), reply, TransferTimeout);
        return count >= 6
            ? MicronucleusInfo.Parse(major, minor, reply[..count])
            : throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                $"it answered the info request with {count} bytes, not 6 or 8, as one that no longer listens does"));
    }

    /// <summary>Erases the flash below the bootloader; the caller then waits <see cref="MicronucleusInfo.EraseSleep"/>.</summary>
    public static void Erase(IUsbLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        link.ControlOut(UsbRequest.VendorOut(EraseRequest), [], TransferTimeout);
    }

    /// <summary>
    /// Writes one page, <paramref name="page"/> (a whole page's bytes), at <paramref name="address"/>: its address and
    /// length, then its bytes 4 at a time; the caller then waits <see cref="MicronucleusInfo.WriteSleep"/>.
    /// </summary>
    public static void WritePage(IUsbLink link, int address, ReadOnlySpan<byte> page)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentOutOfRangeException.ThrowIfNotEqual(page.Length % 4, 0, nameof(page));
        link.ControlOut(UsbRequest.VendorOut(PageRequest, checked((ushort)page.Length), checked((ushort)address)), [],
            TransferTimeout);
        for (var at = 0; at < page.Length; at += 4)
        {
            link.ControlOut(UsbRequest.VendorOut(WordsRequest, BinaryPrimitives.ReadUInt16LittleEndian(page[at..]),
                BinaryPrimitives.ReadUInt16LittleEndian(page[(at + 2)..])), [], TransferTimeout);
        }
    }

    /// <summary>Leaves the bootloader: it starts the program.</summary>
    public static void Run(IUsbLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        link.ControlOut(UsbRequest.VendorOut(RunRequest), [], TransferTimeout);
    }
}
