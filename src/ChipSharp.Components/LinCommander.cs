using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The commander (master) of a LIN bus, the one-wire bus of car seats, windows and lamps, through a LIN transceiver on a
/// serial port. It begins every frame, and either sends its data or lets a responder answer. Open the port at the bus's
/// speed, make one, and send or request:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, Lin.Baud);                 // a LIN transceiver's TXD and RXD
/// var bus = new LinCommander(port: 1);
/// Span&lt;byte&gt; state = stackalloc byte[2];
/// while (true)
/// {
///     bus.Send(id: 16, 1, 128);                          // two data bytes
///     if (bus.Request(id: 17, state) == LinStatus.Ok)    // the responder's two
///         Console.WriteLine($"{state[0]} {state[1]}");
///     Timing.DelayMilliseconds(20);
/// }
/// </code>
/// Try it on a bus of your own, on the bench: a second commander on a car's bus disturbs the car.
/// </summary>
/// <remarks>
/// <para>
/// A frame (LIN 2.2A, 2.3) is a header, which only the commander sends, and a response, which the commander or one
/// responder sends. The header: a break of 13 bits, a delimiter (two bits here; the specification wants one or more), the
/// sync byte, and the identifier with its two parity bits. The response: 1 to 8 data bytes, as many as both ends
/// agreed on for that identifier, and the checksum. <see cref="Send"/> and <see cref="Request"/> wait until the frame is
/// over, with the interrupts on: at 19200 baud 4 ms for 2 data bytes and 7 ms for 8, and 8 and 13 ms when nobody answers.
/// </para>
/// <para>
/// The bus is one wire, so the port hears what it sends: every byte sent is compared with the one that comes back, the
/// header's too, and the frame is stopped at the first that differs (<see cref="LinStatus.Disturbed"/>), one or two bytes
/// late on a chip whose port holds bytes to send. A responder has 1.4 times the response's own time to finish it (2.3.2),
/// and Request waits 78 bits more, 4 ms at 19200 baud: the event of some chips' ports comes only once the line has been
/// quiet for a while (32 bits on the RP2040), for a responder that answers from it, and at this end on a watched port.
/// </para>
/// <para>
/// The clock must be within 0.5% (6.3): a crystal's, or a good resonator's. A struct of a few bytes, no heap. On .NET
/// itself it reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there; the logic is
/// <see cref="LinCommanderCore{TPort}"/>, which runs there too.
/// </para>
/// </remarks>
public struct LinCommander
{
    private LinCommanderCore<UartBreakPort> _core;

    /// <summary>
    /// The commander on UART <paramref name="port"/>, which the program opens at <paramref name="baud"/>, 8N1, before the
    /// first frame: 1000 to 20000, <see cref="Lin.Baud"/> unless given.
    /// </summary>
    public LinCommander(int port, int baud = Lin.Baud) =>
        _core = new LinCommanderCore<UartBreakPort>(new UartBreakPort(port), baud);

    /// <summary>
    /// The checksum of the frames from now on: <see cref="LinChecksum.Enhanced"/> unless the program sets
    /// <see cref="LinChecksum.Classic"/>, for a LIN 1.x responder. Frames 60 and 61 always have the classic one.
    /// </summary>
    public LinChecksum Checksum
    {
        readonly get => _core.Checksum;
        set => _core.Checksum = value;
    }

    /// <summary>
    /// Sends the frame <paramref name="id"/> (0 to 61) with <paramref name="data"/>, 1 to 8 bytes, and waits until it has
    /// gone and come back: <see cref="LinStatus.Ok"/>, <see cref="LinStatus.Disturbed"/>, <see cref="LinStatus.Silent"/>
    /// or <see cref="LinStatus.Refused"/>. Ok says that the bus carried the frame, not that a responder took it.
    /// </summary>
    public LinStatus Send(int id, params ReadOnlySpan<byte> data) => _core.Send(id, data);

    /// <summary>
    /// Sends the header of <paramref name="id"/> (0 to 61) and waits for its response of as many bytes as
    /// <paramref name="data"/> holds, 1 to 8. With <see cref="LinStatus.Ok"/> they are in <paramref name="data"/>; with
    /// any other it is as it was. Also for a frame one responder sends to another.
    /// </summary>
    public LinStatus Request(int id, Span<byte> data) => _core.Request(id, data);
}

/// <summary>
/// The logic of <see cref="LinCommander"/> over any <see cref="IBreakPort"/>. Its members do what
/// <see cref="LinCommander"/>'s say. A test on .NET runs one over a bus of its own.
/// </summary>
public struct LinCommanderCore<TPort> where TPort : struct, IBreakPort
{
    // in bits
    private const int BreakBits = 13;
    private const int DelimiterBits = 2;
    private const int QuietBits = 42;          // a byte, and the 32 bits of quiet the RP2040's event waits for
    private const int LateBits = 78;           // that at this end and at the responder's, with some to spare
    private const int NextByteBits = 14;       // a byte and its share of the 40% (2.3.2)

