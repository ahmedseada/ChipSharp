using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An NXP PN532 NFC reader on an I2C bus, at address 0x24, its only one: the id of a card or tag of ISO/IEC 14443 A held to
/// it, the pages of a MIFARE Ultralight or NTAG tag, and the NDEF message (a link, a text) such a tag carries for phones.
/// <see cref="Pn532Spi"/> is the same on an SPI bus. Make one, <see cref="Open"/> it, then look for cards:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var reader = new Pn532(bus: 0);                  // the module's two switches at I2C: the first on, the second off
/// Bytes16 uid = default;                           // 4, 7 or 10 bytes come
/// if (reader.Open() &amp;&amp; reader.ReadUid(uid, out var length))
///     Console.WriteLine($"{uid[0]:X2}{uid[1]:X2}{uid[2]:X2}{uid[3]:X2} ({length} bytes)");
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A card's id is no secret and no proof: any reader within reach can take it, and cards that give an id of one's
/// choosing are sold cheaply. So an id must never be the only thing that opens a door, starts a machine or spends
/// money. Phones and passports give another id each time.
/// </para>
/// <para>
/// What it does, as NXP's "PN532 User Manual" (UM0701-02, Rev. 02, 2007-11-05) has it. A message is a frame: 0x00 0x00
/// 0xFF, a length and its complement, 0xD4 (0xD5 back), a command (one more back), its bytes, a checksum that makes
/// them add up to 0, and 0x00 (section 6.2.1.1). The PN532 says that it took one with a frame of its own, 00 00 FF 00
/// FF 00 (6.2.1.3), and answers once it is done; over I2C each read begins with a byte whose bit 0 says whether there
/// is anything to read, and what a read leaves of a frame is lost (6.2.4), so the driver asks for the whole frame each
/// time. A frame with another start, length, complement, checksum, sender or command is dropped. <see cref="Open"/>
/// wakes the chip, which starts asleep and holds the clock for up to 2 ms while it wakes (the application note
/// AN10609_3, 2.5.2: so a first transfer may fail), gives it the command that takes it out of that mode
/// (SAMConfiguration, 0x14, normal), checks that it is a PN532 (GetFirmwareVersion, 0x02: 0x32), tells it to look for a
/// card three times and no more (RFConfiguration, 0x32, item 5; without that it would look for ever), and turns off
/// that it may answer as a card itself and that it starts the protocol of bank cards by itself (SetParameters, 0x12).
/// </para>
/// <para>
/// <see cref="ReadUid"/> lets the chip find and select a card (InListPassiveTarget, 0x4A) and checks the length of the
/// id it gives, 4, 7 or 10 bytes, against what came and against the span. <see cref="Read"/> sends the tag READ
/// (InDataExchange, 0x40, with 0x30 and the page), which gives 16 bytes, four pages from that one on; the chip checks
/// the tag's CRC. When a tag refuses a page it stops answering: select it again with <see cref="ReadUid"/>.
/// </para>
/// <para>
/// <see cref="ReadNdef"/> reads page 3, the capability container (0xE1, the version 1, how many bytes there are in
/// eights, and whether they may be read: NXP's NTAG213/215/216 data sheet, Rev. 3.2, 8.5.4), then goes through the
/// blocks from page 4 on, each a type, a length of one byte or three, and its bytes, to the NDEF message (type 0x03) or
/// the end (0xFE), as TI's SLOA227B, 5.2.1, describes the NFC Forum's Type 2 tag. A tag holds what anybody wrote: every
/// length in it is checked against the tag's size and the program's span, and the message is not to be trusted.
/// <see cref="Ndef"/> takes it apart.
/// </para>
/// <para>
/// A struct of 4 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates and
/// nothing stops the program: before <see cref="Open"/> (or after one that said false) the reads say false. Every wait
/// ends: <see cref="Open"/> after 0.4 s at most, <see cref="ReadUid"/> after some 30 ms without a card and 0.2 s at
/// most, <see cref="Read"/> after 0.1 s; so an interrupt handler cannot call them. An answer that comes too late is
/// called off (6.2.2.1 d).
/// </para>
/// <para>
/// Left out, on purpose: writing to tags, the keys of MIFARE Classic cards (their blocks cannot be read here; the
/// <see cref="Rc522"/> takes a key you know), and answering as a card. Also the IRQ pin and the chip's serial port. The
/// logic is <see cref="Pn532Core{TLink}"/>, which runs on .NET too.
/// </para>
/// </remarks>
public struct Pn532
{
    /// <summary>The PN532's address, which it cannot change (its manual writes it as 0x48, with the read bit).</summary>
    public const int Address = 0x24;

