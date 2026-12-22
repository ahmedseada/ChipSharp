namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Net"/>: each member checks its arguments as every target does (a host
/// of 1 to 253 bytes of UTF-8, a port of 1 to 65535, or 0 to 65535 for a UDP socket's own, a timeout above 0 for Resolve
/// and Connect and not negative elsewhere, a datagram of at most 1472 bytes) and hands them to the runtime
/// (<see cref="ChipRuntime"/>) on the stack: a host as UTF-8, an address as its uint, so nothing allocates. What only
/// the runtime knows (a socket's number and kind, the stack's errors, the dotted form of an address) it checks itself.
/// The PC has the runtime's side ("net": true in host.json: src/ChipSharp.Runtime.Shared/chipsharp_net.c over
/// src/ChipSharp.Runtime.Windows/chipsharp_net_windows.c), and the ESP32-S3's and ESP32's ESP-IDF builds (the same core
/// over src/ChipSharp.Runtime.EspIdf/espidf_net.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Net))]
internal static class Net
{
    public static IpAddress Resolve(string host, int timeoutMilliseconds)
    {
        Span<byte> name = stackalloc byte[NetArguments.HostBytes];
        var count = NetArguments.Host(host, name);
        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Net.Resolve waits must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }

        return new IpAddress(ChipRuntime.NetResolve(in name[0], count, timeoutMilliseconds));
    }

    public static int Connect(string host, int port, int timeoutMilliseconds)
    {
        Span<byte> name = stackalloc byte[NetArguments.HostBytes];
        var count = NetArguments.Host(host, name);
        NetArguments.Port(port);
        NetArguments.ConnectTimeout(timeoutMilliseconds);

        // the name first, then the connection in what is left of the time (at least a millisecond, so that a time that
        // ran out ends as the connect's Timeout)
        var start = Runtime.ClockTickCount64();
        var address = ChipRuntime.NetResolve(in name[0], count, timeoutMilliseconds);
        if (address == 0)
        {
            return -1;
        }

        var left = timeoutMilliseconds - (Runtime.ClockTickCount64() - start);
        return ChipRuntime.NetConnect(address, port, left < 1 ? 1 : (int)left);
    }

    public static int Connect(IpAddress address, int port, int timeoutMilliseconds)
    {
        NetArguments.Port(port);
        NetArguments.ConnectTimeout(timeoutMilliseconds);
        return ChipRuntime.NetConnect(address.Value, port, timeoutMilliseconds);
    }

    public static int Listen(int port)
    {
        NetArguments.Port(port);
        return ChipRuntime.NetListen(port);
    }

    public static int Accept(int listener, int timeoutMilliseconds)
    {
        NetArguments.Timeout(timeoutMilliseconds);
        return ChipRuntime.NetAccept(listener, timeoutMilliseconds);
    }

    public static int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        NetArguments.Timeout(timeoutMilliseconds);
        if (data.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.NetWrite(socket, in none, 0, timeoutMilliseconds);
        }

        return ChipRuntime.NetWrite(socket, in data[0], data.Length, timeoutMilliseconds);
    }

    public static int Read(int socket, Span<byte> buffer, int timeoutMilliseconds)
    {
        NetArguments.Timeout(timeoutMilliseconds);
        if (buffer.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.NetRead(socket, ref none, 0, timeoutMilliseconds);
        }

        return ChipRuntime.NetRead(socket, ref buffer[0], buffer.Length, timeoutMilliseconds);
    }

    public static int Available(int socket) => ChipRuntime.NetAvailable(socket);

    public static bool IsConnected(int socket) => ChipRuntime.NetConnected(socket);

    public static IpEndPoint Remote(int socket) =>
        new(new IpAddress(ChipRuntime.NetRemoteAddress(socket)), ChipRuntime.NetRemotePort(socket));

    public static int OpenUdp(int localPort)
    {
        if (localPort < 0 || localPort > 65535)
        {
            Runtime.ThrowValue("A UDP socket's own port is 0 to 65535: 0 for any free port.", "localPort", localPort);
        }

        return ChipRuntime.NetOpenUdp(localPort);
    }

    public static bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram)
    {
        if (to.Port == 0)
        {
            Runtime.ThrowValue("A datagram goes to a port of 1 to 65535.", "to", 0);
        }

        if (datagram.Length > NetArguments.DatagramBytes)
        {
            Runtime.Throw("System.ArgumentException", "A UDP datagram has at most 1472 bytes: an Ethernet frame's 1500, " +
                "less 20 for IPv4's header and 8 for UDP's (no fragments).", "datagram");
        }

        if (datagram.IsEmpty)
        {
            byte none = 0;
            return ChipRuntime.NetSend(socket, to.Address.Value, to.Port, in none, 0);
        }

        return ChipRuntime.NetSend(socket, to.Address.Value, to.Port, in datagram[0], datagram.Length);
    }

    public static int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds)
    {
        NetArguments.Timeout(timeoutMilliseconds);
        int count;
        if (buffer.IsEmpty)
        {
            byte none = 0;
            count = ChipRuntime.NetReceive(socket, ref none, 0, timeoutMilliseconds);
        }
        else
        {
            count = ChipRuntime.NetReceive(socket, ref buffer[0], buffer.Length, timeoutMilliseconds);
        }

        // the sender of what came: a datagram of no bytes came too when the call says None
        from = count > 0 || ChipRuntime.NetError() == 0 ? Remote(socket) : default;
        return count;
    }

    public static void Close(int socket) => ChipRuntime.NetClose(socket);

    public static NetError Error => (NetError)ChipRuntime.NetError();

    public static int MaxSockets => ChipRuntime.NetSockets();
}

