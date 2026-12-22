using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An SD card (SD, SDHC or SDXC, the full-size card or a microSD) on a chip's own 4-bit SD bus (ChipSharp.Hardware's
/// <see cref="SdBus"/>: SDIO, SDMMC), several times faster than <see cref="SdCard"/> on an SPI bus: blocks of 512 bytes,
/// read and written by their number, as a file system wants them (<see cref="IBlockDevice"/>), so
/// <see cref="Fat{TDevice}"/> and <see cref="ExFat{TDevice}"/> run on it as on an <see cref="SdCard"/>:
/// <code>
/// var card = new SdCardSdio(clock: 44, command: 50, data0: 40, data1: 41, data2: 42, data3: 43);  // the WeAct H743's slot
/// Span&lt;byte&gt; sector = stackalloc byte[512];
/// if (card.Open())
/// {
///     var disk = new Fat&lt;SdCardSdio&gt;(card, sector);
///     if (disk.Mount() &amp;&amp; disk.Append("LOG.TXT", out var log)) { disk.Write(ref log, "hello\r\n"u8); disk.Close(ref log); }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Which chips: those whose target's file says <c>"sdBus": true</c>; <c>chipsharp check</c> refuses it on any other, and a
/// constant pin that is not one of the bus's. The pins and the wiring per board are in docs/components/sd-card-fat.md. All
/// six lines must be wired: the card is switched to four data lines. The command and data lines need pull-ups of 10 to 100
/// kOhm: a board's slot has them, and <see cref="SdBus.Open"/> turns the chip's own on for short wires. With data line 3
/// low when it is reset, a card would go into its SPI mode instead.
/// </para>
/// <para>
/// What it does is <see cref="SdCardSdioCore{TBus}"/>'s, which runs on .NET over any <see cref="ISdBus"/>.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program for a card that fails: the methods say false, <see cref="Error"/> why,
/// and <see cref="Result"/> what the bus said. The pins are checked when <see cref="Open"/> runs: one the chip's controller
/// cannot use stops the program with <see cref="SdBus.Open"/>'s message. A card made with <c>default</c> has no pins:
/// <see cref="Open"/> says false and touches nothing. The card's address on the bus is in the struct: a copy
/// (<see cref="Fat{TDevice}"/> keeps one) made before <see cref="Open"/> ran again is not open any more. Every method
/// waits, so an interrupt handler cannot call them.
/// </para>
/// </remarks>
public struct SdCardSdio : IBlockDevice
{
    private SdCardSdioCore<ChipSdBus> _core;

    /// <summary>
    /// A card on the SD bus of these pins (the card's CLK, CMD and DAT0 to DAT3), which are not touched yet.
    /// <paramref name="frequency"/> is the bus's clock once the card is open: at most 25_000_000, the cards' default
    /// speed (above it, 25 MHz); the chip makes the nearest it can at or below.
    /// </summary>
    public SdCardSdio(int clock, int command, int data0, int data1, int data2, int data3, int frequency = 25_000_000) =>
        _core = new SdCardSdioCore<ChipSdBus>(new ChipSdBus(clock, command, data0, data1, data2, data3), frequency);

    /// <inheritdoc cref="SdCardSdioCore{TBus}.Type"/>
    public readonly SdCardType Type => _core.Type;

    /// <inheritdoc cref="SdCardSdioCore{TBus}.BlockCount"/>
    public readonly uint BlockCount => _core.BlockCount;

    /// <inheritdoc cref="SdCardSdioCore{TBus}.Error"/>
    public readonly SdError Error => _core.Error;

    /// <inheritdoc cref="SdCardSdioCore{TBus}.Result"/>
    public readonly SdBusResult Result => _core.Result;

    /// <inheritdoc cref="SdCardSdioCore{TBus}.HighCapacity"/>
    public readonly bool HighCapacity => _core.HighCapacity;

    /// <inheritdoc cref="SdCardSdioCore{TBus}.Open"/>
    public bool Open() => _core.Open();

    /// <inheritdoc cref="SdCardSdioCore{TBus}.ReadBlock"/>
    public bool ReadBlock(uint block, Span<byte> data) => _core.ReadBlock(block, data);

    /// <inheritdoc cref="SdCardSdioCore{TBus}.WriteBlock"/>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data) => _core.WriteBlock(block, data);
}

