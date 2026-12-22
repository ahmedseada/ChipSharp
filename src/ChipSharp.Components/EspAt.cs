using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Wi-Fi modem on a serial port: an ESP-01 module, or any ESP8266 or ESP32 with Espressif's AT firmware (ESP-AT), as
/// <see cref="Wifi"/> with the same four members, so that a program moves between a chip's own radio and a modem by a
/// using alias: <c>using Wifi = ChipSharp.Components.EspAt;</c>, the module's serial setup, and the rest as it is. And
/// with <see cref="Net"/>'s: TCP connections both ways, UDP and names over the modem's own IP stack, on a chip that has
/// none.
/// <code>
/// using Wifi = ChipSharp.Components.EspAt;
///
/// Uart.Open(1, tx: 4, rx: 5, baud: 115200);       // the module's RX on GPIO 4, its TX on GPIO 5
/// EspAt.Open(1);                                  // finds the modem: AT, ATE0, AT+CWMODE=1
/// if (Wifi.Connect("MyNetwork", "password"))      // AT+CWJAP, then AT+CIFSR
/// {
///     Console.WriteLine(Wifi.Address);            // 192.168.1.42
///     var Net = new EspAtNet();                   // Net's members, on the modem
///     var socket = Net.Connect("example.com", 80);
///     ...
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The commands as Espressif's ESP-AT user guide has them (Basic AT Commands, Wi-Fi AT Commands), 115200 baud 8N1 by
/// default (Hardware connection), each a line ending in CR LF. <see cref="Open"/> sends <c>AT</c> every 200 ms until
/// the modem answers <c>OK</c> (it may still be starting: it says <c>ready</c> when it has), then <c>ATE0</c> (no
/// echo), <c>AT+CWMODE=1</c> (station) and <c>AT+CWQAP</c>: it leaves any network the modem joined on its own (ESP-AT
/// keeps the last one in its flash and joins it at power-up), so that the program starts on none, as <see cref="Wifi"/>
/// does. It does not reset the module. <see cref="Connect(string, string, int)"/> sends
/// <c>AT+CWJAP="&lt;network&gt;","&lt;password&gt;"</c>, the name and password in UTF-8 with a backslash before each
/// <c>"</c>, <c>,</c> and <c>\</c> (the user guide's note on AT+CWJAP), waits for its <c>OK</c> (<c>WIFI CONNECTED</c>
/// and <c>WIFI GOT IP</c> come before it) or its <c>FAIL</c> (after <c>+CWJAP:&lt;n&gt;</c>, kept in
/// <see cref="Reason"/>), then <c>AT+CIFSR</c> every 250 ms until its <c>+CIFSR:STAIP</c> line has an address other
/// than 0.0.0.0. <see cref="Disconnect"/> sends <c>AT+CWQAP</c>. The old ESP8266 AT firmware 1.x of many ESP-01s takes
/// the same commands and answers the same.
/// </para>
/// <para>
/// Each command waits for its own <c>OK</c>, <c>ERROR</c> or <c>FAIL</c>, reading what came before it first (the lines
/// the modem sends on its own: a <c>WIFI DISCONNECT</c> ends <see cref="IsConnected"/>). A modem still on the command
/// before answers <c>busy p...</c> and drops the new one, which is sent again when the one before has ended (or after a
/// second). The modem answers no command until a join has ended (ESP-AT's own limit: about 15 s), so a
/// <see cref="Connect(string, string, int)"/> whose time ran out first leaves it joining; it is not
/// <see cref="IsConnected"/>, as <see cref="Wifi"/> says, and the next <see cref="Connect(string, string, int)"/> or
/// <see cref="Disconnect"/> leaves the network first, waiting for the join to end if it must. Waits are counted with
/// <see cref="Stopwatch.GetTimestamp"/>, so <see cref="Connect(string, string, int)"/> takes at most its timeout; the
/// modem's replies are parsed byte by byte as they come (<see cref="EspAtParser"/>), with no line buffer.
/// </para>
/// <para>
/// Where <see cref="Wifi"/> stops the program (a name of more than 32 bytes of UTF-8, a password of more than 64, null,
/// a timeout of 0 or less), <see cref="Connect(string, string, int)"/> says false at once and sends nothing: a throw
/// needs a heap, which the small chips the modem is for have none of. So it does for a name or password with a control
/// character (below U+0020): a CR LF would end the command, and what follows would be the modem's next one. Otherwise
/// the members are <see cref="Wifi"/>'s, signature for signature: <see cref="Address"/> an <see cref="IpAddress"/>,
/// <see cref="IpAddress.None"/> while not connected.
/// </para>
/// <para>
/// The module: 3.3 V, with peaks of about 300 mA while it sends, so a 3.3 V regulator of its own rather than a board's
/// 3V3 pin at its limit; CH_PD (EN) high; its TX to the board's RX and its RX to the board's TX. On the Raspberry Pi
/// Pico, UART1 (UART0 is the console's); on the CH32V003 and the Uno the one serial port, which the console then
/// shares: the modem gets what the program prints, takes each line for a command and says <c>ERROR</c> to it ("any
/// serial port input is considered a command input", Espressif's AT FAQ). So on port 0 a call first ends that line,
/// sends <c>AT</c> and waits for its <c>OK</c>, and no answer to the text is taken for the call's own. Never print
/// there what came from the network: a line of it that begins with <c>AT</c> is a command. The ESP32-S3 boards have
/// Wi-Fi of their own (<see cref="Wifi"/>, whose program is built with ESP-IDF); the other ESP32s' radios come later.
/// </para>
/// <para>
/// <b>Networking</b>: <see cref="Net"/>'s members, signature for signature, but for its <c>IsConnected(socket)</c>,
/// which C# does not allow beside the property <see cref="IsConnected"/>: here it is <see cref="IsSocketConnected"/>,
/// and <see cref="EspAtNet"/> has them all. The first call sets the modem up (several links, each keeping what it
/// receives until it is asked for), so a program that only joins a network sends and holds nothing of it. That is what
/// lets a chip with little memory take a page of any size: the bytes wait in the modem (5760 for a link, 2920 in AT
/// 1.7), which stops the sender when it is full, and go from the port straight into the program's span: neither the
/// program nor the port's 256 bytes has to hold more than the program reads at a time. It needs <c>AT+CIPRECVTYPE</c>
/// (ESP-AT 3.3 and later) or <c>AT+CIPRECVMODE</c> (ESP-AT 2.1 to 3.2, and the ESP8266's AT 1.7); with neither,
/// networking says <see cref="NetError.NotSupported"/> and joining still works.
/// </para>
/// <para>
/// Where it differs from a chip's own stack: five links in all, for connections, the server's clients and UDP, and one
/// server; a failed connection is <see cref="NetError.Failed"/>, as the modem says only <c>ERROR</c>; a call that finds
/// the modem still on a command whose time ran out waits up to two seconds for it. On AT 1.7 UDP is not kept but sent
/// at once: a datagram that comes while another command runs is lost, and one longer than the port holds may be. Bytes
/// that the port lost end a connection where they are noticed (<see cref="NetError.Closed"/>; a length comes with the
/// data) rather than leave a gap. A modem that starts again in the middle ends every socket and the join. No TLS.
/// </para>
/// <para>
/// One modem at a time: the last <see cref="Open"/> chooses its port. Before an <see cref="Open"/> that succeeded,
/// nothing is sent: <see cref="Connect(string, string, int)"/> says false, <see cref="IsConnected"/> false,
/// <see cref="Address"/> 0.0.0.0, a networking call <see cref="NetError.NoNetwork"/>. The state is a static field of
/// about 40 bytes, and one of about 80 more once the program networks; no heap, nothing allocates, nothing stops the
/// program. Every member reads the port (and <see cref="Open"/>, <see cref="Connect(string, string, int)"/>,
/// <see cref="Disconnect"/> and all of networking wait), so an interrupt handler calls none of them.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="EspAtCore{TPort}"/>, which runs on .NET too, and PC unit tests
/// drive it against a model of an ESP-AT modem in the test project (a fake <see cref="ISerialPort"/> that answers each
/// command line as the user guide has it): the commands of <see cref="Open"/>, an echo before <c>ATE0</c>, a modem that
/// starts late and one that never answers; a join and its address, a wrong password, the escapes and UTF-8 of a name,
/// the limits, an address that comes late, a join whose time ran out and the <c>busy p...</c> after it, a connection
/// lost, a <see cref="Connect(string, string, int)"/> while connected, <see cref="Disconnect"/>; the parser with every
/// line it knows, split and mixed. That the members are <see cref="Wifi"/>'s, by reflection; that a program with the
/// alias passes the check for the Uno and the CH32V003 with no heap, where the same program with <see cref="Wifi"/> is
/// refused there. Networking runs in the simulated Pico and Uno against a model of the modem written from Espressif's
/// documents (tools/rp2040-sim/devices/espat.mjs), whose links are the PC's own sockets. No module on a board yet: the
/// shape of AT 1.7's answers, and a UDP link started with no one to send to, wait for one.
/// </para>
/// <para>
/// Plain C# over <see cref="UartPort"/> (<see cref="Uart.ReadByte"/>, <see cref="Uart.WriteByte"/>) and
/// <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and nothing of it into one
/// that does not. On .NET itself <see cref="Open"/> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; before it, the members do nothing.
/// </para>
/// </remarks>
public static class EspAt
{
    /// <summary>The modem's links, which the wire feeds: in a program that only joins a network nothing reaches them.</summary>
    internal static EspAtLinks Links;

