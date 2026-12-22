namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An NXP PN532 NFC reader, as its user manual (UM0701-02, Rev. 02) and application note (AN10609_3, Rev. 1.2) describe it
/// and tools/rp2040-sim/devices/pn532.mjs models it, with one card or none in its field: the chip behind its bus, which
/// takes whole frames (<see cref="Receive"/>) and gives whole frames (<see cref="Frames"/>, once one is ready).
/// <list type="bullet">
/// <item>frames (6.2.1): 00 00 FF, a length and its complement, D4 or D5, the bytes, a checksum, 00. A frame with a wrong
/// length or checksum gets nothing back; one it takes gets 00 00 FF 00 FF 00 after 0.5 ms, then its answer; a wrong command
/// the error frame. That same frame from the program calls off what it does</item>
/// <item>it starts asleep (LowVbat, 2.5.1): the first transfer wakes it, 2 ms later, and until then it does not answer;
/// SAMConfiguration first, before any other command</item>
/// <item>InListPassiveTarget (0x4A) looks for a card as often as RFConfiguration's item 5 says, 5 ms each time without one
/// (for ever with its default); it adds the ATS of a card that has one unless SetParameters turned RATS off</item>
/// <item>InDataExchange (0x40) with READ (0x30) gives 16 bytes of an NTAG213, from page 0 again beyond the last; a page
/// beyond them, or a card that wants a key, gives the status 0x01 or 0x14 and lets the card go</item>
/// </list>
/// The card: ntag (an NTAG213 with a link, https://chipsharp.dev/a, and a text, Hello), none, classic (a MIFARE Classic 1K),
/// bank (one of ISO/IEC 14443-4), long (an NTAG216 with a message of 300 bytes), blank (a new NTAG213), evil (a tag whose
/// message says it is longer than the tag), records (one whose record says it is longer than its message), badsum (each
/// second answer has a wrong checksum), mute (it takes each command and never answers). It prints what it is told:
/// "PN532 wakes", "PN532 looks for a card: id 04a1b2c3d4e5f6", "PN532 reads page 4".
/// <para>
/// A byte the JavaScript has as undefined (a command's value that is not there) is kept as null, and is 0 on the wire, as
/// there; a frame with one has the checksum 0, as JavaScript's NaN gives it.
/// </para>
/// </summary>
public sealed class Pn532
{
    private const double Ms = 1e6;

    /// <summary>What may follow '@' (and '=' on SPI, with ntag): pn532.mjs's PN532_OPTIONS.</summary>
    public static IReadOnlyList<string> Options { get; } = ["none", "classic", "bank", "long", "blank", "evil", "records", "badsum", "mute"];

    private static readonly int?[] Taken = [0x00, 0x00, 0xFF, 0x00, 0xFF, 0x00];

    private static readonly Dictionary<string, Card> Cards = MakeCards();

    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly string _option;
    private readonly Card? _card;
    private double? _awakeAt; // when it is awake; null: asleep
    private bool _normal; // SAMConfiguration has been sent
    private double _retries = 0xFF; // NaN: what an RFConfiguration without its byte leaves (JavaScript's undefined)
    private bool _rats = true;
    private bool _selected;
    private int _answers;

    public Pn532(SimulatedChip chip, Action<string> report, string option)
    {
        _chip = chip;
        _report = line => report($"PN532 {line}");
        _option = option;
        _card = option == "none" ? null : Cards.GetValueOrDefault(option) ?? Cards["ntag"];
    }

    /// <summary>What it has to give, each frame from its time on (bytes null where the JavaScript's are undefined).</summary>
    internal List<(double At, int?[] Bytes)> Frames { get; private set; } = [];

    /// <summary>Until when it does not answer, after an exchange (I2C).</summary>
    internal double QuietUntil { get; private set; }

    /// <summary>Whether a frame is ready.</summary>
    internal bool Ready => Frames.Count > 0 && _chip.Nanoseconds >= Frames[0].At;

    internal void Report(string line) => _report(line);

    /// <summary>Whether it is awake; a first transfer wakes it.</summary>
    internal bool Awake()
    {
        if (_awakeAt is null)
        {
            _awakeAt = _chip.Nanoseconds + 2 * Ms;
            _report("wakes");
        }

        return _chip.Nanoseconds >= _awakeAt.Value;
    }

