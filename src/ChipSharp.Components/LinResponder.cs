using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What <see cref="LinResponder.Update"/> found.</summary>
public enum LinEvent
{
    /// <summary>Nothing new.</summary>
    None = 0,

    /// <summary>
    /// The commander sent a header (<see cref="LinResponder.Id"/>): answer it now with
    /// <see cref="LinResponder.Respond"/>, take its data with <see cref="LinResponder.Receive"/>, or leave it.
    /// </summary>
    Header = 1,

    /// <summary>The data that <see cref="LinResponder.Receive"/> asked for is here, its checksum right.</summary>
    Received = 2,

    /// <summary>The response went out, and came back on the bus as it was sent.</summary>
    Sent = 3,

    /// <summary>A frame went wrong: <see cref="LinResponder.Status"/> says how.</summary>
    Error = 4,
}

/// <summary>
/// A responder (slave) on a LIN bus, through a LIN transceiver on a serial port: it hears the commander's headers, answers
/// the ones that are its own and takes the data of those it wants. Open the port at the bus's speed, make one, and call
/// <see cref="Update"/> often:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, Lin.Baud);                 // a LIN transceiver's TXD and RXD
/// var node = new LinResponder(port: 1);
/// while (true)
/// {
///     switch (node.Update())
///     {
///         case LinEvent.Header when node.Id == 17: node.Respond(level, state); break;   // publishes two bytes
///         case LinEvent.Header when node.Id == 16: node.Receive(length: 2); break;      // subscribes to two
///         case LinEvent.Received: Pin.Write(25, node[0] != 0); break;
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A responder must have sent its whole response in 1.4 times the response's own time (LIN 2.2A, 2.3.2): 8 bits to spare
/// with 1 data byte, 36 with 8 (0.4 and 1.9 ms at 19200 baud). In the program's loop that means a loop which comes round
/// that fast; from the port's event (<c>Uart.Watch</c>, <c>[Interrupt(Event.Uart)]</c>, <c>Update(inHandler: true)</c>)
/// the program can do what it likes. On some chips that event comes only once the line has been quiet for a while (32 bits
/// on the RP2040), too late for the short responses; there the timer event polls instead (<c>Timing.EveryMicroseconds(200)</c>,
/// <c>Update()</c>): docs/components/dmx-lin.md says which.
/// </para>
/// <para>
/// A response that would begin so late that it could run into the next frame is not sent: <see cref="Respond"/> returns
/// false, with <see cref="LinStatus.Late"/>. It begins no sooner than three quarters of a bit after the header was
/// heard, as a port has a byte in the middle of its stop bit.
/// </para>
/// <para>
/// The bus is one wire, so the port hears its own response: each byte is compared with the one sent, and the response is
/// stopped at the first that differs (2.5.2.2). In a handler, on a chip whose port gives each byte as it comes, the
/// bytes go out one at a time, each after the last one came back; otherwise they go to the port together, and one or two
/// more may go out after a wrong one.
/// </para>
/// <para>
/// The clock must be within 1.5% of the bus's speed (6.3): this responder does not measure the sync byte, so a chip on an
/// internal oscillator that is further off needs a crystal. It has no sleep of its own either. A struct of a few fields,
/// no heap. On .NET itself it reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there;
/// the logic is <see cref="LinResponderCore{TPort}"/>, which runs there too.
/// </para>
/// </remarks>
public struct LinResponder
{
    private LinResponderCore<UartBreakPort> _core;

    /// <summary>
    /// A responder on UART <paramref name="port"/>, which the program opens at <paramref name="baud"/>, 8N1, before the
    /// first <see cref="Update"/>: 1000 to 20000, <see cref="Lin.Baud"/> unless given.
    /// </summary>
    public LinResponder(int port, int baud = Lin.Baud) =>
        _core = new LinResponderCore<UartBreakPort>(new UartBreakPort(port), baud);

    /// <summary>
    /// The checksum of the frames from now on: <see cref="LinChecksum.Enhanced"/> unless the program sets
    /// <see cref="LinChecksum.Classic"/>, for a LIN 1.x bus. Frames 60 and 61 always have the classic one.
    /// </summary>
    public LinChecksum Checksum
    {
        readonly get => _core.Checksum;
        set => _core.Checksum = value;
    }

    /// <summary>
    /// Takes the bytes that have come, until something happens. It never waits. Call it over and over in the program's
    /// loop, or in the port's event until it returns <see cref="LinEvent.None"/>, there with
    /// <paramref name="inHandler"/> true.
    /// </summary>
    public LinEvent Update(bool inHandler = false) => _core.Update(inHandler);

