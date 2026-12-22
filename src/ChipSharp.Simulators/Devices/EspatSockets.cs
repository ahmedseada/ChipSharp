using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace ChipSharp.Simulators.Devices;

/// <summary>What a message from the PC's sockets to the ESP-AT modem says (espat-sockets.mjs's posts, by their key).</summary>
internal enum EspAtNet
{
    /// <summary>{ listening: port, ok, why }: the server listens on <see cref="EspAtNetMessage.Port"/>, or cannot.</summary>
    Listening,

    /// <summary>{ resolved: name, address }: a name's address, or null.</summary>
    Resolved,

    /// <summary>{ client: conn, address, port }: the server's new client.</summary>
    Client,

    /// <summary>{ sent: conn, ok }: what was sent has gone out, or could not.</summary>
    Sent,

    /// <summary>{ connected: conn } (UDP: and the PC's port).</summary>
    Connected,

    /// <summary>{ failed: conn, why }.</summary>
    Failed,

    /// <summary>{ ended: conn }: the connection is over (the other side ended it, or it broke).</summary>
    Ended,

    /// <summary>{ data, conn } (UDP: and where it came from, address and port).</summary>
    Data,
}

/// <summary>A message from the PC's sockets: what it says, and what goes with it.</summary>
internal sealed record EspAtNetMessage(EspAtNet Kind, int Conn = 0, int Port = 0, bool Ok = false, string? Why = null,
    string? Address = null, byte[]? Data = null);

/// <summary>
/// The PC's side of the simulated ESP-AT modem (EspAtModem): real sockets, TCP and UDP, as
/// tools/rp2040-sim/devices/espat-sockets.mjs has them. There they are in a worker thread of their own, as the simulators'
/// main loops never return to Node.js's while a program runs; here too: what the modem asks for goes to a thread of the
/// sockets' own, which takes it in turn (from the first, as the worker starts with it), and .NET's sockets do the rest on
/// threads of theirs. The modem's calls, from the simulation's thread, never wait: what it asks for, what came of it
/// (<see cref="Receive"/>, receiveMessageOnPort), and a counter that goes up with each message, which <see cref="Wait"/>
/// waits on (Atomics.wait).
/// <para>
/// It connects to 127.0.0.1 alone, and sends datagrams there alone, unless the modem was given the option "any" by the
/// person who runs it. A server listens on 127.0.0.1 whatever the options; a UDP socket is on 127.0.0.1 too, but with
/// "any", when its peer is another address: then it is on every interface, as answers could not come otherwise. A TCP
/// connection reads as Node.js's socket does with espat-sockets.mjs's pause after each 'data': one piece at a time (the
/// next after <see cref="More"/>), reading on meanwhile into a buffer of 64 KB (Node.js's highWaterMark), and the other
/// side's FIN told once nothing read is left in the buffer.
/// </para>
/// <code>
/// Connect(conn, address, port)          then Connected or Failed (why)
/// Udp(conn, port, open)                 a UDP socket on 127.0.0.1:port (from 49152 on any free one when that is taken;
///                                       open: on every interface, so that it reaches others); then Connected, with
///                                       the port, or Failed
/// Send(conn, data, address, port)       then Sent (ok)
/// More(conn)                            the modem has room again: a TCP connection reads on
/// Close(conn)
/// Listen(port)                          then Listening (ok, why)
/// Unlisten()
/// Resolve(name)                         asked only with "any"; then Resolved (the address or null)
/// </code>
/// and what comes by itself: Data, Ended, Client.
/// </summary>
internal sealed class EspatSockets(bool any) : IDisposable
{
    private const string HERE = "127.0.0.1";

    private readonly ConcurrentQueue<EspAtNetMessage> _messages = new();
    private readonly object _signalLock = new();
    private readonly ConcurrentDictionary<int, object> _connections = new(); // a Tcp, or a UDP Socket
    private int _signal;
    private Socket? _server;
    private readonly BlockingCollection<Action> _actions = [];
    private readonly object _datagrams = new(); // a datagram sent is told before one that came meanwhile
    private Thread? _worker;
    private int _clients;
    private bool _disposed;

