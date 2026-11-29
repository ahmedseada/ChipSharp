namespace ChipSharp.Tests.Components;

/// <summary>
/// A model of an MFRC522 and the cards in its field, for <see cref="Rc522LogicTests"/>: the SPI frames decoded as the
/// data sheet has them (8.1.2.3: an address byte with bit 7 for a read, the register in bits 6 to 1 and bit 0 zero;
/// a read's data one byte after its address byte, a 0x00 last), the registers the driver uses with their behaviour
/// (CommandReg's commands and PowerDown, ComIrqReg's Set1 bit, the FIFO and its level, BitFramingReg's StartSend,
/// Status2Reg's MFCrypto1On), and for Transceive and MFAuthent the cards' answers as ISO/IEC 14443-3 and MIFARE Classic
/// have them, each checked against the frame's CRC_A, which the model computes bit by bit (annex B), not as the driver
/// does. Two cards that answer different bytes at once collide (ErrorReg's CollErr); no answer is the timer's TimerIRq.
/// </summary>
internal sealed class Rc522Model : ISpiModel
{
    public const int CommandReg = 0x01, ComIrqReg = 0x04, ErrorReg = 0x06, Status2Reg = 0x08, FifoDataReg = 0x09,
        FifoLevelReg = 0x0A, ControlReg = 0x0C, BitFramingReg = 0x0D, CollReg = 0x0E, ModeReg = 0x11, TxModeReg = 0x12,
        RxModeReg = 0x13, TxControlReg = 0x14, TxAskReg = 0x15, ModWidthReg = 0x24, TModeReg = 0x2A, TPrescalerReg = 0x2B,
        TReloadRegH = 0x2C, TReloadRegL = 0x2D, VersionReg = 0x37;

    private readonly byte[] _registers = new byte[64];
    private readonly List<byte> _fifo = [];
    private int _command;
    private int _powerDown;

    public Rc522Model(byte version = 0x92)
    {
        Version = version;
        Reset();
    }

    /// <summary>What VersionReg reads.</summary>
    public byte Version { get; }

    /// <summary>When set, no chip: every byte back is this (0x00 a bus pulled low, 0xFF one floating high).</summary>
    public byte? Absent { get; init; }

    /// <summary>How many reads of CommandReg after a SoftReset still show PowerDown (the oscillator starting).</summary>
    public int StartReads { get; init; } = 1;

    /// <summary>The cards in the field.</summary>
    public List<Card> Cards { get; } = [];

    /// <summary>Every transfer as the driver sent it, and the pin changes and waits, in order.</summary>
    public List<string> Log { get; } = [];

    /// <summary>The frames the cards were sent (Transceive's FIFO), in order.</summary>
    public List<byte[]> Sent { get; } = [];

    public int this[int register] => _registers[register];

    public void Transfer(Span<byte> bytes)
    {
        Log.Add(Convert.ToHexString(bytes));
        if (Absent is { } level)
        {
            bytes.Fill(level);
            return;
        }

        Assert.Equal(0, bytes[0] & 1);
        if ((bytes[0] & 0x80) == 0)
        {
            // a write: the address byte, then the data, all to that register
            var register = bytes[0] >> 1;
            for (var i = 1; i < bytes.Length; i++)
            {
                Write(register, bytes[i]);
            }

            bytes.Clear();
            return;
        }

        // a read: each byte after the first is the register of the address byte before it; the last sent is 0x00
        Assert.Equal(0, bytes[^1]);
        var answer = new byte[bytes.Length];
        for (var i = 1; i < bytes.Length; i++)
        {
            Assert.Equal(0x80, bytes[i - 1] & 0x81);
            answer[i] = (byte)Read(bytes[i - 1] >> 1 & 0x3F);
        }

        answer.CopyTo(bytes);
    }

    public void Enable(bool high) => Log.Add(high ? "RST high" : "RST low");

    public void Wait(int microseconds) => Log.Add($"wait {microseconds}");

    private void Reset()
    {
        Array.Clear(_registers);
        _registers[CommandReg] = 0x20;
        _registers[ComIrqReg] = 0x14;
        _registers[ControlReg] = 0x10;
        _registers[CollReg] = 0xA0;
        _registers[ModeReg] = 0x3F;
        _registers[TxControlReg] = 0x80;
        _registers[VersionReg] = Version;
        _fifo.Clear();
        _command = 0;
    }

