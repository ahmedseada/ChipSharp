namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An SD card of high capacity (SDHC, SDXC) on an SPI bus, in the cards' SPI mode, its blocks those of a disk image, as
/// tools/rp2040-sim/devices/sd-card.mjs models it: the SD Association's Physical Layer Simplified Specification (version
/// 9.10), chapter 7, as far as SdCard.cs (ChipSharp.Components, which cites it) and FAT need, one block a command:
/// <code>
/// CMD0   reset: SPI mode, in the idle state (R1 01h)      CMD8   the voltage and pattern, echoed (R7)
/// CMD55, ACMD41   start up: ready 5 ms after the first with HCS set, never without it
/// CMD58  the OCR: started up, high capacity (R3)          CMD59  the check of every CRC, on or off
/// CMD9   the CSD, version 2.0: (C_SIZE + 1) x 512 KB      CMD16  taken, and ignored: blocks are 512 bytes
/// CMD13  the status, no error (R2)
/// CMD17  a block: FEh, its 512 bytes and CRC16, 100 us after the command
/// CMD24  a block written: E5h once it is all there, then DO low for 250 us
/// </code>
/// Every answer comes one byte after its command. Any other command, and any but the first two rows' (and CMD58, CMD59)
/// before the card has started, is illegal (R1 bit 2); a block past the end is a parameter error (bit 6); a wrong CRC7 is
/// bit 3, checked on CMD0 and CMD8, and on every command once CMD59 says so, as a written block's CRC16 is then. The times
/// are the model's own, well within the specification's bounds. Chip select high ends a command. What it does not model:
/// the 74 clocks a card wants before CMD0, its detachment of DO, standard capacity cards, erases and many blocks in one
/// command. It is written from SdCard.cs's citations and the proven drivers' behaviour; no real card checked it.
/// <para>
/// It prints, with the bus's name before it:
/// <code>
/// SPI0 SD card ready, 8192 KB                         it has started
/// SPI0 SD card write block 2048                       a block written
/// SPI0 SD card a clock of 4000000 Hz before it is ready: at most 400000        once
/// SPI0 SD card read 123 blocks, wrote 0               at the end of the run
/// </code>
/// The image (--spi 0=sdcard@PB2=card.img) is an ordinary file, read a block at a time, so a big one costs nothing; the
/// blocks past its last whole 512 KB are not on the card. What the program writes goes into the file when the run ends.
/// </para>
/// </summary>
public sealed class SdCard : ISpiDevice
{
    private const int Block = 512;
    private const int Unit = 1024; // blocks: what a version 2.0 CSD counts in
    private const double StartNanoseconds = 5e6, ReadNanoseconds = 100e3, WriteNanoseconds = 250e3;
    private const int Idle = 0x01, Illegal = 0x04, CrcError = 0x08, Parameter = 0x40;

    private readonly string _file;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly FileStream _image;
    private readonly long _units;
    private readonly Dictionary<long, byte[]> _written = []; // the blocks the program wrote, until the end of the run
    private readonly List<long> _writtenOrder = [];
    private int _reads;
    private int _writes;
    private bool _spi; // it takes no command but CMD0 before that one
    private bool _ready;
    private double? _startsAt; // when it has started: some time after the first ACMD41 with HCS
    private bool _application; // the last command was CMD55
    private bool _checks;
    private bool _warned;
    private double _busyUntil;
    private List<byte> _command = [];
    private List<Answer> _answer = []; // the bytes it sends next: each a byte, or a block that comes at a time
    private Writing? _writing; // a block being sent to it, its bytes from the start token on

    public SdCard(string file, SimulatedChip chip, Action<string> report)
    {
        _file = file;
        _chip = chip;
        _report = report;
        _image = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _units = Math.Min(_image.Length / (Unit * Block), 0x3FFFFF);
        Reset();
        Deselect();
    }

    public string Name => "SD card";