    /// <summary>
    /// Answers the header that <see cref="Update"/> has just returned with <paramref name="data"/>, 1 to 8 bytes, and the
    /// checksum; <see cref="LinEvent.Sent"/> or <see cref="LinEvent.Error"/> follows. False when nothing was sent:
    /// <see cref="Status"/> is <see cref="LinStatus.Refused"/> or <see cref="LinStatus.Late"/>. In the program's loop, on
    /// a chip whose port holds few bytes to send, it returns when most have gone (4 ms for 8 bytes at 19200 baud).
    /// </summary>
    public bool Respond(params ReadOnlySpan<byte> data) => _core.Respond(data);

    /// <summary>
    /// Takes the <paramref name="length"/> data bytes, 1 to 8, that follow the header <see cref="Update"/> has just
    /// returned; <see cref="LinEvent.Received"/> or <see cref="LinEvent.Error"/> follows. False, with
    /// <see cref="LinStatus.Refused"/>, when no header was just returned or the length is another.
    /// </summary>
    public bool Receive(int length) => _core.Receive(length);

    /// <summary>The identifier of the last header, 0 to 63.</summary>
    public readonly int Id => _core.Id;

    /// <summary>How many data bytes the last <see cref="LinEvent.Received"/> brought.</summary>
    public readonly int Length => _core.Length;

    /// <summary>Data byte <paramref name="index"/> (from 0) of the last <see cref="LinEvent.Received"/>, until the next header; 0 past them.</summary>
    public readonly byte this[int index] => _core[index];

    /// <summary>What went wrong at the last <see cref="LinEvent.Error"/>, or why the last call returned false.</summary>
    public readonly LinStatus Status => _core.Status;
}

/// <summary>
/// The logic of <see cref="LinResponder"/> over any <see cref="IBreakPort"/>. Its members do what
/// <see cref="LinResponder"/>'s say. A test on .NET runs one over a bus of its own.
/// </summary>
public struct LinResponderCore<TPort> where TPort : struct, IBreakPort
{
    // what it waits for
    private const byte AwaitBreak = 0;
    private const byte AwaitSync = 1;
    private const byte AwaitIdentifier = 2;
    private const byte AwaitAnswer = 3;        // a header was returned: the program's Respond or Receive
    private const byte AwaitData = 4;
    private const byte AwaitEcho = 5;          // of the response
    private const byte AwaitEnd = 6;           // the frame is over: no byte may come
    private const byte Failed = 7;             // the echo was wrong while the response went to the port

    private TPort _port;
    private Bytes16 _bytes;                    // the data and the checksum, as sent or as they come
    private readonly ushort _bitTime;
    private int _left;                         // when Update last found nothing more to read (not in a handler)
    private int _heard;                        // when it read the header's identifier
    private byte _state, _id, _length, _received;
    private byte _count;                       // the bytes received, or that have come back
    private byte _sent;
    private byte _header;                      // the bits of the header that had yet to come when Update last left
    private bool _handler, _single;            // called from the handler; bytes come and go one at a time

    /// <summary>The logic over <paramref name="port"/>, at <paramref name="baud"/>.</summary>
    public LinResponderCore(TPort port, int baud = Lin.Baud)
    {
        _port = port;
        _bitTime = Lin.BitTime(baud);
    }

    /// <inheritdoc cref="LinResponder.Checksum"/>
    public LinChecksum Checksum { readonly get; set; }

    /// <inheritdoc cref="LinResponder.Id"/>
    public readonly int Id => _id;

    /// <inheritdoc cref="LinResponder.Length"/>
    public readonly int Length => _received;

    /// <inheritdoc cref="LinResponder.this"/>
    public readonly byte this[int index] => (uint)index < _received ? _bytes[index] : (byte)0;

    /// <inheritdoc cref="LinResponder.Status"/>
    public LinStatus Status { readonly get; private set; }

