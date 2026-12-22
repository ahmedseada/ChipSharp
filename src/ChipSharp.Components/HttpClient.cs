using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An HTTP/1.1 client for one server, over any network part (<see cref="INetwork"/>): it sends a request, gives the
/// status, the header lines and the body as they come, and keeps none of them, so a page of any length goes through a
/// buffer of any size. No heap.
/// <code>
/// var http = new HttpClient&lt;NetStack&gt;(new NetStack(), "192.168.1.10", port: 8080);
/// if (http.Get("/temperature") &amp;&amp; http.Status == 200)
/// {
///     Span&lt;byte&gt; piece = stackalloc byte[64];
///     int count;
///     while ((count = http.Read(piece)) &gt; 0)
///     {
///         // the body, a piece at a time; 0 ends it, -1 is a failure
///     }
/// }
///
/// Console.WriteLine(http.Error);                        // None, or why it failed
/// http.Close();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Not encrypted and not authenticated.</b> Plain HTTP: whoever is on the way can read the request and the response,
/// change them, or answer in the server's place (RFC 9112, 11.3 and 11.4). There is no HTTPS yet. Send no password or
/// key over it on a network that is not your own.
/// </para>
/// <para>
/// <b>The host is a string of its own</b>, not a part of a URL: <see cref="INetwork"/> takes a host as a string, and
/// cutting one out of a URL makes a new string, which needs a heap. The host and the port are the client's; each request
/// has a path. For another server make another client.
/// </para>
/// <para>
/// <b>The request</b> (RFC 9112, sections 3 and 5; RFC 9110): <c>GET /path HTTP/1.1</c>, <c>Host</c> (with the port when
/// it is not 80), <c>Connection: close</c>, <c>User-Agent: ChipSharp</c> (unless the program's own lines have one), then
/// <c>Content-Type</c> and <c>Content-Length</c> when it has a body, the program's lines, an empty line and the body. One
/// request a connection (RFC 9112, 9.6): each request makes a new one and closes the one before. No
/// <c>Accept-Encoding</c> is sent, and servers compress for those that ask for it; the standard lets one do it unasked
/// (RFC 9110, 12.5.3), and <c>"Accept-Encoding: identity\r\n"u8</c> among the program's lines tells it not to.
/// </para>
/// <para>
/// <b>What the program passes cannot make a second request of one</b>, or change where the request ends: a host, a
/// method, a path, a content type or header lines with anything their grammar does not have (a line end, a NUL, a space in
/// a path) are refused before anything is sent (<see cref="HttpError.BadArgument"/>), and so are header lines for the
/// fields the client writes itself (<c>Host</c>, <c>Connection</c>, <c>Content-Length</c>, <c>Transfer-Encoding</c>).
/// </para>
/// <para>
/// <b>The response</b> is read a byte at a time through 32 bytes in the struct, with no line buffer. Interim responses
/// (1xx) are passed over (RFC 9110, 15.2). Where the body ends is decided in the order of RFC 9112, 6.3: none for a HEAD
/// request, 204 and 304; chunked when <c>Transfer-Encoding</c> says so, whatever <c>Content-Length</c> says beside it;
/// else <c>Content-Length</c>; else where the server closes, and then a connection cut short looks like the end. A
/// Content-Length repeated with the same number is taken; one that is no number, has more than 18 digits or is repeated
/// with another number is a <see cref="HttpError.BadResponse"/>, and so is a chunk of 2 GB or more. Any transfer coding
/// but chunked is <see cref="HttpError.Unsupported"/>. A line may end in LF alone (RFC 9112, 2.2). Redirects are not
/// followed: read <see cref="Status"/> and the <c>Location</c> line.
/// </para>
/// <para>
/// <b>Time.</b> Each call has one timeout for all it does, however the server hands out its bytes: one byte now and then
/// does not start it again. A header section of more than 65,535 bytes is a <see cref="HttpError.BadResponse"/>. A body has
/// no limit but the server's, so a program that must be done by some time counts it over its calls of <see cref="Read"/>.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program. A failure closes the connection (RFC 9112, 6.3, item 6: a response
/// that is not whole). The client keeps the network by value, so give it a part whose state is not in its struct:
/// <see cref="NetStack"/>, or an ESP-AT modem's (<see cref="INetwork"/>). It is a struct of about 90 bytes: keep it in one
/// variable, since a copy does not know that the other has closed the connection. RFC 9110 and 9112 (June 2022) are the
/// HTTP/1.1 of RFC 7230 and 7231, which they replace.
/// </para>
/// </remarks>
/// <typeparam name="TNet">The network part: <see cref="NetStack"/>, a modem's, or a test's own.</typeparam>
public struct HttpClient<TNet> where TNet : struct, INetwork
{
    // where the response is
    private const byte NoResponse = 0;          // before a request, after Close or a failure
    private const byte Interim = 1;             // in the header lines of a 1xx response
    private const byte Between = 2;             // after them: a status line comes
    private const byte AtHeaders = 3;           // the status line is read: header lines come
    private const byte Counted = 4;             // a body of _left more bytes
    private const byte UntilClose = 5;          // a body until the server closes
    private const byte ChunkSize = 6;           // chunked: a chunk's size line comes (after the last, the trailer lines)
    private const byte ChunkData = 7;           // _left more bytes of a chunk
    private const byte ChunkEnd = 8;            // the line end after a chunk's data
    private const byte Ended = 9;               // the body's end

