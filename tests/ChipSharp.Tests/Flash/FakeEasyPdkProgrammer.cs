using System.Buffers.Binary;
using System.Text;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// An Easy PDK-compatible programmer at the other end of ChipSharp's own client (<see cref="EasyPdkSession"/>): the frames
/// of protocol 1.3 as PdkSharp 0.8 answers them, no serial port. It keeps every command it was sent, an 8 KB IC buffer,
/// and a chip in its socket (<see cref="FakeSocketChip"/>, or none), which keeps the program's words and, for a chip that
/// scrambles them (the PMS150G), moves their bits on the lines as chipsim's socket does (<see cref="PadaukScrambling"/>,
/// the simulator's own reading of the table, not the flasher's <see cref="PdkScramble"/>): a read sends the chip's word,
/// a write takes it. A write is refused (0xFFFD, nothing written) when its VDD is above the firmware's limit: 6.0 V, or
/// <see cref="Pms150gVddMillivolts"/> for a payload that names the PMS150G (PdkSharp's Padauk.IsPms150g). A flash chip's
/// erase ('E') blanks its words (or gives <see cref="EraseResult"/>, or leaves <see cref="StuckWords"/>); 'X' runs the chip,
/// whose serial bytes then go both ways in 'D' frames (<see cref="FromChip"/>, <see cref="ChipReceived"/>) until 'Q'.
/// </summary>
internal sealed class FakeEasyPdkProgrammer : IEasyPdkLink
{
    private readonly List<byte> _in = [];
    private readonly Queue<byte> _out = new();

    /// <summary>Where it is, for the client's messages.</summary>
    public string Name { get; init; } = "COM9";

    /// <summary>'I''s answer.</summary>
    public string Version { get; set; } = "FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3\n";

    /// <summary>The chip in the socket; null for an empty socket.</summary>
    public FakeSocketChip? Chip { get; set; }

    /// <summary>'P''s response instead of the chip's (0xFFFE: the probe's voltages not reached).</summary>
    public uint? ProbeResponse { get; set; }

    /// <summary>The most VDD the firmware sets for a PMS150G's write: 6.6 V (PdkSharp 0.8); 6000 for an older firmware.</summary>
    public int Pms150gVddMillivolts { get; set; } = 6600;

    /// <summary>The commands it answers with an error frame.</summary>
    public HashSet<char> Refuse { get; } = [];

    /// <summary>'C''s answer: the trim and the clock it reached; null for an error frame.</summary>
    public (byte Trim, uint Hertz)? Calibration { get; set; } = (0x84, 2_000_120);

    /// <summary>Every command it was sent, with its payload.</summary>
    public List<(char Command, byte[] Payload)> Sent { get; } = [];

    /// <summary>The IC buffer, 8 KB.</summary>
    public byte[] Buffer { get; } = new byte[EasyPdkSession.BufferBytes];

    /// <summary>The commands sent, as letters: "IPRGZSWVCSWRG".</summary>
    public string Commands => string.Concat(Sent.Select(sent => sent.Command));

    /// <summary>True once the link was disposed.</summary>
    public bool Disposed { get; private set; }

    /// <summary>'E''s result instead of the chip's own erase (0xFFFE: the erase's voltages not reached; nothing erased).</summary>
    public ushort? EraseResult { get; set; }

    /// <summary>Words the erase leaves as they were (a worn chip): word index, then its value.</summary>
    public Dictionary<int, ushort> StuckWords { get; } = [];

    /// <summary>True while the chip runs ('X' answered, until 'Q'): its serial port's bytes go both ways in 'D' frames.</summary>
    public bool Running { get; private set; }

    /// <summary>What the running chip got from the PC, in the 'D' frames the PC sent, in order.</summary>
    public List<byte> ChipReceived { get; } = [];

    /// <summary>Called with each 'D' frame's bytes the PC sends to the running chip.</summary>
    public Action<byte[]>? ChipGot { get; set; }

    /// <summary>The running chip's serial bytes, sent to the PC in a 'D' frame (the programmer's u16 length).</summary>
    public void FromChip(byte[] bytes) => Frame('D', bytes);

    public void Write(ReadOnlySpan<byte> bytes)
    {
        _in.AddRange(bytes.ToArray());
        while (_in.Count >= 2 && _in.Count >= 2 + _in[1])
        {
            var command = (char)_in[0];
            var payload = _in.GetRange(2, _in[1]).ToArray();
            _in.RemoveRange(0, 2 + payload.Length);
            Sent.Add((command, payload));
            Answer(command, payload);
        }
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var count = 0;
        while (count < buffer.Length && _out.Count > 0)
        {
            buffer[count++] = _out.Dequeue();
        }

        return count;   // nothing in time: 0, at once (the programmer's time is the test's)
    }