    private Pn532Core<Pn532I2cLink> _core;

    /// <summary>
    /// The PN532 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up (400 kHz at most): nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Pn532(int bus) => _core = new Pn532Core<Pn532I2cLink>(new Pn532I2cLink(bus));

    /// <summary>
    /// Wakes the chip and sets it up to read cards. True when a PN532 answered; false when none did, and then the reads say
    /// false. It waits 0.4 s at most.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>The version of the chip's own program, as <see cref="Open"/> read it: 16 for 1.6; 0 before.</summary>
    public readonly int Firmware => _core.Firmware;

    /// <summary>
    /// Looks for a card and puts its id into <paramref name="uid"/>: <paramref name="length"/> is 4, 7 or 10. True
    /// then, and the card is selected for <see cref="Read"/> and <see cref="ReadNdef"/>. False, and 0, when none is
    /// there, two are, the answer is not whole or the id is longer than the span. Hold one card at a time to it.
    /// </summary>
    public bool ReadUid(Span<byte> uid, out int length) => _core.ReadUid(uid, out length);

    /// <summary>
    /// The SAK of the card <see cref="ReadUid"/> found last, which says its kind: 0 a MIFARE Ultralight or NTAG, 8 a
    /// MIFARE Classic 1K, 24 a 4K, 32 one that speaks the bank cards' protocol (ISO/IEC 14443-4).
    /// </summary>
    public readonly int Sak => _core.Sak;

    /// <summary>
    /// Reads pages <paramref name="page"/> to page + 3 of the selected MIFARE Ultralight or NTAG tag into the first 16
    /// bytes of
    /// <paramref name="data"/>. True when they came; false for a page that is not there or is locked, another kind of card, a span
    /// shorter than 16 or no selected card. After a false, select the card again.
    /// </summary>
    public bool Read(int page, Span<byte> data) => _core.Read(page, data);

    /// <summary>
    /// Reads the NDEF message of the selected tag into <paramref name="message"/>: <paramref name="length"/> is how
    /// long it is. True when it came whole (a length of 0 is an empty one); false when the tag has none, cannot be read
    /// or its lengths do not fit it, and when the message is longer than the span: then <paramref name="length"/> says
    /// how much it needs. It takes some 10 ms for each 16 bytes.
    /// </summary>
    public bool ReadNdef(Span<byte> message, out int length) => _core.ReadNdef(message, out length);

    /// <summary>Lets the card go and turns the reader's field off, until the next <see cref="ReadUid"/>. True when the chip took it.</summary>
    public bool Release() => _core.Release();
}

/// <summary>
/// An NXP PN532 NFC reader on an SPI bus (<see cref="Pn532"/> has it on I2C, and says what it does and what it must not be
/// used for): <see cref="Spi.Open"/> the bus in mode 0 at 5 MHz at most, make one with the module's SS pin,
/// <see cref="Open"/> it.
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
/// var reader = new Pn532Spi(bus: 0, cs: 17);       // the module's two switches at SPI: the first off, the second on
/// </code>
/// </summary>
/// <remarks>
/// The PN532 takes its bytes least significant bit first (the user manual, 6.1.1.1), which no SPI controller here does by
/// itself, so each is turned round in the program. A transfer's first byte says what it is: 1 a frame to the chip, 2
/// its status, 3 a frame from it (6.2.5). A low SS wakes the chip. A struct of 5 bytes, no heap.
/// </remarks>
public struct Pn532Spi
{
    private Pn532Core<Pn532SpiLink> _core;

    /// <summary>
    /// The PN532 on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its SS on
    /// <paramref name="cs"/> (made an output, high). Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Pn532Spi(int bus, int cs) => _core = new Pn532Core<Pn532SpiLink>(new Pn532SpiLink(bus, cs));

    /// <inheritdoc cref="Pn532.Open"/>
    public bool Open() => _core.Open();

