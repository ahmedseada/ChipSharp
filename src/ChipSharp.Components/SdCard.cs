using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What kind of card <see cref="SdCard.Open"/> found.</summary>
public enum SdCardType : byte
{
    /// <summary>None: <see cref="SdCard.Open"/> has not succeeded.</summary>
    None = 0,

    /// <summary>
    /// An SD card of version 1.x, which does not know CMD8: standard capacity, up to 2 GB; its commands take byte
    /// addresses.
    /// </summary>
    Sd1 = 1,

    /// <summary>
    /// An SD card of version 2.00 or later of standard capacity (SDSC: CCS 0 in its OCR, up to 2 GB): byte addresses.
    /// </summary>
    Sdsc = 2,

    /// <summary>
    /// A card of high or extended capacity (CCS 1 in its OCR: SDHC, more than 2 GB up to 32 GB, or SDXC, up to 2 TB):
    /// block addresses.
    /// </summary>
    Sdhc = 3,
}

/// <summary>Why the last call of an <see cref="SdCard"/> failed.</summary>
public enum SdError : byte
{
    /// <summary>It did not fail.</summary>
    None = 0,

    /// <summary>
    /// <see cref="SdCard.Open"/> has not succeeded, or the card answered as a card that has just woken up (it lost its
    /// power, or was taken out and put back): open it again.
    /// </summary>
    NotOpen,

    /// <summary>
    /// Nothing answered: no card answered CMD0 with "idle" (no card, no power, the wiring), or a later command got no
    /// answer at all; also <see cref="SdCard.Open"/> of a card made with <c>default</c>, which has no pins.
    /// </summary>
    NoCard,

    /// <summary>
    /// A card that answered but cannot be used: it does not take 2.7-3.6 V or did not echo CMD8's pattern, it refused
    /// ACMD41 (an MMC card, not an SD card), its OCR or CSD makes no sense, or it is an SDUC card.
    /// </summary>
    Unusable,

    /// <summary>
    /// The card did not finish in time: starting up (2 s), being ready for a command (300 ms), sending a block (300 ms)
    /// or writing one (600 ms).
    /// </summary>
    Timeout,

    /// <summary>
    /// The card saw a CRC error in a command or a block it was sent, or (with <c>crc: true</c>) a block read had the wrong
    /// CRC16.
    /// </summary>
    Crc,

    /// <summary>
    /// The card refused the command (its R1 said illegal command, address error or parameter error), or sent an error
    /// token instead of a block.
    /// </summary>
    Rejected,

    /// <summary>The card took the block but could not write it: its data response, or its status after, said so.</summary>
    WriteError,

    /// <summary>The block is past the card's end (<see cref="SdCard.BlockCount"/> or more), or the card said so.</summary>
    OutOfRange,

    /// <summary>The span is not 512 bytes long.</summary>
    BadLength,
}