    // what a request's method means for it
    private const byte NoLength = 0;            // GET, DELETE, ...: a Content-Length only with a body
    private const byte WithLength = 1;          // POST, PUT, PATCH: one always
    private const byte Head = 2;                // HEAD: the response has no body
    private const byte BadMethod = 3;           // no method, or CONNECT

    // what the header lines said
    private const byte Chunked = 1;             // Transfer-Encoding: chunked, last
    private const byte OtherCoding = 2;         // another transfer coding, or chunked twice
    private const byte BadLength = 4;           // Content-Length that is no number, or two numbers

    private const byte Broken = 99;             // the count of an element that is not what it should be

    private TNet _network;
    private readonly string _host;
    private readonly int _port;
    private Bytes32 _ahead;                     // bytes that came and are not taken yet: _at to _have
    private byte _at;
    private byte _have;
    private byte _state;
    private byte _framing;
    private bool _open;                         // _socket is a connection of this client's
    private bool _head;                         // the request was a HEAD
    private HttpError _error;
    private NetError _networkError;
    private int _socket;
    private int _start;                         // when the call began, an Environment.TickCount, and how long it may take
    private int _timeout;
    private int _status;
    private ushort _lineBytes;                  // the bytes of the status and header lines so far, or since the last chunk
    private long _length;                       // Content-Length; -1 for none
    private long _left;                         // the bytes left of the body, or of the chunk

    /// <summary>
    /// A client for the server at <paramref name="host"/>, a name (<c>"example.com"</c>) or a dotted address
    /// (<c>"192.168.1.10"</c>), on <paramref name="port"/> (80 unless it says another). Nothing is sent until a request;
    /// a host or a port that cannot be one is the request's <see cref="HttpError.BadArgument"/>.
    /// </summary>
    /// <remarks>A name is ASCII letters, digits, <c>-</c>, <c>.</c> and <c>_</c>, 1 to 253 of them; no IPv6 address.</remarks>
    public HttpClient(TNet network, string host, int port = 80)
    {
        _network = network;
        _host = host;
        _port = port;
        _length = -1;
    }

    /// <summary>The response's status code: 200, 404, ...; 0 before a response, and after a request that failed.</summary>
    /// <remarks>A code the program does not know counts as the first of its class: 471 as 400 (RFC 9110, section 15).</remarks>
    public readonly int Status => _status;

    /// <summary>
    /// The body's length as the <c>Content-Length</c> line gave it; -1 when none did, when the body is chunked, and until
    /// that line has been read: by <see cref="Header"/>, or by the first <see cref="Read"/>, which passes over the lines
    /// left (one with an empty buffer does only that). After a HEAD request it is the length a GET would have had.
    /// </summary>
    public readonly long ContentLength => _framing != 0 ? -1 : _length;

    /// <summary>Why the last request, <see cref="Header"/> or <see cref="Read"/> failed; <see cref="HttpError.None"/> when it did not.</summary>
    public readonly HttpError Error => _error;

