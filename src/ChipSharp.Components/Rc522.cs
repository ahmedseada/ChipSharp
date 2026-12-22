using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An RC522 RFID reader module (NXP's MFRC522) on an SPI bus: 13.56 MHz cards and tags of ISO/IEC 14443 A, their UID
/// (4, 7 or 10 bytes), and the blocks of a MIFARE Classic card (1K, 4K, Mini). <see cref="Spi.Open"/> the bus (mode 0,
/// up to 10 MHz), make one with the module's SDA pin as its chip select, <see cref="Open"/> it, then look for cards:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var reader = new Rc522(bus: 0, cs: 17, reset: 20);   // SDA on GPIO 17, RST on 20
/// Bytes16 uid = default;                            // 4, 7 or 10 bytes come
/// if (reader.Open() &amp;&amp; reader.Present() &amp;&amp; reader.ReadUid(uid, out var length))
///     Console.WriteLine($"{uid[0]:X2}{uid[1]:X2}{uid[2]:X2}{uid[3]:X2} ({length} bytes)");
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip as NXP's MFRC522 data sheet (rev. 3.9) has it: SPI in mode 0, MSB first (8.1.2), each register reached by
/// an address byte, bit 7 set to read, the register's number in bits 6 to 1 (<c>reg &lt;&lt; 1 | 0x80</c>), bit 0
/// zero; a read sends the address byte once per register read and a 0x00 last, a write sends the address byte then
/// the data (8.1.2.3). <see cref="Open"/> does what the proven Arduino library does (miguelbalboa/rfid,
/// <c>PCD_Init</c>): the reset pin low then high, if one is wired; SoftReset, then a wait until CommandReg's PowerDown
/// bit is clear (the oscillator started); TxModeReg and RxModeReg 0x00 (106 kBd, no CRC of the chip's own), ModWidthReg
/// 0x26, the timer to 25 ms (TModeReg 0x80: it starts at the end of each transmission, TPrescalerReg 0xA9: 40 kHz,
/// TReloadReg 1000), TxASKReg 0x40 (100 % ASK), ModeReg 0x3D (CRC preset 0x6363); then the antenna on (TxControlReg
/// bits 1 and 0). VersionReg says the chip: 0x91 for version 1.0, 0x92 for 2.0, other values for the clones (0x88,
/// 0x12, 0xB2 are known); any but 0x00 and 0xFF, which mean nothing answered, is taken and kept in
/// <see cref="Version"/>.
/// </para>
/// <para>
/// Each exchange with a card is the library's <c>PCD_CommunicateWithPICC</c>: Idle, the interrupt bits cleared, the
/// FIFO flushed and filled with the frame, BitFramingReg with the bits of its last byte, Transceive and StartSend; then
/// ComIrqReg is read until RxIRq or IdleIRq says the answer came or TimerIRq says none did (25 ms: no card), in steps
/// of 100 us for at least 40 ms in all; ErrorReg's BufferOvfl, ParityErr and ProtocolErr fail it, CollErr says two
/// cards answered at once; FIFOLevelReg gives the bytes back and ControlReg the valid bits of the last.
/// </para>
/// <para>
/// The cards as ISO/IEC 14443-3 (6.4, and NXP's AN10834) has them: <see cref="Present"/> sends REQA (0x26, 7 bits;
/// WUPA, 0x52, which a halted card answers too, with <c>wake: true</c>) and takes the 2-byte ATQA; <see cref="ReadUid"/>
/// runs the cascade levels: ANTICOLLISION (0x93 0x20, then 0x95, 0x97) for four UID bytes and their BCC (their XOR,
/// <see cref="Bcc"/>), and SELECT (0x93 0x70, the five bytes and their CRC_A) for the SAK, whose bit 2 says the UID goes
/// on at the next level (its first byte then was the cascade tag 0x88). One card at a time: two cards in the field
/// collide in ANTICOLLISION, and ReadUid says false. <see cref="Halt"/> sends HLTA (0x50 0x00 and its CRC_A), which a
/// card does not answer (an answer is a refusal). Every frame's CRC_A is computed here (<see cref="CrcA"/>, ISO/IEC
/// 14443-3 annex B: x^16 + x^12 + x^5 + 1 from 0x6363, a byte at a time, low byte sent first), not by the chip, and
/// every answer's is checked.
/// </para>
/// <para>
/// MIFARE Classic as NXP's MF1S50yyX data sheet (8.6, 8.7, 9) has it: 16 sectors of 4 blocks of 16 bytes on a 1K (a 4K
/// has 32 of 4 and 8 of 16); the last block of a sector is its trailer, with the keys and the access bits.
/// <see cref="Authenticate"/> runs the chip's MFAuthent with key A (0x60) or B (0x61), the block, the six key bytes and
/// the UID's last four bytes (all of a 4-byte UID; NXP's AN10927, 3.2.5), and checks Status2Reg's MFCrypto1On;
/// <see cref="Read"/> is READ (0x30) for 16 bytes and their CRC_A; <see cref="Write"/> is WRITE (0xA0), a 4-bit ACK
/// (0xA), the 16 bytes and their CRC_A, another ACK. A write to a sector trailer is refused unless the call says
/// <c>trailer: true</c>: wrong access bits lock the sector for good. <see cref="StopCrypto"/> clears MFCrypto1On, as
/// the next card needs. The default key of a new card is FF FF FF FF FF FF.
/// </para>
/// <para>
/// A 3.3 V chip (VDD 2.5 to 3.6 V, its inputs not 5 V tolerant): on the Uno the module needs a level shifter on SCK,
/// MOSI, SDA and RST, though many are used without, out of the data sheet's limits. Every method waits (the reset,
/// 100 ms; a card that does not answer, 25 ms), so an interrupt handler cannot call them. A struct of 5 bytes (the bus,
/// the pins, the version and the SAK), no heap: several readers at once, each with a chip select of its own; one made
/// with <c>default</c> has none and finds no chip. Nothing allocates and nothing stops the program: a call before
/// <see cref="Open"/> succeeded, a span too short or a block out of range says false. A frame is at most 19 bytes on
/// the stack.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="Rc522Core{TDevice}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of the chip and its cards in the test project (a fake <see cref="ISpiDevice"/> that decodes
/// each address byte and answers as the chip's registers and FIFO do): the reset and the settings, the version of the
/// chip and of clones, no chip; a card with a 4-byte UID, one with 7 (the cascade tag), one with 10, no card (its
/// TimerIRq), two cards colliding, an answer with a wrong CRC_A; a MIFARE read and write with the right key, a wrong key,
/// a trailer refused, HLTA and WUPA. <see cref="CrcA"/> against the standard's check values and a bit-by-bit model of
/// annex B. A PC test checks and lowers a program of it as chipsharp does for the Uno (no heap). Builds for each chip,
/// their sizes, and runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself making one reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; <see cref="CrcA"/> and <see cref="Bcc"/> run.
/// </para>
/// </remarks>
public struct Rc522
{
    private Rc522Core<SpiDevice> _core;

    /// <summary>
    /// An RC522 on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its SDA (chip select) on
    /// <paramref name="cs"/> (made an output, high) and its RST on <paramref name="reset"/> (made an output, low until
    /// <see cref="Open"/>), or -1 when RST is tied high.
    /// </summary>
    public Rc522(int bus, int cs, int reset = -1) => _core = new Rc522Core<SpiDevice>(new SpiDevice(bus, cs, reset));

    /// <summary>
    /// Resets the chip and sets it up for ISO/IEC 14443 A cards, the antenna on: true when a chip answered (its
    /// <see cref="Version"/> neither 0x00 nor 0xFF); false when none did. It waits about 100 ms.
    /// </summary>
    public bool Open() => _core.Open();

    /// <summary>The chip's VersionReg, as <see cref="Open"/> read it: 0x91 or 0x92 for NXP's, 0x88, 0x12, 0xB2 for clones; 0 before.</summary>
    public readonly int Version => _core.Version;

    /// <summary>The SAK of the card <see cref="ReadUid"/> selected last, which says its type: 0x08 a MIFARE Classic 1K, 0x18 a 4K, 0x09 a Mini, 0x00 an Ultralight or NTAG.</summary>
    public readonly int Sak => _core.Sak;

    /// <summary>
    /// True when a card in the field answers REQA (or, with <paramref name="wake"/>, WUPA, which a halted card answers
    /// too): it is then ready for <see cref="ReadUid"/>. False when none does (after 25 ms), and before <see cref="Open"/>.
    /// </summary>
    public bool Present(bool wake = false) => _core.Present(wake);

    /// <summary>
    /// Selects the card <see cref="Present"/> found and puts its UID into <paramref name="uid"/> (up to 10 bytes:
    /// <paramref name="length"/> is 4, 7 or 10); true then, and <see cref="Sak"/> is its SAK. False, and 0, when no card
    /// answered, two collided, an answer was wrong (its BCC or CRC_A) or the UID is longer than the span.
    /// </summary>
    public bool ReadUid(Span<byte> uid, out int length) => _core.ReadUid(uid, out length);

    /// <summary>
    /// Sends HLTA: the selected card stops answering REQA (WUPA wakes it), until it leaves the field. True when it did not
    /// answer, as a card that takes it does not; it waits 25 ms for that. Halt a card before <see cref="StopCrypto"/>.
    /// </summary>
    public bool Halt() => _core.Halt();

    /// <summary>
    /// Authenticates the sector of <paramref name="block"/> of the selected MIFARE Classic card with the six bytes of
    /// <paramref name="key"/> (key A, or key B with <paramref name="keyB"/>) and its <paramref name="uid"/> (as
    /// <see cref="ReadUid"/> gave it; its last four bytes are used): true when the card took the key, and
    /// <see cref="Read"/> and <see cref="Write"/> reach that sector. False for a wrong key (the card stops answering:
    /// select it again), a key that is not 6 bytes or a UID of fewer than 4.
    /// </summary>
    public bool Authenticate(int block, ReadOnlySpan<byte> key, ReadOnlySpan<byte> uid, bool keyB = false) =>
        _core.Authenticate(block, key, uid, keyB);

    /// <summary>
    /// Reads <paramref name="block"/> (0 to 255) of the authenticated sector into the first 16 bytes of
    /// <paramref name="data"/>: true when 16 bytes and a right CRC_A came; false otherwise, or for a span shorter than 16.
    /// </summary>
    public bool Read(int block, Span<byte> data) => _core.Read(block, data);

    /// <summary>
    /// Writes the 16 bytes of <paramref name="data"/> to <paramref name="block"/> of the authenticated sector: true when
    /// the card acknowledged both parts. False for a span that is not 16 bytes, a NAK, and for a sector trailer
    /// (blocks 3, 7, ... and on a 4K 143, 159, ...) unless <paramref name="trailer"/> says so: wrong access bits there lock
    /// the sector for good.
    /// </summary>
    public bool Write(int block, ReadOnlySpan<byte> data, bool trailer = false) => _core.Write(block, data, trailer);

    /// <summary>Ends the authentication (clears Status2Reg's MFCrypto1On): needed before the reader talks to the next card.</summary>
    public void StopCrypto() => _core.StopCrypto();

    /// <summary>
    /// The CRC_A of <paramref name="data"/>, ISO/IEC 14443-3 annex B: polynomial x^16 + x^12 + x^5 + 1, start 0x6363,
    /// each byte least significant bit first, no final XOR; its low byte goes first. 0x1EA0 for 00 00, 0xCD57 for HLTA's
    /// 50 00.
    /// </summary>
    public static ushort CrcA(params ReadOnlySpan<byte> data)
    {
        // annex B's update, a byte at a time with shifts: no table (one of 256 would take an eighth of an Uno's RAM,
        // where the compiler puts a table of its own making for a loop of single bits)
        var crc = 0x6363;
        for (var i = 0; i < data.Length; i++)
        {
            var ch = (data[i] ^ crc) & 0xFF;
            ch = (ch ^ (ch << 4)) & 0xFF;
            crc = (crc >> 8) ^ (ch << 8) ^ (ch << 3) ^ (ch >> 4);
        }

        return (ushort)crc;
    }

    /// <summary>The BCC of a cascade level's four UID bytes: the XOR of <paramref name="bytes"/>.</summary>
    public static byte Bcc(params ReadOnlySpan<byte> bytes)
    {
        var bcc = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            bcc ^= bytes[i];
        }

        return (byte)bcc;
    }

    /// <summary>
    /// Whether <paramref name="block"/> is a sector trailer of a MIFARE Classic card: the last of each sector of 4 below
    /// 128 (3, 7, ..., 127), of 16 from 128 on (a 4K's 143, 159, ..., 255).
    /// </summary>
    public static bool IsTrailer(int block) => block < 128 ? (block & 3) == 3 : (block & 15) == 15;
}