    private static EspAtLogic<EspAtWire> _modem;

    /// <summary>
    /// The modem on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has set up (at
    /// 115200 baud unless the modem was set otherwise): true when it answered within
    /// <paramref name="timeoutMilliseconds"/> (3 seconds unless the call says), echo off, a station on no network.
    /// False when it did not, and then nothing else sends.
    /// </summary>
    public static bool Open(int port, int timeoutMilliseconds = 3_000)
    {
        _modem = new EspAtLogic<EspAtWire>(new EspAtWire(port));
        if (EspAtUse.Network)
        {
            Links = default;
        }

        return _modem.Open(timeoutMilliseconds);
    }

    /// <summary>
    /// Joins the network named <paramref name="network"/> with <paramref name="password"/> (<c>""</c> for an open
    /// network) and waits until it has an address, at most <paramref name="timeoutMilliseconds"/> (30 seconds unless
    /// the call says), as <see cref="Wifi.Connect"/>: true once it has one, and <see cref="Address"/> is it; false when
    /// the time ran out first, the modem said the join failed (<see cref="Reason"/> says why), before
    /// <see cref="Open"/>, or at once for a name of more than 32 bytes of UTF-8, a password of more than 64, a control
    /// character in either, null, or a timeout of 0 or less. A Connect while connected leaves that network first.
    /// </summary>
    public static bool Connect(string network, string password, int timeoutMilliseconds = 30_000)
    {
        if (EspAtUse.Network)
        {
            _modem.Settle(ref Links);
        }

        return _modem.Connect(network, password, timeoutMilliseconds);
    }