    /// <summary>The counter the two sides share: one up for each message (Atomics.load).</summary>
    public int Signal
    {
        get
        {
            lock (_signalLock)
            {
                return _signal;
            }
        }
    }

    /// <summary>The next message that came, or null (receiveMessageOnPort).</summary>
    public EspAtNetMessage? Receive() => _messages.TryDequeue(out var message) ? message : null;

    /// <summary>
    /// Waits <paramref name="milliseconds"/> at most, less when a message comes, and not at all when one has come since the
    /// counter was <paramref name="seen"/> (Atomics.wait(signal, 0, seen, milliseconds)).
    /// </summary>
    public void Wait(int seen, double milliseconds)
    {
        lock (_signalLock)
        {
            if (_signal == seen)
            {
                Monitor.Wait(_signalLock, TimeSpan.FromMilliseconds(milliseconds));
            }
        }
    }

    public void Connect(int conn, string address, int port) => Do(() => ConnectNow(conn, address, port));

    public void Udp(int conn, int port, bool open) => Do(() => UdpNow(conn, port, open));

    public void Send(int conn, byte[] data, string? address, int port) => Do(() => SendNow(conn, data, address, port));

    public void More(int conn) => Do(() => MoreNow(conn));

    public void Close(int conn) => Do(() => CloseNow(conn));

    public void Listen(int port) => Do(() => ListenNow(port));

    public void Unlisten() => Do(UnlistenNow);

    public void Resolve(string name) => Do(() => ResolveNow(name));

    /// <summary>
    /// The run is over: every socket closes, as they do when Node.js's process ends (after what was asked before, which the
    /// thread finishes first: a second at most).
    /// </summary>
    public void Dispose()
    {
        if (_worker is null || _actions.IsAddingCompleted)
        {
            return;
        }

        _actions.Add(DisposeNow);
        _actions.CompleteAdding();
        _worker.Join(TimeSpan.FromSeconds(1));
    }

    private void ConnectNow(int conn, string address, int port)
    {
        if (!Allowed(address))
        {
            Post(new EspAtNetMessage(EspAtNet.Failed, conn, Why: "only 127.0.0.1 without the option any"));
            return;
        }

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _ = Task.Run(async () =>
        {
            try
            {
                await socket.ConnectAsync(await AddressOf(address).ConfigureAwait(false), port).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or ArgumentException)
            {
                socket.Dispose();
                Post(new EspAtNetMessage(EspAtNet.Failed, conn, Why: e is SocketException failure ? Code(failure) : e.Message));
                return;
            }

            Attach(conn, socket, () => Post(new EspAtNetMessage(EspAtNet.Connected, conn)));
        });
    }