    /// <summary>What the network said, when <see cref="Error"/> is <see cref="HttpError.Network"/>; else <see cref="NetError.None"/>.</summary>
    public readonly NetError NetworkError => _networkError;

    /// <summary>
    /// Asks for <paramref name="path"/> (GET): true once the status line of the response has come, whatever it says
    /// (<see cref="Status"/>); false when it has not within <paramref name="timeoutMilliseconds"/>, from the name's look-up
    /// on, or <see cref="Error"/> says why.
    /// </summary>
    /// <param name="path">
    /// The path and the query, from the first <c>/</c>, as the server is to get it: <c>"/status?unit=c"</c>. Visible ASCII
    /// without <c>#</c>; anything else must be percent-encoded already (a space is <c>%20</c>). <c>""</c> is <c>"/"</c>.
    /// </param>
    /// <param name="timeoutMilliseconds">How long all of it may take, above 0.</param>
    /// <param name="headers">
    /// Header lines of the program's own, each ending in CR LF: <c>"Accept: text/plain\r\nX-Room: 4\r\n"u8</c>.
    /// </param>
    public bool Get(string path, int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default) =>
        Request("GET", NoLength, path, default, null, timeoutMilliseconds, headers);

    /// <summary>
    /// Sends <paramref name="body"/> to <paramref name="path"/> (POST), as <see cref="Get"/> asks for one: true once the
    /// status line of the response has come.
    /// </summary>
    /// <param name="path">As <see cref="Get"/>'s.</param>
    /// <param name="body">The bytes, sent as they are; it may be empty.</param>
    /// <param name="contentType">What they are: <c>"application/json"</c> unless the call says.</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, above 0.</param>
    /// <param name="headers">As <see cref="Get"/>'s.</param>
    public bool Post(string path, ReadOnlySpan<byte> body, string contentType = "application/json",
        int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default) =>
        Request("POST", WithLength, path, body, contentType, timeoutMilliseconds, headers);

    /// <summary>
    /// Sends any request, <see cref="Get"/> and <see cref="Post"/> too: <paramref name="method"/> is <c>"PUT"</c>,
    /// <c>"DELETE"</c>, <c>"HEAD"</c>, <c>"PATCH"</c>, ... (case-sensitive: RFC 9110, 9.1), with no body and a
    /// <paramref name="contentType"/> of null when it has none. Not <c>"CONNECT"</c>, which asks a proxy for a tunnel.
    /// </summary>
    /// <remarks>
    /// The connection of the request before, if it is still open, is closed first. A <c>Content-Length</c> is sent when
    /// there is a body or a content type, and for POST, PUT and PATCH always (RFC 9110, 8.6).
    /// </remarks>
    public bool Send(string method, string path, ReadOnlySpan<byte> body, string? contentType,
        int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default) =>
        Request(method, !IsMethod(method) ? BadMethod : method == "HEAD" ? Head
            : method == "POST" || method == "PUT" || method == "PATCH" ? WithLength : NoLength, path, body, contentType,
            timeoutMilliseconds, headers);
    /// <summary>
    /// The next header line into <paramref name="line"/>, without its line end, as the server wrote it
    /// (<c>Content-Type: text/html</c>): true, and its <paramref name="length"/>; false after the last one, or when it
    /// failed (<see cref="Error"/>). A line longer than the span is cut to it.
    /// </summary>
    /// <remarks>
    /// A name's case is the server's own (<c>content-type</c> and <c>Content-Type</c> are the same field: RFC 9110, 5.1), and
    /// there may be any spaces and tabs around the value (RFC 9112, section 5). A line folded over several, which servers
    /// should not send any more, comes as one with a space at each fold (RFC 9112, 5.2). The lines the program does not
    /// read, <see cref="Read"/> passes over.
    /// </remarks>
    /// <param name="line">Where it goes.</param>
    /// <param name="length">How many bytes of <paramref name="line"/> it took; 0 with false.</param>
    /// <param name="timeoutMilliseconds">How long the line may take, above 0.</param>
    public bool Header(Span<byte> line, out int length, int timeoutMilliseconds = 10_000)
    {
        length = 0;
        _start = Environment.TickCount;
        _timeout = timeoutMilliseconds;
        return _state == AtHeaders && Line(line, out length);
    }