    /// <summary>A frame from the program, as its bytes came.</summary>
    internal void Receive(IReadOnlyList<int> bytes)
    {
        var start = -1;
        for (var i = 0; i < bytes.Count; i++)
        {
            if (bytes[i] == 0x00 && i + 1 < bytes.Count && bytes[i + 1] == 0xFF)
            {
                start = i;
                break;
            }
        }

        if (start < 0)
        {
            return;
        }

        int? At(int index) => index < bytes.Count ? bytes[index] : null;
        var length = At(start + 2);
        var complement = At(start + 3);
        if (length == 0x00 && complement == 0xFF)
        {
            Frames = []; // called off
            return;
        }

        // JavaScript's undefined in the length, the complement or the checksum makes NaN, whose & 0xff is 0: the test passes
        var data = length is { } count ? bytes.Skip(start + 4).Take(count).ToList() : [];
        var checksum = length is { } at ? At(start + 4 + at) : null;
        if ((length is { } l && complement is { } c && ((l + c) & 0xFF) != 0) || (length is { } n && data.Count < n) ||
            (checksum is { } sum && ((data.Sum() + sum) & 0xFF) != 0))
        {
            _report("a frame with a wrong length or checksum");
            return;
        }

        Frames = [(_chip.Nanoseconds + 0.5 * Ms, Taken)]; // a new command ends the one before
        if (_option == "mute")
        {
            return;
        }

        if (data.Count < 2)
        {
            // pn532.mjs reads the command's code from data[1], undefined here, and its toString throws
            throw new InvalidOperationException("Cannot read properties of undefined (reading 'toString')");
        }

        var values = data.Skip(2).ToList();
        if (Command(data[1], values) is { } reply)
        {
            _answers++;
            var spoil = _option == "badsum" && _answers > 5 && _answers % 2 == 0;
            Frames.Add((_chip.Nanoseconds + (0.5 + reply.After) * Ms,
                reply.Bytes is null ? Frame([0x7F], false) : Frame([0xD5, data[1] + 1, .. reply.Bytes], spoil)));
        }
    }

    /// <summary>The frame it has given was taken (I2C: it does not answer for 0.3 ms then).</summary>
    internal void TakenOut()
    {
        Frames.RemoveAt(0);
        QuietUntil = _chip.Nanoseconds + 0.3 * Ms;
    }

    // What a command answers, and how many milliseconds later; no bytes: the error frame; null: nothing for ever.
    private (double After, int?[]? Bytes)? Command(int code, List<int> values)
    {
        int? Value(int index) => index < values.Count ? values[index] : null;
        if (!_normal && code != 0x14)
        {
            _report($"does not take command {JsText.Hex(code, 1)} before SAMConfiguration");
            return (0.2, null);
        }

        switch (code)
        {
            case 0x14:
                _normal = Value(0) == 1;
                _report(_normal ? "awake" : $"SAM mode {(Value(0) is { } mode ? JsText.Number(mode) : "undefined")}");
                return (0.5, []);
            case 0x02:
                return (0.5, [0x32, 0x01, 0x06, 0x07]);
            case 0x12:
                _rats = ((Value(0) ?? 0) & 0x10) != 0;
                return (0.3, []);
            case 0x32:
                if (Value(0) == 5)
                {
                    _retries = Value(3) is { } retries ? retries : double.NaN;
                }

                return (0.3, []);
            case 0x4A:
                return List(Value(0), Value(1));
            case 0x40:
                return Exchange(Value(0), Value(1), Value(2));
            case 0x52:
                _selected = false;
                _report("lets the card go");
                return (1, [0x00]);
            default:
                _report($"command {JsText.Hex(code, 1)} is not modelled");
                return (0.2, null);
        }
    }

    private (double After, int?[]? Bytes)? List(int? count, int? kind)
    {
        // (a count JavaScript has as undefined is neither below 1 nor above 2)
        if (count is < 1 or > 2 || kind != 0)
        {
            return (0.2, null);
        }

        if (_card is null)
        {
            _report("looks for a card: none");
            return _retries == 0xFF ? null : (5 * (_retries + 1), [0x00]);
        }

        _selected = true;
        _report($"looks for a card: id {string.Concat(_card.Id.Select(b => JsText.Hex(b)))}");
        return (8, [0x01, 0x01, .. _card.Atqa, _card.Sak, _card.Id.Length, .. _card.Id,
            .. _rats && _card.Ats is { } ats ? ats : []]);
    }