    /// <inheritdoc cref="LinResponder.Update"/>
    public LinEvent Update(bool inHandler = false)
    {
        _handler = inHandler;
        // the identifier comes at least so many bits after Update last left: its own ten once the sync byte was here, ...
        _header = _state switch { AwaitIdentifier => 0, AwaitSync => 10, _ => 20 };
        _single = inHandler && _state == AwaitIdentifier || _single && _state == AwaitEcho;
        if (_state == Failed)
        {
            return Fail(LinStatus.Disturbed);
        }

        while (true)
        {
            var value = _port.ReadByte();
            if (value < 0)
            {
                if (!_port.BreakReceived())
                {
                    if (!inHandler)
                    {
                        _left = _port.Now();
                    }

                    return LinEvent.None;
                }

                var before = _state;
                _state = AwaitSync;            // a break ends whatever was under way (2.5.2.2)
                if (before == AwaitEcho || before == AwaitData && _count > 0)
                {
                    Status = before == AwaitData ? LinStatus.Incomplete
                        : _count == 0 ? LinStatus.Silent : LinStatus.Disturbed;
                    return LinEvent.Error;
                }

                continue;
            }

            switch (_state)
            {
                case AwaitSync:
                    if (value != Lin.Sync)
                    {
                        return Fail(LinStatus.BadSync);
                    }

                    _state = AwaitIdentifier;
                    break;

                case AwaitIdentifier:
                    var id = Lin.Identifier((byte)value);
                    if (id < 0)
                    {
                        return Fail(LinStatus.BadParity);
                    }

                    _heard = _port.Now();
                    _id = (byte)id;
                    _received = 0;
                    _state = AwaitAnswer;
                    return LinEvent.Header;

                case AwaitData:
                    _bytes[_count] = (byte)value;
                    if (_count++ < _length)
                    {
                        break;
                    }

                    if (_bytes[_length] != Lin.Checksum(_id, Checksum, _bytes[..(int)_length]))
                    {
                        return Fail(LinStatus.BadChecksum);
                    }

                    _received = _length;
                    _state = AwaitEnd;
                    return LinEvent.Received;

                case AwaitEcho:
                    if (value != _bytes[_count])
                    {
                        return Fail(LinStatus.Disturbed);
                    }

                    if (_count++ == _length)
                    {
                        _state = AwaitEnd;
                        return LinEvent.Sent;
                    }

                    if (_single)
                    {
                        _port.WriteByte(_bytes[_sent++]);
                    }

                    break;

                case AwaitEnd:
                    return Fail(LinStatus.TooLong);

                default:
                    _state = AwaitBreak;       // the frame is somebody else's
                    break;
            }
        }
    }

    /// <inheritdoc cref="LinResponder.Respond"/>
    public bool Respond(params ReadOnlySpan<byte> data)
    {
        if (_state != AwaitAnswer || !Lin.IsFrame(_id, data.Length))
        {
            Status = LinStatus.Refused;
            return false;
        }

        // The next frame's break comes no sooner than 1.4 times this frame's own time after its header began (2.4.2): a
        // response that begins 13 bits late, and 4 more for each of its bytes, still ends before it. How late it is
        // nobody knows but by when Update last left; a handler comes by itself in time.
        _length = (byte)data.Length;
        if (!_handler && Past(_left, _header + 13 + 4 * (_length + 1)))
        {
            Status = LinStatus.Late;
            _state = AwaitBreak;
            return false;
        }

        data.CopyTo(_bytes);
        _bytes[_length] = Lin.Checksum(_id, Checksum, data);
        // the port had the identifier in the middle of its stop bit: the response begins after its end
        var rest = (uint)(Lin.Microseconds(3, _bitTime) >> 2);
        while ((uint)(_port.Now() - _heard) < rest)
        {
        }

        _state = AwaitEcho;
        _count = 0;
        _sent = 0;
        do
        {
            _port.WriteByte(_bytes[_sent++]);
            // what has come back already is compared here, so that the rest is not sent after a wrong byte; the last
            // one is Update's
            while (_count < _length)
            {
                var value = _port.ReadByte();
                if (value < 0)
                {
                    break;
                }

                if (value != _bytes[_count++])
                {
                    _state = Failed;
                    return true;
                }
            }
        }
        while (!_single && _sent <= _length);
        return true;
    }

    /// <inheritdoc cref="LinResponder.Receive"/>
    public bool Receive(int length)
    {
        if (_state != AwaitAnswer || !Lin.IsFrame(_id, length))
        {
            Status = LinStatus.Refused;
            return false;
        }

        _length = (byte)length;
        _count = 0;
        _state = AwaitData;
        return true;
    }

    private LinEvent Fail(LinStatus status)
    {
        Status = status;
        _state = AwaitBreak;
        return LinEvent.Error;
    }

    private readonly bool Past(int from, int bits) =>
        (uint)(_port.Now() - from) >= (uint)Lin.Microseconds(bits, _bitTime);
}