    /// <summary>
    /// The next bytes of the body into <paramref name="buffer"/>, as soon as there are any, a chunked body's without its
    /// chunk sizes: how many, above 0; 0 at the body's end; -1 when it failed, the body not whole (<see cref="Error"/>), or
    /// when there is no response.
    /// </summary>
    /// <remarks>
    /// It waits at most <paramref name="timeoutMilliseconds"/> (above 0) for the first of them, and then the response has
    /// failed: <see cref="HttpError.Timeout"/>, the connection closed. At the body's end it is closed too. An empty buffer
    /// reads up to the body, so that <see cref="ContentLength"/> is known, and takes none of it: 0.
    /// </remarks>
    public int Read(Span<byte> buffer, int timeoutMilliseconds = 10_000)
    {
        _start = Environment.TickCount;
        _timeout = timeoutMilliseconds;
        while (_state == AtHeaders)
        {
            Line(default, out _);
        }

        while (_state != Ended)
        {
            if (_state == NoResponse)
            {
                if (_error == HttpError.None)
                {
                    _error = HttpError.Network;            // no request, or closed: no connection
                    _networkError = NetError.Closed;
                }

                return -1;
            }

            if (buffer.IsEmpty)
            {
                return 0;
            }

            if (_state == ChunkSize)
            {
                Size();
                continue;
            }

            if (_state == ChunkEnd)
            {
                var c = LineByte();
                if (c == '\n')
                {
                    _state = ChunkSize;
                    _lineBytes = 0;
                }
                else
                {
                    Bad(c);
                }

                continue;
            }

            // the bytes themselves: straight into the buffer, no more than are left of the body or the chunk
            var most = _state != UntilClose && _left < buffer.Length ? (int)_left : buffer.Length;
            var count = Take(buffer[..most]);
            if (count < 0)
            {
                continue;                                  // failed
            }

            if (_state == UntilClose)
            {
                if (count > 0)
                {
                    return count;
                }

                End();
                continue;
            }

            if (count == 0)
            {
                Fail(HttpError.Network, _network.Error);   // closed before the body's end
                continue;
            }

            _left -= count;
            if (_left == 0)
            {
                if (_state == ChunkData)
                {
                    _state = ChunkEnd;
                }
                else
                {
                    End();
                }
            }

            return count;
        }

        return 0;
    }

    /// <summary>
    /// Ends the response and closes the connection, if there is one: a program that has read enough need not read the rest.
    /// <see cref="Status"/>, <see cref="ContentLength"/> and <see cref="Error"/> stay.
    /// </summary>
    public void Close()
    {
        if (_open)
        {
            _open = false;
            _network.Close(_socket);
        }

        _state = NoResponse;
    }

    /// <summary>
    /// Any request, its <paramref name="kind"/> known already: so a program that only asks with <see cref="Get"/> has no
    /// comparison of text in it.
    /// </summary>
    private bool Request(string method, byte kind, string path, ReadOnlySpan<byte> body, string? contentType,
        int timeoutMilliseconds, ReadOnlySpan<byte> headers)
    {
        Close();
        _status = 0;
        _length = -1;
        _framing = 0;
        _lineBytes = 0;
        _at = _have = 0;
        _error = HttpError.None;
        _networkError = NetError.None;
        if (timeoutMilliseconds <= 0 || kind == BadMethod || !IsPath(path) || !NetText.IsHost(_host) || _port is < 1 or > 65535
            || contentType is not null && !IsValue(contentType) || !AreHeaders(headers, out var agent))
        {
            _error = HttpError.BadArgument;
            return false;
        }

        _start = Environment.TickCount;
        _timeout = timeoutMilliseconds;
        if (Exchange(method, kind, path, body, contentType, headers, agent))
        {
            return true;
        }

        _status = 0;
        return false;
    }