    private void UdpNow(int conn, int port, bool open)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.Bind(new IPEndPoint(any && open ? IPAddress.Any : IPAddress.Loopback, port));
        }
        catch (Exception e) when (e is SocketException or ArgumentOutOfRangeException)
        {
            socket.Dispose();
            if (port >= 49152 && port <= IPEndPoint.MaxPort)
            {
                UdpNow(conn, 0, open); // a program that asked for any port may have got one of the PC's
            }
            else
            {
                Post(new EspAtNetMessage(EspAtNet.Failed, conn, Why: e is SocketException failure ? Code(failure) : "ERR_SOCKET_BAD_PORT"));
            }

            return;
        }

        _connections[conn] = socket;
        Post(new EspAtNetMessage(EspAtNet.Connected, conn, Port: ((IPEndPoint)socket.LocalEndPoint!).Port));
        _ = Task.Run(async () =>
        {
            var buffer = new byte[65536];
            while (true)
            {
                try
                {
                    var received = await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0)).ConfigureAwait(false);
                    var from = (IPEndPoint)received.RemoteEndPoint;
                    lock (_datagrams)
                    {
                        Post(new EspAtNetMessage(EspAtNet.Data, conn, from.Port, Address: from.Address.ToString(),
                            Data: buffer[..received.ReceivedBytes]));
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException) when (_connections.ContainsKey(conn))
                {
                    // a datagram to a closed port, say: UDP has no more to tell
                }
                catch (SocketException)
                {
                    return;
                }
            }
        });
    }

    private void SendNow(int conn, byte[] data, string? address, int port)
    {
        var socket = _connections.GetValueOrDefault(conn);
        if (socket is null || (address is not null && !Allowed(address)))
        {
            Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: false));
        }
        else if (address is not null && socket is Socket udp && IPAddress.TryParse(address, out var to) &&
            to.AddressFamily == AddressFamily.InterNetwork)
        {
            // (on this thread, and told before a datagram that comes meanwhile, as Node.js's send of a datagram calls back once
            // it is out, before an answer can come back to its loop)
            lock (_datagrams)
            {
                bool ok;
                try
                {
                    udp.SendTo(data, new IPEndPoint(to, port));
                    ok = true;
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or ArgumentException)
                {
                    ok = false;
                }

                Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: ok));
            }
        }
        else if (address is not null && socket is Socket named)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await named.SendToAsync(data, new IPEndPoint(await AddressOf(address).ConfigureAwait(false), port)).ConfigureAwait(false);
                    Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: true));
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or ArgumentException)
                {
                    Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: false));
                }
            });
        }
        else if (socket is Tcp tcp)
        {
            tcp.Write(data, ok => Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: ok)));
        }
        else
        {
            Post(new EspAtNetMessage(EspAtNet.Sent, conn, Ok: false));
        }
    }

    private void MoreNow(int conn)
    {
        if (_connections.GetValueOrDefault(conn) is Tcp tcp)
        {
            tcp.More();
        }
    }

    private void CloseNow(int conn)
    {
        _connections.TryRemove(conn, out var socket);
        switch (socket)
        {
            case Tcp tcp:
                tcp.End(); // what was written still goes out
                break;
            case Socket udp:
                udp.Dispose();
                break;
        }
    }

    private void ListenNow(int port)
    {
        var server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            server.Bind(new IPEndPoint(IPAddress.Loopback, port));
            server.Listen();
        }
        catch (SocketException e)
        {
            server.Dispose();
            Post(new EspAtNetMessage(EspAtNet.Listening, Port: port, Ok: false, Why: Code(e)));
            return;
        }

        _server = server;
        Post(new EspAtNetMessage(EspAtNet.Listening, Port: port, Ok: true));
        _ = Task.Run(async () =>
        {
            while (true)
            {
                Socket socket;
                try
                {
                    socket = await server.AcceptAsync().ConfigureAwait(false);
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException)
                {
                    return; // closed
                }

                var conn = -Interlocked.Increment(ref _clients); // the modem's own numbers are above 0
                var remote = (IPEndPoint)socket.RemoteEndPoint!;
                Attach(conn, socket, () => Post(new EspAtNetMessage(EspAtNet.Client, conn, remote.Port, Address: remote.Address.ToString())));
            }
        });
    }

    private void UnlistenNow()
    {
        _server?.Dispose();
        _server = null;
    }

    private void ResolveNow(string name) => _ = Task.Run(async () =>
    {
        string? address = null;
        try
        {
            // (Node.js's lookup of an empty name gives no address and no error)
            if (name.Length > 0)
            {
                var found = await Dns.GetHostAddressesAsync(name, AddressFamily.InterNetwork).ConfigureAwait(false);
                address = found.Length > 0 ? found[0].ToString() : null;
            }
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            address = null;
        }

        Post(new EspAtNetMessage(EspAtNet.Resolved, Address: address));
    });

    private void DisposeNow()
    {
        _disposed = true;
        UnlistenNow();
        foreach (var conn in _connections.Keys)
        {
            if (_connections.TryRemove(conn, out var socket))
            {
                (socket as Tcp)?.Drop();
                (socket as Socket)?.Dispose();
            }
        }
    }

    private static string Code(SocketException e) => e.SocketErrorCode switch
    {
        SocketError.ConnectionRefused => "ECONNREFUSED",
        SocketError.AddressAlreadyInUse => "EADDRINUSE",
        SocketError.AccessDenied => "EACCES",
        SocketError.AddressNotAvailable => "EADDRNOTAVAIL",
        SocketError.TimedOut => "ETIMEDOUT",
        SocketError.HostUnreachable => "EHOSTUNREACH",
        SocketError.NetworkUnreachable => "ENETUNREACH",
        SocketError.ConnectionReset => "ECONNRESET",
        SocketError.ConnectionAborted => "ECONNABORTED",
        SocketError.HostNotFound => "ENOTFOUND",
        SocketError.Shutdown => "EPIPE",
        SocketError.MessageSize => "EMSGSIZE",
        _ => e.SocketErrorCode.ToString(),
    };

    // An address as Node.js's sockets take it: a dotted one as it is, any other through a lookup
    private static async Task<IPAddress> AddressOf(string address) =>
        IPAddress.TryParse(address, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork ? parsed
            : (await Dns.GetHostAddressesAsync(address, AddressFamily.InterNetwork).ConfigureAwait(false)).FirstOrDefault()
                ?? throw new SocketException((int)SocketError.HostNotFound);

    private bool Allowed(string address) => any || address == HERE;

    // What the modem asks for, taken in turn by the sockets' own thread (espat-sockets.mjs's worker, which starts with the
    // first), so that its answers come as they come there: a little later, not at once.
    private void Do(Action action)
    {
        if (_worker is null)
        {
            _worker = new Thread(() =>
            {
                foreach (var next in _actions.GetConsumingEnumerable())
                {
                    try
                    {
                        next();
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
                    {
                        // a socket closed meanwhile: what came of it, if anything, is told by its own events
                    }
                }
            })
            {
                IsBackground = true, // (worker.unref(): the run ends when the program's does)
                Name = "ESP-AT sockets",
            };
            _worker.Start();
        }

        if (!_actions.IsAddingCompleted)
        {
            _actions.Add(action);
        }
    }

    private void Post(EspAtNetMessage message)
    {
        if (_disposed)
        {
            return;
        }

        _messages.Enqueue(message);
        lock (_signalLock)
        {
            _signal++;
            Monitor.PulseAll(_signalLock);
        }
    }

    // A TCP connection's events: told (connected, client) first, then what it reads, each piece stopping the reading until
    // the modem asks for more.
    private void Attach(int conn, Socket socket, Action told)
    {
        socket.NoDelay = true;
        var tcp = new Tcp(socket, data => Post(new EspAtNetMessage(EspAtNet.Data, conn, Data: data)), () =>
        {
            if (_connections.TryRemove(conn, out _))
            {
                Post(new EspAtNetMessage(EspAtNet.Ended, conn));
            }
        });
        _connections[conn] = tcp;
        told();
        tcp.Start();
    }

    /// <summary>
    /// A TCP connection of the PC's, as Node.js's socket with espat-sockets.mjs's 'data' handler, which pauses it: it hands
    /// what it reads on one piece at a time (the next after More), reading on meanwhile into a buffer of 64 KB; the other
    /// side's FIN (or a reset) is told once nothing read is left in the buffer (a reset at once); its writes go out in order.
    /// After End (the modem closed it: Node.js's end() and resume()) what comes is read and dropped until the other side
    /// ends it too.
    /// </summary>
    private sealed class Tcp(Socket socket, Action<byte[]> data, Action ended)
    {
        private const int HighWater = 65536;

        private readonly object _lock = new();
        private readonly Queue<byte[]> _chunks = new();
        private readonly SemaphoreSlim _room = new(0, 1);
        private Task _writing = Task.CompletedTask;
        private int _buffered;
        private bool _paused;
        private bool _eof;
        private bool _closing;
        private bool _over;

        public void Start() => _ = Task.Run(ReadAsync);

        public void Write(byte[] bytes, Action<bool> sent)
        {
            lock (_lock)
            {
                _writing = _writing.ContinueWith(_ =>
                {
                    bool ok;
                    try
                    {
                        var done = 0;
                        while (done < bytes.Length)
                        {
                            done += socket.Send(bytes, done, bytes.Length - done, SocketFlags.None);
                        }

                        ok = true;
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException)
                    {
                        ok = false;
                    }

                    sent(ok);
                }, TaskScheduler.Default);
            }
        }

        // The modem has taken the last piece: the next, if one has come; else the next as it comes.
        public void More()
        {
            lock (_lock)
            {
                _paused = false;
                Deliver();
            }
        }

        // The modem closed it: a FIN once what was written has gone, and what comes after is dropped.
        public void End()
        {
            lock (_lock)
            {
                _closing = true;
                _chunks.Clear();
                _buffered = 0;
                _writing = _writing.ContinueWith(_ => Shut(), TaskScheduler.Default);
                Room();
            }
        }

        // The run is over: closed at once.
        public void Drop()
        {
            lock (_lock)
            {
                _over = true;
                _closing = true;
                _chunks.Clear();
                socket.Dispose();
                Room();
            }
        }

        // The reader may read on (called with the lock held, so that two never release the room at once).
        private void Room()
        {
            if (_room.CurrentCount == 0)
            {
                _room.Release();
            }
        }

        private void Shut()
        {
            try
            {
                socket.Shutdown(SocketShutdown.Send);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // already gone
            }
        }

        // A piece to the modem, unless it has one it has not taken; the FIN (or the end) once none is left.
        private void Deliver()
        {
            if (_over || _closing)
            {
                return;
            }

            if (!_paused && _chunks.Count > 0)
            {
                var chunk = _chunks.Dequeue();
                _buffered -= chunk.Length;
                _paused = true;
                data(chunk);
                Room();
            }

            if (_eof && _chunks.Count == 0)
            {
                _over = true;
                // (Node.js ends its side too once the other side's has ended, then the socket closes)
                _writing = _writing.ContinueWith(_ =>
                {
                    Shut();
                    socket.Dispose();
                    ended();
                }, TaskScheduler.Default);
            }
        }

        private async Task ReadAsync()
        {
            var buffer = new byte[65536];
            while (true)
            {
                while (true)
                {
                    lock (_lock)
                    {
                        if (_over && !_closing)
                        {
                            return;
                        }

                        if (_closing || _buffered < HighWater)
                        {
                            break;
                        }
                    }

                    await _room.WaitAsync().ConfigureAwait(false); // the buffer is full: read on once a piece is taken
                }

                int count;
                try
                {
                    count = await socket.ReceiveAsync(buffer, SocketFlags.None).ConfigureAwait(false);
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException)
                {
                    count = -1; // broken (a reset): over at once
                }

                lock (_lock)
                {
                    if (_closing)
                    {
                        if (count <= 0)
                        {
                            _over = true;
                            socket.Dispose();
                            return;
                        }

                        continue; // closed by the modem: dropped
                    }

                    if (count < 0)
                    {
                        _over = true;
                        _chunks.Clear();
                        socket.Dispose();
                        ended();
                        return;
                    }

                    if (count == 0)
                    {
                        _eof = true;
                        Deliver();
                        return;
                    }

                    _chunks.Enqueue(buffer[..count]);
                    _buffered += count;
                    Deliver();
                }
            }
        }
    }
}