    private int Read(int register)
    {
        switch (register)
        {
            case CommandReg:
                return _registers[CommandReg] | (_powerDown-- > 0 ? 0x10 : 0);
            case FifoDataReg:
                if (_fifo.Count == 0)
                {
                    return 0;
                }

                var value = _fifo[0];
                _fifo.RemoveAt(0);
                return value;
            case FifoLevelReg:
                return _fifo.Count;
            default:
                return _registers[register];
        }
    }

    private void Write(int register, byte value)
    {
        switch (register)
        {
            case CommandReg:
                _registers[CommandReg] = (byte)(0x20 | (value & 0x0F));
                _command = value & 0x0F;
                if (_command == 0x0F)
                {
                    Reset();
                    _powerDown = StartReads;
                }
                else if (_command == 0x0E)
                {
                    Authenticate();
                }

                break;
            case ComIrqReg:
                _registers[ComIrqReg] = (byte)((value & 0x80) != 0 ? _registers[ComIrqReg] | (value & 0x7F)
                    : _registers[ComIrqReg] & ~value);
                break;
            case FifoLevelReg:
                if ((value & 0x80) != 0)
                {
                    _fifo.Clear();
                }

                break;
            case FifoDataReg:
                Assert.True(_fifo.Count < 64, "the FIFO holds 64 bytes");
                _fifo.Add(value);
                break;
            case BitFramingReg:
                _registers[BitFramingReg] = (byte)(value & 0x7F);
                if ((value & 0x80) != 0 && _command == 0x0C)
                {
                    Transceive(value & 0x07);
                }

                break;
            case Status2Reg:
                _registers[Status2Reg] = value;
                if ((value & 0x08) == 0)
                {
                    Cards.ForEach(card => card.Authenticated = -1);
                }

                break;
            default:
                _registers[register] = value;
                break;
        }
    }

    /// <summary>Transceive, started: the FIFO goes to the cards, and their answer comes back into it.</summary>
    private void Transceive(int lastBits)
    {
        var frame = _fifo.ToArray();
        _fifo.Clear();
        Sent.Add(frame);
        var answers = Cards.Select(card => card.Answer(frame, lastBits)).OfType<(byte[] Data, int Bits)>().ToList();
        _registers[ErrorReg] = 0;
        if (answers.Count == 0)
        {
            _registers[ComIrqReg] |= 0x01;                                 // TimerIRq: nothing answered
            return;
        }

        var data = answers[0].Data.ToArray();
        foreach (var other in answers.Skip(1))
        {
            if (!other.Data.SequenceEqual(answers[0].Data))
            {
                _registers[ErrorReg] = 0x08;                               // CollErr
                for (var i = 0; i < data.Length && i < other.Data.Length; i++)
                {
                    data[i] &= other.Data[i];                              // ValuesAfterColl 0: the bits after it 0
                }
            }
        }

        _fifo.AddRange(data);
        _registers[ControlReg] = (byte)(0x10 | answers[0].Bits);
        _registers[ComIrqReg] |= 0x30;                                     // RxIRq, IdleIRq
    }

    /// <summary>MFAuthent: a card of that UID, in the field and selected, checks the key of the block's sector.</summary>
    private void Authenticate()
    {
        var data = _fifo.ToArray();
        _fifo.Clear();
        Assert.Equal(12, data.Length);
        var card = Cards.FirstOrDefault(c => c.State == "active" && c.Uid[^4..].SequenceEqual(data[8..12]));
        if (card is not null && card.Authenticate(data[0], data[1], data[2..8]))
        {
            _registers[Status2Reg] |= 0x08;                                // MFCrypto1On
            _registers[ComIrqReg] |= 0x10;                                 // IdleIRq
        }
        else
        {
            _registers[ComIrqReg] |= 0x01;                                 // no answer to the token: TimerIRq
        }
    }