/// <summary>
/// The card's side of <see cref="SdCardSdio"/> over any <see cref="ISdBus"/>: which commands start a card, read and write
/// its blocks, and what its answers say.
/// </summary>
/// <remarks>
/// <para>
/// Where the protocol is from. The SD Association's Physical Layer Simplified Specification is what defines it; it is
/// offered for download only against accepting its licence, so it was not read for this driver. The facts below are cited
/// from documents that anyone can read: [ATP] ATP Electronics, "ATP UHS-I microSD Memory Card Specification",
/// AF8GUD3-WAAIX, revision 1.6_IT, a card maker's own account of the protocol; [VIK] Viking Technology, "SDHC/SDXC UHS104
/// SD Cards" datasheet, PSSD3xxxxCxxxxxC, revision A (April 3, 2017); and [RM0383] ST's STM32F411 reference manual, Rev 4,
/// 21.4 and 21.5. CMD8's argument and the 500 ms an SDXC card may take to write are those <see cref="SdCard"/> has and
/// cites.
/// </para>
/// <para>
/// <see cref="Open"/>, with one data line and a clock below 400 kHz until the card has its address ([ATP] 4.3: 100 to 400
/// kHz): 2 ms with the clock running (at least 74 clocks before the first command, [ATP] 2.1); CMD0, which resets the
/// card, and CMD8, which says 2.7-3.6 V and which a card of version 1 does not answer ([ATP] 6.6.1; [VIK] 4.3); ACMD41,
/// CMD55 and then CMD41, with the voltages 2.7-3.6 V (the OCR's bits 15 to 23, [VIK] table 5-2) and, on a card that
/// answered CMD8, HCS, until the card says it has started up, up to 2 s (the card has 1 s: [ATP] 6.6.2); CMD2, which makes
/// it name itself, and CMD3, which gives its address, RCA; CMD9 for the CSD, whose size fields give
/// <see cref="BlockCount"/> (<see cref="SdCard.Blocks"/>); CMD7, which selects it; ACMD6, which gives it four data lines
/// ([RM0383] 21.4.9: only after CMD7), and the bus too; CMD16, 512-byte blocks, on a card of standard capacity; then the
/// bus's clock at the frequency asked for, at most 25 MHz ([ATP] 4.3, default speed), and CMD13 until the card is ready.
/// No high-speed mode (CMD6), no 1.8 V.
/// </para>
/// <para>
/// <see cref="ReadBlock"/> is CMD17 and <see cref="WriteBlock"/> CMD24, with the block's number on a card of high capacity
/// and its first byte's on one of standard capacity ([ATP] tables 6-2-4 and 6-2-5, <see cref="SdCard.Address"/>). A write
/// is done only when all of this went well: the card took the command with no error in its status, said that the block's
/// CRC was right, let go of data line 0, and then answered CMD13 with no error, ready for data and back in its transfer
/// state ([RM0383] 21.4.5; [ATP] table 6-5-1). The card forgets an error once it has told it ("clear by read"), so an
/// answer to that CMD13 that comes damaged makes the write a failed one, not one to ask about again.
/// </para>
/// <para>
/// After a block that failed, CMD13 finds out where the card is, CMD12 stops it if it still sends or waits for data, and
/// it is waited for until it is back in its transfer state, so that the next block can work. Nothing is tried again by
/// itself. The waits, besides the bus's own: 600 ms for a card to be ready again.
/// </para>
/// </remarks>
public struct SdCardSdioCore<TBus> : IBlockDevice where TBus : struct, ISdBus
{
    private const int BlockSize = 512;
    private const int IdentificationFrequency = 390_000;    // below 400 kHz, whatever the crystal's error
    private const int FastestFrequency = 25_000_000;        // the cards' default speed