    /// <summary>The connection, the request and the response's status line: true when they all went.</summary>
    private bool Exchange(string method, byte kind, string path, ReadOnlySpan<byte> body, string? contentType,
        ReadOnlySpan<byte> headers, bool agent)
    {
        _socket = _network.Connect(_host, _port, _timeout);
        if (_socket < 0)
        {
            Fail(HttpError.Network, _network.Error);
            return false;
        }

        _open = true;
        var writer = new NetWriter(_socket, _start, _timeout);
        writer.PutAscii(ref _network, method);
        writer.Put(ref _network, (byte)' ');
        if (path.Length == 0)
        {
            writer.Put(ref _network, (byte)'/');                 // RFC 9112, 3.2.1
        }

        writer.PutAscii(ref _network, path);
        writer.Put(ref _network, " HTTP/1.1\r\nHost: "u8);
        writer.PutAscii(ref _network, _host);
        if (_port != 80)
        {
            writer.Put(ref _network, (byte)':');
            writer.PutNumber(ref _network, _port);
        }

        writer.Put(ref _network, "\r\nConnection: close\r\n"u8);
        if (!agent)
        {
            writer.Put(ref _network, "User-Agent: ChipSharp\r\n"u8);
        }

        if (contentType is not null)
        {
            writer.Put(ref _network, "Content-Type: "u8);
            writer.PutAscii(ref _network, contentType);
            writer.Put(ref _network, "\r\n"u8);
        }

        if (body.Length > 0 || contentType is not null || kind == WithLength)
        {
            writer.Put(ref _network, "Content-Length: "u8);
            writer.PutNumber(ref _network, body.Length);
            writer.Put(ref _network, "\r\n"u8);
        }

        writer.Put(ref _network, headers);
        writer.Put(ref _network, "\r\n"u8);
        writer.Put(ref _network, body);
        writer.Flush(ref _network);
        if (writer.Error != NetError.None)
        {
            Fail(HttpError.Network, writer.Error);
            return false;
        }

        _head = kind == Head;
        do
        {
            _length = -1;
            _framing = 0;
            if (!StatusLine())
            {
                return false;
            }

            if (_status == 101)
            {
                Fail(HttpError.Unsupported);               // another protocol follows (RFC 9110, 15.2.2)
                return false;
            }

            _state = _status < 200 ? Interim : AtHeaders;
            while (_state == Interim)
            {
                Line(default, out _);
            }
        }
        while (_state == Between);

        return _state == AtHeaders;
    }

    /// <summary>
    /// The status line (RFC 9112, section 4): <c>HTTP/1.</c>, a digit, a space, three digits, and the reason, which says
    /// nothing a program can use. The space after the code may be missing with the reason.
    /// </summary>
    private bool StatusLine()
    {
        var version = "HTTP/1."u8;
        var status = 0;
        int c;
        for (var i = 0; i < 12; i++)
        {
            c = Next();
            if (i < 7 ? c != version[i] : i == 8 ? c != ' ' : c is < '0' or > '9')
            {
                return Bad(c);
            }

            if (i > 8)
            {
                status = status * 10 + c - '0';
            }
        }

        c = Next();
        if (status < 100 || c is not (' ' or '\r' or '\n'))
        {
            return Bad(c);
        }

        while (c != '\n')
        {
            if (c < 0)
            {
                return false;
            }

            c = Next();
        }

        _status = status;
        return true;
    }

    /// <summary>
    /// One header line (or trailer line, after the last chunk) into <paramref name="line"/>, as much as fits: true; false
    /// at the empty line that ends them, once <see cref="_state"/> is what comes after it, and on a failure. It notes what a
    /// response's Content-Length and Transfer-Encoding say as they pass.
    /// </summary>
    private bool Line(Span<byte> line, out int length)
    {
        length = 0;
        var c = LineByte();
        if (c == '\n')
        {
            LastLine();
            return false;
        }

        // the name is a token, with the colon straight after it (RFC 9112, 5.1); so a line cannot begin with white space
        // (2.2: before the first field it is none; after another it was that one's fold, below)
        var part = new Part { IsLength = _state == AtHeaders, IsCoding = _state == AtHeaders };
        var inValue = false;
        while (true)
        {
            if (inValue)
            {
                if (c == '\n' && IsFolded())
                {
                    c = ' ';                    // the line goes on in the next one: a space for the line end (5.2)
                }

                if (_state == NoResponse)
                {
                    return false;               // failed
                }

                if (c == 0)
                {
                    return Bad(c);              // a NUL (RFC 9110, 5.5)
                }

                if (part.IsLength || part.IsCoding)
                {
                    Value(ref part, c);
                }

                if (c == '\n')
                {
                    return true;
                }
            }
            else if (c == ':' && part.Count > 0)
            {
                part.IsLength &= part.Count == 14;
                part.IsCoding &= part.Count == 17;
                part.Count = 0;
                inValue = true;
            }
            else if (IsToken(c))
            {
                var lower = c is >= 'A' and <= 'Z' ? c + 32 : c;
                part.IsLength &= part.Count < 14 && lower == "content-length"u8[part.Count];
                part.IsCoding &= part.Count < 17 && lower == "transfer-encoding"u8[part.Count];
                part.Count += part.Count < Broken ? (byte)1 : (byte)0;
            }
            else
            {
                return Bad(c);
            }

            if (length < line.Length)
            {
                line[length++] = (byte)c;
            }

            c = LineByte();
        }
    }

