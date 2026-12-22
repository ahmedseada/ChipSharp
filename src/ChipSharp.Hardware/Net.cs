namespace ChipSharp.Hardware;

/// <summary>
/// The network's sockets on the target's own IP stack: TCP connections both ways (<see cref="Connect(string, int, int)"/>,
/// <see cref="Listen"/> and <see cref="Accept"/>, then <see cref="Write"/> and <see cref="Read"/>), UDP datagrams
/// (<see cref="OpenUdp"/>, <see cref="Send"/>, <see cref="Receive"/>) and names (<see cref="Resolve"/>). A socket is a
/// number, 0 to <see cref="MaxSockets"/> - 1, as a serial port is; -1 means none, and <see cref="Error"/> says why.
/// Spans in and out, every wait with a timeout in milliseconds: nothing allocates.
/// <code>
/// var socket = Net.Connect("example.com", 80);
/// if (socket &lt; 0)
/// {
///     Console.WriteLine(Net.Error);              // Timeout, NotFound, Refused, NoNetwork, ...
///     return;
/// }
///
/// Net.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
/// Span&lt;byte&gt; buffer = stackalloc byte[256];
/// var total = 0;
/// int count;
/// while ((count = Net.Read(socket, buffer, timeoutMilliseconds: 5_000)) &gt; 0)
/// {
///     total += count;                            // the page, a piece at a time
/// }
///
/// Console.WriteLine(total);                      // -1 ended it: the server closed, every byte read
/// Net.Close(socket);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs: the PC so far</b> (<c>-t host</c>, <c>host-c</c> and <c>host-vm</c>, built on Windows): Windows'
/// own sockets, with no network to join; a listener is on the PC itself (127.0.0.1) unless the environment variable
/// <c>CHIPSHARP_NET_LISTEN</c> is <c>any</c>. <c>chipsharp check</c> refuses Net on every other target and says why.
/// Coming, behind these same members: the ESP32-S3 and ESP32 boards, whose program is built with ESP-IDF and its lwIP
/// stack, as one that uses <see cref="Wifi"/> is; an ESP-AT modem on any board's serial port
/// (<c>ChipSharp.Components.EspAt</c>) gets the same members. For code written
/// once for any network part, <c>ChipSharp.Components.INetwork</c> has these members as instance members: the target's
/// own stack is <c>NetStack</c> (docs/hardware/net.md).
/// </para>
/// <para>
/// A chip joins its network first (<see cref="Wifi.Connect"/>); before that a call gives <see cref="NetError.NoNetwork"/>.
/// On the PC the network is the PC's own, always there (and its loopback, 127.0.0.1, without one). Not in it: TLS (HTTPS, MQTTS), IPv6, multicast, raw sockets and
/// socket options; HTTP, MQTT and SNTP clients come in ChipSharp.Components, over <c>INetwork</c>.
/// </para>
/// <para>
/// Every member waits for the network's stack or reads its state under the stack's lock, so an interrupt handler never
/// calls one (<c>chipsharp check</c> refuses it there), nor does code between <see cref="Interrupts.Off"/> and
/// <see cref="Interrupts.Restore"/> (the program stops with a message). A handler sets a static volatile field, and
/// Main calls Net. Native code only: a program built for the interpreter cannot use it.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Net
{
    /// <summary>
    /// The first IPv4 address of <paramref name="host"/>, a name ("example.com") or a dotted address ("10.0.2.2", which
    /// is read with no network call), waiting at most <paramref name="timeoutMilliseconds"/> (10 seconds unless the
    /// call says) for the name server. <see cref="IpAddress.None"/> when it has none: <see cref="Error"/> is
    /// <see cref="NetError.NotFound"/> (no such name), <see cref="NetError.Timeout"/> or <see cref="NetError.NoNetwork"/>.
    /// </summary>
    /// <remarks>
    /// A host has 1 to 253 bytes of UTF-8 (RFC 1035, 2.3.4: 255 in the form a name server is sent, so 253 written with
    /// dots): null, an empty one or a longer one stops the program with an <see cref="ArgumentException"/>'s message, and
    /// so does a timeout of 0 or less. On the PC the name server is Windows' (getaddrinfo), which keeps its own time and
    /// takes plain ASCII names.
    /// </remarks>
    public static IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => throw ChipOnly.Method("Net.Resolve");

    /// <summary>
    /// A TCP connection to <paramref name="host"/> (a name or a dotted address) on <paramref name="port"/>:
    /// <see cref="Resolve"/>, then <see cref="Connect(IpAddress, int, int)"/> in what is left of
    /// <paramref name="timeoutMilliseconds"/>. The new socket's number; -1 with the <see cref="Error"/> of the step that
    /// failed.
    /// </summary>
    /// <remarks>
    /// The host as <see cref="Resolve"/> takes it; a port of 1 to 65535 and a timeout above 0, or the program stops with
    /// an <see cref="ArgumentException"/>'s message.
    /// </remarks>
    public static int Connect(string host, int port, int timeoutMilliseconds = 10_000) => throw ChipOnly.Method("Net.Connect");

    /// <summary>
    /// A TCP connection to <paramref name="address"/> on <paramref name="port"/>: the new socket's number once the
    /// connection is made, within <paramref name="timeoutMilliseconds"/> (10 seconds unless the call says). -1 when it
    /// is not: <see cref="Error"/> is <see cref="NetError.Timeout"/>, <see cref="NetError.Refused"/> (nothing listens
    /// there), <see cref="NetError.Unreachable"/>, <see cref="NetError.NoNetwork"/> or <see cref="NetError.NoSocket"/>
    /// (all <see cref="MaxSockets"/> in use).
    /// </summary>
    /// <remarks>
    /// A port of 1 to 65535 and a timeout above 0, or the program stops with an <see cref="ArgumentException"/>'s message.
    /// </remarks>
    public static int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        throw ChipOnly.Method("Net.Connect");

    /// <summary>
    /// A listener for TCP connections on <paramref name="port"/>, which <see cref="Accept"/> hands out: its socket
    /// number (it counts as one socket). -1 with <see cref="NetError.InUse"/> (another socket or program has the port)
    /// or <see cref="NetError.NoSocket"/>.
    /// </summary>
    /// <remarks>
    /// On a chip it listens on every network it is on. On the PC it listens on the PC itself only (127.0.0.1), unless
    /// the environment variable <c>CHIPSHARP_NET_LISTEN</c> is <c>any</c>: Windows' firewall asks the user, in a window,
    /// the first time a program listens for other machines. A port of 1 to 65535, or the program stops with an
    /// <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static int Listen(int port) => throw ChipOnly.Method("Net.Listen");

    /// <summary>
    /// The next connection that came to <paramref name="listener"/>, as a new socket, waiting at most
    /// <paramref name="timeoutMilliseconds"/> (0, unless the call says: only one already waiting). -1 with
    /// <see cref="NetError.Timeout"/> when none came (the listener stays), or <see cref="NetError.NoSocket"/> when every
    /// socket is in use (the connection waits until one is free).
    /// </summary>
    /// <remarks>
    /// A negative timeout stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message; a number that is
    /// not an open listener stops it with an <see cref="InvalidOperationException"/>'s.
    /// </remarks>
    public static int Accept(int listener, int timeoutMilliseconds = 0) => throw ChipOnly.Method("Net.Accept");

    /// <summary>
    /// Hands <paramref name="data"/> to the stack to send on the TCP <paramref name="socket"/>, waiting while its send
    /// buffer is full, at most <paramref name="timeoutMilliseconds"/> (10 seconds unless the call says): how many bytes
    /// it took. All of them, unless the time ran out (<see cref="NetError.Timeout"/>) or the connection ended
    /// (<see cref="NetError.Closed"/>).
    /// </summary>
    /// <remarks>
    /// Taken is not delivered: it does not wait for the other end to acknowledge them; <see cref="Close"/> still sends
    /// what was taken. A negative timeout stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message;
    /// a number that is not an open TCP socket stops it with an <see cref="InvalidOperationException"/>'s.
    /// </remarks>
    public static int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        throw ChipOnly.Method("Net.Write");

    /// <summary>
    /// The bytes that have come on the TCP <paramref name="socket"/>, at most <paramref name="buffer"/>'s length, waiting
    /// at most <paramref name="timeoutMilliseconds"/> (0, unless the call says) for the first: how many (above 0).
    /// <b>0</b> when none came in time (<see cref="NetError.Timeout"/>, a timeout of 0 too). <b>-1</b> when nothing more
    /// will come: the other end closed and every byte it sent was read, or the connection was reset
    /// (<see cref="NetError.Closed"/>).
    /// </summary>
    /// <remarks>
    /// A negative timeout stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message; a number that is
    /// not an open TCP socket stops it with an <see cref="InvalidOperationException"/>'s (UDP's is
    /// <see cref="Receive"/>).
    /// </remarks>
    public static int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) => throw ChipOnly.Method("Net.Read");

    /// <summary>
    /// How many bytes a <see cref="Read"/> of <paramref name="socket"/> returns now, without waiting; for a UDP socket,
    /// the bytes of every datagram waiting.
    /// </summary>
    public static int Available(int socket) => throw ChipOnly.Method("Net.Available");

    /// <summary>
    /// True while more may come on the TCP <paramref name="socket"/>: false once nothing more will (the moment
    /// <see cref="Read"/> returns -1), after <see cref="Close"/>, and for a listener or a UDP socket. Bytes still waiting
    /// after the other end closed keep it true until they are read.
    /// </summary>
    public static bool IsConnected(int socket) => throw ChipOnly.Method("Net.IsConnected");

    /// <summary>
    /// The other end of the TCP <paramref name="socket"/>; for a UDP socket, the sender of the last datagram
    /// <see cref="Receive"/> returned; 0.0.0.0:0 for a listener, or a UDP socket that has received none.
    /// </summary>
    public static IpEndPoint Remote(int socket) => throw ChipOnly.Method("Net.Remote");

    /// <summary>
    /// A UDP socket on <paramref name="localPort"/> (0, unless the call says: any free port): its number. -1 with
    /// <see cref="NetError.InUse"/> or <see cref="NetError.NoSocket"/>.
    /// </summary>
    /// <remarks>
    /// On the PC a UDP socket on a port of its own is on the PC itself (127.0.0.1), as a listener is, unless
    /// <c>CHIPSHARP_NET_LISTEN</c> is <c>any</c>; one on port 0 is on every interface, so that it sends anywhere. A port of
    /// 0 to 65535, or the program stops with an <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static int OpenUdp(int localPort = 0) => throw ChipOnly.Method("Net.OpenUdp");

    /// <summary>
    /// Sends <paramref name="datagram"/> on the UDP <paramref name="socket"/> to <paramref name="to"/>: true when the
    /// stack took it (UDP has no delivery: RFC 768). False with <see cref="NetError.NoNetwork"/> or
    /// <see cref="NetError.Failed"/>.
    /// </summary>
    /// <remarks>
    /// A datagram has at most 1472 bytes (an Ethernet frame's 1500, less 20 for IPv4's header and 8 for UDP's: no
    /// fragments) and goes to a port of 1 to 65535, or the program stops with an <see cref="ArgumentException"/>'s
    /// message. <see cref="IpAddress.Broadcast"/> reaches every device of the local network.
    /// </remarks>
    public static bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => throw ChipOnly.Method("Net.Send");

    /// <summary>
    /// The oldest datagram waiting on the UDP <paramref name="socket"/>, waiting at most
    /// <paramref name="timeoutMilliseconds"/> (0, unless the call says) for one: its length, cut to
    /// <paramref name="buffer"/>'s (the rest of it dropped), and its sender in <paramref name="from"/>. 0 with
    /// <see cref="NetError.Timeout"/> when none came, and then <paramref name="from"/> is 0.0.0.0:0.
    /// </summary>
    /// <remarks>
    /// A negative timeout stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message; a number that is
    /// not an open UDP socket stops it with an <see cref="InvalidOperationException"/>'s.
    /// </remarks>
    public static int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        throw ChipOnly.Method("Net.Receive");

    /// <summary>
    /// Closes <paramref name="socket"/>, and its number is free again: a TCP connection ends with a FIN (the bytes already
    /// taken are still sent). Nothing for -1, or a number already closed.
    /// </summary>
    public static void Close(int socket) => throw ChipOnly.Method("Net.Close");

    /// <summary>
    /// Why the last <see cref="Resolve"/>, <see cref="Connect(IpAddress, int, int)"/>, <see cref="Listen"/>,
    /// <see cref="Accept"/>, <see cref="Write"/>, <see cref="Read"/>, <see cref="OpenUdp"/>, <see cref="Send"/> or
    /// <see cref="Receive"/> did not do what it was asked; <see cref="NetError.None"/> after one that did.
    /// </summary>
    public static NetError Error => throw ChipOnly.Method("Net.Error");

    /// <summary>How many sockets may be open at once, listeners and UDP sockets too: 8 on the PC and on the ESP32s.</summary>
    public static int MaxSockets => throw ChipOnly.Method("Net.MaxSockets");
}
