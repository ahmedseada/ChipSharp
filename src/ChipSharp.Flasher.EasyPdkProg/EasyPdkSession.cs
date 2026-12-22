using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// The bytes between the PC and an Easy PDK-compatible programmer (the owner's PdkSharp, or free-pdk's Easy PDK): its
/// serial port (<see cref="SerialEasyPdkLink"/>), or a simulated programmer's UART.
/// </summary>
public interface IEasyPdkLink : IDisposable
{
    /// <summary>Where the programmer is, for messages: "COM6".</summary>
    string Name { get; }

    /// <summary>Sends <paramref name="bytes"/>, all of them.</summary>
    void Write(ReadOnlySpan<byte> bytes);

    /// <summary>
    /// Reads what has come into <paramref name="buffer"/>, else waits up to <paramref name="timeout"/> (the programmer's
    /// time: a simulated programmer's simulated time) for a byte: the count read, 0 when nothing came in time.
    /// </summary>
    int Read(Span<byte> buffer, TimeSpan timeout);
}

/// <summary>
/// A <see cref="SerialLink"/> as an <see cref="IEasyPdkLink"/>: <c>socket://host:port</c>, a TCP connection to a programmer's
/// serial port somewhere else (a simulated programmer), as ChipSharp's other clients take one.
/// </summary>
public sealed class SerialLinkEasyPdkLink(ISerialLink link) : IEasyPdkLink
{
    public string Name => link.Name;

    public void Write(ReadOnlySpan<byte> bytes) => link.Write(bytes);

    public int Read(Span<byte> buffer, TimeSpan timeout) => link.Read(buffer, timeout);

    public void Dispose() => link.Dispose();
}

/// <summary>The programmer's serial port as an <see cref="IEasyPdkLink"/>: at <see cref="ProgrammerPorts.Baud"/>, 8N1.</summary>
public sealed class SerialEasyPdkLink(SerialConnection connection) : IEasyPdkLink
{
    /// <summary>Opens <paramref name="port"/> (DTR and RTS on when <paramref name="linesOn"/>; <see cref="ProgrammerPorts.LinesOn"/>).</summary>
    public static SerialEasyPdkLink Open(string port, bool linesOn) =>
        new(SerialConnection.Open(port, ProgrammerPorts.Baud, linesOn));

    public string Name => connection.Name;

    public void Write(ReadOnlySpan<byte> bytes) => connection.Write(bytes);

    public int Read(Span<byte> buffer, TimeSpan timeout) => connection.Read(buffer, timeout);

    public void Dispose() => connection.Dispose();
}

/// <summary>
/// A conversation with an Easy PDK-compatible programmer in its protocol 1.3, the one easypdkprog 1.3 speaks and the
/// owner's PdkSharp answers (written from the protocol's facts: the frames, the commands' payloads and their answers, as
/// PdkSharp's README and its src/PdkSharp.Engine document them and easypdkprog 1.3's fpdkcom.c sends them; no code of
/// either, both GPL-3.0). The PC sends <c>[command][length][payload]</c>, the length one byte; the programmer answers
/// <c>[type][length, 2 bytes][payload]</c>, the type 'A' (done, with the command's result) or 'E' (refused: a payload too
/// short, a range outside its buffer, a request it cannot do). Numbers are little-endian, voltages in millivolts. The IC
/// commands ('Z', 'R', 'W', 'V') answer a u16: the IC's 12-bit id when they worked, or an error of 0xFFF0 and up
/// (<see cref="ResultError"/>). Every IC command leaves the chip unpowered when it ends, as the programmer does after each
/// (PdkSharp: VDD off, then VPP, then the +15 V).
/// </summary>
public sealed class EasyPdkSession(IEasyPdkLink link)
{
    /// <summary>How long the programmer is given to answer a short command ('I', 'S', 'G', 'Q').</summary>
    public static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(1);