    public void Dispose() => Disposed = true;

    private void Answer(char command, byte[] payload)
    {
        if (command == 'D')
        {
            // the running chip's serial port: no answer comes
            ChipReceived.AddRange(payload);
            ChipGot?.Invoke(payload);
            return;
        }

        if (Refuse.Contains(command))
        {
            Frame('E', []);
            return;
        }

        switch (command)
        {
            case 'I':
                Frame('A', Encoding.ASCII.GetBytes(Version));
                break;
            case 'P':
                var probe = new byte[16];
                var (response, type) = ProbeResponse is { } forced ? (forced, (byte)0) : Chip?.Probe() ?? (0u, (byte)0);
                BinaryPrimitives.WriteUInt32LittleEndian(probe, response);
                BinaryPrimitives.WriteUInt32LittleEndian(probe.AsSpan(4), 4500);
                BinaryPrimitives.WriteUInt32LittleEndian(probe.AsSpan(8), 2000);
                probe[12] = type;
                Frame('A', probe);
                break;
            case 'S':
                payload.AsSpan(2).CopyTo(Buffer.AsSpan(U16(payload, 0)));
                Frame('A', []);
                break;
            case 'G':
                Frame('A', Buffer.AsSpan(U16(payload, 0), U16(payload, 2)).ToArray());
                break;
            case 'R':
                Result(ReadChip(payload));
                break;
            case 'Z':
                Result(BlankCheck(payload));
                break;
            case 'W':
                Result(WriteChip(payload));
                break;
            case 'V':
                Result(Verify(payload));
                break;
            case 'E':
                if (EraseResult is { } erase)
                {
                    Result(erase);
                    break;
                }

                Result(Chip is { Otp: false } flash && U16(payload, 0) == flash.Id ? flash.Erase() : (ushort)0xFFFF);
                foreach (var (word, value) in StuckWords)
                {
                    Chip!.Words[word] = value;
                }

                break;
            case 'X':
                Running = true;
                Frame('A', []);
                break;
            case 'C':
                if (Calibration is not { } calibration)
                {
                    Frame('E', []);
                    break;
                }

                var answer = new byte[8];
                answer[0] = calibration.Trim;
                BinaryPrimitives.WriteUInt32LittleEndian(answer.AsSpan(4), calibration.Hertz);
                Frame('A', answer);
                break;
            case 'Q':
                Running = false;
                Frame('A', []);
                break;
            default:
                Frame('E', []);
                break;
        }
    }

    private ushort ReadChip(byte[] payload)
    {
        if (Refused(payload, write: false) is { } error)
        {
            return error;
        }

        var (address, offset, count) = (U16(payload, 19), U16(payload, 22), U16(payload, 25));
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(Buffer.AsSpan(2 * (offset + i)), Chip!.Line(address + i));
        }