/// <summary>
/// An SD card (SD, SDHC or SDXC, the full-size card or a microSD) on an SPI bus, in the cards' SPI mode: blocks of 512
/// bytes, read and written by their number, as a file system wants them (<see cref="IBlockDevice"/>). Make one with the
/// bus, its pins and the card's chip select, <see cref="Open"/> it, then read and write blocks into the program's own
/// 512 bytes:
/// <code>
/// var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0; CS made high
/// Span&lt;byte&gt; block = stackalloc byte[512];
/// if (card.Open())                                   // wakes it at 400 kHz, then runs the bus at 4 MHz
/// {
///     card.ReadBlock(0, block);                      // block 0: the partition table, on most cards
///     card.WriteBlock(card.BlockCount - 1, block);   // the last block
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol as the SD Association's Physical Layer Simplified Specification (version 9.10, December 2023) has it in
/// its chapter 7, "SPI Mode", with what the proven drivers (SdFat, Arduino's SD, ChaN's FatFs samples) do where it
/// leaves things open. <see cref="Open"/> runs the bus at 400 kHz in SPI mode 0 (the cards' 100-400 kHz identification
/// clock; the chip makes the nearest it can at or below: 398 kHz on the Pico, 250 kHz on the Uno, 375 kHz on the
/// CH32V003), waits 1 ms and sends 80 clocks with chip select high (at least 74, section 6.4.1.1), then, with it low,
/// CMD0 until the card says it is idle (it now talks SPI); CMD8 with 0x1AA (2.7-3.6 V, check pattern 0xAA), which a
/// version 1 card does not know and a version 2 card echoes; ACMD41 (CMD55, then CMD41, saying the driver takes high
/// capacity cards on a version 2 card) until the card has started up; CMD58 for the OCR, whose CCS bit says high
/// capacity; CMD16 to make a standard capacity card's blocks 512 bytes; CMD59 with <c>crc: true</c>; and CMD9 for the
/// CSD, whose size fields give <see cref="BlockCount"/>. Then it runs the bus at the frequency asked for (4 MHz unless
/// said; at most 25 MHz, the cards' default speed). MMC cards, which the specification's flow does not take, are
/// <see cref="SdError.Unusable"/>.
/// </para>
/// <para>
/// <see cref="ReadBlock"/> is CMD17 with the block's address (<see cref="Address"/>: a standard capacity card counts
/// bytes, a high capacity one blocks), then the start token 0xFE, the 512 bytes and their CRC16;
/// <see cref="WriteBlock"/> is CMD24, the token, the 512 bytes and their CRC16, the card's data response, a wait while
/// the card is busy writing, and CMD13, whose status says whether the write went well. One block at a time: no
/// multi-block commands. Each command and each block clocks out 0xFF while it reads (DI high, as the cards need, so
/// never <see cref="Spi.Read"/>, which sends zeros); chip select goes low for the start-up, a read or a write and high
/// again after it, with one byte more so that the card lets go of DO, and each command waits first until the card is
/// ready (DO high).
/// </para>
/// <para>
/// Every command goes with its right CRC7 (<see cref="Frame"/>, <see cref="Crc7"/>), though a card checks only CMD0's and
/// CMD8's until it is told to. With <c>crc: true</c>, <see cref="Open"/> tells it to (CMD59), each block written goes
/// with its CRC16 (<see cref="Crc16"/>) and each block read is checked against its own, which costs some time on the
/// small chips.
/// </para>
/// <para>
/// Every wait is counted in steps of <see cref="Timing.DelayMicroseconds"/> (10 us; 1 ms while starting up) between one
/// look at the card and the next, and a delay waits at least what it is asked, so each lasts at least its bound: 1 s of
/// tries of CMD0, 2 s of ACMD41 (the specification: at least 1 s from the first ACMD41; an SDUC card, which has no SPI
/// mode, never finishes), 300 ms for a card to be ready for a command and for a block to come (the specification: 100 ms),
/// 600 ms for a block to be written (the specification: 250 ms, 500 ms on SDXC). Without a card, <see cref="Open"/> says
/// false (<see cref="SdError.NoCard"/>) after 1 to 3 s. Every method waits, so an interrupt handler cannot call them.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program for a card that fails: the methods say false and <see cref="Error"/>
/// why. A struct of 16 bytes and no heap: the program owns the 512 bytes (<c>stackalloc byte[512]</c>, or a static
/// array), so several cards, each with a chip select of its own, can share a bus. <see cref="Open"/> sets the bus up
/// (<see cref="Spi.Open"/>) and the reads and writes do not again, so a program that runs another device on the bus at
/// another clock or mode sets it back before the card's next read. The pins and the frequency are checked when
/// <see cref="Open"/> runs: one the bus cannot use, or a clock the chip does not make (the Uno makes up to 8 MHz, the
/// ESP32-S3 up to 20 MHz), stops the program with <see cref="Spi.Open"/>'s message; <c>chipsharp check</c> sees only the
/// constants a program gives <see cref="Spi.Open"/> itself. A card made with <c>default</c> rather than <c>new</c> has
/// no pins: <see cref="Open"/> says false and touches nothing, the rest say <see cref="SdError.NotOpen"/>.
/// </para>
/// <para>
/// An SD card is a 2.7-3.6 V part that takes up to 100 mA while it writes: on a 3.3 V board (the Pico, the ESP32s, the
/// CH32V003 on 3V3) it goes on the board's 3V3 and its pins straight on the bus's; on a 5 V board (the Uno, the Nano) it
/// needs a module with a 3.3 V regulator and a level shifter. DO needs a pull-up, which modules have.
/// </para>
/// <para>
/// How it is proven: the protocol's pieces (the command frames and their CRC7, the CRC16 of a block, what the R1, R3 and
/// R7 answers, the data tokens and the CSD say) are public static methods, which tests run on .NET against the
/// specification's own values. The SPI conversation itself, <see cref="Open"/>, <see cref="ReadBlock"/> and
/// <see cref="WriteBlock"/>, is proven by building it for each chip (it compiles, links and fits), and in the Pico's and
/// the Uno's simulators: with no card at all, by <see cref="Open"/> saying false once its bound has passed, and with a
/// model of a card of high capacity (tools/rp2040-sim/devices/sd-card.mjs, no real card's measure), whose blocks it reads
/// and writes. The owner's board will be its first real run.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Open"/>, <see cref="Spi.Transfer"/>, <see cref="Spi.Write"/>, <see cref="Pin.Output"/>,
/// <see cref="Pin.Write"/> and <see cref="Timing"/>: ChipSharp compiles what a program calls of it with the program, and
/// nothing of it into one that does not. All of it takes, over the bus's own runtime, about 1.9 KB of flash on the
/// CH32V003 and of SRAM on the ESP32-C5, 2.2 KB of flash on the Pico, 2.5 KB of IRAM on the ESP32 and the ESP32-S3 and
/// 4.1 KB of flash on the Uno, and no RAM of its own; it does not fit the STM8S103's 8 KB. The static methods run on
/// .NET too; the rest reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct SdCard : IBlockDevice
{
    private const int BlockSize = 512;
    private const int SlowFrequency = 400_000;      // the cards' identification clock: 100 to 400 kHz
    private const int FastestFrequency = 25_000_000; // the cards' default speed: up to 25 MHz

    // the commands (the specification's table 7-3; ACMD41 is CMD55, then CMD41)
    private const int GoIdle = 0;                   // CMD0, GO_IDLE_STATE: reset; with CS low, into SPI mode
    private const int InterfaceCondition = 8;       // CMD8, SEND_IF_COND: the voltage and a pattern to echo
    private const int SendCsd = 9;                  // CMD9, SEND_CSD: the card-specific data, as a 16-byte block
    private const int SendStatus = 13;              // CMD13, SEND_STATUS: R2, the R1 and a byte of errors
    private const int BlockLength = 16;             // CMD16, SET_BLOCKLEN: a standard capacity card's block size
    private const int ReadSingle = 17;              // CMD17, READ_SINGLE_BLOCK
    private const int WriteSingle = 24;             // CMD24, WRITE_BLOCK
    private const int OperatingCondition = 41;      // ACMD41, SD_SEND_OP_COND: start up; R1 0 once it has
    private const int ApplicationCommand = 55;      // CMD55, APP_CMD: the next command is an ACMD
    private const int ReadOcr = 58;                 // CMD58, READ_OCR: R3, the R1 and the OCR
    private const int CrcOnOff = 59;                // CMD59, CRC_ON_OFF: 1 to have the card check every CRC

    private const uint VoltageAndPattern = 0x1AA;   // CMD8's argument: VHS 0001 (2.7-3.6 V), check pattern 0xAA
    private const uint HighCapacitySupport = 0x40000000; // ACMD41's HCS: the host takes high capacity cards

    // R1, the answer to every command: bit 7 is always 0, so a byte with bit 7 set is no answer (DO idles high)
    private const int Idle = 0x01;                  // in idle state: the card is starting up
    private const int IllegalCommand = 0x04;        // the card does not know the command
    private const int CommandCrcError = 0x08;       // the command's CRC7 was wrong
    private const int NoAnswer = 0x80;
    // NCR: the answer comes within 8 bytes of the command, the proven drivers' sources say (the simplified
    // specification leaves the figure out); a card that takes longer is still heard, up to four times that
    private const int ResponseBytes = 32;

    private const byte StartBlock = 0xFE;           // the token before a block's data
    private const byte Released = 0xFF;             // DO high: the card ready, or not sending

    // the waits, in steps of 10 us (1 ms while starting up), each at least the bound in its name
    private const int Step = 10;
    private const int IdleSteps = 1_000;            // CMD0: 1 s; with nothing to answer, each try's 39 bytes make it
                                                    // about 2 s at 400 kHz, 2.8 s at the Uno's 250 kHz
    private const int StartSteps = 2_000;           // ACMD41: 2 s
    private const int ReadySteps = 30_000;          // ready for a command: 300 ms
    private const int ReadSteps = 30_000;           // a block's start token: 300 ms
    private const int WriteSteps = 60_000;          // writing a block: 600 ms

    private uint _blocks;
    private readonly int _frequency;
    private readonly byte _bus;
    private readonly byte _sck, _tx, _rx, _cs;      // each pin + 1, so that 0 (a card made with default) is pin -1
    private readonly bool _crc;
    private SdCardType _type;
    private SdError _error;

    /// <summary>
    /// A card on SPI bus <paramref name="bus"/>, on the pins <paramref name="sck"/>, <paramref name="tx"/> (MOSI, the
    /// card's DI) and <paramref name="rx"/> (MISO, its DO), with its chip select on <paramref name="chipSelect"/>: makes
    /// that pin an output and high (the card not selected) and touches the bus not yet. <paramref name="frequency"/> is
    /// the bus's clock once the card is open (at most 25_000_000; above it, 25 MHz); with <paramref name="crc"/> the card
    /// and the driver check every CRC.
    /// </summary>
    public SdCard(int bus, int sck, int tx, int rx, int chipSelect, int frequency = 4_000_000, bool crc = false)
    {
        _bus = (byte)bus;
        _sck = Stored(sck);
        _tx = Stored(tx);
        _rx = Stored(rx);
        _cs = Stored(chipSelect);
        _frequency = frequency > FastestFrequency ? FastestFrequency : frequency;
        _crc = crc;
        Pin.Output(_cs - 1);
        Pin.Write(_cs - 1, true);
    }

    /// <summary>What kind of card <see cref="Open"/> found; <see cref="SdCardType.None"/> before it has.</summary>
    public readonly SdCardType Type => _type;

    /// <summary>
    /// How many blocks of 512 bytes the card has, from its CSD; 0 before <see cref="Open"/> has succeeded. A card of
    /// "16 GB" has about 30_000_000 (blocks 0 to <see cref="BlockCount"/> - 1).
    /// </summary>
    public readonly uint BlockCount => _blocks;

    /// <summary>
    /// Why the last <see cref="Open"/>, <see cref="ReadBlock"/> or <see cref="WriteBlock"/> failed; None after one that
    /// did not.
    /// </summary>
    public readonly SdError Error => _error;

    /// <summary>
    /// Whether the card is of high or extended capacity (SDHC, SDXC): <see cref="Type"/> is <see cref="SdCardType.Sdhc"/>.
    /// </summary>
    public readonly bool HighCapacity => _type == SdCardType.Sdhc;

    /// <summary>
    /// Wakes the card up in SPI mode at 400 kHz, finds what kind it is and how many blocks it has, and runs the bus at the
    /// frequency the card was made with. True when the card is ready for <see cref="ReadBlock"/> and
    /// <see cref="WriteBlock"/>; false, with <see cref="Error"/> saying why, when there is none (after 1 to 3 s), it does
    /// not start up, or it is not one this driver takes. Opening it again starts it again.
    /// </summary>
    public bool Open()
    {
        _type = SdCardType.None;
        _blocks = 0;
        if (_cs == 0)
        {
            _error = SdError.NoCard;
            return false;
        }

        Spi.Open(_bus, _sck - 1, _tx - 1, _rx - 1, SlowFrequency, 0);
        Timing.DelayMilliseconds(1);                // 1 ms from the supply's minimum before the first clock
        Pin.Write(_cs - 1, true);
        Span<byte> clocks = stackalloc byte[10];
        Receive(clocks);                            // 80 clocks with CS and DI high: at least 74
        var type = Start();
        Deselect();
        if (type == SdCardType.None)
        {
            return false;
        }

        Spi.Open(_bus, _sck - 1, _tx - 1, _rx - 1, _frequency, 0);
        _type = type;
        _error = SdError.None;
        return true;
    }

    /// <summary>
    /// Reads block <paramref name="block"/> into <paramref name="data"/>, which must be 512 bytes long (CMD17). True when
    /// it did; false, with <see cref="Error"/> saying why, when the card is not open, the block is past its end, the span
    /// is not 512 bytes, or the card failed (then <paramref name="data"/> may hold part of it).
    /// </summary>
    public bool ReadBlock(uint block, Span<byte> data)
    {
        if (!Usable(block, data.Length))
        {
            return false;
        }

        var read = Expect(ReadSingle, Address(block, HighCapacity)) && Data(data);
        Deselect();
        return read;
    }

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, to block <paramref name="block"/> (CMD24), and waits until the card has
    /// written it. True once it has, and said so; false, with <see cref="Error"/> saying why, as <see cref="ReadBlock"/>
    /// says, or when the card could not write it.
    /// </summary>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        if (!Usable(block, data.Length))
        {
            return false;
        }

        var written = Expect(WriteSingle, Address(block, HighCapacity)) && Send(data) && Written();
        Deselect();
        return written;
    }

    /// <summary>
    /// The CRC7 of <paramref name="bytes"/>, 0 to 127: the remainder of the bits, most significant first, times x^7,
    /// divided by x^7 + x^3 + 1 (the specification's section 4.5). A command's is of its first 5 bytes: 0x4A for CMD0
    /// with 0, sent as 0x95; a CSD's of its first 15.
    /// </summary>
    public static byte Crc7(params ReadOnlySpan<byte> bytes)
    {
        // a byte at a time, with no loop over its bits (a loop LLVM may make a table of 256 bytes, which on the Uno is
        // RAM): the register shifted by one with the byte in, u, times x^7 and reduced with x^7 = x^3 + 1 is
        // u's upper half times x^4, plus n * x^3 + n where n is its two halves added, less x^7 once more
        var crc = 0;
        foreach (var value in bytes)
        {
            var u = ((crc << 1) ^ value) & 0xFF;
            var n = (u >> 4) ^ (u & 0x0F);
            crc = (u & 0xF0) ^ (n << 3) ^ n;
            if ((crc & 0x80) != 0)
            {
                crc ^= 0x89;
            }
        }

        return (byte)crc;
    }

    /// <summary>
    /// Writes the 6 bytes of <paramref name="command"/> (0 to 63) with <paramref name="argument"/> into
    /// <paramref name="frame"/> (at least 6 long), as the card takes it: 0x40 + the command, the argument's 4 bytes most
    /// significant first, then the CRC7 of those 5 shifted left with a 1 after it. CMD0 with 0 is 40 00 00 00 00 95.
    /// </summary>
    public static void Frame(int command, uint argument, Span<byte> frame)
    {
        frame[0] = (byte)(0x40 | (command & 0x3F));
        frame[1] = (byte)(argument >> 24);
        frame[2] = (byte)(argument >> 16);
        frame[3] = (byte)(argument >> 8);
        frame[4] = (byte)argument;
        frame[5] = (byte)((Crc7(frame[..5]) << 1) | 1);
    }

    /// <summary>
    /// The CRC16 a block of <paramref name="data"/> goes with, sent most significant byte first: CRC-16/XMODEM, of
    /// x^16 + x^12 + x^5 + 1 from 0 (the specification's section 4.5): 0x7FA1 for 512 bytes of 0xFF.
    /// </summary>
    public static ushort Crc16(params ReadOnlySpan<byte> data)
    {
        // a byte at a time: the eight steps of the division folded into shifts of the byte that leaves the register
        // (x ^ x >> 4, then the polynomial's x^12, x^5 and 1), so no loop over the bits and no table
        var crc = 0;
        foreach (var value in data)
        {
            var leaving = ((crc >> 8) ^ value) & 0xFF;
            leaving ^= leaving >> 4;
            crc = ((crc << 8) ^ (leaving << 12) ^ (leaving << 5) ^ leaving) & 0xFFFF;
        }

        return (ushort)crc;
    }

    /// <summary>
    /// How many blocks of 512 bytes a card has, from its 16-byte <paramref name="csd"/> (CMD9's): for CSD version 1.0
    /// (standard capacity), (C_SIZE + 1) * 2^(C_SIZE_MULT + 2) * 2^READ_BL_LEN bytes; for version 2.0 (high and extended
    /// capacity), (C_SIZE + 1) * 512 KB. 0 for a CSD shorter than 16 bytes, of another version (3.0 is an SDUC card's), or
    /// with a block length other than 512, 1024 or 2048.
    /// </summary>
    public static uint Blocks(ReadOnlySpan<byte> csd)
    {
        if (csd.Length < 16)
        {
            return 0;
        }

        var version = csd[0] >> 6;
        if (version == 1)
        {
            // C_SIZE, 22 bits at [69:48]
            var units = ((uint)(csd[7] & 0x3F) << 16) | ((uint)csd[8] << 8) | csd[9];
            return (units + 1) << 10;
        }

        // C_SIZE, 12 bits at [73:62]; C_SIZE_MULT, 3 bits at [49:47]; READ_BL_LEN, 4 bits at [83:80]
        var size = ((uint)(csd[6] & 0x03) << 10) | ((uint)csd[7] << 2) | ((uint)csd[8] >> 6);
        var multiplier = ((csd[9] & 0x03) << 1) | (csd[10] >> 7);
        var length = csd[5] & 0x0F;
        return version == 0 && length >= 9 && length <= 11 ? (size + 1) << (multiplier + 2 + length - 9) : 0;
    }

    /// <summary>
    /// What R1, a card's answer to a command that should have found it ready, says: None for 0; NoCard for a byte with
    /// bit 7 set (no answer: DO stayed high); Crc for bit 3 (the command's CRC was wrong); NotOpen for 0x01 alone (in
    /// idle state: the card has started again); Rejected for any other (illegal command, address, parameter or erase
    /// errors).
    /// </summary>
    public static SdError Response(byte r1)
    {
        if (r1 == 0)
        {
            return SdError.None;
        }

        if ((r1 & NoAnswer) != 0)
        {
            return SdError.NoCard;
        }

        if ((r1 & CommandCrcError) != 0)
        {
            return SdError.Crc;
        }

        return r1 == Idle ? SdError.NotOpen : SdError.Rejected;
    }

    /// <summary>
    /// Whether the 4 bytes of CMD8's answer after its R1 (R7: <paramref name="r7"/>) say that the card takes 2.7-3.6 V
    /// (voltage accepted, bits 11 to 8, 0001) and echo the check pattern 0xAA (bits 7 to 0): 00 00 01 AA.
    /// </summary>
    public static bool Accepted(ReadOnlySpan<byte> r7) => r7.Length >= 4 && (r7[2] & 0x0F) == 0x01 && r7[3] == 0xAA;

    /// <summary>
    /// What kind of version 2 card its OCR (<paramref name="ocr"/>, the 4 bytes of CMD58's answer after its R1, R3) says
    /// it is: Sdhc when bits 31 (started up) and 30 (CCS, card capacity status) are set, Sdsc when bit 31 alone is; None
    /// when bit 31 is clear (CCS means nothing yet), or the OCR is shorter than 4 bytes.
    /// </summary>
    public static SdCardType Kind(ReadOnlySpan<byte> ocr)
    {
        if (ocr.Length < 4 || (ocr[0] & 0x80) == 0)
        {
            return SdCardType.None;
        }

        return (ocr[0] & 0x40) != 0 ? SdCardType.Sdhc : SdCardType.Sdsc;
    }

    /// <summary>
    /// What a card's data response <paramref name="token"/>, the byte after a block written to it (xxx0sss1), says: None
    /// for sss 010 (taken: 0xE5, 0x05), Crc for 101 (refused: a CRC error, 0x0B), WriteError for 110 (refused: a write
    /// error, 0x0D); Rejected for any other byte (0xFF: none came).
    /// </summary>
    public static SdError DataResponse(byte token) => (token & 0x1F) switch
    {
        0x05 => SdError.None,
        0x0B => SdError.Crc,
        0x0D => SdError.WriteError,
        _ => SdError.Rejected,
    };

    /// <summary>
    /// What the byte a card sent instead of 0xFF while a read waited for its block says: None for the start token 0xFE
    /// (the block follows); Timeout for 0xFF (nothing came); for a data error token (0000xxxx), OutOfRange when its bit 3
    /// (out of range) is set and Rejected otherwise (bit 0 error, bit 1 card controller error, bit 2 card ECC failed);
    /// Rejected for any other byte.
    /// </summary>
    public static SdError ErrorToken(byte token)
    {
        if (token == StartBlock)
        {
            return SdError.None;
        }

        if (token == Released)
        {
            return SdError.Timeout;
        }

        return (token & 0xF8) == 0x08 ? SdError.OutOfRange : SdError.Rejected;
    }

    /// <summary>
    /// The address a read or a write of <paramref name="block"/> takes: the block itself on a card of high capacity
    /// (<paramref name="highCapacity"/>: SDHC, SDXC), its first byte (block * 512) on one of standard capacity.
    /// </summary>
    public static uint Address(uint block, bool highCapacity) => highCapacity ? block : block << 9;

    /// <summary>
    /// The start-up after CMD0's clocks, with the card selected: the card's type, with its blocks counted; None, with the
    /// error, when it does not start.
    /// </summary>
    private SdCardType Start()
    {
        // CMD0 until the card says it is idle: it is in SPI mode
        for (var step = 0; Command(GoIdle, 0) != Idle; step++)
        {
            if (step >= IdleSteps)
            {
                return Failed(SdError.NoCard);
            }

            Timing.DelayMilliseconds(1);
        }

        // CMD8: an illegal command for a version 1 card; a version 2 card echoes it (a second try for a garbled one)
        Span<byte> answer = stackalloc byte[4];
        var version = 0;
        for (var tries = 0; tries < 2 && version == 0; tries++)
        {
            var r1 = Command(InterfaceCondition, VoltageAndPattern);
            Receive(answer);
            if ((r1 & (NoAnswer | IllegalCommand)) == IllegalCommand)
            {
                version = 1;
            }
            else if (r1 == Idle && Accepted(answer))
            {
                version = 2;
            }
        }

        if (version == 0)
        {
            return Failed(SdError.Unusable);
        }

        // ACMD41 until the card has started up (R1 0): at least 1 s from the first
        for (var step = 0; ; step++)
        {
            Command(ApplicationCommand, 0);
            var r1 = Command(OperatingCondition, version == 2 ? HighCapacitySupport : 0);
            if (r1 == 0)
            {
                break;
            }

            if (r1 != Idle)
            {
                return Failed(SdError.Unusable);
            }

            if (step >= StartSteps)
            {
                return Failed(SdError.Timeout);
            }

            Timing.DelayMilliseconds(1);
        }

        // a version 2 card's capacity, from the OCR's CCS
        var type = SdCardType.Sd1;
        if (version == 2)
        {
            if (!Expect(ReadOcr, 0))
            {
                return SdCardType.None;
            }

            Receive(answer);
            type = Kind(answer);
            if (type == SdCardType.None)
            {
                return Failed(SdError.Unusable);
            }
        }

        if ((type != SdCardType.Sdhc && !Expect(BlockLength, BlockSize)) || (_crc && !Expect(CrcOnOff, 1)))
        {
            return SdCardType.None;
        }

        // the CSD, for the size
        Span<byte> csd = stackalloc byte[16];
        if (!Expect(SendCsd, 0) || !Data(csd))
        {
            return SdCardType.None;
        }

        _blocks = Blocks(csd);
        return _blocks == 0 ? Failed(SdError.Unusable) : type;
    }

    /// <summary>None, with <paramref name="error"/> as the error.</summary>
    private SdCardType Failed(SdError error)
    {
        _error = error;
        return SdCardType.None;
    }

    /// <summary>
    /// Whether the card can read or write <paramref name="block"/> from a span <paramref name="length"/> bytes long: the
    /// error None when it can, or why not.
    /// </summary>
    private bool Usable(uint block, int length)
    {
        _error = _type == SdCardType.None ? SdError.NotOpen
            : length != BlockSize ? SdError.BadLength
            : block >= _blocks ? SdError.OutOfRange
            : SdError.None;
        return _error == SdError.None;
    }

    /// <summary>Sends <paramref name="command"/>: true when its R1 is 0; false, with the error saying why, when not.</summary>
    private bool Expect(int command, uint argument)
    {
        var r1 = Command(command, argument);
        if (r1 == 0)
        {
            return true;
        }

        _error = r1 < 0 ? SdError.Timeout : Response((byte)r1);
        return false;
    }

    /// <summary>
    /// Selects the card and sends it <paramref name="command"/>: its R1 (a byte with bit 7 set when none came); -1 when
    /// the card was not ready for it in 300 ms. CMD0 goes without waiting: the card may not be in SPI mode yet.
    /// </summary>
    private readonly int Command(int command, uint argument)
    {
        Pin.Write(_cs - 1, false);
        var steps = command == GoIdle ? 0 : ReadySteps;
        if (Wait(true, steps) != Released && steps != 0)
        {
            return -1;
        }

        Span<byte> frame = stackalloc byte[6];
        Frame(command, argument, frame);
        Spi.Write(_bus, frame);
        var r1 = (int)Released;
        for (var i = 0; i < ResponseBytes && (r1 & NoAnswer) != 0; i++)
        {
            r1 = Byte();
        }

        return r1;
    }

    /// <summary>
    /// Waits for a block's start token, then reads the block into <paramref name="data"/> and its CRC16 (checked with
    /// <c>crc</c>): true when it came, and was right.
    /// </summary>
    private bool Data(Span<byte> data)
    {
        _error = ErrorToken((byte)Wait(false, ReadSteps));
        if (_error != SdError.None)
        {
            return false;
        }

        Receive(data);
        Span<byte> crc = stackalloc byte[2];
        Receive(crc);
        if (_crc && Crc16(data) != ((crc[0] << 8) | crc[1]))
        {
            _error = SdError.Crc;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Sends a block after CMD24's R1: a byte's gap, the start token, <paramref name="data"/> and its CRC16 (0xFFFF
    /// without <c>crc</c>); then waits while the card writes it. True when it took it and finished in 600 ms.
    /// </summary>
    private bool Send(ReadOnlySpan<byte> data)
    {
        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = Released;
        bytes[1] = StartBlock;
        Spi.Write(_bus, bytes[..2]);
        Spi.Write(_bus, data);
        int crc = _crc ? Crc16(data) : 0xFFFF;
        bytes[0] = (byte)(crc >> 8);
        bytes[1] = (byte)crc;
        bytes[2] = Released;
        Spi.Transfer(_bus, bytes, bytes);           // the CRC, and the data response comes back in the third byte
        _error = DataResponse(bytes[2]);
        if (_error != SdError.None)
        {
            return false;
        }

        // the card holds DO low while it writes
        if (Wait(true, WriteSteps) != Released)
        {
            _error = SdError.Timeout;
            return false;
        }

        return true;
    }

    /// <summary>
    /// After a write, CMD13: true when both bytes of its R2 are 0; false (WriteError) when the card says something went
    /// wrong while it wrote (some errors show only then).
    /// </summary>
    private bool Written()
    {
        var r1 = Command(SendStatus, 0);
        if (r1 == 0 && Byte() == 0)
        {
            return true;
        }

        _error = SdError.WriteError;
        return false;
    }

    /// <summary>
    /// Clocks out bytes of 0xFF, 10 us apart, until one reads 0xFF (<paramref name="ready"/>: DO released) or one does
    /// not (a token), at most <paramref name="steps"/> times after the first: the last byte read.
    /// </summary>
    private readonly int Wait(bool ready, int steps)
    {
        var value = Byte();
        for (var step = 0; step < steps && (value == Released) != ready; step++)
        {
            Timing.DelayMicroseconds(Step);
            value = Byte();
        }

        return value;
    }

    /// <summary>Chip select high, and one byte more, after which the card lets go of DO.</summary>
    private readonly void Deselect()
    {
        Pin.Write(_cs - 1, true);
        Byte();
    }

    /// <summary>One byte from the card, while 0xFF goes out.</summary>
    private readonly int Byte()
    {
        Span<byte> one = stackalloc byte[1];
        Receive(one);
        return one[0];
    }

    /// <summary>Fills <paramref name="data"/> from the card, while 0xFF goes out (DI high, as the card wants it).</summary>
    private readonly void Receive(Span<byte> data)
    {
        data.Fill(Released);
        Spi.Transfer(_bus, data, data);
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