    private (double After, int?[]? Bytes)? Exchange(int? number, int? command, int? page)
    {
        if (number != 1 || !_selected)
        {
            return (0.3, [0x27]);
        }

        var memory = _card!.Memory;
        var pageText = page is { } p ? JsText.Number(p) : "undefined";
        // (an undefined page times 4 is NaN, which is not past the memory's end: the read goes on, its bytes undefined)
        if (command != 0x30 || memory is null || (page is { } beyond && beyond * 4 >= memory.Length))
        {
            _report($"the card refuses page {pageText}");
            _selected = false;
            return (memory is null ? 2 : 51.2, [memory is null ? 0x14 : 0x01]);
        }

        _report($"reads page {pageText}");
        var bytes = new int?[17];
        bytes[0] = 0x00;
        for (var i = 0; i < 16; i++)
        {
            bytes[1 + i] = page is { } at ? memory[(at * 4 + i) % memory.Length] : null;
        }

        return (2, bytes);
    }

    // A frame of the bytes, with its checksum (spoilt when asked); 0 when a byte is undefined (NaN & 0xff).
    private static int?[] Frame(int?[] bytes, bool spoil)
    {
        var sum = bytes.Any(b => b is null) ? (int?)null : bytes.Sum(b => b!.Value);
        return [0x00, 0x00, 0xFF, bytes.Length, -bytes.Length & 0xFF, .. bytes, ((sum is { } total ? -total & 0xFF : 0) ^ (spoil ? 0x01 : 0)), 0x00];
    }

    private static Dictionary<string, Card> MakeCards()
    {
        static int[] Text(string value) => [.. value.Select(letter => (int)letter)];

        // A tag's pages, from its data on: the serial number's pages, the capability container, the blocks.
        static int[] Tag(int sizeByte, int pages, int[] data)
        {
            var bytes = new int[pages * 4];
            int[] head = [0x04, 0xA1, 0xB2, 0x9F, 0xC3, 0xD4, 0xE5, 0xF6, 0x04, 0x48, 0x00, 0x00, 0xE1, 0x10, sizeByte, 0x00];
            head.CopyTo(bytes, 0);
            data.CopyTo(bytes, 16);
            return bytes;
        }

        int[] link = [0x91, 0x01, 0x10, 0x55, 0x04, .. Text("chipsharp.dev/a")];
        int[] hello = [0x51, 0x01, 0x08, 0x54, 0x02, .. Text("enHello")];
        int[] atqa = [0x00, 0x44];
        int[] id = [0x04, 0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6];
        int[] lockBlock = [0x01, 0x03, 0xA0, 0x0C, 0x34]; // the lock control block an NTAG213 has when it is new (table 5)
        int[] longText = [0xC1, 0x01, 0x00, 0x00, 0x01, 0x25, 0x54, 0x02, .. Text("en"), .. Enumerable.Range(0, 290).Select(i => 0x61 + (i % 26))];
        Card Ntag(int[] memory) => new(atqa, 0x00, id, null, memory);
        return new Dictionary<string, Card>(StringComparer.Ordinal)
        {
            ["ntag"] = Ntag(Tag(0x12, 45, [.. lockBlock, 0x00, 0x03, link.Length + hello.Length, .. link, .. hello, 0xFE])),
            ["blank"] = Ntag(Tag(0x12, 45, [.. lockBlock, 0x03, 0x00, 0xFE])),
            ["long"] = Ntag(Tag(0x6D, 231, [0x03, 0xFF, longText.Length >> 8, longText.Length & 0xFF, .. longText, 0xFE])),
            ["evil"] = Ntag(Tag(0x12, 45, [0x03, 0xFF, 0x7F, 0xFF, 0xD1, 0x01])),
            ["records"] = Ntag(Tag(0x12, 45, [0x03, 0x08, 0xC1, 0x01, 0xFF, 0xFF, 0xFF, 0xF0, 0x54, 0x02, 0xFE])),
            ["classic"] = new([0x00, 0x04], 0x08, [0xDE, 0xAD, 0xBE, 0x01], null, null),
            ["bank"] = new([0x03, 0x44], 0x20, [0x04, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66], [0x06, 0x75, 0x77, 0x81, 0x02, 0x80], null),
        };
    }