    /// <summary>What <see cref="Line"/> knows of the part of a line it is in: the name, or an element of the value's list.</summary>
    private struct Part
    {
        public bool IsLength;                   // the name is Content-Length's, or its beginning
        public bool IsCoding;                   // Transfer-Encoding's
        public bool Gap;                        // white space came after the element
        public byte Count;                      // the characters: of the name, digits, or letters of "chunked"
        public long Number;                     // the element's, of a Content-Length
    }

    /// <summary>A byte of a Content-Length's or a Transfer-Encoding's value, or the LF that ends it.</summary>
    private void Value(ref Part part, int c)
    {
        if (c is '\n' or ',')
        {
            // the end of an element. Lengths are all the same number (RFC 9112, 6.3, item 5); chunked once, and as the last
            // coding, is all it decodes (6.1, 7.1)
            if (part.IsCoding)
            {
                _framing |= part.Count == 0 ? (byte)0 : part.Count == 7 && (_framing & Chunked) == 0 ? Chunked : OtherCoding;
            }
            else if (part.Count > 0)
            {
                _framing |= part.Count == Broken || _length >= 0 && _length != part.Number ? BadLength : (byte)0;
                _length = part.Number;
            }
            else if (c == '\n' && _length < 0)
            {
                _framing |= BadLength;          // no number in it at all
            }

            part.Count = 0;
            part.Number = 0;
            part.Gap = false;
        }
        else if (c is ' ' or '\t')
        {
            part.Gap = part.Count > 0;
        }
        else if (part.Gap)
        {
            part.Count = Broken;                // "4 2"
        }
        else if (part.IsCoding)
        {
            part.Count = part.Count < 7 && (c | 0x20) == "chunked"u8[part.Count] ? (byte)(part.Count + 1) : Broken;
        }
        else
        {
            // 18 digits are less than a long's most (RFC 9110, 8.6: a number may have any length)
            part.Count = c is >= '0' and <= '9' && part.Count < 18 ? (byte)(part.Count + 1) : Broken;
            part.Number = part.Number * 10 + (c - '0');
        }
    }

    /// <summary>Whether the next line goes on with this one's value: it begins with white space, which is read (RFC 9112, 5.2).</summary>
    private bool IsFolded()
    {
        var folded = false;
        while (Peek() is ' ' or '\t')
        {
            Next();
            folded = true;
        }

        return folded;
    }

    /// <summary>What comes after the empty line: another status line, the body (RFC 9112, 6.3), or, after a chunked body's trailer lines, nothing.</summary>
    private void LastLine()
    {
        if (_state == Interim)
        {
            _state = Between;
        }
        else if (_state != AtHeaders || _head || _status is 204 or 304)
        {
            End();
        }
        else if ((_framing & OtherCoding) != 0)
        {
            Fail(HttpError.Unsupported);
        }
        else if ((_framing & Chunked) != 0)
        {
            _state = ChunkSize;
            _lineBytes = 0;
        }
        else if ((_framing & BadLength) != 0)
        {
            Fail(HttpError.BadResponse);
        }
        else if (_length == 0)
        {
            End();
        }
        else
        {
            _left = _length;
            _state = _length > 0 ? Counted : UntilClose;
        }
    }