    /// <summary>'P': the probe tries five kinds of chip, each entered and left.</summary>
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>'R', 'Z', 'V': a chip's words read at the read voltages (a thousand words: well under a second).</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    /// <summary>'W': the write's blocks (500 blocks of 2 words: under a second on PdkSharp) and the supplies' regulation.</summary>
    public static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);

    /// <summary>'E': a flash chip's erase (its clocks of a few milliseconds each, the supplies' regulation around them).</summary>
    public static readonly TimeSpan EraseTimeout = TimeSpan.FromSeconds(5);

    /// <summary>'C': the calibration's sweep of the trim values (easypdkprog gives it 10 s).</summary>
    public static readonly TimeSpan CalibrateTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The most bytes of the IC buffer one 'S' sends: 253 (the command's length byte holds 2 bytes of offset and them).</summary>
    public const int SetBufferChunk = 128;

    /// <summary>The most bytes of the IC buffer one 'G' asks for.</summary>
    public const int GetBufferChunk = 512;

    /// <summary>The programmer's IC buffer: 0x1000 words (8 KB), which 'S' and 'G' address by byte.</summary>
    public const int BufferBytes = 0x2000;

    private readonly byte[] _scratch = new byte[512];

    /// <summary>Where the programmer is, for messages.</summary>
    public string Where => link.Name;

    /// <summary>
    /// 'I': the programmer's version, "FREE-PDK EASY PROG - HW:9.1 SW:0.7 PROTO:1.3" (PdkSharp on the ESP32), read as
    /// <see cref="ProgrammerVersion"/>. An error when it answers no version, or one of another protocol than 1.3, whose
    /// payloads differ.
    /// </summary>
    public ProgrammerVersion Version()
    {
        var answer = Command((byte)'I', [], ShortTimeout);
        var text = Encoding.ASCII.GetString([.. answer.TakeWhile(b => b != 0)]).TrimEnd();
        var version = ProgrammerVersion.Parse(text)
            ?? throw new ChipSharpException($"The programmer on {Where} answered the version request with \"{text}\", not an " +
                "Easy PDK programmer's version (\"FREE-PDK EASY PROG - HW:... SW:... PROTO:1.3\").");
        if (version.ProtocolMajor != 1 || version.ProtocolMinor != 3)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The programmer on {Where} speaks the Easy PDK protocol {version.ProtocolMajor}.{version.ProtocolMinor}; " +
                $"ChipSharp's client speaks 1.3 (\"{text}\"). Flash the programmer with a firmware of protocol 1.3: " +
                $"PdkSharp's, or free-pdk's Easy PDK firmware 1.3."));
        }

        return version;
    }

    /// <summary>
    /// 'P': what answers in the socket, at the probe's low voltages (the programmer's: 4.5 V VPP, 2.0 V VDD): a flash chip
    /// first, then the OTP kinds. The response is 0 when nothing answered.
    /// </summary>
    public ProbeResult Probe()
    {
        var answer = Command((byte)'P', [], ProbeTimeout, 16);
        var response = BinaryPrimitives.ReadUInt32LittleEndian(answer);
        return new ProbeResult(response, (int)BinaryPrimitives.ReadUInt32LittleEndian(answer.AsSpan(4)),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(answer.AsSpan(8)), answer[12]);
    }

    /// <summary>
    /// 'R' then 'G': the chip's first <paramref name="count"/> words, as the chip holds them (scrambled, on a chip that
    /// scrambles its words), at the chip's read voltages; and the command's result, the chip's id or an error.
    /// </summary>
    public (ushort Result, ushort[] Words) Read(PdkProgramming chip, int count)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var payload = IcPayload(chip, chip.Read, 27);
        Address(payload, 0, chip.AddressBits, 0, chip.DataBits, count);
        var result = IcCommand((byte)'R', payload, ReadTimeout);
        if (result != chip.Id)
        {
            return (result, []);
        }

        var bytes = GetBuffer(0, 2 * count);
        var words = new ushort[count];
        for (var i = 0; i < count; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2 * i));
        }

        return (result, words);
    }

    /// <summary>'Z': every word of the chip blank but its excluded ones (the factory's, the fuse): the chip's id, or an error.</summary>
    public ushort BlankCheck(PdkProgramming chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var payload = IcPayload(chip, chip.Read, 28);
        payload[19] = (byte)chip.AddressBits;
        payload[20] = (byte)chip.DataBits;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(21), (ushort)chip.Words);
        payload[23] = chip.ExcludeFirst ? (byte)1 : (byte)0;   // word 0 checked too, but on a chip whose word 0 is the system's
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(24), (ushort)chip.ExcludeStart);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(26), (ushort)chip.ExcludeEnd);
        return IcCommand((byte)'Z', payload, ReadTimeout);
    }

    /// <summary>
    /// 'W': writes <paramref name="count"/> words of the programmer's IC buffer, from its word <paramref name="address"/>,
    /// to the chip's words from <paramref name="address"/>, at the chip's write voltages, in its blocks (a block whose
    /// words are all blank is skipped): the chip's id, or an error. The buffer must hold the words as the chip is to hold
    /// them (scrambled, on a chip that scrambles its words).
    /// </summary>
    /// <summary>
    /// 'E': a flash chip erased, every word but the factory's (the PFS154's 0x7E0-0x7EF), at its erase voltages, with its
    /// erase clocks (fpdkcom.c's FPDKCOM_IC_Erase: the IC's id, its type, the four voltages, the clocks); the chip's id,
    /// or an error.
    /// </summary>
    public ushort Erase(PdkProgramming chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var voltages = chip.Erase ?? throw new ArgumentException($"The {chip.Ic} is not a flash chip: it has no erase.", nameof(chip));
        var payload = IcPayload(chip, voltages, 20);
        payload[19] = (byte)chip.EraseClocks;
        return IcCommand((byte)'E', payload, EraseTimeout);
    }

    public ushort Write(PdkProgramming chip, int address, int count)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var payload = IcPayload(chip, chip.Write, 30);
        Address(payload, address, chip.AddressBits, address, chip.DataBits, count);
        payload[27] = (byte)chip.BlockWords;
        payload[28] = (byte)chip.BlockGroups;
        payload[29] = (byte)chip.BlockPulses;
        return IcCommand((byte)'W', payload, WriteTimeout);
    }

    /// <summary>
    /// 'V': the chip's first <paramref name="count"/> words against the IC buffer's, at the read voltages, but the excluded
    /// ones and those the buffer holds blank: the chip's id, or <see cref="VerifyFailed"/>.
    /// </summary>
    public ushort Verify(PdkProgramming chip, int count)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var payload = IcPayload(chip, chip.Read, 32);
        Address(payload, 0, chip.AddressBits, 0, chip.DataBits, count);
        payload[27] = chip.ExcludeFirst ? (byte)1 : (byte)0;   // word 0 compared too, but on a chip whose word 0 is the system's
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(28), (ushort)chip.ExcludeStart);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(30), (ushort)chip.ExcludeEnd);
        return IcCommand((byte)'V', payload, ReadTimeout);
    }

    /// <summary>
    /// 'C': runs the chip (VDD <paramref name="millivolts"/>, no VPP), whose program has the calibration loop in it, and
    /// tunes the trim register the loop writes until the system clock is <paramref name="hertz"/> (<paramref name="kind"/>
    /// 1 the IHRC, 2 the ILRC), a pass of the loop being <paramref name="loopCycles"/> cycles: the trim value and the
    /// clock it gave. Null when the programmer could not calibrate (an error frame).
    /// </summary>
    public (byte Trim, uint Hertz)? Calibrate(int kind, int millivolts, uint hertz, int loopCycles)
    {
        var payload = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)kind);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)millivolts);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), hertz);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12), (uint)loopCycles);
        var answer = Exchange((byte)'C', payload, CalibrateTimeout);
        if (answer.Type != (byte)'A')
        {
            return null;
        }

        if (answer.Payload.Length < 8)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The programmer on {Where} answered 'C' with {answer.Payload.Length} bytes, not the 8 of a trim and a clock."));
        }

        return (answer.Payload[0], BinaryPrimitives.ReadUInt32LittleEndian(answer.Payload.AsSpan(4)));
    }

    /// <summary>'S': puts <paramref name="bytes"/> into the programmer's IC buffer from byte <paramref name="offset"/>, in chunks.</summary>
    public void SetBuffer(int offset, ReadOnlySpan<byte> bytes)
    {
        if (offset < 0 || offset + bytes.Length > BufferBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "The bytes must fit the programmer's 8 KB IC buffer.");
        }

        for (var at = 0; at < bytes.Length; at += SetBufferChunk)
        {
            var chunk = bytes.Slice(at, Math.Min(SetBufferChunk, bytes.Length - at));
            var payload = new byte[2 + chunk.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)(offset + at));
            chunk.CopyTo(payload.AsSpan(2));
            Command((byte)'S', payload, ShortTimeout);
        }
    }

    /// <summary>'G': <paramref name="count"/> bytes of the programmer's IC buffer from byte <paramref name="offset"/>, in chunks.</summary>
    public byte[] GetBuffer(int offset, int count)
    {
        var bytes = new byte[count];
        for (var at = 0; at < count; at += GetBufferChunk)
        {
            var take = Math.Min(GetBufferChunk, count - at);
            var payload = new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)(offset + at));
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), (ushort)take);
            Command((byte)'G', payload, ShortTimeout, take).AsSpan(0, take).CopyTo(bytes.AsSpan(at));
        }

        return bytes;
    }

    /// <summary>
    /// 'X': the chip in the socket runs, at <paramref name="vddMillivolts"/> and no VPP, its serial port forwarded in 'D'
    /// frames (easypdkprog's start: fpdkcom.c, FPDKCOM_IC_StartExecution, VDD as a u32 in millivolts). False when the
    /// programmer refused it (an error frame).
    /// </summary>
    public bool StartRunning(int vddMillivolts)
    {
        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)vddMillivolts);
        return Exchange((byte)'X', payload, ShortTimeout).Type == (byte)'A';
    }

    /// <summary>
    /// What the running chip sent since, in its 'D' frames, waiting up to <paramref name="timeout"/> for the first: empty
    /// when nothing came (easypdkprog's FPDKCOM_IC_ReceiveDebugData).
    /// </summary>
    public byte[] ReceiveRunning(TimeSpan timeout)
    {
        var first = new byte[1];
        if (link.Read(first, timeout) <= 0)
        {
            return [];
        }

        var rest = ReadExactly(2, ShortTimeout, (byte)'D');
        var body = ReadExactly(rest[0] | rest[1] << 8, ShortTimeout, (byte)'D');
        return first[0] == (byte)'D' ? body : [];
    }

    /// <summary>Sends <paramref name="bytes"/> to the running chip's serial port, in 'D' frames (no answer comes).</summary>
    public void SendRunning(ReadOnlySpan<byte> bytes)
    {
        for (var at = 0; at < bytes.Length; at += 255)
        {
            var chunk = bytes.Slice(at, Math.Min(255, bytes.Length - at));
            var frame = new byte[2 + chunk.Length];
            frame[0] = (byte)'D';
            frame[1] = (byte)chunk.Length;
            chunk.CopyTo(frame.AsSpan(2));
            link.Write(frame);
        }
    }

    /// <summary>
    /// 'Q': everything off. The programmer stops a running chip and switches both supplies off, then the +15 V (PdkSharp:
    /// run mode stopped, VDD off, VPP off). Sent before any failure is reported; its own failure is not one (true when it
    /// was answered).
    /// </summary>
    public bool Stop()
    {
        try
        {
            return Exchange((byte)'Q', [], ShortTimeout).Type == (byte)'A';
        }
        catch (Exception e) when (e is ChipSharpException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    // ---- the IC commands' payloads ----

    /// <summary>The u16 results of the IC commands that are errors: 0xFFF0 and up (easypdkprog: FPDK_ERR_ERROR and up).</summary>
    public const ushort ErrorFirst = 0xFFF0;

    /// <summary>'V''s result when a word differs.</summary>
    public const ushort VerifyFailed = 0xFFFB;

    /// <summary>
    /// What an IC command's error result means, as the protocol's error codes say (PdkSharp's src/PdkSharp.Engine/Protocol.cs,
    /// easypdkprog's FPDK_ERR_MSG): 0xFFFF unknown, 0xFFFE the entry voltages, 0xFFFD the operation's voltages, 0xFFFC the
    /// chip's id, 0xFFFB verify, 0xFFFA not blank.
    /// </summary>
    public static string ResultError(ushort result) => result switch
    {
        0xFFFF => "the programmer cannot do that for this kind of chip (\"unknown\")",
        0xFFFE => "the programmer could not set the voltages that enter programming mode (VPP, then VDD)",
        0xFFFD => "the programmer could not set the operation's voltages (VDD, then VPP): above its limit, or not reached",
        0xFFFC => "the chip in the socket did not answer with the expected id",
        0xFFFB => "a word read back differs from what was written",
        0xFFFA => "the chip is not blank",
        _ => string.Create(CultureInfo.InvariantCulture, $"the programmer answered the error 0x{result:x4}"),
    };

    // the payload's start: the id, the type, the command pair and the operation's pair of voltages
    private static byte[] IcPayload(PdkProgramming chip, PdkVoltages voltages, int length)
    {
        var payload = new byte[length];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, chip.Id);
        payload[2] = chip.Type;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(3), (uint)voltages.VddCommand);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(7), (uint)voltages.VppCommand);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(11), (uint)voltages.VddOperation);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(15), (uint)voltages.VppOperation);
        return payload;
    }

    // 'R', 'W', 'V': the chip's address, its bits, the buffer's word offset, the words' bits, the count
    private static void Address(byte[] payload, int address, int addressBits, int offset, int dataBits, int count)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(19), (ushort)address);
        payload[21] = (byte)addressBits;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(22), (ushort)offset);
        payload[24] = (byte)dataBits;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(25), (ushort)count);
    }

    private ushort IcCommand(byte command, byte[] payload, TimeSpan timeout) =>
        BinaryPrimitives.ReadUInt16LittleEndian(Command(command, payload, timeout, 2));

    // ---- frames ----

    // a command whose answer must be 'A' with at least `length` bytes of payload
    private byte[] Command(byte command, ReadOnlySpan<byte> payload, TimeSpan timeout, int length = 0)
    {
        var answer = Exchange(command, payload, timeout);
        if (answer.Type != (byte)'A')
        {
            throw new ChipSharpException($"The programmer on {Where} refused '{(char)command}' (it answered with an error " +
                "frame): its firmware may be older than the command, or the command's payload was cut short on the way.");
        }

        if (answer.Payload.Length < length)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The programmer on {Where} answered '{(char)command}' with {answer.Payload.Length} bytes, not {length}."));
        }

        return answer.Payload;
    }

    private (byte Type, byte[] Payload) Exchange(byte command, ReadOnlySpan<byte> payload, TimeSpan timeout)
    {
        if (payload.Length > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "A command's payload is at most 255 bytes.");
        }

        var frame = new byte[2 + payload.Length];
        frame[0] = command;
        frame[1] = (byte)payload.Length;
        payload.CopyTo(frame.AsSpan(2));
        link.Write(frame);

        while (true)
        {
            var header = ReadExactly(3, timeout, command);
            var type = header[0];
            var length = header[1] | header[2] << 8;
            if (type is not ((byte)'A' or (byte)'E' or (byte)'D'))
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The programmer on {Where} answered '{(char)command}' with bytes that are no Easy PDK frame (0x{type:x2} " +
                    $"0x{header[1]:x2} 0x{header[2]:x2})."));
            }

            var body = ReadExactly(length, timeout, command);
            if (type != (byte)'D')
            {
                return (type, body);
            }

            // a running chip's serial data ('D'), from before: not this command's answer
        }
    }

    private byte[] ReadExactly(int count, TimeSpan timeout, byte command)
    {
        var bytes = new byte[count];
        var got = 0;
        while (got < count)
        {
            var read = link.Read(_scratch.AsSpan(0, Math.Min(_scratch.Length, count - got)), timeout);
            if (read <= 0)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The programmer on {Where} did not answer '{(char)command}' within {timeout.TotalSeconds:0.#} s " +
                    $"({got} of {count} bytes came)."));
            }

            _scratch.AsSpan(0, read).CopyTo(bytes.AsSpan(got));
            got += read;
        }

        return bytes;
    }
}

