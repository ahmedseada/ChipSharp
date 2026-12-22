using System.Globalization;
using System.Text;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.UsbAsp;

/// <summary>
/// A USBASP opened on the USB, and what ChipSharp asks of it: every request a vendor control request to the device on
/// endpoint 0 (it has no other endpoint), its bRequest the function, wValue and wIndex its four bytes of arguments (wValue's
/// low byte first), each answered within <see cref="TimeoutMilliseconds"/>. Written from the protocol's facts only, as
/// two GPL-2.0 sources give them (neither one's code, comments or structure is used):
/// <list type="bullet">
/// <item>Thomas Fischl's USBASP firmware, usbasp.2011-05-28 (version 1.4, https://www.fischl.de/usbasp/; GPL-2.0, its
/// Readme.txt): firmware/usbasp.h for the request numbers and the clock choices, firmware/main.c for each request's setup
/// fields and reply, firmware/isp.c for what the firmware does on the ISP lines, firmware/usbconfig.h for the device's
/// ids and names, Changelog.txt for the versions (software control of the ISP clock came with version 1.3,
/// 2009-02-28). usbasp.2007-10-23 (version 1.2) has the same requests but 10, and clocks at 375 kHz, 8 kHz with its
/// slow-clock jumper on (firmware/main.c, firmware/isp.c).</item>
/// <item>avrdude's client of it (https://github.com/avrdudes/avrdude, src/usbasp.c, src/usbasp.h and src/usbdevs.h;
/// GPL-2.0): which requests go to the computer (all but a write's), the lengths asked, the 5 s timeout, the names it
/// checks, the 100 ms it waits after the connect request, blocks of at most 200 bytes.</item>
/// </list>
/// The requests used here, by number:
/// <list type="bullet">
/// <item>1, connect: the firmware drives RESET low and SCK low, gives RESET a short positive pulse and leaves it low,
/// and starts its ISP clock at the speed chosen last with request 10 (8 kHz whatever was chosen while the board's
/// slow-clock jumper is on). No reply.</item>
/// <item>2, disconnect: the firmware lets go of RESET, SCK and MOSI (inputs, no pull-ups), so the chip runs. No reply.</item>
/// <item>3, transmit: the four bytes of one ISP instruction (wValue's low byte, its high byte, wIndex's low byte, its high
/// byte) go to the chip; the reply is the four bytes that came back.</item>
/// <item>4, read flash: wValue the byte address, wLength how many bytes; the reply is the flash's bytes from there.</item>
/// <item>5, enable programming: the firmware sends Programming Enable up to 32 times, with a positive pulse on RESET after
/// each that is not echoed, as the datasheets say; the one-byte reply is 0 when the chip answered, 1 when it did not.</item>
/// <item>6, write flash: wValue the byte address, wIndex's low byte the page size's low 8 bits, its high byte the block's
/// flags in bits 0 to 3 (1: the first block of a write, 2: the last) and the page size's bits 8 to 11 in bits 4 to 7; the
/// data, wLength bytes, follows from the computer. The firmware loads each byte into the chip's page buffer (Load
/// Program Memory Page, low byte or high byte by the address's lowest bit), counts a page from the first block on, and
/// at each page's end, or the last block's end, writes the page (Write Program Memory Page) and waits for it, reading the
/// page's last byte back until it is no longer FF (4.8 ms when that byte is FF itself). So a page written whole, in one
/// request flagged first and last, is written and done when the request ends.</item>
/// <item>10, choose the ISP clock (wValue's low byte, <see cref="SlowClock"/>): taken at the next connect; the one-byte
/// reply is 0. Firmware older than version 1.3 does not know it and answers with no byte, as the firmware answers every
/// request it does not know.</item>
/// </list>
/// A USBASP is USB 16c0:05dc, V-USB's shared ids (firmware/usbconfig.h: obdev's free shared vendor and product ids;
/// avrdude's usbdevs.h), which other hobby devices share: a USBASP is told by its manufacturer and product names,
/// "www.fischl.de" and "USBasp", as avrdude tells it. The names are its string descriptors, read with the standard
/// GET_DESCRIPTOR request (USB 2.0, 9.4.3): the device descriptor for their indexes (iManufacturer, byte 14; iProduct,
/// byte 15; Table 9-8), string descriptor 0 for the language (its first LANGID, 9.6.7), then each string, in UTF-16LE
/// after its two header bytes (Table 9-16).
/// </summary>
internal sealed class UsbAspDevice(IUsbLink link)
{
    /// <summary>Each request's timeout in milliseconds, avrdude's (5000).</summary>
    public const int TimeoutMilliseconds = 5000;