    /// <summary>
    /// A chunk's size line (RFC 9112, 7.1): hex digits, and maybe extensions after a <c>;</c>, which nothing here knows
    /// (7.1.1). A size of 0 is the last chunk's: the trailer lines after it, if any, are read and dropped (7.1.2).
    /// </summary>
    private void Size()
    {
        var size = 0;
        var any = false;
        int c, digit;
        while ((digit = Digit(c = LineByte())) >= 0)
        {
            if (size > int.MaxValue >> 4)
            {
                Bad(c);                         // 2 GB or more in one chunk
                return;
            }

            size = size << 4 | digit;
            any = true;
        }

        while (c is ' ' or '\t')
        {
            c = LineByte();
        }

        if (c == ';')
        {
            while (c >= 0 && c != '\n')
            {
                c = LineByte();
            }
        }

        if (c != '\n' || !any)
        {
            Bad(c);
            return;
        }

        if (size > 0)
        {
            _left = size;
            _state = ChunkData;
            return;
        }

        while (_state == ChunkSize)
        {
            Line(default, out _);
        }
    }

    /// <summary>A hex digit's value, or -1.</summary>
    private static int Digit(int c) => c is >= '0' and <= '9' ? c - '0' : (c | 0x20) is >= 'a' and <= 'f' ? (c | 0x20) - 'a' + 10 : -1;

    /// <summary>The next byte of a line, a CR LF as one LF; -1 when it failed, as <see cref="Next"/>, or at a CR on its own (RFC 9112, 2.2).</summary>
    private int LineByte()
    {
        var c = Next();
        if (c == '\r')
        {
            c = Next();
            if (c != '\n')
            {
                Bad(c);
                return -1;
            }
        }

        return c;
    }

    /// <summary>
    /// The next byte of the response's lines, or -1 when it failed: no more came in time, the server closed, or the header
    /// section, or the lines between two chunks, are longer than 65,535 bytes.
    /// </summary>
    private int Next()
    {
        var c = Peek();
        if (c >= 0)
        {
            _at++;
            if (++_lineBytes == 0)
            {
                Fail(HttpError.BadResponse);
                return -1;
            }
        }

        return c;
    }

    /// <summary><see cref="Next"/>'s byte, which stays the next one.</summary>
    private int Peek()
    {
        if (_at == _have)
        {
            _at = _have = 0;
            Span<byte> ahead = _ahead;
            var count = Receive(ahead);
            if (count <= 0)
            {
                if (count == 0)
                {
                    Fail(HttpError.Network, _network.Error);
                }

                return -1;
            }

            _have = (byte)count;
        }

        return _ahead[_at];
    }

    /// <summary>Bytes of the body, those read ahead first: how many; 0 when the server closed, -1 when it failed.</summary>
    private int Take(Span<byte> buffer)
    {
        var count = _have - _at;
        if (count == 0)
        {
            return Receive(buffer);
        }

        if (count > buffer.Length)
        {
            count = buffer.Length;
        }

        ReadOnlySpan<byte> ahead = _ahead;
        ahead.Slice(_at, count).CopyTo(buffer);
        _at += (byte)count;
        return count;
    }

    /// <summary>Bytes from the network: how many; 0 when the server closed, -1 when it failed.</summary>
    private int Receive(Span<byte> buffer)
    {
        while (true)
        {
            var left = NetText.Left(_start, _timeout);
            if (left == 0)
            {
                Fail(HttpError.Timeout);
                return -1;
            }

            var count = _network.Read(_socket, buffer, left);
            if (count != 0)
            {
                return count < 0 ? 0 : count;
            }

            if (_network.Error is not (NetError.None or NetError.Timeout))
            {
                Fail(HttpError.Network, _network.Error);
                return -1;
            }
        }
    }

    /// <summary>The body's end: nothing more is read, so the connection is closed.</summary>
    private void End()
    {
        Close();
        _state = Ended;
    }

    /// <summary>False, for a byte that is not what HTTP has there; for -1, whose failure is noted already, only false.</summary>
    private bool Bad(int c)
    {
        if (c >= 0)
        {
            Fail(HttpError.BadResponse);
        }

        return false;
    }

    private void Fail(HttpError error, NetError networkError = NetError.None)
    {
        if (error == HttpError.Network && networkError == NetError.Timeout)
        {
            error = HttpError.Timeout;
            networkError = NetError.None;
        }

        _error = error;
        _networkError = networkError;
        Close();
    }