    private TPort _port;
    private readonly ushort _bitTime;

    /// <summary>The logic over <paramref name="port"/>, at <paramref name="baud"/>.</summary>
    public LinCommanderCore(TPort port, int baud = Lin.Baud)
    {
        _port = port;
        _bitTime = Lin.BitTime(baud);
    }

    /// <inheritdoc cref="LinCommander.Checksum"/>
    public LinChecksum Checksum { readonly get; set; }

    /// <inheritdoc cref="LinCommander.Send"/>
    public LinStatus Send(int id, params ReadOnlySpan<byte> data)
    {
        if (!Lin.IsFrame(id, data.Length))
        {
            return LinStatus.Refused;
        }

        Bytes16 frame = default;
        frame[0] = Lin.Sync;
        frame[1] = Lin.ProtectedIdentifier(id);
        data.CopyTo(frame[2..]);
        frame[data.Length + 2] = Lin.Checksum(id, Checksum, data);
        ReadOnlySpan<byte> bytes = frame[..(data.Length + 3)];
        Break();
        var heard = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            _port.WriteByte(bytes[i]);
            if (!Hear(bytes[..(i + 1)], ref heard))
            {
                return LinStatus.Disturbed;
            }
        }

        _port.WaitSent();
        var sent = _port.Now();
        while (heard < bytes.Length)
        {
            var late = Past(sent, QuietBits);
            if (!Hear(bytes, ref heard))
            {
                return LinStatus.Disturbed;
            }

            if (late && heard < bytes.Length)
            {
                return heard == 0 ? LinStatus.Silent : LinStatus.Disturbed;
            }
        }

        return LinStatus.Ok;
    }

    /// <inheritdoc cref="LinCommander.Request"/>
    public LinStatus Request(int id, Span<byte> data)
    {
        if (!Lin.IsFrame(id, data.Length))
        {
            return LinStatus.Refused;
        }

        var identifier = Lin.ProtectedIdentifier(id);
        Break();
        _port.WriteByte(Lin.Sync);
        _port.WriteByte(identifier);
        _port.WaitSent();
        var sent = _port.Now();
        var limit = NextByteBits * (data.Length + 1) + LateBits;
        Bytes16 answer = default;
        var count = -2;                        // the header's two bytes come back first
        while (count <= data.Length)
        {
            var late = Past(sent, limit);
            var value = _port.ReadByte();
            if (value >= 0)
            {
                if (count >= 0)
                {
                    answer[count] = (byte)value;
                }
                else if (value != (count == -2 ? Lin.Sync : identifier))
                {
                    return LinStatus.Disturbed;
                }

                count++;
            }
            else if (_port.BreakReceived())
            {
                if (count > -2)
                {
                    return LinStatus.Disturbed;    // (before the header's bytes it is its own break)
                }
            }
            else if (late)
            {
                return count switch
                {
                    -2 => LinStatus.Silent,
                    -1 => LinStatus.Disturbed,
                    0 => LinStatus.NoResponse,
                    _ => LinStatus.Incomplete,
                };
            }
        }

        ReadOnlySpan<byte> bytes = answer[..data.Length];
        if (answer[data.Length] != Lin.Checksum(id, Checksum, bytes))
        {
            return Follows() ? LinStatus.TooLong : LinStatus.BadChecksum;
        }

        bytes.CopyTo(data);
        return LinStatus.Ok;
    }

    // The break and its delimiter, with nothing older left to read.
    private void Break()
    {
        _port.WaitSent();
        Drop();
        _port.SendBreak(Lin.Microseconds(BreakBits, _bitTime), Lin.Microseconds(DelimiterBits, _bitTime));
        Drop();
    }

    // Reads what has come and throws it away, breaks too.
    private void Drop()
    {
        while (_port.ReadByte() >= 0 || _port.BreakReceived())
        {
        }
    }

    // Compares what has come back with what was sent, heard bytes of which have come before: false at the first that differs.
    private bool Hear(ReadOnlySpan<byte> sent, ref int heard)
    {
        while (heard < sent.Length)
        {
            var value = _port.ReadByte();
            if (value >= 0)
            {
                if (sent[heard] != value)
                {
                    return false;
                }

                heard++;
            }
            else if (!_port.BreakReceived())
            {
                break;
            }
            else if (heard > 0)
            {
                return false;                  // another node's break (before the first byte it is its own)
            }
        }

        return true;
    }

    // Whether one more byte comes in the next moment.
    private bool Follows()
    {
        var from = _port.Now();
        while (_port.ReadByte() < 0)
        {
            if (Past(from, NextByteBits))
            {
                return false;
            }
        }

        return true;
    }

    private readonly bool Past(int from, int bits) =>
        (uint)(_port.Now() - from) >= (uint)Lin.Microseconds(bits, _bitTime);
}