    /// <inheritdoc cref="Pn532.Firmware"/>
    public readonly int Firmware => _core.Firmware;

    /// <inheritdoc cref="Pn532.ReadUid"/>
    public bool ReadUid(Span<byte> uid, out int length) => _core.ReadUid(uid, out length);

    /// <inheritdoc cref="Pn532.Sak"/>
    public readonly int Sak => _core.Sak;

    /// <inheritdoc cref="Pn532.Read"/>
    public bool Read(int page, Span<byte> data) => _core.Read(page, data);

    /// <inheritdoc cref="Pn532.ReadNdef"/>
    public bool ReadNdef(Span<byte> message, out int length) => _core.ReadNdef(message, out length);

    /// <inheritdoc cref="Pn532.Release"/>
    public bool Release() => _core.Release();
}

/// <summary>
/// How a <see cref="Pn532Core{TLink}"/> reaches its chip: whole frames each way. <see cref="Pn532I2cLink"/> and
/// <see cref="Pn532SpiLink"/> are the real ones; a test on .NET gives the core a fake chip instead.
/// </summary>
public interface IPn532Link
{
    /// <summary>Does what wakes the chip, and waits until it is awake.</summary>
    void Wake();

    /// <summary>Sends <paramref name="frame"/> whole. True when the chip took it, as far as the bus can say.</summary>
    bool Send(ReadOnlySpan<byte> frame);

    /// <summary>
    /// Takes the chip's frame, as many bytes of it as <paramref name="frame"/> holds, if it has one now. False when it
    /// has none yet or does not answer.
    /// </summary>
    bool Receive(Span<byte> frame);

    /// <summary>Waits at least <paramref name="milliseconds"/>.</summary>
    void Wait(int milliseconds);
}

/// <summary>A PN532 on an I2C bus of the board (<see cref="IPn532Link"/>): a readonly struct of 1 byte over <see cref="I2c"/>.</summary>
public readonly struct Pn532I2cLink : IPn532Link
{
    private readonly byte _bus;

    /// <summary>The PN532 on <paramref name="bus"/>, which <see cref="I2c.Open"/> has set up.</summary>
    public Pn532I2cLink(int bus) => _bus = (byte)bus;

    /// <summary>Addresses the chip, which wakes it, and waits out its 2 ms: it holds the clock meanwhile, and the transfer may fail.</summary>
    public void Wake()
    {
        Span<byte> status = stackalloc byte[1];
        I2c.Read(_bus, Pn532.Address, status);
        Wait(5);
    }

    /// <summary>Sends <paramref name="frame"/> to the chip's address.</summary>
    public bool Send(ReadOnlySpan<byte> frame) => I2c.Write(_bus, Pn532.Address, frame);

    /// <summary>
    /// Reads the status byte, which every read begins with, and the frame after it, in one transfer: a stop in between
    /// would lose the frame (the user manual, 6.2.4). Bit 0 says whether there was one.
    /// </summary>
    public bool Receive(Span<byte> frame)
    {
        Span<byte> bytes = stackalloc byte[Pn532Core<Pn532I2cLink>.LongestFrame + 1];
        if (frame.Length >= bytes.Length || !I2c.Read(_bus, Pn532.Address, bytes[..(frame.Length + 1)]) || (bytes[0] & 1) == 0)
        {
            return false;
        }

        bytes[1..(frame.Length + 1)].CopyTo(frame);
        return true;
    }

    /// <summary>Waits at least <paramref name="milliseconds"/> (<see cref="Timing.DelayMilliseconds"/>).</summary>
    public void Wait(int milliseconds) => Timing.DelayMilliseconds(milliseconds);
}

