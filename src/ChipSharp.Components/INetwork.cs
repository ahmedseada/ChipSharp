using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A network part as code over it reaches it: <see cref="Net"/>'s members, signature for signature, so that the same
/// code runs over the target's own IP stack (<see cref="NetStack"/>), over an ESP-AT modem on any serial port, or,
/// later, over a W5500 Ethernet chip. Code that takes it as a type argument (<c>where TNet : struct, INetwork</c>) is
/// compiled for the struct it gets, which ChipSharp calls directly, with no heap and no boxing; a test on .NET gives the
/// same code a fake instead.
/// <code>
/// static int Fetch&lt;TNet&gt;(TNet network, Span&lt;byte&gt; page) where TNet : struct, INetwork
/// {
///     var socket = network.Connect("example.com", 80);
///     if (socket &lt; 0)
///     {
///         return -1;                            // network.Error says why
///     }
///
///     network.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
///     var total = 0;
///     int count;
///     while (total &lt; page.Length &amp;&amp; (count = network.Read(socket, page[total..], 5_000)) &gt; 0)
///     {
///         total += count;
///     }
///
///     network.Close(socket);
///     return total;
/// }
///
/// Span&lt;byte&gt; page = stackalloc byte[512];
/// Fetch(new NetStack(), page);                  // the target's own stack
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Each member does what <see cref="Net"/>'s member of the same name does; see there. Sockets are the part's own
/// numbers, 0 to <see cref="MaxSockets"/> - 1. A part that cannot do something says so in <see cref="Error"/>
/// (<see cref="NetError.NotSupported"/>): an ESP-AT modem has one listener.
/// </para>
/// <para>
/// HTTP, MQTT and SNTP clients (coming in ChipSharp.Components) keep the network they are given by value, so they take a
/// part with no state of its own in the struct: <see cref="NetStack"/>, whose state is the runtime's; a modem's
/// (<c>EspAtNet</c>, whose state is the static <c>EspAt</c>'s); later a W5500's, whose state is in the chip. A part that
/// keeps state in its struct (<c>EspAtCore</c>) is passed by <c>ref</c> to code of the program's own, as for
/// <see cref="IWifi"/>.
/// </para>
/// <para>
/// Now: the PC's own sockets through <see cref="NetStack"/>. To come, behind this interface: ESP-IDF's lwIP through
/// <see cref="NetStack"/>, ESP-AT modems (<c>EspAtNet</c>, and <c>EspAtCore</c> as an INetwork), and the W5500
/// (docs/hardware/net.md).
/// </para>
/// </remarks>
public interface INetwork
{
    /// <summary>The first IPv4 address of <paramref name="host"/> (<see cref="Net.Resolve"/>); <see cref="IpAddress.None"/> when it has none.</summary>
    IpAddress Resolve(string host, int timeoutMilliseconds = 10_000);

    /// <summary>A TCP connection to <paramref name="host"/> on <paramref name="port"/> (<see cref="Net.Connect(string, int, int)"/>): its socket, or -1.</summary>
    int Connect(string host, int port, int timeoutMilliseconds = 10_000);

    /// <summary>A TCP connection to <paramref name="address"/> on <paramref name="port"/> (<see cref="Net.Connect(IpAddress, int, int)"/>): its socket, or -1.</summary>
    int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000);

    /// <summary>A listener for TCP connections on <paramref name="port"/> (<see cref="Net.Listen"/>): its socket, or -1.</summary>
    int Listen(int port);

    /// <summary>The next connection to <paramref name="listener"/> as a new socket (<see cref="Net.Accept"/>), or -1.</summary>
    int Accept(int listener, int timeoutMilliseconds = 0);

    /// <summary>Hands <paramref name="data"/> to the part to send (<see cref="Net.Write"/>): how many bytes it took.</summary>
    int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000);

    /// <summary>The bytes that came (<see cref="Net.Read"/>): how many; 0 when none came in time; -1 when nothing more will.</summary>
    int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0);

    /// <summary>How many bytes a <see cref="Read"/> returns now, without waiting (<see cref="Net.Available"/>).</summary>
    int Available(int socket);

    /// <summary>True while more may come on the TCP <paramref name="socket"/> (<see cref="Net.IsConnected"/>).</summary>
    bool IsConnected(int socket);

    /// <summary>The other end of <paramref name="socket"/> (<see cref="Net.Remote"/>).</summary>
    IpEndPoint Remote(int socket);

    /// <summary>A UDP socket on <paramref name="localPort"/> (<see cref="Net.OpenUdp"/>): its number, or -1.</summary>
    int OpenUdp(int localPort = 0);

    /// <summary>Sends <paramref name="datagram"/> to <paramref name="to"/> (<see cref="Net.Send"/>): true when the part took it.</summary>
    bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram);

    /// <summary>The oldest datagram and its sender (<see cref="Net.Receive"/>): its length; 0 when none came in time.</summary>
    int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0);

    /// <summary>Closes <paramref name="socket"/> (<see cref="Net.Close"/>); nothing for -1 or one already closed.</summary>
    void Close(int socket);

    /// <summary>Why the last call did not do what it was asked (<see cref="Net.Error"/>).</summary>
    NetError Error { get; }

    /// <summary>How many sockets may be open at once (<see cref="Net.MaxSockets"/>).</summary>
    int MaxSockets { get; }
}

/// <summary>
/// The target's own IP stack as an <see cref="INetwork"/>: each member is <see cref="Net"/>'s. <c>new NetStack()</c>
/// wherever code takes a <c>TNet : struct, INetwork</c>.
/// </summary>
/// <remarks>
/// A readonly struct with no fields: the target has one stack, <see cref="Net"/>'s, and the struct only reaches it, so it
/// may be copied and kept by value (an HTTP or MQTT client keeps it so). Where <see cref="Net"/> runs, it runs, and
/// <c>chipsharp check</c> refuses it where it refuses <see cref="Net"/> (the PC runs it so far: docs/hardware/net.md).
/// On .NET itself its members reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct NetStack : INetwork
{
    /// <inheritdoc/>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => Net.Resolve(host, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000) => Net.Connect(host, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        Net.Connect(address, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Listen(int port) => Net.Listen(port);

    /// <inheritdoc/>
    public int Accept(int listener, int timeoutMilliseconds = 0) => Net.Accept(listener, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        Net.Write(socket, data, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) => Net.Read(socket, buffer, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Available(int socket) => Net.Available(socket);

    /// <inheritdoc/>
    public bool IsConnected(int socket) => Net.IsConnected(socket);

    /// <inheritdoc/>
    public IpEndPoint Remote(int socket) => Net.Remote(socket);

    /// <inheritdoc/>
    public int OpenUdp(int localPort = 0) => Net.OpenUdp(localPort);

    /// <inheritdoc/>
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => Net.Send(socket, to, datagram);

    /// <inheritdoc/>
    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        Net.Receive(socket, buffer, out from, timeoutMilliseconds);

    /// <inheritdoc/>
    public void Close(int socket) => Net.Close(socket);

    /// <inheritdoc/>
    public NetError Error => Net.Error;

    /// <inheritdoc/>
    public int MaxSockets => Net.MaxSockets;
}