/// <summary>
/// What 'P' found: the chip's <paramref name="Response"/> (0 for nothing), the VPP and VDD it was found at (millivolts),
/// and its kind (<paramref name="Type"/>: 0xF0 flash, 0x12 OTP1_2, 0x22 OTP2_2, 0x21 OTP2_1, 0x31 OTP3_1).
/// </summary>
public sealed record ProbeResult(uint Response, int VppMillivolts, int VddMillivolts, byte Type)
{
    /// <summary>True when something answered (not nothing, not an error).</summary>
    public bool Found => Response != 0 && !Failed;

    /// <summary>
    /// True when the probe itself failed: a response of 0xFFF0-0xFFFF is an error (the programmer could not set the probe's
    /// voltages: 0xFFFE), as easypdkprog reads it.
    /// </summary>
    public bool Failed => Response is >= EasyPdkSession.ErrorFirst and <= 0xFFFF;

    /// <summary>
    /// The 12-bit id of a chip of <paramref name="dataBits"/>-bit words, as the response carries it: a flash chip's in the
    /// low 12 bits of its answer; an OTP chip's after its words' bits, which the probe reads as 16-bit words, so shifted
    /// up by the bits the words lack, twice for the two-word kinds (OTP1_2, OTP2_2), once for the others (easypdkprog's
    /// decoding of the probe, fpdkicdata.c).
    /// </summary>
    /// <summary>
    /// True when this is a chip of programming type <paramref name="type"/>, <paramref name="dataBits"/>-bit words and id
    /// <paramref name="id"/>, as easypdkprog matches a probe (fpdkicdata.c, FPDKICDATA_GetICDataByCmdResponse): a flash
    /// chip's response is its id, or its id one bit early (the PFS172 answers on 17 clocks, so the 16 read lose its last
    /// bit: 0x653 for 0xCA6); an OTP chip's is its id below its kind's padding bits (<see cref="Id"/>).
    /// </summary>
    public bool IsChip(byte type, int dataBits, int id) => (type & 0xF0) == 0xF0
        ? (Type & 0xF0) == 0xF0 && (Response == id || Response << 1 == id)
        : Type == type && Id(dataBits) == id;