    // the commands ([ATP] 6.2.3; an ACMD is CMD55, then the command)
    private const int GoIdle = 0;                   // CMD0, GO_IDLE_STATE: reset
    private const int AllSendCid = 2;               // CMD2, ALL_SEND_CID: R2, the card's name
    private const int SendAddress = 3;              // CMD3, SEND_RELATIVE_ADDR: R6, the address it chose
    private const int SetBusWidth = 6;              // ACMD6, SET_BUS_WIDTH: argument 2, four lines
    private const int SelectCard = 7;               // CMD7, SELECT_CARD: R1b
    private const int InterfaceCondition = 8;       // CMD8, SEND_IF_COND: R7
    private const int SendCsd = 9;                  // CMD9, SEND_CSD: R2
    private const int StopTransmission = 12;        // CMD12, STOP_TRANSMISSION: R1b
    private const int SendStatus = 13;              // CMD13, SEND_STATUS: R1
    private const int BlockLength = 16;             // CMD16, SET_BLOCKLEN: R1
    private const int ReadSingle = 17;              // CMD17, READ_SINGLE_BLOCK: R1
    private const int WriteSingle = 24;             // CMD24, WRITE_BLOCK: R1
    private const int OperatingCondition = 41;      // ACMD41, SD_SEND_OP_COND: R3, the OCR
    private const int ApplicationCommand = 55;      // CMD55, APP_CMD: R1

    private const uint VoltageAndPattern = 0x1AA;   // CMD8's argument, as SdCard's: 2.7-3.6 V, the pattern 0xAA
    private const uint AnswerBits = 0xFFF;          // what R7 gives back of it
    private const uint Voltages = 0x00FF8000;       // the OCR's bits 15 to 23: 2.7-3.6 V ([VIK] table 5-2)
    private const uint HighCapacityBit = 0x40000000; // HCS in ACMD41's argument, CCS in the OCR: bit 30
    private const uint StartedUp = 0x80000000;      // the OCR's bit 31
    private const uint FourLines = 2;               // ACMD6's argument ([ATP] table 6-2-11)

    // the card status, R1 ([ATP] table 6-5-1, [RM0383] table 101)
    private const uint OutOfRange = 1u << 31;
    private const uint WriteProtected = 1u << 26;   // WP_VIOLATION
    private const uint Locked = 1u << 25;           // CARD_IS_LOCKED: it has a password
    private const uint AddressError = 1u << 13;     // the status's ERROR where R6 has it ([RM0383] 21.5.8)
    // OUT_OF_RANGE to LOCK_UNLOCK_FAILED (31-24), CARD_ECC_FAILED, CC_ERROR, ERROR (21-19), CSD_OVERWRITE (16). Not
    // COM_CRC_ERROR and ILLEGAL_COMMAND (23, 22): they are of the command before, and one the card refuses for either has
    // no answer at all ([ATP] 6.8.3)
    private const uint Errors = 0xFF390000;
    private const uint ReadyForData = 1u << 8;
    private const uint ExpectsApplication = 1u << 5; // APP_CMD
    private const uint Transfer = 4;                // CURRENT_STATE, bits 12 to 9: tran
    private const uint SendingData = 5;             // data
    private const uint ReceivingData = 6;           // rcv

    private const int WakeTries = 10;               // 10 ms apart: a card whose supply has just come up
    private const int StartSteps = 2_000;           // ACMD41: at least 2 s, 1 ms a step
    private const int ReadySteps = 6_000;           // ready again: at least 600 ms, 100 us a step
    private const int ReadyStep = 100;
    private const int Tries = 3;                    // of a command that has nothing to lose

    private readonly TBus _bus;
    private readonly int _frequency;
    private uint _blocks;
    private uint _address;                          // the RCA in bits 31 to 16, as the commands take it
    private SdCardType _type;
    private SdError _error;
    private SdBusResult _result;

    /// <summary>A card on <paramref name="bus"/>, whose clock is at most <paramref name="frequency"/> once it is open.</summary>
    public SdCardSdioCore(TBus bus, int frequency = FastestFrequency)
    {
        _bus = bus;
        _frequency = frequency > FastestFrequency ? FastestFrequency : frequency;
    }

    /// <summary>What kind of card <see cref="Open"/> found; <see cref="SdCardType.None"/> before it has.</summary>
    public readonly SdCardType Type => _type;

    /// <summary>
    /// How many blocks of 512 bytes the card has, from its CSD; 0 before <see cref="Open"/> has succeeded.
    /// </summary>
    public readonly uint BlockCount => _blocks;

    /// <summary>
    /// Why the last <see cref="Open"/>, <see cref="ReadBlock"/> or <see cref="WriteBlock"/> failed; None after one that did
    /// not. NoCard: nothing answered. Crc: an answer or a block came damaged, or the card said so of the one it was sent (a
    /// data line that is not wired shows this way, at the first block). Timeout: the card, or the chip's controller
    /// (<see cref="Result"/> says which), did not finish in time.
    /// </summary>
    public readonly SdError Error => _error;

