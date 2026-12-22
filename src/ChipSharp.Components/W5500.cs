using System.Runtime.CompilerServices;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A WIZnet W5500 Ethernet chip on an SPI bus (the small modules with a network socket: WIZ850io, "W5500 Lite" and others):
/// a wired network for a chip that has none, with TCP connections both ways, UDP and names, in the W5500's own eight
/// sockets. It is an <see cref="INetwork"/>, with the members of <see cref="Net"/>, so <see cref="HttpClient{TNet}"/>,
/// <see cref="MqttClient{TNet}"/> and <see cref="Sntp"/> run over it. <see cref="Spi.Open"/> the bus (mode 0, up to
/// 33 MHz), <see cref="Open"/> the chip with a hardware address of your own, and get it an address:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 10_000_000, mode: 0);
/// var net = new W5500();
/// if (net.Open(bus: 0, cs: 17, mac: [2, 0, 0, 10, 20, 30]) &amp;&amp; net.RequestAddress())   // from the router
/// {
///     Console.WriteLine(net.Address);               // 192.168.1.42
///     var listener = net.Listen(80);
///     while (net.KeepAddress())                     // often: it renews the address
///     {
///         var client = net.Accept(listener);
///         if (client &lt; 0) continue;
///         net.Write(client, "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello"u8);
///         net.Close(client);
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>The hardware address</b> (MAC): the W5500 comes with none, so the program gives its six bytes. Every device of a
/// network needs one of its own: with two the same, the switch sends each one's data now here, now there, the router gives
/// both the same address, and neither works for long. A first byte of 2 marks an address as given out by whoever runs the
/// network, not by a maker (the "locally administered" bit; a first byte of 6, 10 or 14 has it too): choose the other
/// five at random, once for each device. An odd first byte is a group of devices, which no device can be: <see cref="Open"/>
/// refuses it.
/// </para>
/// <para>
/// <b>The address</b>: <see cref="RequestAddress"/> asks the network's router for one (DHCP), which lends it for a time, and
/// <see cref="KeepAddress"/>, called often, has it renewed; <see cref="UseAddress"/> gives the chip one that you chose. With
/// the address the router names the server that <see cref="Resolve"/> asks for names (DNS).
/// </para>
/// <para>
/// <b>What goes wrong, and how the program sees it.</b> No chip, or a wrong wire: <see cref="Open"/> is false, with
/// <see cref="NetError.NoNetwork"/>. A cable out: <see cref="IsLinked"/> is false, and <see cref="Connect(IpAddress, int, int)"/>,
/// <see cref="Send"/> and <see cref="Resolve"/> say <see cref="NetError.NoNetwork"/> at once; an open connection does not
/// notice until something is sent on it, and ends (<see cref="NetError.Closed"/>) when half a minute of repeating it brought no
/// answer. A chip that restarted (its supply dipped, its reset pin went low) has forgotten all: <see cref="IsOpen"/> and
/// <see cref="KeepAddress"/> are false, connections have ended; <see cref="Open"/> it again. An address that could not be
/// renewed in time: <see cref="KeepAddress"/> is false, every connection and UDP socket has ended, a listener stays, and
/// KeepAddress goes on asking for another.
/// </para>
/// <para>
/// <b>Where the state is</b>: in the chip (its registers and its 16 KB of memory each way, 2 KB a socket) and in one static
/// field of about 70 bytes, which this struct, with no fields, only reaches. So it may be copied and kept by value, as the
/// clients keep it, and <c>new W5500()</c> anywhere is the same chip: the one that <see cref="Open"/> was called for last. A
/// second chip on the board is a <see cref="W5500Core{TDevice}"/>, which keeps its state itself.
/// </para>
/// <para>
/// <b>Sockets</b>: eight in all, numbered 0 to 7, each in memory of the chip's, so a page of any size passes through a
/// program with a few bytes to spare. A listener takes one. When a connection comes the W5500 makes the listening socket
/// the connection itself, so <see cref="Accept"/> gives the connection a new number and has another of the chip's sockets
/// listen in its place: the listener's number stays good. Between a connection's arrival and the Accept that takes it
/// nothing listens, and another caller is turned away: call Accept often. A look-up needs a socket for its time, and so
/// does the renewal of the address: leave one free.
/// </para>
/// <para>
/// Where it differs from <see cref="Net"/>: nothing stops the program. A socket that is not open or of the wrong kind is
/// <see cref="NetError.Closed"/>; a port, a timeout, a length or a host that is none is <see cref="NetError.Failed"/>. The
/// chip does not say why a connection failed when nothing answered, so a host that is not there is a
/// <see cref="NetError.Timeout"/>, after 2 seconds in the own network. An empty datagram cannot be sent.
/// <see cref="Send"/> waits until the chip has found the other end's hardware address, 2 seconds at most, and says
/// <see cref="NetError.Unreachable"/> when none answered.
/// </para>
/// <para>
/// <b>What it does not protect against.</b> Nothing here is encrypted. Identifiers and ports are drawn so that the ones
/// before do not tell the next, and an answer counts only from the server asked, on the port asked, with the question
/// repeated: that keeps out someone elsewhere who must guess them. It does not keep out anyone who can see the traffic: on
/// the same network, and at every router on the way, one can answer first and send this program to another address, and
/// any device of the network can play the router and hand out addresses. No name server's word is proof of who is at the
/// other end. And the drawing is only as good as the chance that went in: at power-up that is little, so give
/// <see cref="Stir"/> some if your chip has any.
/// </para>
/// <para>
/// The facts: WIZnet's "W5500 Datasheet" 1.1.0 and its application notes on TCP and UDP
/// (https://docs.wiznet.io/Product/Chip/Ethernet/W5500); DHCP from RFC 2131 and 2132, DNS from RFC 1035 and 5452. WIZnet's page
/// lists no errata for the W5500. Every wait ends. No heap. Each member talks to the chip, so an interrupt handler calls
/// none, and no handler may use the same SPI bus while Main does.
/// </para>
/// <para>
/// How far it is proven: on .NET and on the simulated Pico and Uno, against models of the chip written from the same
/// datasheet as this driver, one of them with the PC's own sockets behind it (tools/rp2040-sim/devices/w5500.mjs). Such a model
/// shows that the driver does what the datasheet was taken to say, not that the chip does. It has not been tried with a
/// real module.
/// </para>
/// </remarks>
public readonly struct W5500 : INetwork
{
    private static W5500Core<SpiDevice> _chip;

    /// <summary>
    /// Starts the chip on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/> and its reset pin on <paramref name="reset"/> (-1 when it is not wired), with the hardware
    /// address <paramref name="mac"/>: six bytes, the first of them even; [2, and five of your own] unless you have one.
    /// Everything before it is forgotten: the address, the sockets. True when a W5500 answered; false when none did
    /// (<see cref="NetError.NoNetwork"/>) or for a hardware address that is none (<see cref="NetError.Failed"/>).
    /// </summary>
    public bool Open(int bus, int cs, ReadOnlySpan<byte> mac, int reset = -1)
    {
        _chip.Use(new SpiDevice(bus, cs, reset));
        return _chip.Open(mac);
    }

    /// <summary>True while the chip answers and has the hardware address it was given: false before <see cref="Open"/>, and once it restarted or its wires came off.</summary>
    public bool IsOpen => _chip.IsOpen;

    /// <summary>True while the cable is in and the other end of it is on; the two need a second or three after <see cref="Open"/> to agree.</summary>
    public bool IsLinked => _chip.IsLinked;

    /// <summary>
    /// Asks the network for an address (DHCP), waiting at most <paramref name="timeoutMilliseconds"/> (30 seconds unless the
    /// call says) for the cable, the server and a check that nobody else has it. True once the chip has one. False when it has
    /// none yet: <see cref="Error"/> is <see cref="NetError.NoNetwork"/> with no chip or no cable, else
    /// <see cref="NetError.Timeout"/>; <see cref="KeepAddress"/> then goes on asking. An address the chip had is given
    /// up first, and every socket ends.
    /// </summary>
    public bool RequestAddress(int timeoutMilliseconds = 30_000) => _chip.RequestAddress(timeoutMilliseconds);

    /// <summary>
    /// Keeps the address of <see cref="RequestAddress"/>: call it often, once a second at least while the program has nothing
    /// better to do and once a day at the very least. True while the chip has an address that is good. When half of its time is over it asks the
    /// server for more, and does not wait for the answer, which a later call takes: a call is short, or 2 seconds when the
    /// server has gone. False when there is no address now, and then it goes on asking for one: true again once it has it.
    /// With an address of <see cref="UseAddress"/> it only looks whether the chip still has it. It leaves
    /// <see cref="Error"/> alone.
    /// </summary>
    public bool KeepAddress() => _chip.KeepAddress();

    /// <summary>
    /// Gives the chip a fixed address, one that the router does not give out to others: with the network's
    /// <paramref name="subnetMask"/> (255.255.255.0 at most homes), its <paramref name="gateway"/> (the router, for everything
    /// outside the network) and its <paramref name="nameServer"/> (often the router too; <see cref="IpAddress.None"/> when no
    /// name is ever looked up). Every socket ends. True when the chip has it; false before <see cref="Open"/> or for no address.
    /// </summary>
    public bool UseAddress(IpAddress address, IpAddress subnetMask, IpAddress gateway, IpAddress nameServer = default) =>
        _chip.UseAddress(address, subnetMask, gateway, nameServer);

    /// <summary>The chip's address, e.g. 192.168.1.42; <see cref="IpAddress.None"/> while it has none.</summary>
    public IpAddress Address => _chip.Address;

    /// <summary>The network's mask, e.g. 255.255.255.0.</summary>
    public IpAddress SubnetMask => _chip.SubnetMask;

    /// <summary>The router's address, e.g. 192.168.1.1; <see cref="IpAddress.None"/> when the network named none.</summary>
    public IpAddress Gateway => _chip.Gateway;

    /// <summary>The server that <see cref="Resolve"/> asks; <see cref="IpAddress.None"/> when there is none.</summary>
    public IpAddress NameServer => _chip.NameServer;

    /// <summary>
    /// Mixes <paramref name="value"/> into what identifiers and ports are drawn from: a number that others cannot know, from a
    /// random number source of the chip, the last bits of an analog pin that hangs in the air, or one kept from the last
    /// run. After <see cref="Open"/>, before <see cref="RequestAddress"/>; several calls add up.
    /// </summary>
    public void Stir(int value) => _chip.Stir(value);

    /// <summary>
    /// The first IPv4 address of <paramref name="host"/>, as <see cref="Net.Resolve"/>: a dotted address is read as it is, a
    /// name asked of <see cref="NameServer"/>, again every 2 seconds, for at most <paramref name="timeoutMilliseconds"/>.
    /// <see cref="IpAddress.None"/> when it has none: <see cref="Error"/> is <see cref="NetError.NotFound"/>,
    /// <see cref="NetError.Timeout"/>, <see cref="NetError.NoNetwork"/>, <see cref="NetError.NoSocket"/>,
    /// <see cref="NetError.NotSupported"/> without a name server, or <see cref="NetError.Failed"/> when the server could not
    /// say or the host cannot be asked for (letters, digits, <c>-</c>, <c>_</c> and dots, 63 characters at most between two).
    /// Nothing is kept: each call asks again.
    /// </summary>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => _chip.Resolve(host, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000) => _chip.Connect(host, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) =>
        _chip.Connect(address, port, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Listen(int port) => _chip.Listen(port);

    /// <inheritdoc/>
    public int Accept(int listener, int timeoutMilliseconds = 0) => _chip.Accept(listener, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        _chip.Write(socket, data, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) => _chip.Read(socket, buffer, timeoutMilliseconds);

    /// <inheritdoc/>
    public int Available(int socket) => _chip.Available(socket);

    /// <inheritdoc/>
    public bool IsConnected(int socket) => _chip.IsConnected(socket);

    /// <inheritdoc/>
    public IpEndPoint Remote(int socket) => _chip.Remote(socket);

    /// <inheritdoc/>
    public int OpenUdp(int localPort = 0) => _chip.OpenUdp(localPort);

    /// <inheritdoc/>
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => _chip.Send(socket, to, datagram);

    /// <inheritdoc/>
    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        _chip.Receive(socket, buffer, out from, timeoutMilliseconds);

    /// <inheritdoc/>
    public void Close(int socket) => _chip.Close(socket);

    /// <inheritdoc/>
    public NetError Error => _chip.Error;

    /// <summary>8: the chip's sockets.</summary>
    public int MaxSockets => _chip.MaxSockets;
}

/// <summary>
/// <see cref="W5500"/> over any <see cref="ISpiDevice"/>, its state in the struct: for a second chip on a board
/// (<c>new W5500Core&lt;SpiDevice&gt;(new SpiDevice(bus, cs, reset))</c>), and for a test on .NET, which gives it a fake chip.
/// Its members do what <see cref="W5500"/>'s say.
/// </summary>
/// <remarks>
/// It keeps which of the chip's sockets are in use, so there must be one of it for a chip: code of the program's own takes
/// it by <c>ref</c>, never as a copy. An HTTP or MQTT client keeps a copy, so once a client has it, with its address got, only
/// that client may use that chip. Two chips are two of these, or <see cref="W5500"/> and one of these; they share nothing
/// but the SPI bus.
/// </remarks>
public partial struct W5500Core<TDevice> : INetwork where TDevice : struct, ISpiDevice
{
    private const byte Count = 8;
    private const int Nap = 100;                  // microseconds between two looks at the chip
    private const int LongestDatagram = 1472;     // an Ethernet frame's 1500 bytes less IPv4's 20 and UDP's 8
    private const byte DatagramHeader = 8;        // the sender's address, its port and the length, before each datagram in the chip
    private const int SendLimit = 3_000;          // the chip looks for a hardware address for 1.8 s (RTR, RCR: 4.1)
    private const int LastWords = 1_000;          // how long Close waits for what was taken to go out

    // what a number of the program's is: the block of the chip's socket behind it (its top five bits), and one of these
    private const byte Kinds = 0x03;
    private const byte Connection = 0x01;
    private const byte Listener = 0x02;
    private const byte Datagrams = 0x03;
    private const byte Sending = 0x04;            // a connection whose last SEND has not ended

    private W5500Bus<TDevice> _chip;
    private DhcpLease _lease;
    private IpAddress _nameServer;
    private Numbers _sockets;                     // every number has a socket of the chip's, a free one too: no two the same
    private NetError _error;
    private NetSecret _secret;

    [InlineArray(Count)]
    private struct Numbers
    {
        private byte _first;
    }

    /// <summary>The chip behind <paramref name="device"/>: nothing is sent until <see cref="Open"/>.</summary>
    public W5500Core(TDevice device) => _chip = new W5500Bus<TDevice>(device);

    /// <summary>Another device, for the static chip of <see cref="W5500"/>.</summary>
    internal void Use(TDevice device) => _chip.Device = device;

    /// <inheritdoc cref="W5500.Open"/>
    public bool Open(ReadOnlySpan<byte> mac)
    {
        _lease = default;
        _nameServer = IpAddress.None;
        for (byte i = 0; i < Count; i++)
        {
            _sockets[i] = W5500Bus<TDevice>.Block(i);
        }

        // the reset pin, when it is wired: low for 500 us at least, and 1 ms until the clock is steady (5.5.1)
        _chip.Device.Enable(false);
        _chip.Device.Wait(1_000);
        _chip.Device.Enable(true);
        _chip.Device.Wait(2_000);

        // and the reset by register, which clears its own bit once it is done (4.1, MR). The two registers read differently
        // on a chip that is there, and the same on a line that floats
        _chip.Write(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Mode, W5500Bus<TDevice>.ResetBit);
        if (!_chip.Becomes(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Mode, 0)
            || _chip.Read(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Version) != 4)
        {
            return Fail(NetError.NoNetwork);
        }

        _secret.Stir();
        if (mac.Length == 6)
        {
            _chip.WriteHardwareAddress(mac);
            _secret.Stir(MacEnd);
            if (IsOpen && (_chip.Read(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.HardwareAddress) & 1) == 0)
            {
                return Done();
            }

            _chip.Write(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Mode, W5500Bus<TDevice>.ResetBit);      // forgets it
        }

        return Fail(NetError.Failed);
    }

    /// <inheritdoc cref="W5500.IsOpen"/>
    public bool IsOpen
    {
        get
        {
            // a chip that restarted has no hardware address
            return _chip.Read(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Version) == 4 && (MacStart | MacEnd) != 0;
        }
    }

    /// <inheritdoc cref="W5500.IsLinked"/>
    public bool IsLinked =>
        IsOpen && (_chip.Read(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.Phy) & W5500Bus<TDevice>.LinkBit) != 0;

    /// <inheritdoc cref="W5500.Stir"/>
    public void Stir(int value) => _secret.Stir((uint)value);

    /// <inheritdoc cref="W5500.Connect(string, int, int)"/>
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000)
    {
        var start = Environment.TickCount;
        var address = Resolve(host, timeoutMilliseconds);
        if (_error != NetError.None)
        {
            return -1;
        }

        var left = NetText.Left(start, timeoutMilliseconds);
        return left == 0 ? None(NetError.Timeout) : Connect(address, port, left);
    }

    /// <inheritdoc cref="W5500.Connect(IpAddress, int, int)"/>
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000)
    {
        if (!IsPort(port) || timeoutMilliseconds <= 0 || address == IpAddress.None)
        {
            return None(NetError.Failed);
        }

        if (!IsReady())
        {
            return None(NetError.NoNetwork);
        }

        var start = Environment.TickCount;
        var socket = Take(Connection, NewPort());
        if (socket < 0)
        {
            return -1;
        }

        var block = Block(socket);
        _chip.Name(block, new IpEndPoint(address, port));
        _chip.Command(block, W5500Bus<TDevice>.CommandConnect);
        while (true)
        {
            var status = _chip.Status(block);
            if (IsOpenConnection(status))
            {
                _secret.Stir();
                _error = NetError.None;
                return socket;
            }

            if (status is not (W5500Bus<TDevice>.StateInit or W5500Bus<TDevice>.StateSynSent))
            {
                // closed: nobody answered in the chip's own time, or the other end said no (4.2, CONNECT)
                _error = (_chip.Read(block, W5500Bus<TDevice>.SocketInterrupt) & W5500Bus<TDevice>.TimedOut) != 0
                    ? NetError.Timeout : NetError.Refused;
                break;
            }

            if (IsOver(start, timeoutMilliseconds))
            {
                break;
            }
        }

        Close(socket);
        return -1;
    }

    /// <inheritdoc cref="W5500.Listen"/>
    public int Listen(int port)
    {
        if (!IsPort(port))
        {
            return None(NetError.Failed);
        }

        if (IsUsed(Listener, (ushort)port))
        {
            return None(NetError.InUse);
        }

        var socket = Take(Listener, (ushort)port);
        if (socket >= 0)
        {
            _chip.Command(Block(socket), W5500Bus<TDevice>.CommandListen);
        }

        return socket;
    }

    /// <inheritdoc cref="W5500.Accept"/>
    public int Accept(int listener, int timeoutMilliseconds = 0)
    {
        var start = Environment.TickCount;
        while (IsKind(listener, Listener))
        {
            var block = Block(listener);
            var status = _chip.Status(block);
            if (status is not (W5500Bus<TDevice>.StateListen or W5500Bus<TDevice>.StateSynReceived))
            {
                var port = _chip.Read16(block, W5500Bus<TDevice>.SourcePort);
                if (port == 0)
                {
                    break;                        // the chip has restarted
                }

                var socket = -1;
                if (IsOpenConnection(status))
                {
                    socket = FreeNumber();
                    if (socket < 0)
                    {
                        return None(NetError.NoSocket);                 // it waits in the chip until a number is free
                    }

                    // the chip's socket is the connection now: it goes to the new number, and the new number's listens
                    var other = Block(socket);
                    _sockets[socket] = (byte)(block | Connection);
                    _sockets[listener] = (byte)(other | Listener);
                    block = other;
                    _secret.Stir();
                }

                // (or who called has gone before this, or never finished)
                _chip.Open(block, W5500Bus<TDevice>.ModeTcp, port);
                _chip.Command(block, W5500Bus<TDevice>.CommandListen);
                if (socket >= 0)
                {
                    _error = NetError.None;
                    return socket;
                }
            }

            if (IsOver(start, timeoutMilliseconds))
            {
                return -1;
            }
        }

        return None(NetError.Closed);
    }

    /// <inheritdoc cref="W5500.Write"/>
    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000)
    {
        var start = Environment.TickCount;
        var taken = 0;
        _error = NetError.Closed;
        while (IsKind(socket, Connection))
        {
            var block = Block(socket);
            if (taken == data.Length)
            {
                _error = NetError.None;
                break;
            }

            if (!IsOpenConnection(_chip.Status(block)))
            {
                break;
            }

            var room = HasSent(ref _sockets[socket]) ? _chip.Size(block, W5500Bus<TDevice>.SendRoom) : 0;
            if (room > 0)
            {
                // into the chip's memory after what is there, then the pointer, then SEND (4.2, Sn_TX_WR)
                var count = Math.Min(room, data.Length - taken);
                var pointer = _chip.Read16(block, W5500Bus<TDevice>.SendWrite);
                _chip.WriteSend(block, pointer, data.Slice(taken, count));
                _chip.Write16(block, W5500Bus<TDevice>.SendWrite, (ushort)(pointer + count));
                StartSending(ref _sockets[socket]);
                taken += count;
            }
            else if (IsOver(start, timeoutMilliseconds))
            {
                break;
            }
        }

        return taken;
    }

    /// <inheritdoc cref="W5500.Read"/>
    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0)
    {
        var start = Environment.TickCount;
        while (IsKind(socket, Connection))
        {
            // the state first: what came before the other end closed is there when the state says so
            var block = Block(socket);
            var status = _chip.Status(block);
            var size = _chip.Size(block, W5500Bus<TDevice>.Received);
            if (size > 0 || (status == W5500Bus<TDevice>.StateEstablished && buffer.Length == 0))
            {
                var count = Math.Min(size, buffer.Length);
                if (count > 0)
                {
                    var pointer = _chip.Read16(block, W5500Bus<TDevice>.ReceiveRead);
                    _chip.ReadReceived(block, pointer, buffer.Slice(0, count));
                    Drop(block, (ushort)(pointer + count));
                }

                _error = NetError.None;
                return count;
            }

            if (status != W5500Bus<TDevice>.StateEstablished)
            {
                break;
            }

            if (IsOver(start, timeoutMilliseconds))
            {
                return 0;
            }
        }

        return None(NetError.Closed);
    }

    /// <inheritdoc cref="W5500.Available"/>
    public int Available(int socket)
    {
        var kind = Kind(socket);
        if ((kind & Connection) == 0)             // (Datagrams has that bit too)
        {
            return 0;
        }

        var block = Block(socket);
        int size = _chip.Size(block, W5500Bus<TDevice>.Received);
        if (kind == Connection)
        {
            return size;
        }

        // the datagrams' bytes, without the eight in front of each
        var total = 0;
        var at = _chip.Read16(block, W5500Bus<TDevice>.ReceiveRead);
        while (size >= DatagramHeader)
        {
            var length = (int)_chip.ReadReceived(block, (ushort)(at + 6), 2);
            size -= DatagramHeader + length;
            if (size < 0)
            {
                break;                                                  // the rest of it is still coming
            }

            at += (ushort)(DatagramHeader + length);
            total += length;
        }

        return total;
    }

    /// <inheritdoc cref="W5500.IsConnected"/>
    public bool IsConnected(int socket) => IsKind(socket, Connection)
        && (_chip.Status(Block(socket)) == W5500Bus<TDevice>.StateEstablished
            || _chip.Size(Block(socket), W5500Bus<TDevice>.Received) > 0);

    /// <inheritdoc cref="W5500.Remote"/>
    public IpEndPoint Remote(int socket) => (Kind(socket) & Connection) != 0 ? _chip.Peer(Block(socket)) : default;

    /// <inheritdoc cref="W5500.OpenUdp"/>
    public int OpenUdp(int localPort = 0)
    {
        if ((uint)localPort > 65535)
        {
            return None(NetError.Failed);
        }

        return localPort == 0 ? Take(Datagrams, NewPort())
            : IsUsed(Datagrams, (ushort)localPort) ? None(NetError.InUse) : Take(Datagrams, (ushort)localPort);
    }

    /// <inheritdoc cref="W5500.Send"/>
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram)
    {
        if (!IsKind(socket, Datagrams) || _chip.Status(Block(socket)) != W5500Bus<TDevice>.StateUdp)
        {
            return Fail(NetError.Closed);
        }

        if (datagram.Length is 0 or > LongestDatagram || to.Port == 0 || to.Address == IpAddress.None)
        {
            return Fail(NetError.Failed);
        }

        if (!IsReady())
        {
            return Fail(NetError.NoNetwork);
        }

        var block = Block(socket);
        _chip.WriteSend(block, _chip.Read16(block, W5500Bus<TDevice>.SendWrite), datagram);
        return Transmit(block, to, (ushort)datagram.Length, SendLimit);
    }

    /// <inheritdoc cref="W5500.Receive"/>
    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0)
    {
        from = default;
        var start = Environment.TickCount;
        while (IsKind(socket, Datagrams) && _chip.Status(Block(socket)) == W5500Bus<TDevice>.StateUdp)
        {
            var block = Block(socket);
            if (Look(block, out var datagram))
            {
                from = datagram.From;
                var count = Math.Min(datagram.Length, buffer.Length);
                _chip.ReadReceived(block, datagram.Data, buffer.Slice(0, count));
                Drop(block, (ushort)(datagram.Data + datagram.Length));
                _chip.Name(block, from);
                _error = NetError.None;
                return count;
            }

            if (IsOver(start, timeoutMilliseconds))
            {
                return 0;
            }
        }

        _error = NetError.Closed;                 // no such socket, or it ended: its address was lost, or the chip restarted
        return 0;
    }

    /// <inheritdoc cref="W5500.Close"/>
    public void Close(int socket)
    {
        var kind = Kind(socket);
        if (kind == 0)
        {
            return;
        }

        var block = Block(socket);
        var command = W5500Bus<TDevice>.CommandClose;
        if (kind == Connection && IsOpenConnection(_chip.Status(block)))
        {
            // what was taken goes out first, then a FIN, which the chip sees through by itself: the number is free now, and
            // the chip's socket once the other end has answered, or when it is needed (FreeNumber)
            var error = _error;
            var start = Environment.TickCount;
            while (!HasSent(ref _sockets[socket]) && IsOpenConnection(_chip.Status(block)) && !IsOver(start, LastWords))
            {
            }

            _error = error;
            command = W5500Bus<TDevice>.CommandDisconnect;
        }

        _chip.Command(block, command);
        _sockets[socket] = block;
    }

    /// <inheritdoc cref="W5500.Error"/>
    public readonly NetError Error => _error;

    /// <inheritdoc cref="W5500.MaxSockets"/>
    public readonly int MaxSockets => Count;

    // ---- numbers and the chip's sockets ---------------------------------------------------------------------------------

    private bool Fail(NetError error)
    {
        _error = error;
        return false;
    }

    private bool Done()
    {
        _error = NetError.None;
        return true;
    }

    /// <summary>-1, and why.</summary>
    private int None(NetError error)
    {
        _error = error;
        return -1;
    }

    /// <summary>Whether a wait's time is over (its error is then a timeout, or a failure when it was no time); if not, a pause.</summary>
    private bool IsOver(int start, int timeout)
    {
        if (NetText.Left(start, timeout) != 0)
        {
            _chip.Device.Wait(Nap);
            return false;
        }

        _error = timeout < 0 ? NetError.Failed : NetError.Timeout;
        return true;
    }

    private static bool IsPort(int port) => port is >= 1 and <= 65535;

    private static bool IsOpenConnection(byte status) =>
        status is W5500Bus<TDevice>.StateEstablished or W5500Bus<TDevice>.StateCloseWait;

    /// <summary>
    /// What <paramref name="socket"/> is to the program; 0 when it is free or no number, or the one the driver itself has
    /// for the address (a program may close a number twice, and the driver may have it by then).
    /// </summary>
    private readonly byte Kind(int socket) =>
        (uint)socket < Count && socket != _lease.Socket - 1 ? (byte)(_sockets[socket] & Kinds) : (byte)0;

    private readonly bool IsKind(int socket, byte kind) => Kind(socket) == kind;

    /// <summary>The block of the chip's socket behind a number.</summary>
    private readonly byte Block(int socket) => (byte)(_sockets[socket] & W5500Bus<TDevice>.ToSockets);

    /// <summary>Whether the chip answers, has an address, and has a network on its cable.</summary>
    private bool IsReady() => _chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SourceAddress) != 0 && IsLinked;

    /// <summary>
    /// A free number whose socket the chip is done with. When every free one is still saying good-bye to the other end of its
    /// last connection, one of them is cut short. -1 when there is none.
    /// </summary>
    private int FreeNumber()
    {
        var free = -1;
        for (byte i = 0; i < Count; i++)
        {
            if ((_sockets[i] & Kinds) == 0)
            {
                free = i;
                if (_chip.Status(Block(i)) == W5500Bus<TDevice>.StateClosed)
                {
                    break;
                }
            }
        }

        return free;                              // (opening it closes it first)
    }

    /// <summary>Opens a free number's socket on <paramref name="port"/>: the number, or -1 and why.</summary>
    private int Take(byte kind, ushort port)
    {
        if (!IsOpen)
        {
            return None(NetError.NoNetwork);
        }

        var socket = FreeNumber();
        if (socket < 0)
        {
            return None(NetError.NoSocket);
        }

        var block = Block(socket);
        if (!_chip.Open(block, kind == Datagrams ? W5500Bus<TDevice>.ModeUdp : W5500Bus<TDevice>.ModeTcp, port))
        {
            return None(NetError.NoNetwork);
        }

        _sockets[socket] = (byte)(block | kind);
        _error = NetError.None;
        return socket;
    }

    /// <summary>Whether a number of that kind is on <paramref name="port"/>.</summary>
    private bool IsUsed(byte kind, ushort port)
    {
        for (byte i = 0; i < Count; i++)
        {
            if ((_sockets[i] & Kinds) == kind && _chip.Read16(Block(i), W5500Bus<TDevice>.SourcePort) == port)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A port nobody could foresee, 1024 to 65535 (RFC 6056, 3.2), and no number has.</summary>
    private ushort NewPort()
    {
        while (true)
        {
            var port = (ushort)_secret.Next();
            if (port >= 1024 && !IsUsed(Listener, port) && !IsUsed(Datagrams, port) && !IsUsed(Connection, port))
            {
                return port;
            }
        }
    }

    // ---- bytes ----------------------------------------------------------------------------------------------------------

    /// <summary>Gives the chip back its memory up to <paramref name="pointer"/> (4.2, Sn_RX_RD: the pointer, then RECV).</summary>
    private void Drop(byte block, ushort pointer)
    {
        _chip.Write16(block, W5500Bus<TDevice>.ReceiveRead, pointer);
        _chip.Command(block, W5500Bus<TDevice>.CommandReceive);
    }

    /// <summary>SEND, for a connection: what the pointers have between them goes out.</summary>
    private void StartSending(ref byte number)
    {
        var block = (byte)(number & W5500Bus<TDevice>.ToSockets);
        _chip.Write(block, W5500Bus<TDevice>.SocketInterrupt, W5500Bus<TDevice>.SendDone);
        _chip.Command(block, W5500Bus<TDevice>.CommandSend);
        number |= Sending;
    }

    /// <summary>
    /// Whether the connection's last SEND has ended, as it must have before the next (WIZnet's application note on TCP, "Check
    /// send data"). One that sent only a part of what it was given is given the rest again, as the note asks.
    /// </summary>
    private bool HasSent(ref byte number)
    {
        if ((number & Sending) != 0)
        {
            var block = (byte)(number & W5500Bus<TDevice>.ToSockets);
            if ((_chip.Read(block, W5500Bus<TDevice>.SocketInterrupt) & W5500Bus<TDevice>.SendDone) == 0)
            {
                return false;
            }

            if (!IsEmpty(block))
            {
                StartSending(ref number);
                return false;
            }

            number &= unchecked((byte)~Sending);
        }

        return true;
    }

    /// <summary>Whether the chip has sent all that was written.</summary>
    private bool IsEmpty(byte block) => _chip.Read16(block, W5500Bus<TDevice>.SendRead) == _chip.Read16(block, W5500Bus<TDevice>.SendWrite);

    /// <summary>The oldest datagram of a UDP socket; false when none is there.</summary>
    private bool Look(byte block, out Arrival datagram)
    {
        datagram = default;
        for (byte i = 0; ; i++)
        {
            var size = _chip.Size(block, W5500Bus<TDevice>.Received);
            if (size == 0)
            {
                return false;
            }

            var pointer = _chip.Read16(block, W5500Bus<TDevice>.ReceiveRead);
            if (size >= DatagramHeader)
            {
                var portAndLength = _chip.ReadReceived(block, (ushort)(pointer + 4), 4);
                datagram.Length = (ushort)portAndLength;
                datagram.Data = (ushort)(pointer + DatagramHeader);
                if (datagram.Length <= size - DatagramHeader)
                {
                    datagram.From = new IpEndPoint(new IpAddress(_chip.ReadReceived(block, pointer, 4)), (int)(portAndLength >> 16));
                    return true;
                }
            }

            // fewer bytes than the datagram has: the rest may still be coming. If it is not, these bytes are no
            // datagram's, and nothing says where the next one starts: all of them go
            if (i == 20)
            {
                Drop(block, (ushort)(pointer + size));
                return false;
            }

            _chip.Device.Wait(Nap);
        }
    }

    /// <summary>
    /// Sends the <paramref name="count"/> bytes that were written into a UDP socket's memory, and waits until they have gone
    /// or nobody has answered for their address; at most <paramref name="limit"/> milliseconds. The socket's other end stays
    /// what it was (<see cref="Remote"/>).
    /// </summary>
    private bool Transmit(byte block, IpEndPoint to, ushort count, int limit)
    {
        var start = Environment.TickCount;
        var peer = _chip.Peer(block);
        _chip.Name(block, to);
        _chip.Write16(block, W5500Bus<TDevice>.SendWrite, (ushort)(_chip.Read16(block, W5500Bus<TDevice>.SendWrite) + count));
        _chip.Write(block, W5500Bus<TDevice>.SocketInterrupt, W5500Bus<TDevice>.AllInterrupts);
        _chip.Command(block, W5500Bus<TDevice>.CommandSend);
        byte ended;
        do
        {
            ended = (byte)(_chip.Read(block, W5500Bus<TDevice>.SocketInterrupt) & (W5500Bus<TDevice>.SendDone | W5500Bus<TDevice>.TimedOut));
        }
        while (ended == 0 && !IsOver(start, limit));

        if (ended != W5500Bus<TDevice>.SendDone && !IsEmpty(block))
        {
            // what did not go is still in its memory, and would go out in front of the next: the socket starts afresh
            _chip.Open(block, W5500Bus<TDevice>.ModeUdp, _chip.Read16(block, W5500Bus<TDevice>.SourcePort));
        }

        _chip.Name(block, peer);
        return ended == W5500Bus<TDevice>.SendDone ? Done() : Fail(NetError.Unreachable);
    }

    /// <summary>A datagram in the chip's memory: its sender, where its bytes are, and how many.</summary>
    private struct Arrival
    {
        public IpEndPoint From;
        public ushort Data;
        public ushort Length;
    }
}