    /// <summary>
    /// True from a <see cref="Connect(string, string, int)"/> that returned true until <see cref="Disconnect"/>, or
    /// until the modem says <c>WIFI DISCONNECT</c> (the connection is lost); a connection lost is not taken back when
    /// the modem joins again on its own: call <see cref="Connect(string, string, int)"/>. It reads what the modem sent.
    /// </summary>
    public static bool IsConnected => EspAtUse.Network ? _modem.IsStillConnected(ref Links) : _modem.IsConnected;

    /// <summary>The address the network gave, e.g. 192.168.1.42, as <c>AT+CIFSR</c> said it; <see cref="IpAddress.None"/>, 0.0.0.0, while not <see cref="IsConnected"/>.</summary>
    public static IpAddress Address => EspAtUse.Network && !IsConnected ? IpAddress.None : _modem.Address;

    /// <summary>Leaves the network (<c>AT+CWQAP</c>): not <see cref="IsConnected"/> and no <see cref="Address"/> until the next <see cref="Connect(string, string, int)"/>; nothing when not connected.</summary>
    public static void Disconnect()
    {
        if (EspAtUse.Network)
        {
            _modem.Settle(ref Links);
        }

        _modem.Disconnect();
    }

    /// <summary>Why the last <see cref="Connect(string, string, int)"/> failed, as the modem said (<c>+CWJAP:&lt;n&gt;</c>): 1 a timeout, 2 a wrong password, 3 no such network, 4 another failure; 0 when it did not say.</summary>
    public static int Reason => _modem.Reason;

    /// <summary>
    /// The first IPv4 address of <paramref name="host"/>, as <see cref="Net.Resolve"/>: a dotted address is read with
    /// no command, a name asked with <c>AT+CIPDOMAIN</c>, waiting at most <paramref name="timeoutMilliseconds"/>.
    /// <see cref="IpAddress.None"/> when it has none: <see cref="Error"/> is <see cref="NetError.NotFound"/> (the modem
    /// said <c>ERROR</c>, which it does too when no name server answered it), <see cref="NetError.Timeout"/>,
    /// <see cref="NetError.NoNetwork"/> before a <see cref="Connect(string, string, int)"/>, or
    /// <see cref="NetError.NotSupported"/> for a name of more than 239 bytes (a command has 256).
    /// </summary>
    public static IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => _modem.Resolve(ref Links, host, timeoutMilliseconds);

    /// <summary>
    /// A TCP connection to <paramref name="host"/> on <paramref name="port"/>, as
    /// <see cref="Net.Connect(string, int, int)"/>: <see cref="Resolve"/>, then
    /// <see cref="Connect(IpAddress, int, int)"/> in what is left of the time.
    /// </summary>
    public static int Connect(string host, int port, int timeoutMilliseconds = 10_000) =>
        _modem.Connect(ref Links, host, port, timeoutMilliseconds);