    /// <summary>The requests (bRequest).</summary>
    public const byte ConnectRequest = 1, DisconnectRequest = 2, TransmitRequest = 3, ReadFlashRequest = 4,
        EnableRequest = 5, WriteFlashRequest = 6, ClockRequest = 10;

    /// <summary>
    /// The ISP clock chosen: 93.75 kHz (clock choice 8; the firmware's hardware SPI at its 12 MHz / 128), which avrdude's
    /// <c>-B 10</c> chooses. A chip takes an ISP clock high and low for more than 2 of its own cycles each (Atmel-2586Q
    /// 20.5, DS40002061B 28.8): below 250 kHz at the 1 MHz a new chip runs at (its CKDIV8 fuse programmed). Without a
    /// choice the firmware clocks at 375 kHz, too fast for it.
    /// </summary>
    public const byte SlowClock = 8;

    /// <summary>The flags of a write's blocks.</summary>
    public const int FirstBlock = 1, LastBlock = 2;

    /// <summary>The most bytes one read or write request carries (avrdude's blocks: 200).</summary>
    public const int BlockBytes = 200;

    /// <summary>The names a USBASP gives (firmware/usbconfig.h; avrdude's usbasp.c checks the same).</summary>
    public const string ManufacturerName = "www.fischl.de", ProductName = "USBasp";

    /// <summary>The standard GET_DESCRIPTOR request, and the descriptor types it asks for (USB 2.0, Table 9-4 and 9-5).</summary>
    private const byte GetDescriptor = 6, DeviceType = 1, StringType = 3;

    /// <summary>US English, the language a device's strings are asked in when it lists none (USB LANGID 0409).</summary>
    private const ushort English = 0x0409;

    /// <summary>The opened device.</summary>
    public IUsbLink Link { get; } = link;