    private sealed record Card(int[] Atqa, int Sak, int[] Id, int[]? Ats, int[]? Memory);
}

/// <summary>
/// The PN532 on an I2C bus, at 0x24 (<see cref="Pn532"/>): a read begins with a status byte, bit 0 ready (its other bits
/// undefined, 0x5A here). A read that found it ready takes the frame, and what it did not read of it is lost, as 6.2.4
/// says, which it prints. It does not answer for 0.3 ms after an exchange, nor while it wakes.
/// </summary>
public sealed class Pn532OnI2c(SimulatedChip chip, Action<string> log, string? at) : II2cDevice
{
    private readonly Pn532 _chip = new(chip, log, at ?? "");
    private List<int> _bytes = [];
    private int _index;
    private bool _reading;
    private int?[]? _given;

    public string Name => "PN532";

    public bool Start(bool read)
    {
        if (!_chip.Awake() || chip.Nanoseconds < _chip.QuietUntil)
        {
            return false;
        }

        _reading = read;
        _bytes = [];
        _index = 0;
        _given = read && _chip.Ready ? _chip.Frames[0].Bytes : null;
        return true;
    }

    public bool Write(byte value)
    {
        _bytes.Add(value);
        return true;
    }

    public byte Read()
    {
        var at = _index++;
        return at == 0 ? (byte)(_given is null ? 0x5A : 0x5B)
            : _given is not null && at - 1 < _given.Length ? (byte)((_given[at - 1] ?? 0) & 0xFF) : (byte)0x00;
    }

    public void Stop()
    {
        if (_reading && _given is not null)
        {
            if (_index - 1 < _given.Length)
            {
                _chip.Report($"loses {_given.Length - _index + 1} bytes of a frame that was not read whole");
            }

            _chip.TakenOut();
        }
        else if (!_reading && _bytes.Count > 0)
        {
            _chip.Receive(_bytes);
        }

        _reading = false;
        _bytes = [];
    }
}

/// <summary>
/// The PN532 on an SPI bus (<see cref="Pn532"/>), selected by its SS: each byte goes least significant bit first, and a
/// transfer begins with 1 (a frame to it), 2 (its status) or 3 (a frame from it) (6.2.5); a low SS alone wakes it. It says
/// once when the program's mode or clock is not the chip's (mode 0, 5 MHz at most).
/// </summary>
public sealed class Pn532OnSpi(SimulatedChip chip, Action<string> report, string option) : ISpiDevice
{
    private readonly Pn532 _chip = new(chip, report, option);
    private readonly List<int> _bytes = [];
    private bool _warned;
    private bool _up;

    public string Name => "PN532";

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (!_warned && (mode != 0 || hertz > 5e6))
        {
            report($"PN532 mode {mode} at {hertz} Hz: it takes mode 0 at 5 MHz at most");
            _warned = true;
        }

        var at = _bytes.Count;
        _bytes.Add(Reversed(value));
        if (at == 0)
        {
            _up = _chip.Awake();
            return 0x00;
        }

        if (!_up)
        {
            return 0x00;
        }

        var kind = _bytes[0] & 3;
        return kind == 2 ? Reversed(_chip.Ready ? 0x51 : 0x50)
            : kind == 3 && _chip.Ready ? Reversed(at - 1 < _chip.Frames[0].Bytes.Length ? _chip.Frames[0].Bytes[at - 1] ?? 0 : 0) : (byte)0x00;
    }

    public void Deselect()
    {
        if (_bytes.Count == 0)
        {
            _chip.Awake(); // a low SS alone wakes it
        }
        else if (_up && (_bytes[0] & 3) == 1)
        {
            _chip.Receive(_bytes.Skip(1).ToList());
        }
        else if (_up && (_bytes[0] & 3) == 3 && _chip.Ready)
        {
            _chip.TakenOut();
        }

        _bytes.Clear();
    }

    // A byte's bits the other way round (only its low 8 bits count).
    private static byte Reversed(int value)
    {
        var result = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            result |= ((value >> bit) & 1) << (7 - bit);
        }

        return (byte)result;
    }
}