    public int Id(int dataBits)
    {
        if ((Type & 0xF0) == 0xF0)
        {
            return (int)(Response & 0xFFF);
        }

        var words = Type is 0x12 or 0x22 ? 2 : 1;
        return (int)((Response >> (words * Math.Max(0, 16 - dataBits))) & 0xFFF);
    }
}

/// <summary>
/// An Easy PDK programmer's version (the answer to 'I'): its hardware (9.x a PdkSharp board: 9.1 the ESP32, 9.2 the
/// Pico, 9.3 the RP2350-Zero; 1.x free-pdk's Easy PDK), its firmware and its protocol.
/// </summary>
public sealed record ProgrammerVersion(string Text, int HardwareMajor, int HardwareMinor, int ProtocolMajor, int ProtocolMinor)
{
    /// <summary>True for a PdkSharp board (hardware 9.x).</summary>
    public bool IsPdkSharp => HardwareMajor == 9;

    /// <summary>The version in <paramref name="text"/>, or null when it is not an Easy PDK programmer's.</summary>
    public static ProgrammerVersion? Parse(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text,
            @"^FREE-PDK\s*EASY\s*PROG\s*-\s*HW:\s*(\d+)\.\s*(\d+)\s*SW:\s*\d+\.\s*\d+\s*PROTO:\s*(\d+)\.\s*(\d+)");
        return match.Success
            ? new ProgrammerVersion(text, Number(1), Number(2), Number(3), Number(4))
            : null;

        int Number(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }
}