    /// <summary>A token's character (RFC 9110, 5.6.2).</summary>
    private static bool IsToken(int c)
    {
        // a bit for each of 32 characters: the digits and !#$%&'*+-. ; the capitals and ^_ ; the small letters and `|~
        var set = c is < 32 or > 126 ? 0u : c < 64 ? 0x03FF6CFAu : c < 96 ? 0xC7FFFFFEu : 0x57FFFFFFu;
        return (set >> (c & 31) & 1) != 0;
    }

    private static bool IsMethod(string? method)
    {
        if (method is null || method.Length == 0 || method == "CONNECT")
        {
            return false;
        }

        for (var i = 0; i < method.Length; i++)
        {
            if (!IsToken(method[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Empty, or from a slash on visible ASCII without a <c>#</c>, whose part of a URL is not sent (RFC 9110, 7.1).</summary>
    private static bool IsPath(string? path)
    {
        if (path is null || path.Length > 0 && path[0] != '/')
        {
            return false;
        }

        for (var i = 0; i < path.Length; i++)
        {
            if (path[i] is <= ' ' or '#' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A field's value of visible ASCII and spaces, not empty.</summary>
    private static bool IsValue(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] is < ' ' or > '~')
            {
                return false;
            }
        }

        return value.Length > 0;
    }

    /// <summary>
    /// Whether <paramref name="lines"/> are whole header lines (RFC 9112, section 5), each a name, a colon, a value with no
    /// control character but a tab, and CR LF; none of them empty, which would end the request's header, folded, or for a
    /// field the client writes itself. <paramref name="agent"/>: one is a User-Agent.
    /// </summary>
    private static bool AreHeaders(ReadOnlySpan<byte> lines, out bool agent)
    {
        agent = false;
        var at = 0;
        while (at < lines.Length)
        {
            var first = at;
            while (at < lines.Length && IsToken(lines[at]))
            {
                at++;
            }

            if (at == first || at == lines.Length || lines[at] != ':')
            {
                return false;
            }

            var name = lines[first..at];
            if (Is(name, "host"u8) || Is(name, "connection"u8) || Is(name, "content-length"u8) || Is(name, "transfer-encoding"u8))
            {
                return false;
            }

            agent |= Is(name, "user-agent"u8);
            at++;
            while (at < lines.Length && (lines[at] >= ' ' && lines[at] != 127 || lines[at] == '\t'))
            {
                at++;
            }

            if (lines.Length - at < 2 || lines[at] != '\r' || lines[at + 1] != '\n')
            {
                return false;
            }

            at += 2;
        }

        return true;
    }

    /// <summary>Whether <paramref name="name"/> is the field <paramref name="lower"/>, in any case.</summary>
    private static bool Is(ReadOnlySpan<byte> name, ReadOnlySpan<byte> lower)
    {
        if (name.Length != lower.Length)
        {
            return false;
        }

        for (var i = 0; i < name.Length; i++)
        {
            if ((name[i] is >= (byte)'A' and <= (byte)'Z' ? name[i] + 32 : name[i]) != lower[i])
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Why the last request, header line or read of an <see cref="HttpClient{TNet}"/> failed.</summary>
public enum HttpError : byte
{
    /// <summary>It did not fail.</summary>
    None = 0,

    /// <summary>
    /// The program passed what a request cannot have, and nothing was sent: a host, a port, a method, a path, a content type
    /// or header lines with a character that is not theirs (a line end, a NUL, a space in a path), a header line for a field
    /// the client writes itself, or a timeout of 0 or less.
    /// </summary>
    BadArgument,

    /// <summary>
    /// The server answered in a way the client does not read: a transfer coding other than chunked (gzip), or a switch to
    /// another protocol (status 101).
    /// </summary>
    Unsupported,

    /// <summary>
    /// The network failed: no such name, a refused connection, no network yet, or a connection that ended before the
    /// response did. <see cref="HttpClient{TNet}.NetworkError"/> says which.
    /// </summary>
    Network,

    /// <summary>
    /// What came is not HTTP/1: another protocol's answer, a header line or a chunk that is none, lengths that contradict each
    /// other or are too large, or a header section of more than 65,535 bytes.
    /// </summary>
    BadResponse,

    /// <summary>The time the call was given ran out first.</summary>
    Timeout,
}
