using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A message from the PC's sockets (<see cref="PcSockets"/>): whose (<see cref="Id"/>), what (<see cref="Kind"/>:
/// connected, refused, failed, listening, caller, written, data, ended, closed, reset, bound, finished), and what goes with
/// it.
/// </summary>
internal sealed record PcMessage(string? Id, string Kind, byte[]? Bytes = null, string? Address = null, int Port = 0,
    string? Caller = null, string? Why = null);

/// <summary>
/// Sockets of the PC for a simulated network part (the W5500): TCP both ways and UDP, as tools/rp2040-sim/devices/
/// pc-sockets.mjs has them. The simulation runs in one loop that does not wait for the sockets: they work on threads of
/// their own and say what happens by messages, which the simulation takes when it wants to (<see cref="Take"/>).
/// <para>
/// Everything is on the PC itself: connections go to 127.0.0.1 and nowhere else, and servers and UDP sockets are on
/// 127.0.0.1, unless the caller says any: then connections go to the address given and servers are on every interface.
/// </para>
/// <code>
/// Connect(id, address, port)      then connected, refused or failed
/// Listen(id, port)                then listening (its port: a free one for 0) or failed; for each caller a caller
///                                 message, with the caller's own id from then on
/// Write(id, bytes)                then written, once the PC's stack has them
/// End(id), Drop(id)               a FIN; the end of it at once
/// More(id)                        the bytes of the last data message are taken: read more (one piece at a time)
/// OpenUdp(id), Send(id, address, port, bytes)    then bound (its port); data (UDP: address and port too), ended (a FIN),
///                                 closed, reset
/// Take(milliseconds)              the next message, waiting so long for one at most; null for none
/// Finish()                        what was written goes out (2 s at most); everything closes
/// </code>
/// </summary>
internal sealed class PcSockets(bool any)
{
    private const int FinishLimit = 2000; // milliseconds for what is still on its way when the simulation ends

    private readonly BlockingCollection<PcMessage> _messages = [];
    private readonly ConcurrentDictionary<string, object> _sockets = new(StringComparer.Ordinal); // Connection, Socket (a server or UDP)
    private int _callers;

    public void Connect(string id, string address, int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        _sockets[id] = socket;
        _ = Task.Run(async () =>
        {
            try
            {
                await socket.ConnectAsync(IPAddress.Parse(Own(address)), port).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or FormatException)
            {
                socket.Dispose();
                if (!_sockets.TryRemove(id, out _))
                {
                    return; // dropped meanwhile: Node.js says nothing of a connection it destroys before it is made
                }

                var code = e is SocketException failure ? Code(failure) : "EINVAL";
                Tell(new PcMessage(id, code == "ECONNREFUSED" ? "refused" : "failed", Why: code));
                return;
            }

            if (!_sockets.ContainsKey(id))
            {
                socket.Dispose(); // dropped meanwhile
                return;
            }

            Follow(id, socket, () => Tell(new PcMessage(id, "connected")));
        });
    }