    /// <summary>What the bus said of the last command or block that decided <see cref="Error"/>.</summary>
    public readonly SdBusResult Result => _result;

    /// <summary>Whether the card is of high or extended capacity (SDHC, SDXC).</summary>
    public readonly bool HighCapacity => _type == SdCardType.Sdhc;

    /// <summary>
    /// Starts the bus and the card, finds what kind it is and how many blocks it has, and runs the bus with four data
    /// lines at the frequency the card was made with. True when the card is ready for <see cref="ReadBlock"/> and
    /// <see cref="WriteBlock"/>; false, with <see cref="Error"/> saying why, when there is none (after some 0.2 s), it does
    /// not start up (after 2 to 4 s), or it is not one this driver takes. Opening it again starts it again.
    /// </summary>
    public bool Open()
    {
        _type = SdCardType.None;
        _blocks = 0;
        _address = 0;
        _result = SdBusResult.Done;
        _error = SdError.None;
        if (!_bus.Open())
        {
            return Failed(SdError.NoCard);
        }

        _bus.Clock(IdentificationFrequency);
        _bus.Delay(2_000);
        var type = StartUp();
        if (type == SdCardType.None || !Identify() || !Prepare(type))
        {
            _blocks = 0;
            return false;
        }

        _type = type;
        return true;
    }

    /// <summary>
    /// Reads block <paramref name="block"/> into <paramref name="data"/>, which must be 512 bytes long. True when it did;
    /// false, with <see cref="Error"/> saying why, when the card is not open, the block is past its end, the span is not 512
    /// bytes, or the card or the bus failed (then <paramref name="data"/> may hold part of it).
    /// </summary>
    public bool ReadBlock(uint block, Span<byte> data)
    {
        if (!Usable(block, data.Length))
        {
            return false;
        }

        _result = _bus.Read(ReadSingle, SdCard.Address(block, HighCapacity), data);
        return Taken(SdError.Rejected);
    }

    /// <summary>
    /// Writes <paramref name="data"/>, 512 bytes, to block <paramref name="block"/>, and waits until the card has written it.
    /// True once it has, and said that nothing went wrong; false, with <see cref="Error"/> saying why, as
    /// <see cref="ReadBlock"/> says, or when the card could not write it: the block may then hold the old bytes or the new.
    /// </summary>
    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        if (!Usable(block, data.Length))
        {
            return false;
        }

        _result = _bus.Write(WriteSingle, SdCard.Address(block, HighCapacity), data);
        if (!Taken(SdError.WriteError))
        {
            return false;
        }

        _error = Ready(1, SdError.WriteError);
        if (_error == SdError.None)
        {
            return true;
        }