/// <summary>A PN532 on an SPI bus of the board (<see cref="IPn532Link"/>): a readonly struct of 2 bytes over <see cref="Spi"/> and <see cref="Pin"/>.</summary>
public readonly struct Pn532SpiLink : IPn532Link
{
    // a transfer's first byte (the user manual, 6.2.5)
    private const int DataWriting = 1;
    private const int StatusReading = 2;
    private const int DataReading = 3;

    private readonly byte _bus;
    private readonly byte _select;              // the SS pin + 1; 0 (made with default): no chip

    /// <summary>The PN532 on <paramref name="bus"/>, its SS on <paramref name="cs"/>, which becomes an output, high.</summary>
    public Pn532SpiLink(int bus, int cs)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        if (_select != 0)
        {
            Pin.Write(cs, true);
            Pin.Output(cs);
        }
    }

    /// <summary>Holds SS low for 5 ms, which wakes the chip.</summary>
    public void Wake()
    {
        if (_select != 0)
        {
            Pin.Write(_select - 1, false);
            Wait(5);
            Pin.Write(_select - 1, true);
        }
    }

    /// <summary>Sends <paramref name="frame"/>. True when there is a chip select: SPI cannot say whether a chip took it.</summary>
    public bool Send(ReadOnlySpan<byte> frame)
    {
        if (_select == 0)
        {
            return false;
        }

        Pin.Write(_select - 1, false);
        Spi.WriteByte(_bus, Reverse(DataWriting));
        for (var i = 0; i < frame.Length; i++)
        {
            Spi.WriteByte(_bus, Reverse(frame[i]));
        }

        Pin.Write(_select - 1, true);
        return true;
    }

    /// <summary>Reads the status, whose bit 0 says whether there is a frame, and then the frame.</summary>
    public bool Receive(Span<byte> frame)
    {
        Span<byte> status = stackalloc byte[1];
        return Take(StatusReading, status) && (status[0] & 1) != 0 && Take(DataReading, frame);
    }

    /// <summary>Waits at least <paramref name="milliseconds"/> (<see cref="Timing.DelayMilliseconds"/>).</summary>
    public void Wait(int milliseconds) => Timing.DelayMilliseconds(milliseconds);

    private bool Take(int what, Span<byte> bytes)
    {
        if (_select == 0)
        {
            return false;
        }

        Pin.Write(_select - 1, false);
        Spi.WriteByte(_bus, Reverse(what));
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Reverse(Spi.ReadByte(_bus));
        }

        Pin.Write(_select - 1, true);
        return true;
    }

    /// <summary>The byte's bits the other way round: the halves, the quarters of each, then their bits change places.</summary>
    private static byte Reverse(int value)
    {
        value = (value & 0x0F) << 4 | value >> 4 & 0x0F;
        value = (value & 0x33) << 2 | value >> 2 & 0x33;
        return (byte)((value & 0x55) << 1 | value >> 1 & 0x55);
    }
}

/// <summary>
/// The logic of <see cref="Pn532"/> and <see cref="Pn532Spi"/> over any <see cref="IPn532Link"/>: the chip's frames,
/// its commands, and a tag's pages and blocks. Its members do what <see cref="Pn532"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each link type as a template, with no heap and no boxing (<c>where TLink : struct</c>).
/// </remarks>
public struct Pn532Core<TLink> where TLink : struct, IPn532Link
{
    /// <summary>The longest frame the core reads: a tag's 16 bytes with their status and the frame around them.</summary>
    public const int LongestFrame = 26;

    // the commands (user manual, table 12)
    private const int GetFirmwareVersion = 0x02;
    private const int SetParameters = 0x12;
    private const int SamConfiguration = 0x14;
    private const int RfConfiguration = 0x32;
    private const int InDataExchange = 0x40;
    private const int InListPassiveTarget = 0x4A;
    private const int InRelease = 0x52;

    private const int ToChip = 0xD4;
    private const int FromChip = 0xD5;
    private const int Pn532Ic = 0x32;
    private const int AutomaticAtrRes = 0x04;   // SetParameters: what it has by itself, without the RATS and the emulation

    // a Type 2 tag
    private const int ReadPages = 0x30;
    private const int CapabilityPage = 3;
    private const int CapabilityMagic = 0xE1;
    private const int NullBlock = 0x00;
    private const int NdefBlock = 0x03;
    private const int LastBlock = 0xFE;
    private const int LongLength = 0xFF;

    private TLink _link;
    private byte _firmware;                     // the version's two numbers, 0x16 for 1.6; 0 until Open succeeded
    private byte _sak;
    private bool _selected;

    /// <summary>The logic over <paramref name="link"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Pn532Core(TLink link) => _link = link;

    /// <inheritdoc cref="Pn532.Firmware"/>
    public readonly int Firmware => (_firmware >> 4) * 10 + (_firmware & 15);

