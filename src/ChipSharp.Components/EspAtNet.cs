using System.Runtime.CompilerServices;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The network of an ESP-AT modem as an <see cref="INetwork"/>: each member is <see cref="EspAt"/>'s. <c>new EspAtNet()</c>
/// wherever code takes a <c>TNet : struct, INetwork</c> (an HTTP or MQTT client keeps it by value), once
/// <see cref="EspAt.Open"/> found the modem and <see cref="EspAt.Connect(string, string, int)"/> joined a network.
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 115200);
/// if (EspAt.Open(1) &amp;&amp; EspAt.Connect("MyNetwork", "password"))
/// {
///     var net = new EspAtNet();                          // Net's members, on the modem
///     var socket = net.Connect("example.com", 80);
///     net.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
///     Span&lt;byte&gt; piece = stackalloc byte[64];
///     int count;
///     while ((count = net.Read(socket, piece, 5_000)) &gt; 0) { /* a piece of the page */ }
///     net.Close(socket);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A readonly struct with no fields: the state is the static <see cref="EspAt"/>'s, so the struct may be copied and kept
/// by value. A variable of it named <c>Net</c> takes the place of <see cref="Net"/> in a program written for a chip's own
/// stack: every <c>Net.Member(...)</c> after <c>var Net = new EspAtNet();</c> is the modem's.
/// </para>
/// <para>
/// The sockets are the modem's five links (0 to 4) and its one server (5): <see cref="MaxSockets"/> is 6. What differs
/// from <see cref="Net"/> is in <see cref="EspAt"/>'s remarks.
/// </para>
/// </remarks>
public readonly struct EspAtNet : INetwork
{
    /// <inheritdoc/>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => EspAt.Resolve(host, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000) => EspAt.Connect(host, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        EspAt.Connect(address, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Listen(int port) => EspAt.Listen(port);

    /// <inheritdoc/>
    public int Accept(int listener, int timeoutMilliseconds = 0) => EspAt.Accept(listener, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        EspAt.Write(socket, data, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) => EspAt.Read(socket, buffer, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Available(int socket) => EspAt.Available(socket);

    /// <inheritdoc/>
    public bool IsConnected(int socket) => EspAt.IsSocketConnected(socket);

    /// <inheritdoc/>
    public IpEndPoint Remote(int socket) => EspAt.Remote(socket);

    /// <inheritdoc/>
    public int OpenUdp(int localPort = 0) => EspAt.OpenUdp(localPort);

    /// <inheritdoc/>
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => EspAt.Send(socket, to, datagram);

    /// <inheritdoc/>
    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        EspAt.Receive(socket, buffer, out from, timeoutMilliseconds);

    /// <inheritdoc/>
    public void Close(int socket) => EspAt.Close(socket);

    /// <inheritdoc/>
    public NetError Error => EspAt.Error;

    /// <inheritdoc/>
    public int MaxSockets => EspAt.MaxSockets;
}

/// <summary>
/// What of the modem's networking the program uses: each is set by the calls that need it, and by nothing else. In a
/// program without such a call nothing ever writes it, so the compiler takes it for false and leaves out what is only
/// for it: a program that only joins a network is the same, byte for byte, as without this file, and one with
/// connections of its own alone has nothing of UDP or of a server.
/// </summary>
internal static class EspAtUse
{
    public static bool Network;                 // any networking call
    public static bool Udp;                     // OpenUdp
    public static bool Server;                  // Listen
    public static bool Ends;                    // Remote, OpenUdp: who is at the other end
}

/// <summary>
/// The serial port as <see cref="EspAtLogic{TWire}"/> reads it: each byte the modem sent passes the links first
/// (<see cref="EspAtLinks.Read"/>), which keep raw data from the Wi-Fi logic's parser.
/// </summary>
internal interface IEspAtWire : ISerialPort
{
    /// <summary>True when the console writes to the port too, so that the modem gets the program's text and answers it.</summary>
    bool Shared { get; }

    /// <summary>Reads the raw bytes that come next into <paramref name="into"/>, dropping what does not fit: how many it holds.</summary>
    int Take(Span<byte> into);
}

/// <summary>The wire of the static <see cref="EspAt"/>, on a UART: its links are <see cref="EspAt"/>'s own, not in the struct.</summary>
internal readonly struct EspAtWire(int port) : IEspAtWire
{
    private readonly byte _port = (byte)port;

    /// <summary>Port 0: on every board whose console is a serial port, it is that one.</summary>
    public bool Shared => _port == 0;

    public int ReadByte() => EspAtUse.Network ? ReadLinks() : Uart.ReadByte(_port);

    public void WriteByte(byte value)
    {
        if (EspAtUse.Network)
        {
            var port = new UartPort(_port);
            EspAt.Links.Writing(ref port);
        }

        Uart.WriteByte(_port, value);
    }

    public int Take(Span<byte> into)
    {
        var port = new UartPort(_port);
        return EspAt.Links.Take(ref port, into);
    }

    private int ReadLinks()
    {
        var port = new UartPort(_port);
        return EspAt.Links.Read(ref port);
    }
}

/// <summary>The wire of an <see cref="EspAtCore{TPort}"/>, on any port: it keeps its links.</summary>
internal struct EspAtTap<TPort>(TPort port, bool shared) : IEspAtWire where TPort : struct, ISerialPort
{
    public EspAtLinks Links;
    private TPort _port = port;

    public bool Shared { get; } = shared;

    public int ReadByte() => EspAtUse.Network ? Links.Read(ref _port) : _port.ReadByte();

    public void WriteByte(byte value)
    {
        if (EspAtUse.Network)
        {
            Links.Writing(ref _port);
        }

        _port.WriteByte(value);
    }

    public int Take(Span<byte> into) => Links.Take(ref _port, into);
}

/// <summary>What the modem said last, for the networking command that waits for it: a word of <see cref="EspAtLinks"/>, by its number.</summary>
internal enum EspAtSign : byte
{
    None = 0,
    Data = 2,                                   // the raw bytes a command asked for come next
    Busy = 6,
    Error = 9,
    Fail = 10,
    Ok = 11,
    Unsent = 12,
    Sent = 13,
    Ready = 14,
    Prompt = 15,
}

/// <summary>A number, or an address in its dotted form, char by char.</summary>
internal struct EspAtValue
{
    private ushort _number;
    private byte _digits;
    private byte _dots;
    private bool _bad;
    private uint _address;

    /// <summary>The number, below 65536; 0 for what is none.</summary>
    public readonly ushort Number => _bad ? (ushort)0 : _number;

    /// <summary>The address, its first byte in the highest 8 bits; 0 for what is none.</summary>
    public readonly uint Address => _dots == 3 && !_bad && _digits is > 0 and < 4 && _number < 256 ? _address << 8 | _number : 0;

    /// <summary>The next char; a quote is none of its own.</summary>
    public void Take(byte c)
    {
        var digit = (byte)(c - '0');
        if (digit <= 9)
        {
            _bad |= _number >= 6553;            // so that a number stays below 65536
            _number = (ushort)(_number * 10 + digit);
            _digits++;
        }
        else if (c == '.' && _digits is > 0 and < 4 && _number < 256)
        {
            _address = _address << 8 | _number;
            _number = 0;
            _digits = 0;
            _dots++;
        }
        else if (c != '"')
        {
            _bad = true;
        }
    }
}

/// <summary>The bytes the modem holds for each link (for a UDP link that has not started: its own port).</summary>
[InlineArray(EspAtLinks.None)]
internal struct EspAtWaiting
{
    private ushort _first;
}

/// <summary>
/// The modem's five links and the lines about them, parsed byte by byte with no line buffer: what
/// <see cref="EspAtParser"/> is for a join. It sees each byte first (<see cref="Read"/>); the raw data in the middle of a
/// line, whose length the line gave, it never parses.
/// </summary>
/// <remarks>
/// <para>
/// The lines, from Espressif's ESP-AT user guide (TCP/IP AT Commands; AT Command Set, "AT Messages") and, for the AT
/// firmware 1.x of many ESP-01s, its ESP8266 Non-OS AT Instruction Set 3.0.5 (5.2 and Appendix B): <c>OK</c>,
/// <c>ERROR</c>, <c>busy p...</c>, <c>ready</c>, <c>SEND OK</c>, <c>SEND FAIL</c>, the prompt <c>&gt;</c> (no line end
/// after it; a space in 1.x), <c>&lt;link&gt;,CONNECT</c>, <c>&lt;link&gt;,CLOSED</c>, and those whose fields are
/// numbers, addresses in quotes and raw bytes:
/// </para>
/// <list type="bullet">
/// <item><c>+IPD,&lt;link&gt;,&lt;bytes&gt;</c>: the modem holds so many for the link (passive receiving);</item>
/// <item><c>+IPD,&lt;link&gt;,&lt;bytes&gt;[,"&lt;address&gt;",&lt;port&gt;]:&lt;data&gt;</c>: the data at once: UDP in
/// 1.x, whose passive receiving is TCP's only (5.2.25);</item>
/// <item><c>+CIPRECVDATA:&lt;bytes&gt;,["&lt;address&gt;",&lt;port&gt;,]&lt;data&gt;</c>: the data asked for, its sender
/// after <c>AT+CIPDINFO=1</c>. 1.7 answers <c>+CIPRECVDATA,&lt;bytes&gt;:&lt;data&gt;</c>, not as its document has it
/// (so the WiFiEspAT library's source says), so either sign is taken in either place;</item>
/// <item><c>+CIPRECVLEN:&lt;bytes&gt;,...</c>: for each link (empty, or -1, for one that is not there);</item>
/// <item><c>+CIPSTATE:</c> or <c>+CIPSTATUS:&lt;link&gt;,"&lt;type&gt;","&lt;address&gt;",&lt;port&gt;,...</c>;</item>
/// <item><c>+CIPDOMAIN:"&lt;address&gt;"</c>, in quotes or not.</item>
/// </list>
/// <para>
/// Every number is taken as untrusted: a link that is not 0 to 4 is none, a length that is no number, or before raw data
/// above <see cref="MostRaw"/>, is 0, and a length only says how many bytes are read, never where to.
/// </para>
/// <para>
/// What a link is, is a bit in each of eight bytes (1 for link 0 to 16 for link 4), not a byte for each link: on an AVR a
/// field at a fixed place takes a third of the code an element of an array does, and there are many questions here.
/// </para>
/// </remarks>
internal struct EspAtLinks
{
    public const byte None = 5;                 // no link: they are 0 to 4
    public const byte Listener = 5;             // the server's socket number

    // the server
    public const byte Listening = 1;
    public const byte Lost = 2;                 // the modem started again: its server is gone

    private const int MostRaw = 8192;           // more raw bytes than any ESP-AT sends at once (2920) or is asked for (2048)
    private const int TakeLimit = 2_000;        // milliseconds for raw bytes that stop coming, and one more for each byte

    // where the line is
    private const byte AtStart = 0;
    private const byte AfterRaw = 1;            // right behind raw data
    private const byte AtComma = 2;             // after a link's digit
    private const byte InWord = 3;
    private const byte InFields = 4;            // after a word that has fields
    private const byte InNothing = 5;           // a line that is nothing here

    // the words' numbers: those with fields (EspAtSign.Busy is the last), then whole lines
    private const byte Domain = 1;
    private const byte Data = 2;
    private const byte Lengths = 3;
    private const byte Status = 4;
    private const byte Arrived = 5;
    private const byte Closed = 7;
    private const byte Connected = 8;

    // the links, a bit each
    public byte Taken;                          // the program has it: a socket
    public byte Starting;                       // AT+CIPSTART not answered yet; with Udp: not sent yet; not Taken: given up
    public byte Ended;                          // the modem said CLOSED: the link is its own again
    public byte Broken;                         // bytes were lost, or the modem started again: nothing more on it
    public byte Left;                           // of Clients: gone, its bytes still there
    public byte Full;                           // the modem holds bytes for it
    private byte _udp;
    private byte _clients;
    private EspAtWaiting _waiting;

    // the command that waits: when its time is over, and what its line has in the places of its template
    public int Deadline;                        // Environment.TickCount's
    public byte About;                          // the link
    public ushort Count;
    public ushort Port;
    public uint Address;                        // and the address the modem answers a name with
    public string? Host;

    public EspAtSign Sign;                      // the reply the command waits for, once it came: nothing is read until it is taken
    public bool Asking;                         // a networking command waits for its reply
    public bool Commanded;                      // another command (a join) went out: raw data in its way is dropped
    public bool Late;                           // a command's time ran out: its reply may still come
    public bool Spoken;                         // the console may have written to the modem since the last command
    public bool Accepted;                       // OK came where the prompt was waited for
    public bool Doubtful;                       // more than OK came to AT, so that another OK may follow
    public bool Restarted;                      // the modem said ready
    public bool Set;                            // the modem was asked for all it needs to network
    public bool Able;                           // and can
    private bool _informed;
    public byte Server;
    public NetError Error;

    public ushort Raw;                          // raw bytes that come next
    public byte RawOf;                          // the link whose they are, its bit
    public bool RawAsked;                       // and whether a command asked for them
    public byte Sending;                        // the link whose data went out last, its bit
    public byte From;                           // the link whose other end the next two are, its bit; 0: none's
    public ushort FromPort;
    public uint FromAddress;
    public ushort Looked;                       // when the modem last said what it holds: a time's low bits
    public bool Unsure;                         // a read took all that was known of: there may be more

    private byte _part;                         // where the line is
    private byte _word;                         // the next char of the word it may be: its place in Words
    private byte _at;                           // how many chars of the word it has
    private byte _kind;                         // the word, once it has fields: its number
    private byte _field;                        // the field it is in; 0 ends with the sign after the word
    private byte _link;
    private byte _run;                          // bytes that came with no gap between them
    private ushort _length;
    private EspAtValue _value;

    /// <summary>The UDP links.</summary>
    public byte Udp
    {
        readonly get => EspAtUse.Udp ? _udp : (byte)0;
        set
        {
            if (EspAtUse.Udp)
            {
                _udp = value;
            }
        }
    }

    /// <summary>The links on which a client of the server came, which Accept has not given yet.</summary>
    public byte Clients
    {
        readonly get => EspAtUse.Server ? _clients : (byte)0;
        set
        {
            if (EspAtUse.Server)
            {
                _clients = value;
            }
        }
    }

    /// <summary><c>AT+CIPDINFO=1</c>: <c>+CIPRECVDATA</c> names the sender.</summary>
    public bool Informed
    {
        readonly get => EspAtUse.Udp && _informed;
        set
        {
            if (EspAtUse.Udp)
            {
                _informed = value;
            }
        }
    }

    /// <summary>The time of the command that waits is over.</summary>
    public readonly bool Over => Environment.TickCount - Deadline >= 0;

    /// <summary>The connections the program has that are not broken, nor given to another client since.</summary>
    public readonly byte Streams => (byte)(Taken & ~(Udp | Broken | Clients));

    /// <summary>The UDP links the program has that still are.</summary>
    public readonly byte Datagrams => (byte)(Taken & Udp & ~(Broken | Ended | Clients));

    /// <summary>The bit of link <paramref name="number"/>, 0 for a number that is no link's.</summary>
    public static byte Bit(int number) => (uint)number < None ? (byte)(1 << number) : (byte)0;

    /// <summary>Gives the command that waits <paramref name="milliseconds"/> from now.</summary>
    public void Wait(int milliseconds) => Deadline = Environment.TickCount + milliseconds;

    /// <summary>The bytes the modem holds for link <paramref name="number"/>, 0 to 4.</summary>
    public readonly ushort Waiting(int number) => _waiting[number];

    /// <summary>
    /// The next byte for the Wi-Fi logic's parser, seen here first; -1 when none has come, or while a reply or raw data
    /// waits to be taken.
    /// </summary>
    public int Read<TPort>(ref TPort port) where TPort : struct, ISerialPort
    {
        if (Commanded)
        {
            Take(ref port, default);
        }

        // a pause after 255 bytes with no gap, so that a modem that never stops sending cannot keep a wait from its end
        var c = -1;
        if (Raw == 0 && Sign == EspAtSign.None && ++_run != 0)
        {
            c = port.ReadByte();
            if (c < 0)
            {
                _run = 0;
            }
            else
            {
                Feed((byte)c);
            }
        }

        return c;
    }

    /// <summary>Before a byte goes out: raw data that nobody took is dropped, as the reply comes after it.</summary>
    public void Writing<TPort>(ref TPort port) where TPort : struct, ISerialPort
    {
        Commanded = !Asking;
        Take(ref port, default);
    }

    /// <summary>
    /// Reads the raw bytes that come next into <paramref name="into"/>, at most its length, and drops the rest: how many
    /// it holds. Bytes that stop coming (the port lost some) end it: a connection is broken then, as it is when bytes
    /// that no command asked for were dropped.
    /// </summary>
    public int Take<TPort>(ref TPort port, Span<byte> into) where TPort : struct, ISerialPort
    {
        ushort count = 0;
        if (Raw > 0)
        {
            var broken = into.IsEmpty && !RawAsked;
            var over = (ushort)(Environment.TickCount + TakeLimit + Raw);
            do
            {
                var c = port.ReadByte();
                if (c >= 0)
                {
                    Raw--;
                    if (count < into.Length)
                    {
                        into[count++] = (byte)c;
                    }
                }
                else if ((short)(Environment.TickCount - over) >= 0)
                {
                    Raw = 0;
                    broken = true;
                }
            }
            while (Raw > 0);

            if (broken)
            {
                Broken |= (byte)(RawOf & ~Udp);
            }
        }

        return count;
    }

    /// <summary>Notes why a call fails, or that it does not, and gives what it returns.</summary>
    public int Fail(NetError error, int result)
    {
        Error = error;
        return result;
    }

    /// <summary>Forgets what the link of <paramref name="me"/> was.</summary>
    public void Forget(byte me)
    {
        var others = (byte)~me;
        Taken &= others;
        Udp &= others;
        Starting &= others;
        Ended &= others;
        Broken &= others;
        Full &= others;
        From &= others;
    }

    /// <summary>The modem holds <paramref name="bytes"/> for link <paramref name="number"/>.</summary>
    public void Holds(byte number, ushort bytes)
    {
        var me = Bit(number);
        if ((me & ~Starting) != 0)              // UDP not started has its port there
        {
            _waiting[number] = bytes;
            Full |= me;
            if (bytes == 0)
            {
                Full ^= me;
            }
        }
    }

    /// <summary>Takes the next byte that is not raw data.</summary>
    private void Feed(byte c)
    {
        if (_part == AfterRaw)
        {
            // the line's end comes after the data asked for, or OK itself: anything else, and a byte of the data, or of
            // its length, was lost on the way
            if (RawAsked && c is not ((byte)'\r' or (byte)'O'))
            {
                Broken |= (byte)(RawOf & ~Udp);
            }

            _part = AtStart;
        }

        if (c < ' ')
        {
            if (c is (byte)'\r' or (byte)'\n')
            {
                End();
                _part = AtStart;
            }
            else
            {
                _part = InNothing;
            }
        }
        else if (_part == AtStart)
        {
            if (c == '>')
            {
                if (Asking)
                {
                    Sign = EspAtSign.Prompt;
                }
            }
            else if (c != ' ')                  // one comes after the prompt in 1.x
            {
                _word = 1;
                _at = 0;
                _part = AtComma;
                _link = (byte)(c - '0');
                if (_link >= None)
                {
                    _link = None;
                    _part = InWord;
                    Match(c);
                }
            }
        }
        else if (_part == AtComma)
        {
            _part = c == ',' ? InWord : InNothing;
        }
        else if (_part == InWord)
        {
            Match(c);
        }
        else if (_part == InFields)
        {
            Field(c);
        }
    }

    /// <summary>
    /// The next char of a word: of the word so far, or of a later one that begins the same; the sign after a word that
    /// has fields ends field 0.
    /// </summary>
    private void Match(byte c)
    {
        const byte Comparing = 0;
        const byte Passing = 1;                 // to the next word
        const byte Sharing = 2;                 // at how many chars it shares with the one before

        var doing = Comparing;
        while (true)
        {
            var one = Words[_word++];
            if (doing == Sharing)
            {
                if (one < _at)
                {
                    _part = InNothing;          // no word begins as the line does
                    return;
                }

                doing = one == _at ? Comparing : Passing;
            }
            else if (one < ' ')
            {
                if (doing == Comparing)
                {
                    // the word is whole, and the line goes on
                    _kind = one;
                    _field = 0;
                    _length = 0;
                    _part = InNothing;
                    if (one <= (byte)EspAtSign.Busy)
                    {
                        _part = InFields;
                        _value = default;
                        Field(c);
                    }

                    return;
                }

                doing = Sharing;
            }
            else if (doing == Comparing)
            {
                if (one == c)
                {
                    _at++;
                    return;
                }

                doing = Passing;
            }
        }
    }

    /// <summary>A char of a field, or the sign that ends it.</summary>
    private void Field(byte c)
    {
        if (c is (byte)',' or (byte)':')
        {
            EndField(c);
        }
        else
        {
            _value.Take(c);
        }
    }

    /// <summary>A field ended, with <paramref name="c"/> after it (0: the line's end).</summary>
    private void EndField(byte c)
    {
        var number = _value.Number;
        var field = _field++;
        if (_kind == Lengths)
        {
            Holds((byte)(field - 1), number);
        }
        else if (_kind == Domain)
        {
            if (field == 1 && Address == 0)
            {
                Address = _value.Address;
            }
        }
        else if (field > 0)
        {
            if (_kind == Data)
            {
                field++;                        // it has no link: the command's, and then as +IPD
                _link = About;
            }

            if (field == 1)
            {
                _link = number < None ? (byte)number : None;
            }
            else if (field == 2)
            {
                _length = number > MostRaw ? (ushort)0 : number;
                if (_kind == Arrived && c == 0)
                {
                    Holds(_link, number);
                }
            }
            else if (EspAtUse.Ends && (_kind != Status || _link == About))
            {
                if (field == 3)
                {
                    FromAddress = _value.Address;
                }
                else if (field == 4)
                {
                    FromPort = number;
                    From = Bit(_link);
                }
            }

            // the raw bytes: after +IPD's colon; after the length, or the sender's port, of +CIPRECVDATA
            if (_kind == Arrived ? c == ':' : _kind == Data && c != 0 && field == (Informed ? 4 : 2))
            {
                Raw = _length;
                RawOf = Bit(_link);
                RawAsked = _kind == Data;
                if (field == 2)
                {
                    From = 0;                   // and no sender
                }

                _part = AfterRaw;
            }
        }

        _value = default;
    }

    /// <summary>The line ended.</summary>
    private void End()
    {
        // a word's number, or a char of the word the line ended in
        var kind = _part == InWord ? Words[_word] : _kind;
        if (_part == InFields)
        {
            EndField(0);
        }
        else if (_part != InWord)
        {
            return;
        }

        var me = Bit(_link);
        if (kind == Closed)
        {
            if ((Clients & me) != 0)
            {
                // the client that waits for Accept: gone, unless it left bytes
                Left |= me;
                Clients &= (byte)(Full | ~me);
            }
            else if (Asking || (Taken & me) != 0)
            {
                Ended |= me;
            }
            else
            {
                Starting &= (byte)~me;          // a connection the program gave up
            }
        }
        else if (kind == Connected)
        {
            // the connection the program starts, or a client of the server: the modem gives a link again once it said
            // CLOSED, whether the program closed its socket yet or not
            if (EspAtUse.Server && (Starting & me) == 0)
            {
                Holds(_link, 0);
                Clients |= me;
                Ended |= me;
                Left &= (byte)~me;
                From = 0;
            }
        }
        else if (kind is >= (byte)EspAtSign.Busy and <= (byte)EspAtSign.Ready)
        {
            Say((EspAtSign)kind);
        }
    }

    /// <summary>A reply, or the modem's own ready.</summary>
    private void Say(EspAtSign sign)
    {
        if (sign == EspAtSign.Ready)
        {
            // it started again: no connection, no server, and its settings are the first ones
            Broken |= (byte)(Taken & ~Starting);
            Starting &= Taken;
            Clients = 0;
            if (EspAtUse.Server && Server != 0)
            {
                Server = Lost;
            }

            Set = false;
            Restarted = true;
            sign = EspAtSign.Error;
        }

        if (sign == EspAtSign.Unsent)
        {
            Broken |= Sending;
        }

        if (Asking)
        {
            Sign = sign == EspAtSign.Fail ? EspAtSign.Error : sign;
        }
        else if (sign != EspAtSign.Busy)
        {
            Late = false;                       // the command whose time ran out has ended
        }
    }

    /// <summary>
    /// The words, in an order in which those that begin the same follow each other. Before each, how many chars it
    /// shares with the one before, which are left out; after each, its number: 1 to 6 have fields, the others are whole
    /// lines (<see cref="EspAtSign"/>'s numbers, <see cref="Closed"/> and <see cref="Connected"/>). A 0 and a 15 end them.
    /// </summary>
    private static ReadOnlySpan<byte> Words =>
        ("\u0000+CIPDOMAIN\u0001\u0004RECVDATA\u0002\u0008LEN\u0003\u0004STAT\u0004\u0001IPD\u0005"u8
         + "\u0000CLOSED\u0007\u0001ONNECT\u0008\u0000ERROR\u0009\u0000FAIL\u000A\u0000OK\u000B"u8
         + "\u0000SEND FAIL\u000C\u0005OK\u000D\u0000busy \u0006\u0000ready\u000E\u0000\u000F"u8);
}

/// <summary>
/// The networking half of the modem's logic: <see cref="EspAt"/>'s members over the links, which the caller keeps
/// (<see cref="EspAt"/> in a static field, <see cref="EspAtCore{TPort}"/> in its wire).
/// </summary>
internal partial struct EspAtLogic<TWire>
{
    private const int MostHost = 239;           // AT+CIPDOMAIN="..." and its CR LF in the 256 bytes a command may have
    private const int MostPiece = 2048;         // of AT+CIPSEND and AT+CIPRECVDATA: the ESP8266's most
    private const int MostDatagram = 1472;      // as Net.Send's: an Ethernet frame's 1500, less 20 and 8 for the headers
    private const int SetUpLimit = 5_000;       // for a call that has no timeout
    private const int Pause = 50;               // after which no second reply comes from a modem that has said OK

    private const byte AnyLink = 31;

    // the places in a line that EspAtLinks' fields fill
    private const byte LinkPlace = 1;           // About
    private const byte CountPlace = 2;
    private const byte AddressPlace = 3;
    private const byte PortPlace = 4;
    private const byte HostPlace = 5;

    /// <inheritdoc cref="EspAt.Resolve"/>
    public IpAddress Resolve(ref EspAtLinks links, string host, int timeoutMilliseconds)
    {
        links.Wait(timeoutMilliseconds);
        return new IpAddress(Find(ref links, timeoutMilliseconds > 0 ? host : null));
    }

    /// <inheritdoc cref="EspAt.Connect(string, int, int)"/>
    public int Connect(ref EspAtLinks links, string host, int port, int timeoutMilliseconds)
    {
        links.Wait(timeoutMilliseconds);
        var address = Find(ref links, timeoutMilliseconds > 0 && IsPort(port) ? host : null);
        return address == 0 ? -1 : Start(ref links, address, port);
    }

    /// <inheritdoc cref="EspAt.Connect(IpAddress, int, int)"/>
    public int Connect(ref EspAtLinks links, IpAddress address, int port, int timeoutMilliseconds)
    {
        links.Wait(timeoutMilliseconds);
        return timeoutMilliseconds <= 0 || !IsPort(port) || address == IpAddress.None
            ? links.Fail(NetError.Failed, -1)
            : Start(ref links, address.Value, port);
    }

    private static bool IsPort(int port) => port is > 0 and < 65536;

    /// <summary>The address of a host, 0 with why when it has none.</summary>
    private uint Find(ref EspAtLinks links, string? host)
    {
        links.Address = 0;
        var error = NetError.Failed;
        if (host is not null && host.Length > 0)
        {
            error = NetError.None;
            var value = default(EspAtValue);
            foreach (var c in host)
            {
                value.Take((byte)c);
                if (c is <= ' ' or '"' or ',' or '\\' or > '~')
                {
                    error = NetError.NotFound;  // no host has them, and a command would end at some
                }
            }

            if (error == NetError.None)
            {
                links.Address = value.Address;
                if (links.Address == 0)
                {
                    error = host.Length > MostHost ? NetError.NotSupported : Prepare(ref links);
                    if (error == NetError.None)
                    {
                        links.Host = host;
                        Command(ref links, "AT+CIPDOMAIN=\"\u0005\""u8, EspAtSign.Ok);
                        if (links.Address == 0)
                        {
                            error = Why(ref links, NetError.NotFound);
                        }
                    }
                }
            }
        }

        links.Error = error;
        return links.Address;
    }

    /// <summary>A TCP connection, on the highest free link: its number, or -1 with why.</summary>
    private int Start(ref EspAtLinks links, uint address, int port)
    {
        var number = FreeLink(ref links);
        if (number >= 0)
        {
            var me = EspAtLinks.Bit(number);
            links.Starting |= me;
            links.Address = address;
            links.Port = (ushort)port;
            if (Command(ref links, "AT+CIPSTART=\u0001,\"TCP\",\"\u0003\",\u0004"u8, EspAtSign.Ok) == EspAtSign.Ok)
            {
                links.Taken |= me;
            }
            else
            {
                links.Error = Why(ref links, NetError.Failed);
                number = -1;
            }

            if (!links.Late)
            {
                links.Starting &= (byte)~me;
            }                                   // else the modem goes on with it: FreeLink closes it later
        }

        return number;
    }

    /// <inheritdoc cref="EspAt.Listen"/>
    public int Listen(ref EspAtLinks links, int port)
    {
        EspAtUse.Server = true;
        links.Wait(SetUpLimit);
        var error = IsPort(port) ? Prepare(ref links) : NetError.Failed;
        if (error == NetError.None && links.Server != 0)
        {
            error = NetError.NotSupported;      // "Only one server can be created at most" (AT+CIPSERVER)
        }

        if (error == NetError.None)
        {
            links.Port = (ushort)port;
            if (Command(ref links, "AT+CIPSERVER=1,\u0004"u8, EspAtSign.Ok) == EspAtSign.Ok)
            {
                links.Server = EspAtLinks.Listening;
                return links.Fail(NetError.None, EspAtLinks.Listener);
            }

            error = Why(ref links, NetError.Failed);
        }

        return links.Fail(error, -1);
    }

    /// <inheritdoc cref="EspAt.Accept"/>
    public int Accept(ref EspAtLinks links, int listener, int timeoutMilliseconds)
    {
        links.Wait(timeoutMilliseconds);
        while (true)
        {
            var over = Pump(ref links, 0);
            if (listener != EspAtLinks.Listener || links.Server != EspAtLinks.Listening)
            {
                return links.Fail(NetError.Closed, -1);
            }

            byte me = 1;
            for (byte i = 0; i < EspAtLinks.None; i++)
            {
                if ((links.Clients & ~links.Taken & me) != 0)
                {
                    links.Clients ^= me;
                    links.Taken |= me;
                    links.Ended ^= (byte)(me & ~links.Left);
                    return links.Fail(NetError.None, i);
                }

                me <<= 1;
            }

            if (over)
            {
                return links.Fail(NetError.Timeout, -1);
            }
        }
    }

    /// <inheritdoc cref="EspAt.Write"/>
    public int Write(ref EspAtLinks links, int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        var me = EspAtLinks.Bit(socket);
        links.Wait(timeoutMilliseconds);
        var until = links.Deadline;
        var taken = 0;
        while (true)
        {
            var over = Pump(ref links, 0);
            var error = NetError.Closed;
            if ((links.Streams & ~links.Ended & me) != 0)
            {
                error = NetError.None;
                if (taken != data.Length)
                {
                    error = NetError.Timeout;
                    if (taken == 0 || !over)
                    {
                        links.About = (byte)socket;
                        error = Push(ref links, "AT+CIPSEND=\u0001,\u0002"u8, data, taken);
                        links.Deadline = until;
                        if (links.Sending != 0)
                        {
                            taken += links.Count;       // the modem has them, though SEND OK may be late
                        }
                    }
                }
            }

            if (error != NetError.None || taken == data.Length)
            {
                return links.Fail(error, taken);
            }
        }
    }

    /// <summary>
    /// One <c>AT+CIPSEND</c>: the command, the prompt, the bytes from <paramref name="at"/> on, <c>SEND OK</c>. <see cref="EspAtLinks.Sending"/> is the
    /// link when the modem has the bytes, else 0. One the modem takes is seen through to its end, up to two seconds
    /// past the deadline each for the prompt and the end: half of one would leave the modem waiting for the rest.
    /// </summary>
    private NetError Push(ref EspAtLinks links, ReadOnlySpan<byte> line, ReadOnlySpan<byte> bytes, int at)
    {
        var me = EspAtLinks.Bit(links.About);
        links.Sending = 0;
        links.Accepted = false;
        links.Count = (ushort)(bytes.Length - at > MostPiece ? MostPiece : bytes.Length - at);
        if (Command(ref links, line, EspAtSign.Prompt) == EspAtSign.Prompt)
        {
            for (ushort i = 0; i < links.Count; i++)
            {
                Wire.WriteByte(bytes[at + i]);
            }

            links.Sending = me;
            if (Command(ref links, default, EspAtSign.Sent) == EspAtSign.Sent)
            {
                return NetError.None;
            }

            if (!links.Late)
            {
                links.Sending = 0;
                links.Broken |= me;             // ERROR or SEND FAIL: some of the bytes are lost
            }
        }
        else if (links.Late && links.Accepted)
        {
            // OK but no prompt: it was lost on the way, and the modem takes the next bytes for the data. It gets blanks,
            // which are no command either, and the connection is over
            links.Broken |= me;
            for (var i = links.Count; i > 0; i--)
            {
                Wire.WriteByte((byte)' ');
            }
        }

        return Why(ref links, ((links.Ended | links.Broken) & me) != 0 ? NetError.Closed : NetError.Failed);
    }

    /// <inheritdoc cref="EspAt.Read"/>
    public int Read(ref EspAtLinks links, int socket, Span<byte> buffer, int timeoutMilliseconds)
    {
        var me = EspAtLinks.Bit(socket);
        links.Wait(timeoutMilliseconds);
        while (true)
        {
            var over = Pump(ref links, 0);
            var error = NetError.Closed;
            if ((links.Streams & me) != 0)
            {
                if (buffer.IsEmpty)
                {
                    return links.Fail(NetError.None, 0);
                }

                if (Holds(ref links, me))
                {
                    var count = Fetch(ref links, (byte)socket, buffer);
                    if (count > 0)
                    {
                        return links.Fail(NetError.None, count);
                    }

                    error = NetError.None;
                }
                else if ((links.Ended & me) == 0)
                {
                    error = NetError.None;
                }
            }

            if (error == NetError.Closed)
            {
                return links.Fail(error, -1);
            }

            if (over)
            {
                return links.Fail(NetError.Timeout, 0);
            }
        }
    }

    /// <summary>
    /// Whether the modem holds bytes for the link of <paramref name="me"/>: asked with <c>AT+CIPRECVLEN?</c> when its
    /// last <c>+IPD</c> may not say all (after a read that took all it told of), and once a second while it says
    /// nothing, as a line can be lost.
    /// </summary>
    private bool Holds(ref EspAtLinks links, byte me)
    {
        if (((links.Full | links.Starting) & me) == 0)
        {
            var quiet = (ushort)(Environment.TickCount - links.Looked);
            if (links.Unsure || quiet >= Again)
            {
                links.Looked += quiet;
                var until = links.Deadline;
                links.Wait(CommandLimit);
                Command(ref links, "AT+CIPRECVLEN?"u8, EspAtSign.Ok);
                links.Unsure = links.Late;
                links.Deadline = until;
            }
        }

        return (links.Full & me) != 0;
    }

    /// <summary>
    /// Reads what the modem holds for link <paramref name="number"/> into <paramref name="buffer"/>
    /// (<c>AT+CIPRECVDATA</c>), what does not fit dropped: how many bytes; 0 when there were none after all, or its
    /// <c>OK</c> did not come, so that some of the bytes may not have either: a connection is broken then, a datagram lost.
    /// </summary>
    private int Fetch(ref EspAtLinks links, byte number, Span<byte> buffer)
    {
        var me = EspAtLinks.Bit(number);
        var udp = (links.Udp & me) != 0;
        var until = links.Deadline;
        var count = 0;
        links.Wait(CommandLimit);
        Inform(ref links, udp);
        if (!links.Late)
        {
            // a datagram is asked for whole: what is left of one is not another
            links.About = number;
            links.Count = (ushort)(udp || buffer.Length > MostPiece ? MostPiece : buffer.Length);
            links.RawAsked = false;
            var sign = Command(ref links, "AT+CIPRECVDATA=\u0001,\u0002"u8, EspAtSign.Data);
            if (sign == EspAtSign.Data)
            {
                count = Wire.Take(buffer);
                sign = Command(ref links, default, EspAtSign.Ok);
            }

            if (!udp && (sign == EspAtSign.None || (sign == EspAtSign.Ok && !links.RawAsked)))
            {
                links.Broken |= me;             // OK after no data at all: the line was not read as one
            }

            if (links.Late || (links.Broken & me) != 0)
            {
                count = 0;
            }
            else
            {
                // what +IPD told of and is not read yet is still there; less than was asked for was all there was
                var left = links.Waiting(number) - count;
                if (udp || left < 0 || count < links.Count)
                {
                    left = 0;
                    links.Unsure = udp || count == links.Count;
                }

                links.Holds(number, (ushort)left);
            }
        }

        links.Looked = (ushort)Environment.TickCount;
        links.Deadline = until;
        return count;
    }

    /// <summary>
    /// Has the modem name a datagram's sender, or not, in what is read (<c>AT+CIPDINFO</c>). Only for UDP: after the
    /// length in <c>+CIPRECVDATA</c>, 1.x has the data where 2.x would have the sender, and a connection's data may look
    /// like one.
    /// </summary>
    private void Inform(ref EspAtLinks links, bool on)
    {
        if (links.Informed != on)
        {
            links.About = on ? (byte)1 : (byte)0;
            if (Command(ref links, "AT+CIPDINFO=\u0001"u8, EspAtSign.Ok) == EspAtSign.Ok)
            {
                links.Informed = on;
            }
        }
    }

    /// <inheritdoc cref="EspAt.Available"/>
    public int Available(ref EspAtLinks links, int socket)
    {
        var me = EspAtLinks.Bit(socket);
        links.Wait(CommandLimit);
        Pump(ref links, AnyLink);
        Hear(ref links, (byte)socket, me);
        return (links.Taken & ~(links.Broken | links.Clients) & me) == 0 ? 0
            : links.Raw > 0 && links.RawOf == me ? links.Raw
            : Holds(ref links, me) ? links.Waiting(socket) : 0;
    }

    /// <inheritdoc cref="EspAt.IsSocketConnected"/>
    public bool IsSocketConnected(ref EspAtLinks links, int socket)
    {
        Pump(ref links, AnyLink);
        return (links.Streams & (links.Unsure ? AnyLink : links.Full | ~links.Ended) & EspAtLinks.Bit(socket)) != 0;
    }

    /// <inheritdoc cref="EspAt.Remote"/>
    public IpEndPoint Remote(ref EspAtLinks links, int socket)
    {
        var me = EspAtLinks.Bit(socket);
        EspAtUse.Ends = true;
        Pump(ref links, AnyLink);
        if ((links.Streams & ~(links.Ended | links.From) & me) != 0)
        {
            links.Wait(CommandLimit);
            links.About = (byte)socket;
            if (Command(ref links, "AT+CIPSTATE?"u8, EspAtSign.Ok) == EspAtSign.Error)
            {
                Command(ref links, "AT+CIPSTATUS"u8, EspAtSign.Ok);
            }
        }

        return Sender(ref links, me);
    }

    /// <inheritdoc cref="EspAt.OpenUdp"/>
    public int OpenUdp(ref EspAtLinks links, int localPort)
    {
        EspAtUse.Udp = EspAtUse.Ends = true;
        links.Wait(SetUpLimit);
        if ((uint)localPort > 65535)
        {
            return links.Fail(NetError.Failed, -1);
        }

        var number = FreeLink(ref links);
        if (number >= 0)
        {
            // started with its first Send or Receive: AT+CIPSTART wants to know where to. Any port: one of 49152 to 65535
            var me = EspAtLinks.Bit(number);
            links.Holds((byte)number, (ushort)(localPort != 0 ? localPort : 0xC000 | Environment.TickCount));
            links.Full &= (byte)~me;
            links.Taken |= me;
            links.Udp |= me;
            links.Starting |= me;
        }

        return number;
    }

    /// <summary>Starts the UDP link <paramref name="number"/> on its own port, towards an address, unless it has; the links' error says why not.</summary>
    private void StartUdp(ref EspAtLinks links, byte number, byte me, uint address, ushort port)
    {
        links.Error = NetError.None;
        if ((links.Starting & links.Udp & me) != 0)
        {
            links.Error = Prepare(ref links);
            if (links.Error == NetError.None)
            {
                Inform(ref links, true);        // 1.x names a datagram's sender in +IPD, 2.x in +CIPRECVDATA, both after this
                links.About = number;
                links.Address = address;
                links.Port = port;
                links.Count = links.Waiting(number);
                if (Command(ref links, "AT+CIPSTART=\u0001,\"UDP\",\"\u0003\",\u0004,\u0002,2"u8, EspAtSign.Ok) != EspAtSign.Ok)
                {
                    links.Error = Why(ref links, NetError.Failed);
                    if (!links.Late)
                    {
                        return;
                    }

                    links.Broken |= me;         // it may have started: Close closes it
                }

                links.Starting &= (byte)~me;
            }
        }
    }

    /// <summary>
    /// Has a UDP link receive before the program sent anything on it: started with no one to send to, "0.0.0.0" and its
    /// own port, as Arduino's WiFiEspAT library starts one.
    /// </summary>
    private void Hear(ref EspAtLinks links, byte number, byte me) =>
        StartUdp(ref links, number, me, 0, me != 0 ? links.Waiting(number) : (ushort)0);

    /// <inheritdoc cref="EspAt.Send"/>
    public bool Send(ref EspAtLinks links, int socket, IpEndPoint to, ReadOnlySpan<byte> datagram)
    {
        var me = EspAtLinks.Bit(socket);
        links.Wait(CommandLimit);
        Pump(ref links, 0);
        links.Error = NetError.Failed;
        if (to.Port != 0 && !datagram.IsEmpty && datagram.Length <= MostDatagram)
        {
            StartUdp(ref links, (byte)socket, me, to.Address.Value, (ushort)to.Port);
            if (links.Error == NetError.None)
            {
                links.Error = NetError.Closed;
                if ((links.Datagrams & me) != 0)
                {
                    links.About = (byte)socket;
                    links.Address = to.Address.Value;
                    links.Port = (ushort)to.Port;
                    links.Error = Push(ref links, "AT+CIPSEND=\u0001,\u0002,\"\u0003\",\u0004"u8, datagram, 0);
                }
            }
        }

        return links.Error == NetError.None;
    }

    /// <inheritdoc cref="EspAt.Receive"/>
    public int Receive(ref EspAtLinks links, int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds)
    {
        var me = EspAtLinks.Bit(socket);
        links.Wait(timeoutMilliseconds);
        var until = links.Deadline;
        var count = 0;
        while (true)
        {
            var over = Pump(ref links, me);
            links.Wait(CommandLimit);
            Hear(ref links, (byte)socket, me);
            links.Deadline = until;
            if (links.Error == NetError.None && (links.Datagrams & me) == 0)
            {
                links.Error = NetError.Closed;
            }

            if (links.Error != NetError.None)
            {
                break;
            }

            if (links.Raw > 0 && links.RawOf == me)
            {
                count = Wire.Take(buffer);      // 1.x: the datagram itself
            }
            else if (Holds(ref links, me))
            {
                links.From = 0;
                count = Fetch(ref links, (byte)socket, buffer);
            }

            if (count > 0)
            {
                break;
            }

            if (over)
            {
                links.Error = NetError.Timeout;
                break;
            }
        }

        from = count > 0 ? Sender(ref links, me) : default;
        return count;
    }

    /// <inheritdoc cref="EspAt.Close"/>
    public void Close(ref EspAtLinks links, int socket)
    {
        links.Wait(CommandLimit);
        Pump(ref links, 0);
        var closing = (byte)(EspAtLinks.Bit(socket) & links.Taken);
        if (EspAtUse.Server && socket == EspAtLinks.Listener)
        {
            if (links.Server == EspAtLinks.Listening)
            {
                Command(ref links, "AT+CIPSERVER=0"u8, EspAtSign.Ok);
            }

            links.Server = 0;
            closing = (byte)(links.Clients & ~links.Taken);     // the clients nobody took
        }

        byte me = 1;
        for (byte i = 0; i < EspAtLinks.None; i++)
        {
            if ((closing & me) != 0)
            {
                CloseLink(ref links, i, me);
            }

            me <<= 1;
        }
    }

    /// <summary>Closes a link, if the modem still has it, and frees it, or leaves it to the client that came on it since.</summary>
    private void CloseLink(ref EspAtLinks links, byte number, byte me)
    {
        var there = ((links.Ended & links.Taken | links.Starting & links.Udp) & me) == 0;
        if (there)
        {
            // what comes on it now is the end of it, or a new client
            links.Clients &= (byte)~me;
            links.Forget(me);
            links.Taken |= me;
            links.About = number;
            Command(ref links, "AT+CIPCLOSE=\u0001"u8, EspAtSign.Ok);
        }

        // a client that came since keeps its bytes
        if ((links.Clients & me) != 0)
        {
            links.Taken &= (byte)~me;
            links.Udp &= (byte)~me;
            links.Broken &= (byte)~me;
        }
        else
        {
            links.Forget(me);
            if (there && links.Late)
            {
                links.Starting |= me;           // not closed in time: FreeLink closes it when it needs one
            }
        }
    }

    /// <summary>
    /// A link nobody has, for the program: the highest, as the modem gives its server's clients the lowest. -1 with why:
    /// the modem has no network, or its links are in use. One that was given up (its time ran out) is closed first.
    /// </summary>
    private int FreeLink(ref EspAtLinks links)
    {
        links.Error = Prepare(ref links);
        if (links.Error == NetError.None)
        {
            byte me = 16;
            for (byte i = EspAtLinks.None; i-- > 0;)
            {
                if ((links.Starting & ~links.Taken & me) != 0)
                {
                    CloseLink(ref links, i, me);
                }

                if (((links.Taken | links.Clients | links.Starting) & me) == 0)
                {
                    links.Forget(me);
                    links.About = i;
                    return i;
                }

                me >>= 1;
            }

            links.Error = NetError.NoSocket;
        }

        return -1;
    }

    /// <summary>The other end last heard of, when it is that of the link of <paramref name="me"/>.</summary>
    private static IpEndPoint Sender(ref EspAtLinks links, byte me) =>
        (links.From & me) != 0 ? new IpEndPoint(new IpAddress(links.FromAddress), links.FromPort) : default;

    /// <summary>
    /// Reads what the modem sent: true when the call's time is over. Raw data of other links than those of
    /// <paramref name="mine"/> is dropped, but for that: a call that does not wait leaves it to the one that wants it.
    /// </summary>
    private bool Pump(ref EspAtLinks links, byte mine)
    {
        var over = links.Over;
        links.Commanded = false;
        links.Spoken = Wire.Shared;
        Drain();
        Restarted(ref links);
        if (!over && (links.RawOf & mine) == 0)
        {
            Wire.Take(default);
        }

        return over;
    }

    /// <summary><see cref="IsConnected"/> once the program networks: false too after the modem started again.</summary>
    public bool IsStillConnected(ref EspAtLinks links)
    {
        Pump(ref links, AnyLink);
        return _connected;
    }

    /// <summary>After the modem said <c>ready</c>: it started again, and is on no network that the program joined.</summary>
    private void Restarted(ref EspAtLinks links)
    {
        if (links.Restarted)
        {
            links.Restarted = false;
            _joined = _connected = false;
        }
    }

    /// <summary>
    /// What every call that needs the network does first: a network joined, and the modem set to several links that keep
    /// their data until it is asked for. The first time it sends the lines that do that: what a program before a reset
    /// of the board left in the modem goes first, its server and its connections (<c>AT+CIPMUX</c> "can only be changed
    /// after all connections are disconnected"); then several links; no sender in what is read; and passive receiving,
    /// <c>AT+CIPRECVTYPE</c> since ESP-AT 3.3, <c>AT+CIPRECVMODE</c> before.
    /// </summary>
    private NetError Prepare(ref EspAtLinks links)
    {
        EspAtUse.Network = true;
        Pump(ref links, 0);
        if (_connected && !links.Set)
        {
            Command(ref links, "ATE0"u8, EspAtSign.Ok);
            Did(ref links, "AT+CIPSERVER=0,1"u8);
            Did(ref links, "AT+CIPCLOSE=5"u8);
            var able = Did(ref links, "AT+CIPMUX=1"u8);
            Did(ref links, "AT+CIPDINFO=0"u8);
            links.Able = able & (Did(ref links, "AT+CIPRECVTYPE=5,1"u8) || Did(ref links, "AT+CIPRECVMODE=1"u8));
            links.Informed = false;
            links.Set = _connected && !links.Late;      // (it may have started again in the middle)
        }

        return !_connected ? NetError.NoNetwork : !links.Set ? NetError.Timeout : links.Able ? NetError.None : NetError.NotSupported;
    }

    /// <summary>Sends a line that sets the modem up, unless the one before ran out of time: true when it said OK.</summary>
    private bool Did(ref EspAtLinks links, ReadOnlySpan<byte> line) =>
        !links.Late && Command(ref links, line, EspAtSign.Ok) == EspAtSign.Ok;

    /// <summary>
    /// Waits until the modem has nothing more to say to what it got before, as that would be taken for the next command's
    /// reply: true when it answers again. <c>AT</c> on a line of its own finds out. A modem still on a command whose time
    /// ran out is busy and drops it; one that got the program's text says ERROR to that first.
    /// </summary>
    private bool Settled(ref EspAtLinks links)
    {
        links.Doubtful = links.Late;
        links.Late = links.Spoken = false;
        Command(ref links, "\r\nAT"u8, EspAtSign.Fail);

        // with anything but one OK, another may follow: that was the late command's, or AT went out twice
        var start = Environment.TickCount;
        while (links.Doubtful && !links.Late && Environment.TickCount - start < Pause)
        {
            Drain();
        }

        return !links.Late;
    }

    /// <summary>Before a join, or leaving the network: a networking command whose time ran out may still hold the modem.</summary>
    public void Settle(ref EspAtLinks links)
    {
        if (links.Late)
        {
            links.Wait(Retry);
            Settled(ref links);
        }
    }

    /// <summary>
    /// Sends a command (none for an empty <paramref name="line"/>: the reply to what went before) and waits for
    /// <paramref name="want"/> or an error until the links' deadline, or for two seconds if that is later and something
    /// the modem began must be seen through. <see cref="EspAtSign.None"/> when the time ran out,
    /// <see cref="EspAtSign.Busy"/> when the modem was still on the command before and never took this one, both with
    /// <see cref="EspAtLinks.Late"/>. A line the modem drops as busy goes out again when that one has ended, or 200 ms
    /// later; raw data nobody asked for is dropped. <see cref="EspAtSign.Fail"/> is no reply to wait
    /// for but asks for OK alone, whatever errors come before it.
    /// </summary>
    private EspAtSign Command(ref EspAtLinks links, ReadOnlySpan<byte> line, EspAtSign want)
    {
        if ((links.Late || (links.Spoken && !line.IsEmpty)) && !Settled(ref links))
        {
            return EspAtSign.Busy;
        }

        var since = Environment.TickCount;
        if ((line.IsEmpty || want is not (EspAtSign.Ok or EspAtSign.Fail)) && links.Deadline - since < CommandLimit)
        {
            links.Deadline = since + CommandLimit;
        }

        var send = true;
        var dropped = false;
        links.Sign = EspAtSign.None;
        links.Asking = true;
        while (true)
        {
            if (send)
            {
                Send(ref links, line);
                send = dropped = false;
            }

            Drain();
            var sign = links.Sign;
            links.Sign = EspAtSign.None;
            if (links.Raw > 0)
            {
                if (want == EspAtSign.Data && links.RawAsked)
                {
                    sign = EspAtSign.Data;
                }
                else
                {
                    Wire.Take(default);
                }
            }

            if (sign == EspAtSign.Busy)
            {
                dropped = links.Doubtful = true;
                since = Environment.TickCount;
            }
            else if (dropped)
            {
                // the command before has ended, or in a while: this one again
                send = sign != EspAtSign.None || (ushort)(Environment.TickCount - since) >= Retry;
            }
            else if (sign == EspAtSign.None || (sign == EspAtSign.Prompt && want != EspAtSign.Prompt))
            {
            }
            else if (sign == EspAtSign.Ok && want is EspAtSign.Prompt or EspAtSign.Sent)
            {
                links.Accepted = true;          // what is waited for comes after it
            }
            else if (sign == EspAtSign.Error && want == EspAtSign.Fail)
            {
                links.Doubtful = true;          // to what came before AT
            }
            else
            {
                links.Asking = false;
                Restarted(ref links);
                return sign;
            }

            if (links.Over)
            {
                links.Asking = false;
                links.Late = true;
                return dropped ? EspAtSign.Busy : EspAtSign.None;
            }
        }
    }

    /// <summary>Sends a networking command: <paramref name="line"/> with the links' fields in its places, and CR LF.</summary>
    private void Send(ref EspAtLinks links, ReadOnlySpan<byte> line)
    {
        if (line.IsEmpty)
        {
            return;
        }

        foreach (var c in line)
        {
            if (c == HostPlace)
            {
                Quoted(links.Host!);
            }
            else if (c == AddressPlace)
            {
                var address = links.Address;
                for (byte i = 4; i > 0; i--)
                {
                    Number((byte)(address >> 24));
                    address <<= 8;
                    if (i > 1)
                    {
                        Wire.WriteByte((byte)'.');
                    }
                }
            }
            else if (c > HostPlace)
            {
                Wire.WriteByte(c);
            }
            else
            {
                Number(c == LinkPlace ? links.About : c == CountPlace ? links.Count : links.Port);
            }
        }

        Write("\r\n"u8);
    }

    /// <summary>Sends <paramref name="number"/> in decimal.</summary>
    private void Number(ushort number)
    {
        if (number >= 10)
        {
            Number((ushort)(number / 10));
        }

        Wire.WriteByte((byte)('0' + number % 10));
    }

    /// <summary>Why a command failed: its time ran out, the network is lost, or <paramref name="refused"/>.</summary>
    private readonly NetError Why(ref EspAtLinks links, NetError refused) =>
        links.Late ? NetError.Timeout : _connected ? refused : NetError.NoNetwork;
}