        Recover();
        return false;
    }

    /// <summary>
    /// CMD0, CMD8 and ACMD41 until the card has started up: its type; None, with the error, when it does not.
    /// </summary>
    private SdCardType StartUp()
    {
        var version = Wake();
        if (version == 0)
        {
            return SdCardType.None;
        }

        // the same argument every time ([ATP] 6.6.3)
        var argument = version == 2 ? Voltages | HighCapacityBit : Voltages;
        var misses = 0;
        for (var step = 0; ; step++)
        {
            _result = _bus.Command(ApplicationCommand, 0, SdResponse.Short);
            if (_result == SdBusResult.Done)
            {
                _result = _bus.Command(OperatingCondition, argument, SdResponse.ShortNoCrc);
            }

            if (_result == SdBusResult.Done)
            {
                misses = 0;
                var condition = _bus.Response(0);
                if ((condition & StartedUp) != 0)
                {
                    return version == 1 ? SdCardType.Sd1
                        : (condition & HighCapacityBit) != 0 ? SdCardType.Sdhc
                        : SdCardType.Sdsc;
                }
            }
            else if (++misses >= Tries)
            {
                // a card that answers CMD55 or CMD8 but not this is no SD memory card for this supply
                Failed(_result == SdBusResult.NoResponse ? SdError.Unusable : Reason(_result));
                return SdCardType.None;
            }

            if (step >= StartSteps)
            {
                Failed(SdError.Timeout);
                return SdCardType.None;
            }

            _bus.Delay(1_000);
        }
    }

    /// <summary>
    /// Resets the card until it answers: 2 for one that gives CMD8's argument back, 1 for one that does not know CMD8 but
    /// takes CMD55; 0, with the error, for none.
    /// </summary>
    private int Wake()
    {
        var error = SdError.NoCard;
        for (var step = 0; step < WakeTries; step++)
        {
            if (step != 0)
            {
                _bus.Delay(10_000);
            }

            Reset();
            // twice: a version 2 card that lost one would be taken for a version 1 card
            for (var tries = 0; tries < 2; tries++)
            {
                _result = _bus.Command(InterfaceCondition, VoltageAndPattern, SdResponse.Short);
                if (_result != SdBusResult.NoResponse)
                {
                    break;
                }
            }

            if (_result == SdBusResult.Done)
            {
                if ((_bus.Response(0) & AnswerBits) == VoltageAndPattern)
                {
                    return 2;
                }

                error = SdError.Unusable;
                continue;
            }

            if (_result == SdBusResult.NoResponse)
            {
                Reset();                            // the card may have CMD8 down as an illegal command
                _result = _bus.Command(ApplicationCommand, 0, SdResponse.Short);
                if (_result == SdBusResult.Done && (_bus.Response(0) & ExpectsApplication) != 0)
                {
                    return 1;
                }
            }

            error = _result == SdBusResult.Done ? SdError.Unusable : Reason(_result);
        }

        Failed(error);
        return 0;
    }

    /// <summary>CMD0, which no card answers, and 1 ms.</summary>
    private readonly void Reset()
    {
        _bus.Command(GoIdle, 0, SdResponse.None);
        _bus.Delay(1_000);
    }

    /// <summary>CMD2 and CMD3 for the card's address, and CMD9 for its size.</summary>
    private bool Identify()
    {
        _result = _bus.Command(AllSendCid, 0, SdResponse.Long);
        if (_result != SdBusResult.Done)
        {
            return Failed(Reason(_result));
        }

        // R6: the address in bits 31 to 16; 0 is every card's before it has one, so another is asked for
        for (var tries = 0; _address == 0; tries++)
        {
            if (tries >= Tries)
            {
                return Failed(SdError.Unusable);
            }

            _result = _bus.Command(SendAddress, 0, SdResponse.Short);
            if (_result != SdBusResult.Done)
            {
                return Failed(Reason(_result));
            }

            var answer = _bus.Response(0);
            if ((answer & AddressError) != 0)
            {
                return Failed(SdError.Unusable);
            }

            _address = answer & 0xFFFF0000;
        }

        _result = _bus.Command(SendCsd, _address, SdResponse.Long);
        if (_result != SdBusResult.Done)
        {
            return Failed(Reason(_result));
        }

        Span<byte> csd = stackalloc byte[16];       // its bits 127 to 120 first
        for (var i = 0; i < 16; i++)
        {
            csd[i] = (byte)(_bus.Response(3 - (i >> 2)) >> (24 - 8 * (i & 3)));
        }

        _blocks = SdCard.Blocks(csd);
        return _blocks != 0 || Failed(SdError.Unusable);
    }

    /// <summary>Selects the card, gives it and the bus four data lines, and runs the bus at its frequency.</summary>
    private bool Prepare(SdCardType type)
    {
        if (!Expect(SelectCard, _address, SdResponse.ShortBusy))
        {
            return false;
        }

        if ((_bus.Response(0) & Locked) != 0)
        {
            return Failed(SdError.Unusable);
        }

        if (!Expect(ApplicationCommand, _address, SdResponse.Short) || !Expect(SetBusWidth, FourLines, SdResponse.Short))
        {
            return false;
        }

        _bus.Width(4);
        if (type != SdCardType.Sdhc && !Expect(BlockLength, BlockSize, SdResponse.Short))
        {
            return false;
        }

        _bus.Clock(_frequency);
        var error = Ready(Tries, SdError.Rejected);
        return error == SdError.None || Failed(error);
    }

    /// <summary>
    /// Whether the card can read or write <paramref name="block"/> from a span <paramref name="length"/> bytes long: the
    /// error None when it can, or why not.
    /// </summary>
    private bool Usable(uint block, int length)
    {
        _result = SdBusResult.Done;
        _error = _type == SdCardType.None ? SdError.NotOpen
            : length != BlockSize ? SdError.BadLength
            : block >= _blocks ? SdError.OutOfRange
            : SdError.None;
        return _error == SdError.None;
    }

    /// <summary>Sends a command whose answer is R1: true when it came with no error in it.</summary>
    private bool Expect(int command, uint argument, SdResponse response)
    {
        _result = _bus.Command(command, argument, response);
        var error = _result == SdBusResult.Done ? Refusal(_bus.Response(0) & ~Locked, SdError.Rejected) : Reason(_result);
        return error == SdError.None || Failed(error);
    }

    /// <summary>
    /// What became of the block just read or written: true when the bus was right and the card's answer to the command has
    /// no error; otherwise false, with the error (the card's own first: a block it refused never comes), and the card
    /// brought back.
    /// </summary>
    private bool Taken(SdError other)
    {
        var answered = _result != SdBusResult.NoResponse && _result != SdBusResult.ResponseCrc;
        _error = answered ? Refusal(_bus.Response(0), other) : SdError.None;
        if (_error == SdError.None)
        {
            _error = Reason(_result);
        }

        if (_error == SdError.None)
        {
            return true;
        }

        Recover();
        return false;
    }

    /// <summary>
    /// CMD13 until the card is ready for data and in its transfer state: None when it is; the error its status has,
    /// <paramref name="other"/> for one with no name of its own; Timeout after 600 ms; the bus's error when
    /// <paramref name="tries"/> answers did not come right.
    /// </summary>
    private SdError Ready(int tries, SdError other)
    {
        var misses = 0;
        for (var step = 0; ; step++)
        {
            _result = _bus.Command(SendStatus, _address, SdResponse.Short);
            if (_result == SdBusResult.Done)
            {
                var status = _bus.Response(0);
                var error = Refusal(status, other);
                if (error != SdError.None)
                {
                    return error;
                }

                if ((status & ReadyForData) != 0 && State(status) == Transfer)
                {
                    return SdError.None;
                }
            }
            else if (++misses >= tries)
            {
                return Reason(_result);
            }

            if (step >= ReadySteps)
            {
                return SdError.Timeout;
            }

            _bus.Delay(ReadyStep);
        }
    }

    /// <summary>
    /// After a block that failed: the card back in its transfer state, with CMD12 when it still sends or waits for data;
    /// what it says of errors is dropped, as <see cref="Error"/> has the first already.
    /// </summary>
    private readonly void Recover()
    {
        var misses = 0;
        for (var step = 0; step < ReadySteps && misses < Tries; step++)
        {
            if (_bus.Command(SendStatus, _address, SdResponse.Short) == SdBusResult.Done)
            {
                var status = _bus.Response(0);
                var state = State(status);
                if (state == Transfer && (status & ReadyForData) != 0)
                {
                    return;
                }

                if (state is SendingData or ReceivingData)
                {
                    _bus.Command(StopTransmission, 0, SdResponse.ShortBusy);
                }
            }
            else
            {
                misses++;
            }

            _bus.Delay(ReadyStep);
        }
    }

    /// <summary>False, with <paramref name="error"/> as the error.</summary>
    private bool Failed(SdError error)
    {
        _error = error;
        return false;
    }

    /// <summary>
    /// What a card's status (R1) says went wrong: None, OutOfRange, WriteError for a block that is write protected, or
    /// <paramref name="other"/>.
    /// </summary>
    private static SdError Refusal(uint status, SdError other) =>
        (status & Errors) == 0 ? SdError.None
        : (status & OutOfRange) != 0 ? SdError.OutOfRange
        : (status & WriteProtected) != 0 ? SdError.WriteError
        : other;

    /// <summary>What the bus's result is as the card's error.</summary>
    private static SdError Reason(SdBusResult result) => result switch
    {
        SdBusResult.Done => SdError.None,
        SdBusResult.NoResponse => SdError.NoCard,
        SdBusResult.ResponseCrc or SdBusResult.DataCrc => SdError.Crc,
        _ => SdError.Timeout,
    };

    /// <summary>CURRENT_STATE, bits 12 to 9 of the card's status.</summary>
    private static uint State(uint status) => (status >> 9) & 15;
}