    /// <summary>
    /// A TCP connection to <paramref name="address"/> on <paramref name="port"/> (<c>AT+CIPSTART</c>), as
    /// <see cref="Net.Connect(IpAddress, int, int)"/>: its socket, 0 to 4; -1 when it was not made: <see cref="Error"/>
    /// is <see cref="NetError.Failed"/> when the modem said <c>ERROR</c> (it does not say whether nothing listens there
    /// or no one is), <see cref="NetError.Timeout"/>, <see cref="NetError.NoNetwork"/>, <see cref="NetError.NoSocket"/>
    /// when its five links are in use, or <see cref="NetError.NotSupported"/> for a firmware that does not keep what it
    /// receives until it is asked for (before 1.7 on an ESP8266).
    /// </summary>
    public static int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        _modem.Connect(ref Links, address, port, timeoutMilliseconds);

    /// <summary>
    /// A listener for TCP connections on <paramref name="port"/> (<c>AT+CIPSERVER</c>), as <see cref="Net.Listen"/>:
    /// always socket 5, as the modem has one server; -1 with <see cref="NetError.NotSupported"/> while it is open. Its
    /// clients take the modem's links, and the modem closes one that says nothing for three minutes (its
    /// <c>AT+CIPSTO</c>).
    /// </summary>
    public static int Listen(int port) => _modem.Listen(ref Links, port);

    /// <summary>The next connection to <paramref name="listener"/> as a new socket, 0 to 4, as <see cref="Net.Accept"/>; -1 with <see cref="NetError.Timeout"/>.</summary>
    public static int Accept(int listener, int timeoutMilliseconds = 0) => _modem.Accept(ref Links, listener, timeoutMilliseconds);

    /// <summary>
    /// Sends <paramref name="data"/> on the TCP <paramref name="socket"/> (<c>AT+CIPSEND</c>, up to 2048 bytes each),
    /// as <see cref="Net.Write"/>: how many bytes the modem took. A piece that has begun is seen through, up to two
    /// seconds past <paramref name="timeoutMilliseconds"/>.
    /// </summary>
    public static int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        _modem.Write(ref Links, socket, data, timeoutMilliseconds);

    /// <summary>
    /// The bytes that have come on the TCP <paramref name="socket"/>, as <see cref="Net.Read"/>: the modem keeps them
    /// until this asks (<c>AT+CIPRECVDATA</c>, up to 2048 bytes), and they go from the port straight into
    /// <paramref name="buffer"/>. How many; 0 when none came in time; -1 when nothing more will come.
    /// </summary>
    public static int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) =>
        _modem.Read(ref Links, socket, buffer, timeoutMilliseconds);

    /// <summary>The bytes the modem holds for <paramref name="socket"/>, as <see cref="Net.Available"/>: the last <c>+IPD</c> less what was read since, or asked (<c>AT+CIPRECVLEN?</c>).</summary>
    public static int Available(int socket) => _modem.Available(ref Links, socket);

    /// <summary>
    /// <see cref="Net.IsConnected"/> of the TCP <paramref name="socket"/>: true while more may come. By another name
    /// here, as <see cref="IsConnected"/> is the network's (<see cref="Wifi.IsConnected"/>);
    /// <see cref="EspAtNet.IsConnected"/> is this one.
    /// </summary>
    public static bool IsSocketConnected(int socket) => _modem.IsSocketConnected(ref Links, socket);

    /// <summary>
    /// The other end of <paramref name="socket"/>, as <see cref="Net.Remote"/>. A TCP connection's is asked of the
    /// modem (<c>AT+CIPSTATE?</c>, or <c>AT+CIPSTATUS</c>), which forgets it when the connection ends: 0.0.0.0:0 then.
    /// A UDP socket's is the sender of the last datagram <see cref="Receive"/> gave, until another socket's takes its
    /// place.
    /// </summary>
    public static IpEndPoint Remote(int socket) => _modem.Remote(ref Links, socket);

    /// <summary>
    /// A UDP socket on <paramref name="localPort"/> (0: one of 49152 to 65535), as <see cref="Net.OpenUdp"/>: 0 to 4.
    /// The modem hears of it at the first <see cref="Send"/>, <see cref="Receive"/> or <see cref="Available"/>.
    /// </summary>
    public static int OpenUdp(int localPort = 0) => _modem.OpenUdp(ref Links, localPort);

    /// <summary>Sends <paramref name="datagram"/>, of 1 to 1472 bytes, to <paramref name="to"/>, as <see cref="Net.Send"/>: true when the modem took it.</summary>
    public static bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => _modem.Send(ref Links, socket, to, datagram);

    /// <summary>
    /// The oldest datagram and its sender, as <see cref="Net.Receive"/>. Datagrams that wait together come as one from
    /// the modem (ESP-AT 2.1 to 4.1 keep no boundary between them); on the AT firmware 1.x one that comes while another
    /// command runs is lost.
    /// </summary>
    public static int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        _modem.Receive(ref Links, socket, buffer, out from, timeoutMilliseconds);

    /// <summary>Closes <paramref name="socket"/> (<c>AT+CIPCLOSE</c>; the listener: <c>AT+CIPSERVER=0</c>), as <see cref="Net.Close"/>; nothing for one that is not open.</summary>
    public static void Close(int socket) => _modem.Close(ref Links, socket);

    /// <summary>
    /// Why the last networking call did not do what it was asked, as <see cref="Net.Error"/>. Where <see cref="Net"/>
    /// stops the program, the call here fails: <see cref="NetError.Closed"/> for a socket that is not open or of the
    /// wrong kind, <see cref="NetError.Failed"/> for a port, a timeout or a datagram's length it cannot have, or no
    /// host.
    /// </summary>
    public static NetError Error => Links.Error;

    /// <summary>6: the modem's five links and its server.</summary>
    public static int MaxSockets => EspAtLinks.Listener + 1;
}