    /// <summary>Why a file cannot be a card's image: null when it can.</summary>
    public static string? ImageError(string file)
    {
        try
        {
            if (Directory.Exists(file))
            {
                return "is no ordinary file";
            }

            using var handle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return handle.Length < Unit * Block ? "is smaller than 512 KB, the least a card of this kind has" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "cannot be read";
        }
    }

    /// <summary>One byte from the bus while chip select is low; the byte the card sends back meanwhile.</summary>
    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (!_ready && hertz > 400_000 && !_warned)
        {
            _warned = true;
            _report($"SD card a clock of {hertz} Hz before it is ready: at most 400000");
        }

        var sent = Next();
        if (_writing is not null)
        {
            Take(value);
        }
        else if (_command.Count > 0 || (value & 0xC0) == 0x40)
        {
            _command.Add(value);
            if (_command.Count == 6)
            {
                var command = _command.ToArray();
                _command = [];
                Run(command);
            }
        }

        return sent;
    }

    /// <summary>Chip select high: what was being sent, either way, is over.</summary>
    public void Deselect()
    {
        _command = [];
        _answer = [];
        _writing = null;
    }

    /// <summary>The end of the run: what the program wrote goes into the image.</summary>
    public void Finish()
    {
        _report($"SD card read {_reads} blocks, wrote {_writes}");
        _image.Dispose();
        if (_written.Count > 0)
        {
            using var image = new FileStream(_file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            foreach (var number in _writtenOrder)
            {
                image.Position = number * Block;
                image.Write(_written[number]);
            }
        }
    }

    // The CRC7 of a command or a CSD, sent as its seven bits and a 1.
    private static int Crc7(IEnumerable<byte> bytes)
    {
        var crc = 0;
        foreach (var value in bytes)
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                var output = ((crc >> 6) ^ (value >> bit)) & 1;
                crc = ((crc << 1) & 0x7F) ^ (output != 0 ? 0x09 : 0);
            }
        }

        return (crc << 1) | 1;
    }

    // The CRC16 of a block, its two bytes.
    private static byte[] Crc16(IEnumerable<byte> bytes)
    {
        var crc = 0;
        foreach (var value in bytes)
        {
            crc ^= value << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = ((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)) & 0xFFFF;
            }
        }

        return [(byte)(crc >> 8), (byte)crc];
    }

    // A block of data as the card sends it: the start token, the bytes, their CRC16.
    private static IEnumerable<Answer> Token(byte[] data) =>
        new byte[] { 0xFE }.Concat(data).Concat(Crc16(data)).Select(value => new Answer(value, null));

    private void Reset()
    {
        _ready = false;
        _startsAt = null;
        _application = false;
        _checks = false;
    }

    private byte Next()
    {
        if (_answer.Count == 0)
        {
            return _chip.Nanoseconds < _busyUntil ? (byte)0x00 : (byte)0xFF;
        }

        var first = _answer[0];
        if (first.Later is null)
        {
            _answer.RemoveAt(0);
            return first.Value;
        }

        if (_chip.Nanoseconds < first.Later.Value.At)
        {
            return 0xFF;
        }

        _answer.RemoveAt(0);
        _answer.InsertRange(0, first.Later.Value.Bytes);
        var next = _answer[0];
        _answer.RemoveAt(0);
        return next.Value;
    }

    // A command's six bytes: its answer, a byte after it.
    private void Run(byte[] frame)
    {
        var index = frame[0] & 0x3F;
        var argument = (uint)((frame[1] << 24) | (frame[2] << 16) | (frame[3] << 8) | frame[4]);
        if (!_spi && index != 0)
        {
            return;
        }

        var application = _application;
        _application = false;
        if ((_checks || index == 0 || index == 8) && Crc7(frame.Take(5)) != frame[5])
        {
            if (_spi)
            {
                Say(CrcError);
            }

            return;
        }

        var past = argument >= _units * Unit;
        if (application && index == 41)
        {
            if ((argument & 0x40000000) != 0)
            {
                _startsAt ??= _chip.Nanoseconds + StartNanoseconds;
            }

            if (!_ready && _startsAt is { } startsAt && _chip.Nanoseconds >= startsAt)
            {
                _ready = true;
                _report($"SD card ready, {_units * Unit / 2} KB");
            }

            Say(0);
            return;
        }

        switch (index)
        {
            case 0:
                _spi = true;
                Reset();
                Say(0);
                return;
            case 8:
                Say(0, 0, 0, (byte)((argument >> 8) & 0x0F), (byte)argument);
                return;
            case 55:
                _application = true;
                Say(0);
                return;
            case 58:
                Say(0, _ready ? (byte)0xC0 : (byte)0x00, 0xFF, 0x80, 0x00);
                return;
            case 59:
                _checks = (argument & 1) != 0;
                Say(0);
                return;
        }

        if (!_ready)
        {
            Say(Illegal);
            return;
        }

        switch (index)
        {
            case 9:
                Say(0, [new Answer(0xFF, null), .. Token(Csd())]);
                return;
            case 13:
                Say(0, 0x00);
                return;
            case 16:
                Say(0);
                return;
            case 17:
                if (past)
                {
                    Say(Parameter);
                    return;
                }

                _reads++;
                Say(0, [new Answer(0, (_chip.Nanoseconds + ReadNanoseconds, [.. Token(ReadBlock(argument))]))]);
                return;
            case 24:
                if (past)
                {
                    Say(Parameter);
                    return;
                }

                _writing = new Writing(argument);
                Say(0);
                return;
            default:
                Say(Illegal);
                return;
        }
    }

    // An answer: R1, with the idle bit while the card has not started, then the bytes after it.
    private void Say(int r1, params byte[] after) => Say(r1, [.. after.Select(value => new Answer(value, null))]);

    private void Say(int r1, List<Answer> after) =>
        _answer = [new Answer(0xFF, null), new Answer((byte)(r1 | (_ready ? 0 : Idle)), null), .. after];

    // A block being written to it: nothing before its start token counts.
    private void Take(byte value)
    {
        var writing = _writing!;
        if (writing.Bytes is null)
        {
            if (value == 0xFE)
            {
                writing.Bytes = [];
            }

            return;
        }

        writing.Bytes.Add(value);
        if (writing.Bytes.Count < Block + 2)
        {
            return;
        }

        var data = writing.Bytes.Take(Block).ToArray();
        var crc = Crc16(data);
        _writing = null;
        if (_checks && (crc[0] != writing.Bytes[Block] || crc[1] != writing.Bytes[Block + 1]))
        {
            _answer = [new Answer(0xEB, null)];
            return;
        }

        if (!_written.ContainsKey(writing.Block))
        {
            _writtenOrder.Add(writing.Block);
        }

        _written[writing.Block] = data;
        _writes++;
        _answer = [new Answer(0xE5, null)];
        _busyUntil = _chip.Nanoseconds + WriteNanoseconds;
        _report($"SD card write block {writing.Block}");
    }

    private byte[] ReadBlock(long number)
    {
        if (_written.TryGetValue(number, out var written))
        {
            return written;
        }

        var data = new byte[Block];
        _image.Position = number * Block;
        _image.ReadAtLeast(data, Block, throwOnEndOfStream: false);
        return data;
    }

    // The CSD of a card of high capacity, version 2.0: C_SIZE at bits 69 to 48, the rest what the version fixes.
    private byte[] Csd()
    {
        var size = _units - 1;
        byte[] bytes = [0x40, 0x0E, 0x00, 0x32, 0x5B, 0x59, 0x00, (byte)((size >> 16) & 0x3F), (byte)((size >> 8) & 0xFF),
            (byte)(size & 0xFF), 0x7F, 0x80, 0x0A, 0x40, 0x00];
        return [.. bytes, (byte)Crc7(bytes)];
    }

    /// <summary>A byte the card sends, or (Later) a block it sends once its time has come.</summary>
    private readonly record struct Answer(byte Value, (double At, List<Answer> Bytes)? Later);

    /// <summary>A block being sent to the card: its number, and its bytes from the start token on (null before it).</summary>
    private sealed class Writing(long block)
    {
        public long Block { get; } = block;

        public List<byte>? Bytes { get; set; }
    }
}