    /// <summary>The CRC_A of <paramref name="data"/> bit by bit, as ISO/IEC 14443-3 annex B defines it (0x8408 is x^16 + x^12 + x^5 + 1 reflected).</summary>
    public static ushort CrcBits(ReadOnlySpan<byte> data)
    {
        var crc = 0x6363;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x8408 : crc >> 1;
            }
        }

        return (ushort)crc;
    }

    /// <summary>A card of ISO/IEC 14443 A: its UID, SAK and state; a MIFARE Classic 1K's 64 blocks, new (every key FF).</summary>
    internal sealed class Card
    {
        private int _level;
        private int _writing = -1;

        public Card(byte[] uid, byte sak = 0x08)
        {
            Uid = uid;
            Sak = sak;
            for (var block = 0; block < 64; block++)
            {
                Blocks[block] = Rc522Model.IsTrailer(block)
                    ? [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x07, 0x80, 0x69, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]
                    : new byte[16];
            }
        }

        public byte[] Uid { get; }

        public byte Sak { get; }

        public byte[][] Blocks { get; } = new byte[64][];

        /// <summary>idle, ready, active or halt (ISO/IEC 14443-3 figure 7).</summary>
        public string State { get; set; } = "idle";

        /// <summary>The sector authenticated, or -1.</summary>
        public int Authenticated { get; set; } = -1;

        /// <summary>When set, the CRC_A of every answer with a CRC is wrong.</summary>
        public bool BadCrc { get; set; }

        /// <summary>The ATQA's first byte says the UID's size (bits 7 and 6: single, double, triple).</summary>
        private byte[] Atqa => [(byte)(Uid.Length == 4 ? 0x04 : Uid.Length == 7 ? 0x44 : 0x84), 0x00];

        /// <summary>The four bytes of each cascade level: the cascade tag 0x88 and three UID bytes, but at the last level.</summary>
        private List<byte[]> Levels => Uid.Length switch
        {
            4 => [Uid],
            7 => [[0x88, .. Uid[..3]], Uid[3..]],
            _ => [[0x88, .. Uid[..3]], [0x88, .. Uid[3..6]], Uid[6..]],
        };

        public (byte[] Data, int Bits)? Answer(byte[] frame, int lastBits)
        {
            if (lastBits == 7 && frame.Length == 1)
            {
                // REQA wakes an idle card, WUPA a halted one too
                if (frame[0] == 0x26 && State == "idle" || frame[0] == 0x52 && State is "idle" or "halt")
                {
                    State = "ready";
                    _level = 0;
                    return (Atqa, 0);
                }

                return null;
            }

            Assert.Equal(0, lastBits);
            var select = 0x93 + 2 * _level;
            if (State == "ready")
            {
                var level = Levels[_level];
                if (frame is [var sel, 0x20] && sel == select)
                {
                    return ([.. level, Xor(level)], 0);
                }

                if (frame.Length == 9 && frame[0] == select && frame[1] == 0x70 && CrcRight(frame)
                    && frame[2..6].SequenceEqual(level) && frame[6] == Xor(level))
                {
                    var more = _level < Levels.Count - 1;
                    if (more)
                    {
                        _level++;
                    }
                    else
                    {
                        State = "active";
                    }

                    return (WithCrc([(byte)(more ? 0x04 : Sak)]), 0);
                }

                State = "idle";
                return null;
            }

            if (State != "active" || !CrcRight(frame))
            {
                return null;
            }

            if (frame is [0x50, 0x00, _, _])
            {
                State = "halt";
                Authenticated = -1;
                return null;                                               // HLTA has no answer
            }

            if (frame is [0x30, var read, _, _])
            {
                return Authenticated == Sector(read) ? (WithCrc(Blocks[read]), 0) : ([0x04], 4);   // NAK
            }

            if (frame is [0xA0, var write, _, _])
            {
                _writing = Authenticated == Sector(write) ? write : -1;
                return _writing >= 0 ? ([0x0A], 4) : ([0x04], 4);
            }

            if (frame.Length == 18 && _writing >= 0)
            {
                Blocks[_writing] = frame[..16];
                _writing = -1;
                return ([0x0A], 4);
            }

            return null;
        }

        public bool Authenticate(byte command, byte block, byte[] key)
        {
            var trailer = Blocks[Sector(block) * 4 + 3];
            var right = command switch
            {
                0x60 => trailer[..6].SequenceEqual(key),
                0x61 => trailer[10..].SequenceEqual(key),
                _ => false,
            };
            if (!right)
            {
                State = "idle";                                            // a wrong key: the card stops answering
                return false;
            }

            Authenticated = Sector(block);
            return true;
        }

        private static int Sector(int block) => block / 4;

        private static byte Xor(byte[] bytes) => bytes.Aggregate((byte)0, (x, b) => (byte)(x ^ b));

        private static bool CrcRight(byte[] frame)
        {
            var crc = CrcBits(frame.AsSpan(0, frame.Length - 2));
            return frame[^2] == (byte)crc && frame[^1] == (byte)(crc >> 8);
        }

        private byte[] WithCrc(byte[] data)
        {
            var crc = CrcBits(data);
            if (BadCrc)
            {
                crc ^= 0x0100;
            }

            return [.. data, (byte)crc, (byte)(crc >> 8)];
        }
    }

    private static bool IsTrailer(int block) => (block & 3) == 3;
}