    public void Listen(string id, int port) => _ = Task.Run(async () =>
    {
        // (on a thread of the sockets', as Node.js's listen calls back later: what follows never waits for it)
        var server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            server.Bind(new IPEndPoint(any ? IPAddress.Any : IPAddress.Loopback, port));
            server.Listen();
        }
        catch (SocketException e)
        {
            server.Dispose();
            Tell(new PcMessage(id, "failed", Why: Code(e)));
            return;
        }

        _sockets[id] = server;
        Tell(new PcMessage(id, "listening", Port: ((IPEndPoint)server.LocalEndPoint!).Port));
        while (true)
        {
            Socket tcp;
            try
            {
                tcp = await server.AcceptAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                return; // closed
            }

            tcp.NoDelay = true;
            var caller = $"caller{Interlocked.Increment(ref _callers)}";
            var remote = (IPEndPoint)tcp.RemoteEndPoint!;
            Follow(caller, tcp, () => Tell(new PcMessage(id, "caller", Address: remote.Address.ToString(), Port: remote.Port, Caller: caller)));
        }
    });

    public void Write(string? id, byte[] bytes)
    {
        if (id is not null && _sockets.GetValueOrDefault(id) is Connection connection)
        {
            connection.Write(bytes);
        }
    }

    public void End(string? id)
    {
        if (id is not null && _sockets.GetValueOrDefault(id) is Connection connection)
        {
            connection.End();
        }
    }

    public void Drop(string? id)
    {
        if (id is null || !_sockets.TryRemove(id, out var socket))
        {
            return;
        }

        switch (socket)
        {
            case Connection connection:
                connection.Drop();
                break;
            case Socket other:
                other.Dispose();
                break;
        }
    }

    public void More(string? id)
    {
        if (id is not null && _sockets.GetValueOrDefault(id) is Connection connection)
        {
            connection.More();
        }
    }

    public void OpenUdp(string id)
    {
        var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _sockets[id] = udp;
        try
        {
            udp.Bind(new IPEndPoint(any ? IPAddress.Any : IPAddress.Loopback, 0));
        }
        catch (SocketException)
        {
            return; // UDP says nothing
        }

        _ = Task.Run(async () =>
        {
            // (told from a thread of the sockets', as Node.js's bind calls back later)
            Tell(new PcMessage(id, "bound", Port: ((IPEndPoint)udp.LocalEndPoint!).Port));
            var buffer = new byte[65536];
            while (true)
            {
                try
                {
                    var received = await udp.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0)).ConfigureAwait(false);
                    var from = (IPEndPoint)received.RemoteEndPoint;
                    Tell(new PcMessage(id, "data", buffer[..received.ReceivedBytes], from.Address.ToString(), from.Port));
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException) when (_sockets.ContainsKey(id))
                {
                    // a port that nobody has: UDP says nothing
                }
                catch (SocketException)
                {
                    return;
                }
            }
        });
    }

    public void Send(string id, string address, int port, byte[] bytes)
    {
        if (_sockets.GetValueOrDefault(id) is Socket udp)
        {
            try
            {
                udp.SendTo(bytes, new IPEndPoint(IPAddress.Parse(Own(address)), port));
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or FormatException)
            {
                // UDP says nothing
            }
        }
    }

    /// <summary>The next message, waiting <paramref name="milliseconds"/> at most for one; null for none.</summary>
    public PcMessage? Take(double milliseconds = 0) =>
        _messages.TryTake(out var message, milliseconds > 0 ? TimeSpan.FromMilliseconds(milliseconds) : TimeSpan.Zero) ? message : null;

    /// <summary>What was written goes out before the sockets close, for 2 s at most.</summary>
    public void Finish()
    {
        var open = _sockets.Values.OfType<Connection>().Select(connection => connection.Finish()).ToArray();
        Task.WaitAll(open, FinishLimit);
        foreach (var socket in _sockets.Values)
        {
            (socket as IDisposable ?? (socket as Connection)?.Socket)?.Dispose();
        }
    }

    private void Tell(PcMessage message) => _messages.Add(message);

    private string Own(string address) => any ? address : "127.0.0.1";

    // A socket error by the name Node.js gives it (pc-sockets.mjs passes error.code on).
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
        _ => e.SocketErrorCode.ToString(),
    };

    // A connection's events, the same for both ways it is made: told (connected, caller) first, then what it reads.
    private void Follow(string id, Socket socket, Action told)
    {
        var connection = new Connection(id, socket, Tell, () => _sockets.TryRemove(id, out _));
        _sockets[id] = connection;
        told();
        connection.Start();
    }

    /// <summary>
    /// A TCP connection of the PC's, as Node.js's socket with pc-sockets.mjs's pause after each 'data': it hands what it reads
    /// on one piece at a time (the next after More), reading on meanwhile into a buffer of 64 KB (Node.js's highWaterMark);
    /// the other end's FIN is told once nothing it read is left in the buffer, whether or not the last piece was taken. Its
    /// writes go out in order.
    /// </summary>
    private sealed class Connection(string id, Socket socket, Action<PcMessage> tell, Action gone)
    {
        private const int HighWater = 65536;

        private readonly object _lock = new();
        private readonly Queue<byte[]> _chunks = new();
        private readonly SemaphoreSlim _room = new(0, 1);
        private Task _writing = Task.CompletedTask;
        private int _buffered;
        private bool _handedOut; // a piece is told and not taken yet
        private bool _eof;
        private bool _readEnded;
        private bool _writeEnded;
        private bool _closed;

        public Socket Socket { get; } = socket;

        public void Start() => _ = Task.Run(ReadAsync);

        public void Write(byte[] bytes)
        {
            lock (_lock)
            {
                _writing = _writing.ContinueWith(_ =>
                {
                    try
                    {
                        var sent = 0;
                        while (sent < bytes.Length)
                        {
                            sent += Socket.Send(bytes, sent, bytes.Length - sent, SocketFlags.None);
                        }
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException)
                    {
                        // Node.js calls write's callback with the error: written all the same
                    }

                    tell(new PcMessage(id, "written"));
                }, TaskScheduler.Default);
            }
        }

        public void End()
        {
            lock (_lock)
            {
                _writing = _writing.ContinueWith(_ => Shut(), TaskScheduler.Default);
            }
        }

        // The last piece is taken: the next, if one has come (Node.js's resume of a stream that flows does nothing more).
        public void More()
        {
            lock (_lock)
            {
                _handedOut = false;
                Deliver();
            }
        }

        public void Drop()
        {
            lock (_lock)
            {
                _closed = true;
                _chunks.Clear();
            }

            Socket.Dispose();
            tell(new PcMessage(id, "closed")); // Node.js's destroy() closes it, and says so
        }

        // What was written goes out, then a FIN, unless it has had one.
        public Task Finish()
        {
            lock (_lock)
            {
                _writing = _writing.ContinueWith(_ => Shut(), TaskScheduler.Default);
                return _writing;
            }
        }

        private void Shut()
        {
            lock (_lock)
            {
                if (_writeEnded || _closed)
                {
                    return;
                }

                _writeEnded = true;
                try
                {
                    Socket.Shutdown(SocketShutdown.Send);
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException)
                {
                    // already gone
                }

                CloseIfDone();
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
                        if (_closed)
                        {
                            return;
                        }

                        if (_buffered < HighWater)
                        {
                            break;
                        }
                    }

                    await _room.WaitAsync().ConfigureAwait(false); // the buffer is full: read on once a piece is taken
                }

                int count;
                try
                {
                    count = await Socket.ReceiveAsync(buffer, SocketFlags.None).ConfigureAwait(false);
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException)
                {
                    lock (_lock)
                    {
                        if (_closed)
                        {
                            return;
                        }

                        // broken off: what is in the buffer is lost, as Node.js's destroy() loses it
                        _closed = true;
                        _chunks.Clear();
                        gone();
                        Socket.Dispose();
                        tell(new PcMessage(id, "reset"));
                    }

                    return;
                }

                lock (_lock)
                {
                    if (count == 0)
                    {
                        _eof = true;
                    }
                    else
                    {
                        _chunks.Enqueue(buffer[..count]);
                        _buffered += count;
                    }

                    Deliver();
                }

                if (count == 0)
                {
                    return;
                }
            }
        }

        // (under the lock) The next piece, when none is waiting to be taken; the FIN once the buffer is empty.
        private void Deliver()
        {
            if (_closed)
            {
                return;
            }

            if (!_handedOut && _chunks.TryDequeue(out var chunk))
            {
                _buffered -= chunk.Length;
                _handedOut = true;
                tell(new PcMessage(id, "data", chunk));
                if (_buffered < HighWater && _room.CurrentCount == 0)
                {
                    _room.Release();
                }
            }

            if (_chunks.Count == 0 && _eof && !_readEnded)
            {
                _readEnded = true;
                tell(new PcMessage(id, "ended"));
                CloseIfDone();
            }
        }

        // (under the lock) Both ends said so: the connection is over (Node.js's 'close', without an error).
        private void CloseIfDone()
        {
            if (!_readEnded || !_writeEnded || _closed)
            {
                return;
            }

            _closed = true;
            gone();
            Socket.Dispose();
            tell(new PcMessage(id, "closed"));
        }
    }
}