/// <summary>
/// <see cref="EspAt"/> over any <see cref="ISerialPort"/>, its state in the struct: the commands, the waits for their
/// replies and what the modem says on its own. A second modem on a board with more UARTs is one of these over a
/// <see cref="UartPort"/>; a test on .NET runs one over a fake modem. Its members do what <see cref="EspAt"/>'s say. It
/// is an <see cref="IWifi"/>, as <see cref="WifiRadio"/> is, so that code written once over <c>TWifi : struct,
/// IWifi</c> runs over the modem or the chip's own radio, and an <see cref="INetwork"/>, as <see cref="NetStack"/> is.
/// </summary>
/// <remarks>
/// A struct of the port, an <see cref="EspAtParser"/>, the modem's links and a few fields; ChipSharp compiles it for
/// each port type as a template, with no heap and no boxing (<c>where TPort : struct</c>). It keeps state, so code over
/// <see cref="IWifi"/> or <see cref="INetwork"/> takes it by <c>ref</c>: <c>Join(ref modem)</c>. Its links are in the
/// struct whether the program networks or not (about 80 bytes); the static <see cref="EspAt"/>'s are not.
/// </remarks>
public struct EspAtCore<TPort> : IWifi, INetwork where TPort : struct, ISerialPort
{
    private EspAtLogic<EspAtTap<TPort>> _modem;

    /// <summary>
    /// The modem on <paramref name="port"/>: nothing is sent until <see cref="Open"/>. <paramref name="shared"/>: the
    /// console writes to that port too (the Uno's only one), as <see cref="EspAt"/> takes port 0 to be.
    /// </summary>
    public EspAtCore(TPort port, bool shared = false) => _modem = new EspAtLogic<EspAtTap<TPort>>(new EspAtTap<TPort>(port, shared));

    /// <inheritdoc cref="EspAt.Open"/>
    public bool Open(int timeoutMilliseconds = 3_000)
    {
        if (EspAtUse.Network)
        {
            _modem.Wire.Links = default;
        }

        return _modem.Open(timeoutMilliseconds);
    }

    /// <inheritdoc cref="EspAt.Connect(string, string, int)"/>
    public bool Connect(string network, string password, int timeoutMilliseconds = 30_000)
    {
        if (EspAtUse.Network)
        {
            _modem.Settle(ref _modem.Wire.Links);
        }

        return _modem.Connect(network, password, timeoutMilliseconds);
    }

    /// <inheritdoc cref="EspAt.IsConnected"/>
    public bool IsConnected => EspAtUse.Network ? _modem.IsStillConnected(ref _modem.Wire.Links) : _modem.IsConnected;

    /// <inheritdoc cref="EspAt.Address"/>
    public IpAddress Address => EspAtUse.Network && !IsConnected ? IpAddress.None : _modem.Address;

    /// <inheritdoc cref="EspAt.Reason"/>
    public readonly int Reason => _modem.Reason;

    /// <inheritdoc cref="EspAt.Disconnect"/>
    public void Disconnect()
    {
        if (EspAtUse.Network)
        {
            _modem.Settle(ref _modem.Wire.Links);
        }

        _modem.Disconnect();
    }