    /// <summary>
    /// The names the device gives: its manufacturer and its product (null for a name it does not give), from its string
    /// descriptors.
    /// </summary>
    /// <exception cref="UsbException">A request failed, or the device descriptor came too short to hold the names' indexes.</exception>
    public (string? Manufacturer, string? Product) Names()
    {
        Span<byte> device = stackalloc byte[18];
        var count = Link.ControlIn(UsbRequest.StandardIn(GetDescriptor, DeviceType << 8), device, TimeoutMilliseconds);
        if (count < 16)
        {
            throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                $"its device descriptor came with {count} bytes, too few to hold its names"));
        }

        int manufacturer = device[14], product = device[15];
        if (manufacturer == 0 && product == 0)
        {
            return (null, null);
        }

        Span<byte> text = stackalloc byte[255];
        count = Link.ControlIn(UsbRequest.StandardIn(GetDescriptor, StringType << 8), text, TimeoutMilliseconds);
        var language = count >= 4 && text[1] == StringType ? (ushort)(text[2] | text[3] << 8) : English;
        return (Text(manufacturer, language), Text(product, language));
    }

    /// <summary>
    /// Chooses the ISP clock the next <see cref="Connect"/> starts (<paramref name="choice"/>, as <see cref="SlowClock"/>);
    /// false when the firmware does not know the request (older than version 1.3): it then clocks at its own speed.
    /// </summary>
    public bool Clock(byte choice)
    {
        Span<byte> reply = stackalloc byte[4];
        var count = Link.ControlIn(UsbRequest.VendorIn(ClockRequest, choice), reply, TimeoutMilliseconds);
        return count == 1 && reply[0] == 0;
    }

    /// <summary>Holds the chip in reset, its ISP lines driven, the clock chosen last running (request 1).</summary>
    public void Connect() => Empty(ConnectRequest);

    /// <summary>Lets go of the chip's ISP lines and its RESET: it runs (request 2).</summary>
    public void Disconnect() => Empty(DisconnectRequest);

    /// <summary>
    /// Has the firmware put the chip into programming mode (request 5); false when the chip did not answer.
    /// </summary>
    /// <exception cref="UsbAspException">The firmware does not know the request.</exception>
    public bool EnterProgramming()
    {
        Span<byte> reply = stackalloc byte[4];
        var count = Link.ControlIn(UsbRequest.VendorIn(EnableRequest), reply, TimeoutMilliseconds);
        return count >= 1
            ? reply[0] == 0
            : throw new UsbAspException("it answers the request that starts programming with nothing", missingRequest: true);
    }

    /// <summary>Sends one ISP instruction (four bytes) to the chip; returns the four bytes that came back (request 3).</summary>
    /// <exception cref="UsbAspException">Not four bytes came back.</exception>
    public byte[] Send(ReadOnlySpan<byte> instruction)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(instruction.Length, 4, nameof(instruction));
        var reply = new byte[4];
        var count = Link.ControlIn(UsbRequest.VendorIn(TransmitRequest, (ushort)(instruction[0] | instruction[1] << 8),
            (ushort)(instruction[2] | instruction[3] << 8)), reply, TimeoutMilliseconds);
        return count == 4 ? reply
            : count == 0 ? throw new UsbAspException("it answers an ISP instruction with nothing", missingRequest: true)
            : throw new UsbAspException(string.Create(CultureInfo.InvariantCulture,
                $"it answered an ISP instruction with {count} bytes, not 4"));
    }

    /// <summary>Reads the flash from the byte address <paramref name="address"/> into <paramref name="data"/> (request 4).</summary>
    /// <exception cref="UsbAspException">Fewer bytes came than were asked for.</exception>
    public void ReadFlash(int address, Span<byte> data)
    {
        for (var at = 0; at < data.Length; at += BlockBytes)
        {
            var block = data.Slice(at, Math.Min(BlockBytes, data.Length - at));
            var count = Link.ControlIn(UsbRequest.VendorIn(ReadFlashRequest, Address(address + at)), block, TimeoutMilliseconds);
            if (count == 0)
            {
                throw new UsbAspException("it answers a read of the flash with nothing", missingRequest: true);
            }

            if (count != block.Length)
            {
                throw new UsbAspException(string.Create(CultureInfo.InvariantCulture,
                    $"it answered a read of {block.Length} bytes of the flash at byte {address + at} with {count}"));
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="page"/>, one whole page of the chip's flash, at the byte address <paramref name="address"/>
    /// (a page's start; request 6, in blocks of at most <see cref="BlockBytes"/>, the first flagged first and the last
    /// flagged last). The firmware has written the page, and waited for it, when this returns.
    /// </summary>
    public void WritePage(int address, ReadOnlySpan<byte> page)
    {
        ArgumentOutOfRangeException.ThrowIfZero(page.Length, nameof(page));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(page.Length, 4095, nameof(page));
        for (var at = 0; at < page.Length; at += BlockBytes)
        {
            var block = page.Slice(at, Math.Min(BlockBytes, page.Length - at));
            var flags = (at == 0 ? FirstBlock : 0) | (at + block.Length == page.Length ? LastBlock : 0);
            var index = (ushort)((page.Length & 0xFF) | (flags | (page.Length >> 4 & 0xF0)) << 8);
            Link.ControlOut(UsbRequest.VendorOut(WriteFlashRequest, Address(address + at), index), block, TimeoutMilliseconds);
        }
    }

    /// <summary>A request with no arguments whose reply, if any, does not matter (connect, disconnect).</summary>
    private void Empty(byte request)
    {
        Span<byte> reply = stackalloc byte[4];
        Link.ControlIn(UsbRequest.VendorIn(request), reply, TimeoutMilliseconds);
    }

    /// <summary>The string descriptor <paramref name="index"/> in <paramref name="language"/>; null for index 0 (none).</summary>
    private string? Text(int index, ushort language)
    {
        if (index == 0)
        {
            return null;
        }

        Span<byte> text = stackalloc byte[255];
        var count = Link.ControlIn(UsbRequest.StandardIn(GetDescriptor, (ushort)(StringType << 8 | index), language), text,
            TimeoutMilliseconds);
        if (count < 2 || text[1] != StringType)
        {
            return null;
        }

        var length = Math.Min(count, (int)text[0]) & ~1;
        return length > 2 ? Encoding.Unicode.GetString(text[2..length]) : "";
    }

    /// <summary>A byte address as a request's wValue: below 64 KB (the chips here have 32 KB at most).</summary>
    private static ushort Address(int address) => checked((ushort)address);
}

/// <summary>A USBASP answer ChipSharp does not expect: too few bytes, or none to a request its firmware does not know.</summary>
/// <param name="message">What it answered, and to what.</param>
/// <param name="missingRequest">True when it answered with nothing, as its firmware answers a request it does not know.</param>
internal sealed class UsbAspException(string message, bool missingRequest = false) : IOException(message)
{
    /// <summary>True when the firmware does not know the request (too old for this flasher).</summary>
    public bool MissingRequest { get; } = missingRequest;
}