    /// <inheritdoc cref="Pn532.Sak"/>
    public readonly int Sak => _sak;

    /// <inheritdoc cref="Pn532.Open"/>
    public bool Open()
    {
        _firmware = 0;
        _selected = false;
        _link.Wake();
        CallOff();                              // whatever it still does for a program that ran before
        Span<byte> answer = stackalloc byte[4];
        var awake = false;
        for (var attempt = 0; attempt < 3 && !awake; attempt++)
        {
            awake = Command(answer, 20, SamConfiguration, 1) == 0;
        }

        // the version: the chip, two numbers, what it can do
        if (!awake || Command(answer, 20, GetFirmwareVersion) != 4 || answer[0] != Pn532Ic)
        {
            return false;
        }

        var firmware = (byte)(answer[1] << 4 | answer[2] & 15);
        if (Command(answer, 20, SetParameters, AutomaticAtrRes) != 0 || Command(answer, 20, RfConfiguration, 5, 0xFF, 1, 2) != 0)
        {
            return false;
        }

        _firmware = firmware;
        return true;
    }

    /// <inheritdoc cref="Pn532.ReadUid"/>
    public bool ReadUid(Span<byte> uid, out int length)
    {
        length = 0;
        _sak = 0;
        _selected = false;
        if (_firmware == 0)
        {
            return false;
        }

        // one card of type A: how many it found, the card's number, SENS_RES (two bytes), SEL_RES, the id's length, the id
        Span<byte> found = stackalloc byte[16];
        var count = Command(found, 200, InListPassiveTarget, 1, 0);
        if (count < 6 || found[0] != 1 || found[1] != 1)
        {
            return false;
        }

        int size = found[5];
        if (size is not (4 or 7 or 10) || size > count - 6 || size > uid.Length)
        {
            return false;
        }

        found.Slice(6, size).CopyTo(uid);
        length = size;
        _sak = found[4];
        _selected = true;
        return true;
    }

    /// <inheritdoc cref="Pn532.Read"/>
    public bool Read(int page, Span<byte> data)
    {
        if (!_selected || (uint)page > 255 || data.Length < 16)
        {
            return false;
        }

        // the status (0: it went well), then the 16 bytes
        Span<byte> answer = stackalloc byte[17];
        if (Command(answer, 100, InDataExchange, 1, ReadPages, (byte)page) != 17 || (answer[0] & 0x3F) != 0)
        {
            _selected = false;
            return false;
        }

        answer[1..].CopyTo(data);
        return true;
    }

    /// <inheritdoc cref="Pn532.ReadNdef"/>
    public bool ReadNdef(Span<byte> message, out int length)
    {
        length = 0;
        Span<byte> block = stackalloc byte[16];
        if (!Read(CapabilityPage, block) || block[0] != CapabilityMagic || block[1] >> 4 != 1 || block[3] >> 4 != 0)
        {
            return false;
        }

        // the bytes for data, from page 4 on; READ takes no page above 255
        var size = Math.Min(block[2] * 8, (256 - CapabilityPage - 1) * 4);
        var loaded = -1;                        // which 16 of them are in the block
        var at = 0;
        while (at < size)
        {
            if (!Take(at++, size, block, ref loaded, out var type) || type == LastBlock)
            {
                return false;
            }

            if (type == NullBlock)
            {
                continue;
            }

            // its length: one byte, or 0xFF and two, the high one first
            if (!Take(at++, size, block, ref loaded, out var count))
            {
                return false;
            }

            if (count == LongLength)
            {
                if (!Take(at, size, block, ref loaded, out var high) || !Take(at + 1, size, block, ref loaded, out var low))
                {
                    return false;
                }

                count = high << 8 | low;
                at += 2;
            }

            if (count > size - at)
            {
                return false;                   // more than the tag holds
            }

            if (type != NdefBlock)
            {
                at += count;
                continue;
            }

            length = count;
            if (count > message.Length)
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                if (!Take(at + i, size, block, ref loaded, out var value))
                {
                    length = 0;
                    return false;
                }

                message[i] = (byte)value;
            }

            return true;
        }