    /// <inheritdoc cref="EspAt.Resolve"/>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) =>
        _modem.Resolve(ref _modem.Wire.Links, host, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Connect(string, int, int)"/>
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000) =>
        _modem.Connect(ref _modem.Wire.Links, host, port, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Connect(IpAddress, int, int)"/>
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        _modem.Connect(ref _modem.Wire.Links, address, port, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Listen"/>
    public int Listen(int port) => _modem.Listen(ref _modem.Wire.Links, port);

    /// <inheritdoc cref="EspAt.Accept"/>
    public int Accept(int listener, int timeoutMilliseconds = 0) =>
        _modem.Accept(ref _modem.Wire.Links, listener, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Write"/>
    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        _modem.Write(ref _modem.Wire.Links, socket, data, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Read"/>
    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) =>
        _modem.Read(ref _modem.Wire.Links, socket, buffer, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Available"/>
    public int Available(int socket) => _modem.Available(ref _modem.Wire.Links, socket);

    /// <inheritdoc cref="EspAt.IsSocketConnected"/>
    public bool IsSocketConnected(int socket) => _modem.IsSocketConnected(ref _modem.Wire.Links, socket);

    /// <inheritdoc/>
    bool INetwork.IsConnected(int socket) => IsSocketConnected(socket);

    /// <inheritdoc cref="EspAt.Remote"/>
    public IpEndPoint Remote(int socket) => _modem.Remote(ref _modem.Wire.Links, socket);

    /// <inheritdoc cref="EspAt.OpenUdp"/>
    public int OpenUdp(int localPort = 0) => _modem.OpenUdp(ref _modem.Wire.Links, localPort);

    /// <inheritdoc cref="EspAt.Send"/>
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) =>
        _modem.Send(ref _modem.Wire.Links, socket, to, datagram);

    /// <inheritdoc cref="EspAt.Receive"/>
    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        _modem.Receive(ref _modem.Wire.Links, socket, buffer, out from, timeoutMilliseconds);

    /// <inheritdoc cref="EspAt.Close"/>
    public void Close(int socket) => _modem.Close(ref _modem.Wire.Links, socket);

    /// <inheritdoc cref="EspAt.Error"/>
    public NetError Error => _modem.Wire.Links.Error;

    /// <inheritdoc cref="EspAt.MaxSockets"/>
    public int MaxSockets => EspAt.MaxSockets;
}

/// <summary>
/// The modem's logic, for <see cref="EspAt"/> and <see cref="EspAtCore{TPort}"/> over their wires: here how it is found
/// and joins a network; its networking, over the links the caller passes, in EspAtNet.cs.
/// </summary>
internal partial struct EspAtLogic<TWire> where TWire : struct, IEspAtWire
{
    // the commands it sends
    private const int At = 0;
    private const int EchoOff = 1;
    private const int Station = 2;
    private const int Quit = 3;
    private const int Join = 4;
    private const int Ask = 5;                  // AT+CIFSR: the address
    private const int Clear = 6;                // AT on a line of its own: its OK comes after what else the modem has to say

    // the waits, in milliseconds
    private const int Retry = 200;              // between ATs while the modem starts
    private const int Again = 1_000;            // before a command dropped with busy is sent again, at most
    private const int Look = 250;               // between AT+CIFSRs while the address has not come
    private const int CommandLimit = 2_000;     // a command that is not a join
    private const int JoinLimit = 20_000;       // a join the modem is still on: its own limit is about 15 s

    /// <summary>The port, and the links on it.</summary>
    public TWire Wire;

    private EspAtParser _parser;
    private IpAddress _address;                 // as the last +CIFSR:STAIP said
    private int _reason;
    private bool _open;
    private bool _connected;                    // as the program sees it: IsConnected
    private bool _joined;                       // the modem said it joined a network, and has not left it
    private bool _joining;                      // a join ran out of time: the modem may still be on it

    /// <summary>The logic over <paramref name="wire"/>: nothing is sent until <see cref="Open"/>.</summary>
    public EspAtLogic(TWire wire) => Wire = wire;

    /// <inheritdoc cref="EspAt.Open"/>
    public bool Open(int timeoutMilliseconds = 3_000)
    {
        _parser = default;
        _address = default;
        _reason = 0;
        _open = _connected = _joined = _joining = false;
        if (timeoutMilliseconds <= 0)
        {
            return false;
        }

        // AT every 200 ms until it answers OK: it may still be starting
        var deadline = Deadline(timeoutMilliseconds);
        while (true)
        {
            var until = Deadline(Retry);
            if (until - deadline > 0)
            {
                until = deadline;
            }

            if (Exchange(At, null, null, until) == EspAtReply.Ok)
            {
                break;
            }

            while (Stopwatch.GetTimestamp() - until < 0)
            {
                Drain();
            }

            if (Stopwatch.GetTimestamp() - deadline >= 0)
            {
                return false;
            }
        }

        if (Exchange(EchoOff, null, null, deadline) != EspAtReply.Ok || Exchange(Station, null, null, deadline) != EspAtReply.Ok
            || Exchange(Quit, null, null, deadline) != EspAtReply.Ok)
        {
            return false;
        }

        _joined = false;
        _open = true;
        return true;
    }

    /// <inheritdoc cref="EspAt.Connect(string, string, int)"/>
    public bool Connect(string network, string password, int timeoutMilliseconds = 30_000)
    {
        _connected = false;
        _address = default;
        _reason = 0;
        if (!_open || network is null || password is null || timeoutMilliseconds <= 0 || Utf8Length(network) > 32
            || Utf8Length(password) > 64)
        {
            return false;
        }

        var deadline = Deadline(timeoutMilliseconds);
        Drain();                                   // a WIFI DISCONNECT, or the end of a join that ran out of time
        if (_joined || _joining)
        {
            // on a network (or maybe, after a join that ran out of time): leave it first
            if (Exchange(Quit, null, null, deadline) != EspAtReply.Ok)
            {
                return false;
            }

            _joined = _joining = false;
        }

        var reply = Exchange(Join, network, password, deadline);
        if (reply != EspAtReply.Ok)
        {
            _joining = reply == EspAtReply.None;   // the time ran out: the modem goes on with it
            return false;
        }

        _joined = true;

        // the address: AT+CIFSR until the network has given one
        while (true)
        {
            if (Exchange(Ask, null, null, deadline) == EspAtReply.None)
            {
                return false;
            }

            if (_address != IpAddress.None)
            {
                break;
            }

            var until = Deadline(Look);
            if (_reason != 0 || until - deadline >= 0)
            {
                return false;                      // (it failed after all: the OK was to an AT before it)
            }

            while (Stopwatch.GetTimestamp() - until < 0)
            {
                Drain();
            }
        }

        _connected = true;
        return true;
    }

    /// <inheritdoc cref="EspAt.IsConnected"/>
    public bool IsConnected
    {
        get
        {
            if (_open)
            {
                Drain();
            }

            return _connected;
        }
    }

    /// <inheritdoc cref="EspAt.Address"/>
    public IpAddress Address
    {
        get
        {
            if (_open)
            {
                Drain();
            }

            return _connected ? _address : default;
        }
    }

    /// <inheritdoc cref="EspAt.Reason"/>
    public readonly int Reason => _reason;

    /// <inheritdoc cref="EspAt.Disconnect"/>
    public void Disconnect()
    {
        _connected = false;
        if (!_open)
        {
            return;
        }

        Drain();
        if (!_joined && !_joining)
        {
            return;                                // on no network: nothing to leave
        }

        // a join that ran out of time may hold the modem up to its own limit
        var deadline = Deadline(_joining ? JoinLimit : CommandLimit);
        if (Exchange(Quit, null, null, deadline) == EspAtReply.Ok)
        {
            _joined = _joining = false;
        }
    }

    /// <summary>
    /// Sends <paramref name="command"/> and waits for its OK, ERROR or FAIL until <paramref name="deadline"/> (a
    /// <see cref="Stopwatch"/> timestamp): that reply, or <see cref="EspAtReply.None"/> when the time ran out. A
    /// command the modem dropped as busy is sent again once the one before has ended, or after <see cref="Again"/>.
    /// </summary>
    private EspAtReply Exchange(int command, string? network, string? password, long deadline)
    {
        if (Wire.Shared && command is Quit or Join)
        {
            Exchange(Clear, null, null, deadline);     // what the modem has to say to the program's text comes first
        }

        Drain();
        Send(command, network, password);
        var sent = true;
        var since = 0L;
        while (true)
        {
            var now = Stopwatch.GetTimestamp();
            if (now - deadline >= 0)
            {
                return EspAtReply.None;
            }

            var c = Wire.ReadByte();
            if (c < 0)
            {
                if (!sent && now - since >= Ticks(Again))
                {
                    Send(command, network, password);
                    sent = true;
                }

                continue;
            }

            var reply = Note(_parser.Feed((byte)c));
            if (reply == EspAtReply.Busy)
            {
                sent = false;                      // dropped: the modem is still on the command before
                since = now;
            }
            else if (reply is EspAtReply.Ok or EspAtReply.Error or EspAtReply.Fail)
            {
                if (!sent)
                {
                    Send(command, network, password);  // the command before has ended: ours now
                    sent = true;
                }
                else if (command != Clear || reply != EspAtReply.Error)
                {
                    return reply;
                }                                  // else to the text before it: its own comes next
            }
        }
    }

    /// <summary>Feeds the parser what the modem has sent: lines on its own, or the end of a command before.</summary>
    private void Drain()
    {
        for (var c = Wire.ReadByte(); c >= 0; c = Wire.ReadByte())
        {
            var reply = Note(_parser.Feed((byte)c));
            if (_joining && reply is EspAtReply.Ok or EspAtReply.Error or EspAtReply.Fail)
            {
                _joining = false;                  // the join that ran out of time has ended
                _joined |= reply == EspAtReply.Ok;
            }
        }
    }

    /// <summary>Takes what a reply says of the modem's network and address; the reply as it was.</summary>
    private EspAtReply Note(EspAtReply reply)
    {
        switch (reply)
        {
            case EspAtReply.Connected:
            case EspAtReply.GotIp:
                _joined = true;
                break;
            case EspAtReply.Disconnected:
                _joined = false;
                _connected = false;
                break;
            case EspAtReply.JoinFailed:
                _reason = _parser.Reason;
                break;
            case EspAtReply.Address:
                _address = _parser.Address;
                break;
        }

        return reply;
    }

    /// <summary>Sends <paramref name="command"/>'s line, CR LF at its end.</summary>
    private void Send(int command, string? network, string? password)
    {
        switch (command)
        {
            case At:
                Write("AT\r\n"u8);
                break;
            case Clear:
                Write("\r\nAT\r\n"u8);
                break;
            case EchoOff:
                Write("ATE0\r\n"u8);
                break;
            case Station:
                Write("AT+CWMODE=1\r\n"u8);
                break;
            case Quit:
                Write("AT+CWQAP\r\n"u8);
                break;
            case Ask:
                Write("AT+CIFSR\r\n"u8);
                break;
            default:
                Write("AT+CWJAP=\""u8);
                Quoted(network!);
                Write("\",\""u8);
                Quoted(password!);
                Write("\"\r\n"u8);
                break;
        }
    }

    /// <summary>Sends <paramref name="bytes"/>.</summary>
    private void Write(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            Wire.WriteByte(bytes[i]);
        }
    }

    /// <summary>
    /// Sends <paramref name="text"/> in UTF-8, a backslash before each <c>"</c>, <c>,</c> and <c>\</c>; a lone
    /// surrogate as U+FFFD, as .NET's encoder sends it.
    /// </summary>
    private void Quoted(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c is '"' or ',' or '\\')
            {
                Wire.WriteByte((byte)'\\');
                Wire.WriteByte((byte)c);
                continue;
            }

            if (c < 0x80)
            {
                Wire.WriteByte((byte)c);
                continue;
            }

            if (c < 0x800)
            {
                Wire.WriteByte((byte)(0xC0 | c >> 6));
                Wire.WriteByte((byte)(0x80 | (c & 0x3F)));
                continue;
            }

            if (c is >= 0xD800 and <= 0xDBFF && i + 1 < text.Length && text[i + 1] is >= (char)0xDC00 and <= (char)0xDFFF)
            {
                var point = 0x10000 + ((c - 0xD800) << 10) + (text[++i] - 0xDC00);
                Wire.WriteByte((byte)(0xF0 | point >> 18));
                Wire.WriteByte((byte)(0x80 | (point >> 12 & 0x3F)));
                Wire.WriteByte((byte)(0x80 | (point >> 6 & 0x3F)));
                Wire.WriteByte((byte)(0x80 | (point & 0x3F)));
                continue;
            }

            if (c is >= 0xD800 and <= 0xDFFF)
            {
                c = 0xFFFD;
            }

            Wire.WriteByte((byte)(0xE0 | c >> 12));
            Wire.WriteByte((byte)(0x80 | (c >> 6 & 0x3F)));
            Wire.WriteByte((byte)(0x80 | (c & 0x3F)));
        }
    }