/// <summary>
/// <see cref="ChipSharp.Hardware.NetError"/>, with its values, the runtime's numbers (src/ChipSharp.Runtime.Shared's
/// chipsharp_hardware.h, "Networking").
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.NetError))]
internal enum NetError : byte
{
    None = 0,
    Timeout = 1,
    NotFound = 2,
    Refused = 3,
    Unreachable = 4,
    Closed = 5,
    NoNetwork = 6,
    NoSocket = 7,
    InUse = 8,
    NotSupported = 9,
    Failed = 10,
}

/// <summary>
/// The arguments of <see cref="Net"/> checked: a null, or a value outside what the network takes, stops the program with
/// an exception's message, as .NET would throw it.
/// </summary>
internal static class NetArguments
{
    /// <summary>The most bytes of UTF-8 a host has: RFC 1035, 2.3.4, a name's 255 octets as sent, 253 written with dots.</summary>
    public const int HostBytes = 253;

    /// <summary>The most bytes a datagram has: an Ethernet frame's 1500, less IPv4's header (20) and UDP's (8).</summary>
    public const int DatagramBytes = 1472;

    /// <summary>
    /// <paramref name="host"/> in UTF-8 into <paramref name="bytes"/> (253 of them): how many it took, 1 to 253. A null,
    /// an empty host or a longer one stops the program with an exception's message.
    /// </summary>
    public static int Host(string host, Span<byte> bytes)
    {
        if (host is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "host");
        }

        var count = Utf8Text.Encode(host, bytes);
        if (count <= 0)
        {
            Runtime.Throw("System.ArgumentException", "A host is a name of 1 to 253 bytes of UTF-8 (RFC 1035: 255 in the " +
                "form a name server is sent) or a dotted address such as \"10.0.2.2\".", "host");
        }

        return count;
    }

    /// <summary>Stops the program for a port outside 1 to 65535.</summary>
    public static void Port(int port)
    {
        if (port < 1 || port > 65535)
        {
            Runtime.ThrowValue("A port is 1 to 65535.", "port", port);
        }
    }

    /// <summary>Stops the program for a time to connect of 0 or less.</summary>
    public static void ConnectTimeout(int timeoutMilliseconds)
    {
        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Net.Connect waits must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }
    }

    /// <summary>Stops the program for a negative time to wait (0 does not wait).</summary>
    public static void Timeout(int timeoutMilliseconds)
    {
        if (timeoutMilliseconds < 0)
        {
            Runtime.ThrowValue("The time a Net call waits cannot be negative: 0 does not wait.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }
    }
}