        return Chip!.Id;
    }

    private ushort BlankCheck(byte[] payload)
    {
        if (Refused(payload, write: false) is { } error)
        {
            return error;
        }

        var (words, first, start, end) = (U16(payload, 21), payload[23] != 0, U16(payload, 24), U16(payload, 26));
        var chip = Chip!;
        for (var a = first ? 1 : 0; a < words; a++)
        {
            if ((a < start || a >= end) && chip.Words[a] != chip.Blank)
            {
                return 0xFFFA;
            }
        }

        return chip.Id;
    }

    private ushort WriteChip(byte[] payload)
    {
        if (Refused(payload, write: true) is { } error)
        {
            return error;
        }

        var (address, offset, count) = (U16(payload, 19), U16(payload, 22), U16(payload, 25));
        var chip = Chip!;
        for (var i = 0; i < count; i++)
        {
            chip.Take(address + i, BinaryPrimitives.ReadUInt16LittleEndian(Buffer.AsSpan(2 * (offset + i))));
        }

        chip.Writes++;
        return chip.Id;
    }

    private ushort Verify(byte[] payload)
    {
        if (Refused(payload, write: false) is { } error)
        {
            return error;
        }

        var (address, count, first, start, end) = (U16(payload, 19), U16(payload, 25), payload[27] != 0, U16(payload, 28),
            U16(payload, 30));
        var chip = Chip!;
        for (var i = 0; i < count; i++)
        {
            var a = address + i;
            var wanted = BinaryPrimitives.ReadUInt16LittleEndian(Buffer.AsSpan(2 * i)) & chip.Blank;
            if ((first && a == 0) || (a >= start && a < end) || wanted == chip.Blank)
            {
                continue;
            }

            if (chip.Line(a) != wanted)
            {
                return EasyPdkSession.VerifyFailed;
            }
        }

        return chip.Id;
    }

    // what PdkSharp 0.8 refuses before a word moves: an operation's VDD above its limit (0xFFFD), a command pair above 6 V
    // (0xFFFE), another chip or none (0xFFFC; an OTP chip's id read at the command pair first)
    private ushort? Refused(byte[] payload, bool write)
    {
        var (id, type) = (U16(payload, 0), payload[2]);
        if (U32(payload, 3) > 6000)
        {
            return 0xFFFE;
        }

        if (Chip is not { } chip || chip.Id != id || chip.Type != type)
        {
            return 0xFFFC;
        }

        var dataBits = write ? payload[24] : chip.DataBits;   // 'W': the words' bits at 24
        var limit = write && id == 0x639 && type == 0x12 && dataBits == 13 ? Pms150gVddMillivolts : 6000;
        return U32(payload, 11) > limit ? (ushort)0xFFFD : null;
    }

    private void Result(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        Frame('A', bytes);
    }

    private void Frame(char type, byte[] payload)
    {
        _out.Enqueue((byte)type);
        _out.Enqueue((byte)payload.Length);
        _out.Enqueue((byte)(payload.Length >> 8));
        foreach (var b in payload)
        {
            _out.Enqueue(b);
        }
    }

    private static int U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    private static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
}

/// <summary>
/// A Padauk chip in <see cref="FakeEasyPdkProgrammer"/>'s socket: its id, programming type and word width, its words (the
/// program's, as the chip runs them; blank but the factory's), whether it is one-time programmable (a write only clears
/// bits) and its scrambling on the lines.
/// </summary>
internal sealed class FakeSocketChip(ushort id, byte type, int dataBits, int words, PadaukScrambling? scramble = null)
{
    public ushort Id { get; } = id;

    public byte Type { get; } = type;

    public int DataBits { get; } = dataBits;

    public bool Otp => (Type & 0xF0) != 0xF0;

    public ushort Blank => (ushort)((1 << DataBits) - 1);

    /// <summary>The program's words, as the chip runs them.</summary>
    public ushort[] Words { get; } = Enumerable.Repeat((ushort)((1 << dataBits) - 1), words).ToArray();

    /// <summary>The 'W' commands that wrote.</summary>
    public int Writes { get; set; }

    /// <summary>The PMS150G, blank (chipsim's socket table: its id, OTP1_2, 13-bit words, 1K of them, its scrambling).</summary>
    public static FakeSocketChip Pms150g() =>
        new(0x639, 0x12, 13, 1024, PadaukSocket.Chips["pms150g"].Scramble ?? throw new InvalidOperationException("no scramble"));

    /// <summary>A PMS150C, blank: OTP1_2, 13-bit words, no scrambling.</summary>
    public static FakeSocketChip Pms150c() => new(0xA16, 0x12, 13, 1024);

    /// <summary>
    /// 'P''s response for it, as PdkSharp's probe gives it: a flash chip's id; an OTP chip's below its words' missing bits
    /// read as 16-bit words, twice for the two-word kinds (0x639 &lt;&lt; 6 = 0x18e40 for the PMS150G).
    /// </summary>
    public (uint Response, byte Type) Probe() => Otp
        ? ((uint)Id << ((Type is 0x12 or 0x22 ? 2 : 1) * (16 - DataBits)), Type)
        : (Id, 0xF0);

    /// <summary>The word at <paramref name="address"/> as the chip sends it on the lines (scrambled when it scrambles).</summary>
    public ushort Line(int address) =>
        address >= Words.Length ? Blank : (ushort)(scramble?.ToChip(address, Words[address]) ?? Words[address]);

    /// <summary>A word written on the lines at <paramref name="address"/>: bits only cleared (a blank one changes nothing).</summary>
    public void Take(int address, ushort line)
    {
        if (address >= Words.Length || (line & Blank) == Blank)
        {
            return;
        }

        var word = (ushort)(scramble?.FromChip(address, line & Blank) ?? (line & Blank));
        Words[address] &= word;
    }

    public ushort Erase()
    {
        Array.Fill(Words, Blank);
        return Id;
    }
}