    /// <summary>
    /// The bytes <paramref name="text"/> takes in UTF-8 (a pair of surrogates 4, a lone one 3, as .NET counts them), or
    /// more than any text here may take for one with a control character: a CR LF ends an AT command, so the rest of
    /// the text would be the modem's next command.
    /// </summary>
    private static int Utf8Length(string text)
    {
        var length = 0;
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c < ' ')
            {
                return int.MaxValue;
            }

            if (c < 0x80)
            {
                length++;
            }
            else if (c < 0x800)
            {
                length += 2;
            }
            else if (c is >= 0xD800 and <= 0xDBFF && i + 1 < text.Length && text[i + 1] is >= (char)0xDC00 and <= (char)0xDFFF)
            {
                length += 4;
                i++;
            }
            else
            {
                length += 3;
            }
        }

        return length;
    }

    /// <summary>The <see cref="Stopwatch"/> timestamp <paramref name="milliseconds"/> from now.</summary>
    private static long Deadline(int milliseconds) => Stopwatch.GetTimestamp() + Ticks(milliseconds);

    /// <summary><paramref name="milliseconds"/> in <see cref="Stopwatch"/> ticks (a microsecond each on a chip).</summary>
    private static long Ticks(int milliseconds) => milliseconds * Stopwatch.Frequency / 1000;
}