/// <summary>
/// The logic of <see cref="Rc522"/> over any <see cref="ISpiDevice"/>: the chip's registers, its exchanges with a card,
/// the ISO/IEC 14443 A selection and MIFARE Classic's commands. <see cref="Rc522"/> runs it over a
/// <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip. Its members do what <see cref="Rc522"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device and 2 bytes; ChipSharp compiles it for each device type as a template, with no heap and no
/// boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Rc522Core<TDevice> where TDevice : struct, ISpiDevice
{
    // the registers (MFRC522 data sheet, table 20)
    private const int CommandReg = 0x01;
    private const int ComIrqReg = 0x04;
    private const int ErrorReg = 0x06;
    private const int Status2Reg = 0x08;
    private const int FifoDataReg = 0x09;
    private const int FifoLevelReg = 0x0A;
    private const int ControlReg = 0x0C;
    private const int BitFramingReg = 0x0D;
    private const int CollReg = 0x0E;
    private const int ModeReg = 0x11;
    private const int TxModeReg = 0x12;
    private const int RxModeReg = 0x13;
    private const int TxControlReg = 0x14;
    private const int TxAskReg = 0x15;
    private const int ModWidthReg = 0x24;
    private const int TModeReg = 0x2A;
    private const int TPrescalerReg = 0x2B;
    private const int TReloadRegH = 0x2C;
    private const int TReloadRegL = 0x2D;
    private const int VersionReg = 0x37;

    // the chip's commands (table 149)
    private const int Idle = 0x00;
    private const int Transceive = 0x0C;
    private const int MfAuthent = 0x0E;
    private const int SoftReset = 0x0F;

    // bits: CommandReg's PowerDown; ComIrqReg's; ErrorReg's; Status2Reg's MFCrypto1On; BitFramingReg's StartSend
    private const int PowerDown = 0x10;
    private const int TimerIrq = 0x01;
    private const int IdleIrq = 0x10;
    private const int RxIrq = 0x20;
    private const int Errors = 0x13;               // BufferOvfl, ParityErr, ProtocolErr
    private const int CollErr = 0x08;
    private const int Crypto1On = 0x08;
    private const int StartSend = 0x80;

    // the cards' commands (ISO/IEC 14443-3, MIFARE Classic)
    private const int Reqa = 0x26;
    private const int Wupa = 0x52;
    private const int SelectLevel1 = 0x93;         // 0x95, 0x97 for levels 2 and 3
    private const int CascadeTag = 0x88;
    private const int Hlta = 0x50;
    private const int MifareRead = 0x30;
    private const int MifareWrite = 0xA0;
    private const int KeyA = 0x60;
    private const int KeyB = 0x61;
    private const int Ack = 0x0A;

    // what an exchange gives when no bytes came back
    private const int NoAnswer = -1;               // the chip's timer ran out: nothing answered
    private const int Failed = -2;                 // an error, or more bytes than the answer holds

    // the steps of 100 us between looks at ComIrqReg: 40 ms at least, past the 25 ms of the chip's timer
    private const int Steps = 400;

    private TDevice _device;
    private byte _version;                         // VersionReg; 0 until Open succeeded
    private byte _sak;

    /// <summary>The logic over <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public Rc522Core(TDevice device) => _device = device;

    /// <inheritdoc cref="Rc522.Version"/>
    public readonly int Version => _version;

    /// <inheritdoc cref="Rc522.Sak"/>
    public readonly int Sak => _sak;

    /// <inheritdoc cref="Rc522.Open"/>
    public bool Open()
    {
        _version = 0;
        _sak = 0;

        // RST (NRSTPD) low then high: a hard reset, where the pin is wired; then SoftReset, and the oscillator's start
        // (crystal + 37.74 us): CommandReg's PowerDown clears when it has
        _device.Enable(false);
        _device.Wait(10);
        _device.Enable(true);
        _device.Wait(50_000);
        Write(CommandReg, SoftReset);
        _device.Wait(50_000);
        for (var tries = 0; tries < 3 && (Read(CommandReg) & PowerDown) != 0; tries++)
        {
            _device.Wait(50_000);
        }

        var version = Read(VersionReg);
        if (version is 0x00 or 0xFF)
        {
            return false;                          // nothing answered: the bus reads all low or all high
        }

        Write(TxModeReg, 0x00);                    // 106 kBd, no CRC of the chip's own
        Write(RxModeReg, 0x00);
        Write(ModWidthReg, 0x26);
        Write(TModeReg, 0x80);                     // TAuto: the timer starts at the end of each transmission
        Write(TPrescalerReg, 0xA9);                // 13.56 MHz / (2 x 0xA9 + 1) = 40 kHz: 25 us a tick
        Write(TReloadRegH, 0x03);                  // 1000 ticks: 25 ms
        Write(TReloadRegL, 0xE8);
        Write(TxAskReg, 0x40);                     // 100 % ASK
        Write(ModeReg, 0x3D);                      // CRC preset 0x6363
        Write(CollReg, 0x00);                      // ValuesAfterColl 0: the bits after a collision read 0
        Write(TxControlReg, Read(TxControlReg) | 0x03);   // the antenna on: Tx1RFEn and Tx2RFEn
        _version = (byte)version;
        return true;
    }

    /// <inheritdoc cref="Rc522.Present"/>
    public bool Present(bool wake = false)
    {
        if (_version == 0)
        {
            return false;
        }

        Span<byte> command = stackalloc byte[1];
        command[0] = (byte)(wake ? Wupa : Reqa);
        Span<byte> atqa = stackalloc byte[2];
        var count = Exchange(command, 7, atqa, out var bits, out var collision);

        // two cards of different types collide in the ATQA: still a card present
        return collision && count >= 0 || count == 2 && bits == 0;
    }

    /// <inheritdoc cref="Rc522.ReadUid"/>
    public bool ReadUid(Span<byte> uid, out int length)
    {
        length = 0;
        _sak = 0;
        if (_version == 0)
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[9];     // SEL, NVB, 4 UID bytes, BCC, CRC_A
        Span<byte> answer = stackalloc byte[5];
        Span<byte> sak = stackalloc byte[3];
        var taken = 0;
        for (var level = 0; level < 3; level++)
        {
            // ANTICOLLISION: NVB 0x20, no UID bits known yet: the card answers its four bytes of this level and the BCC
            frame[0] = (byte)(SelectLevel1 + 2 * level);
            frame[1] = 0x20;
            var count = Exchange(frame[..2], 0, answer, out var bits, out var collision);
            if (count != 5 || bits != 0 || collision || Rc522.Bcc(answer[..4]) != answer[4])
            {
                return false;
            }

            // SELECT: NVB 0x70, the five bytes and the CRC_A; the SAK (and its CRC_A) back
            frame[1] = 0x70;
            answer.CopyTo(frame[2..7]);
            Append(frame[..7], frame);
            count = Exchange(frame, 0, sak, out bits, out collision);
            if (count != 3 || bits != 0 || collision || !Checked(sak))
            {
                return false;
            }

            // SAK bit 2: the UID goes on at the next level, and this level's first byte was the cascade tag
            var more = (sak[0] & 0x04) != 0;
            var first = more ? 1 : 0;
            if ((more && answer[0] != CascadeTag) || taken + 4 - first > uid.Length)
            {
                return false;
            }

            answer[first..4].CopyTo(uid[taken..]);
            taken += 4 - first;
            if (!more)
            {
                length = taken;
                _sak = sak[0];
                return true;
            }
        }

        return false;                              // a fourth level: no such card
    }

    /// <inheritdoc cref="Rc522.Halt"/>
    public bool Halt()
    {
        if (_version == 0)
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4];
        frame[0] = Hlta;
        frame[1] = 0x00;
        Append(frame[..2], frame);
        Span<byte> answer = stackalloc byte[2];
        return Exchange(frame, 0, answer, out _, out _) == NoAnswer;
    }

    /// <inheritdoc cref="Rc522.Authenticate"/>
    public bool Authenticate(int block, ReadOnlySpan<byte> key, ReadOnlySpan<byte> uid, bool keyB = false)
    {
        if (_version == 0 || (uint)block > 255 || key.Length != 6 || uid.Length < 4)
        {
            return false;
        }

        Span<byte> data = stackalloc byte[12];
        data[0] = (byte)(keyB ? KeyB : KeyA);
        data[1] = (byte)block;
        key.CopyTo(data[2..]);
        uid[^4..].CopyTo(data[8..]);
        if (!Run(MfAuthent, data, 0, IdleIrq) || (Read(ErrorReg) & Errors) != 0)
        {
            return false;
        }

        return (Read(Status2Reg) & Crypto1On) != 0;
    }

    /// <inheritdoc cref="Rc522.Read"/>
    public bool Read(int block, Span<byte> data)
    {
        if (_version == 0 || (uint)block > 255 || data.Length < 16)
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[4];
        frame[0] = MifareRead;
        frame[1] = (byte)block;
        Append(frame[..2], frame);
        Span<byte> answer = stackalloc byte[18];
        var count = Exchange(frame, 0, answer, out var bits, out var collision);
        if (count != 18 || bits != 0 || collision || !Checked(answer))
        {
            return false;
        }

        answer[..16].CopyTo(data);
        return true;
    }

    /// <inheritdoc cref="Rc522.Write"/>
    public bool Write(int block, ReadOnlySpan<byte> data, bool trailer = false)
    {
        if (_version == 0 || (uint)block > 255 || data.Length != 16 || (!trailer && Rc522.IsTrailer(block)))
        {
            return false;
        }

        Span<byte> frame = stackalloc byte[18];
        frame[0] = MifareWrite;
        frame[1] = (byte)block;
        Append(frame[..2], frame);
        if (!Acknowledged(frame[..4]))
        {
            return false;
        }

        data.CopyTo(frame);
        Append(frame[..16], frame);
        return Acknowledged(frame);
    }

    /// <inheritdoc cref="Rc522.StopCrypto"/>
    public void StopCrypto()
    {
        if (_version != 0)
        {
            Write(Status2Reg, Read(Status2Reg) & ~Crypto1On);
        }
    }

    /// <summary>
    /// Sends <paramref name="send"/> to the card (of its last byte <paramref name="lastBits"/> bits: 0 for all 8) and
    /// takes the answer into <paramref name="answer"/>: the bytes that came back, <see cref="NoAnswer"/> when none did
    /// or <see cref="Failed"/>; <paramref name="bits"/> the valid bits of the last (0 for all 8), and whether two cards
    /// collided.
    /// </summary>
    private int Exchange(ReadOnlySpan<byte> send, int lastBits, Span<byte> answer, out int bits, out bool collision)
    {
        bits = 0;
        collision = false;
        if (!Run(Transceive, send, lastBits, RxIrq | IdleIrq))
        {
            return NoAnswer;
        }

        var error = Read(ErrorReg);
        if ((error & Errors) != 0)
        {
            return Failed;
        }

        var count = Read(FifoLevelReg) & 0x7F;
        if (count > answer.Length)
        {
            return Failed;
        }

        ReadFifo(answer[..count]);
        bits = Read(ControlReg) & 0x07;
        collision = (error & CollErr) != 0;
        return count;
    }

    /// <summary>
    /// Runs the chip's <paramref name="command"/> on <paramref name="data"/> (put in the FIFO) and waits until
    /// ComIrqReg has a bit of <paramref name="done"/>: true then; false when the timer ran out first, or the bound.
    /// </summary>
    private bool Run(int command, ReadOnlySpan<byte> data, int lastBits, int done)
    {
        Write(CommandReg, Idle);
        Write(ComIrqReg, 0x7F);                    // Set1 0: clears every interrupt bit
        Write(FifoLevelReg, 0x80);                 // FlushBuffer
        WriteFifo(data);
        Write(BitFramingReg, lastBits);
        Write(CommandReg, command);
        if (command == Transceive)
        {
            Write(BitFramingReg, lastBits | StartSend);
        }

        for (var step = 0; step < Steps; step++)
        {
            var irq = Read(ComIrqReg);
            if ((irq & done) != 0)
            {
                return true;
            }

            if ((irq & TimerIrq) != 0)
            {
                return false;
            }

            _device.Wait(100);
        }

        return false;
    }

    /// <summary>
    /// Whether the last two bytes of <paramref name="answer"/> are the CRC_A of the bytes before them, low byte first.
    /// </summary>
    private static bool Checked(ReadOnlySpan<byte> answer)
    {
        var crc = Rc522.CrcA(answer[..^2]);
        return answer[^2] == (byte)crc && answer[^1] == (byte)(crc >> 8);
    }

    /// <summary>Puts the CRC_A of <paramref name="data"/> into the two bytes after it in <paramref name="frame"/>, low byte first.</summary>
    private static void Append(ReadOnlySpan<byte> data, Span<byte> frame)
    {
        var crc = Rc522.CrcA(data);
        frame[data.Length] = (byte)crc;
        frame[data.Length + 1] = (byte)(crc >> 8);
    }

    /// <summary>Sends <paramref name="frame"/> (a MIFARE WRITE or its data): true when the card answered the 4-bit ACK.</summary>
    private bool Acknowledged(ReadOnlySpan<byte> frame)
    {
        Span<byte> answer = stackalloc byte[1];
        var count = Exchange(frame, 0, answer, out var bits, out _);
        return count == 1 && bits == 4 && (answer[0] & 0x0F) == Ack;
    }

    /// <summary>The value of <paramref name="register"/>: its address byte (bit 7 set to read), then a 0x00 that clocks the value in.</summary>
    private int Read(int register)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)(0x80 | register << 1);
        bytes[1] = 0x00;
        _device.Transfer(bytes);
        return bytes[1];
    }

    /// <summary>Writes <paramref name="value"/> to <paramref name="register"/>: its address byte (bit 7 clear), then the value.</summary>
    private void Write(int register, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)(register << 1);
        bytes[1] = (byte)value;
        _device.Transfer(bytes);
    }

    /// <summary>Puts <paramref name="data"/> (at most 18 bytes) into the FIFO in one transfer: FIFODataReg's address byte, then the bytes.</summary>
    private void WriteFifo(ReadOnlySpan<byte> data)
    {
        Span<byte> bytes = stackalloc byte[19];
        bytes[0] = FifoDataReg << 1;
        data.CopyTo(bytes[1..]);
        _device.Transfer(bytes[..(data.Length + 1)]);
    }

    /// <summary>
    /// Takes as many bytes from the FIFO as <paramref name="data"/> holds (at most 18), in one transfer: FIFODataReg's
    /// read address byte once for each, then a 0x00; each byte comes back one place after the address byte that asked.
    /// </summary>
    private void ReadFifo(Span<byte> data)
    {
        if (data.Length == 0)
        {
            return;
        }

        Span<byte> bytes = stackalloc byte[19];
        var frame = bytes[..(data.Length + 1)];
        frame.Fill(0x80 | FifoDataReg << 1);
        frame[^1] = 0x00;
        _device.Transfer(frame);
        frame[1..].CopyTo(data);
    }
}