        return false;
    }

    /// <inheritdoc cref="Pn532.Release"/>
    public bool Release()
    {
        _selected = false;
        Span<byte> status = stackalloc byte[1];
        return _firmware != 0 && Command(status, 100, InRelease, 0) == 1 && (status[0] & 0x3F) == 0;
    }

    /// <summary>Byte <paramref name="at"/> of the tag's <paramref name="size"/> bytes for data, whose 16 it reads into <paramref name="block"/> when they are not there yet.</summary>
    private bool Take(int at, int size, Span<byte> block, ref int loaded, out int value)
    {
        value = 0;
        if (at >= size)
        {
            return false;
        }

        if (loaded != at >> 4)
        {
            if (!Read(CapabilityPage + 1 + (at >> 4) * 4, block))
            {
                return false;
            }

            loaded = at >> 4;
        }

        value = block[at & 15];
        return true;
    }

    /// <summary>
    /// Sends <paramref name="command"/> (with its bytes), waits for the chip to say that it took it (30 ms at most) and
    /// then for its answer (<paramref name="milliseconds"/> at most), whose bytes after the command go into
    /// <paramref name="answer"/>. How many came; -1 when the chip did not take it or did not answer, or the answer is wrong or longer than the span.
    /// </summary>
    private int Command(Span<byte> answer, int milliseconds, params ReadOnlySpan<byte> command)
    {
        // 00 00 FF, the length and its complement, D4, the command, the checksum, 00 (user manual, 6.2.1.1)
        Span<byte> frame = stackalloc byte[LongestFrame];
        frame[0] = 0x00;
        frame[1] = 0x00;
        frame[2] = 0xFF;
        frame[3] = (byte)(command.Length + 1);
        frame[4] = (byte)-(command.Length + 1);
        frame[5] = ToChip;
        var sum = ToChip;
        for (var i = 0; i < command.Length; i++)
        {
            frame[6 + i] = command[i];
            sum += command[i];
        }

        frame[6 + command.Length] = (byte)-sum;
        frame[7 + command.Length] = 0x00;

        // it may not answer its address for a moment after an exchange (6.2.4)
        for (var attempt = 0; !_link.Send(frame[..(8 + command.Length)]); attempt++)
        {
            if (attempt == 5)
            {
                return -1;
            }

            _link.Wait(1);
        }

        // 00 00 FF 00 FF 00: it took the frame
        if (!Await(frame[..6], 30) || !Starts(frame) || frame[3] != 0x00 || frame[4] != 0xFF
            || !Await(frame[..(9 + answer.Length)], milliseconds))
        {
            CallOff();
            return -1;
        }

        if (!Starts(frame))
        {
            return -1;
        }

        // the length counts D5, the command + 1 and the bytes; the error frame's is 1
        int length = frame[3];
        if ((byte)(length + frame[4]) != 0 || length < 2 || length - 2 > answer.Length || frame[5] != FromChip || frame[6] != command[0] + 1)
        {
            return -1;
        }

        sum = 0;
        for (var i = 0; i <= length; i++)
        {
            sum += frame[5 + i];                // with the checksum they add up to 0
        }

        if ((byte)sum != 0)
        {
            return -1;
        }

        frame.Slice(7, length - 2).CopyTo(answer);
        return length - 2;
    }

    private static bool Starts(ReadOnlySpan<byte> frame) => frame[0] == 0x00 && frame[1] == 0x00 && frame[2] == 0xFF;

    /// <summary>Waits for the chip's next frame, for <paramref name="milliseconds"/> at least, a little more by the reads' own time.</summary>
    private bool Await(Span<byte> frame, int milliseconds)
    {
        for (var i = 0; !_link.Receive(frame); i++)
        {
            if (i >= milliseconds)
            {
                return false;
            }

            _link.Wait(1);
        }

        return true;
    }

    /// <summary>Tells the chip to drop what it does, with the frame that says "taken" (user manual, 6.2.2.1 d).</summary>
    private void CallOff()
    {
        Span<byte> frame = stackalloc byte[6];
        frame[0] = 0x00;
        frame[1] = 0x00;
        frame[2] = 0xFF;
        frame[3] = 0x00;
        frame[4] = 0xFF;
        frame[5] = 0x00;
        _link.Send(frame);
        _link.Wait(1);
    }
}
