extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// One network connection of a script, for the clients over <see cref="INetwork"/> (HttpClient, MqttClient, Sntp): what the
/// server sends and when, whether it closes at the end or falls silent, and what was sent to it. Time is
/// <see cref="TestClock"/>'s, and passes only while the client waits. A test hands the script to the client in a
/// <see cref="ScriptedNetwork"/>.
/// </summary>
internal sealed class NetworkScript
{
    private int _at;
    private int _offset;
    private int _reads;

    public NetworkScript()
    {
    }

    /// <summary>A server that has all of <paramref name="answer"/> ready at once.</summary>
    public NetworkScript(byte[] answer, bool closes = false)
    {
        Input.Add((0, answer));
        Closes = closes;
    }

    public NetworkScript(string answer, bool closes = false)
        : this(Encoding.Latin1.GetBytes(answer), closes)
    {
    }

    /// <summary>What the server sends: the bytes, and the millisecond from which they can be read.</summary>
    public List<(long At, byte[] Bytes)> Input { get; } = [];

    /// <summary>The most bytes a Read gives: 1 hands an answer out a byte at a time.</summary>
    public int Piece { get; init; } = int.MaxValue;

    /// <summary>The server closes after its last byte; else it says nothing more.</summary>
    public bool Closes { get; init; }

    /// <summary>Why no connection comes about; None when one does.</summary>
    public NetError ConnectError { get; init; }

    /// <summary>The network's buffer takes no more than this of what the client sends.</summary>
    public int WriteLimit { get; init; } = int.MaxValue;

    /// <summary>Called after each Write, e.g. to answer it.</summary>
    public Action? Written { get; set; }

    /// <summary>The datagrams that come: when, from where, and their bytes.</summary>
    public List<(long At, IpEndPoint From, byte[] Bytes)> Datagrams { get; } = [];

    /// <summary>Called with each datagram sent and where it went.</summary>
    public Action<byte[], IpEndPoint>? DatagramSent { get; set; }

    /// <summary>All that was sent.</summary>
    public List<byte> Sent { get; } = [];

    /// <summary>How often a connection or UDP socket was opened and closed.</summary>
    public int Opened { get; private set; }

    public int Closed { get; private set; }

    /// <summary>How often the client looked for bytes.</summary>
    public int Reads => _reads;

    public bool IsOpen { get; private set; }

    public NetError Error { get; private set; }

    /// <summary>Whether every socket that was opened has been closed.</summary>
    public bool IsBalanced => Opened == Closed && !IsOpen;

    /// <summary>The next request on this script starts with <paramref name="answer"/>.</summary>
    public void Restart(byte[] answer)
    {
        Input.Clear();
        Input.Add((0, answer));
        _at = _offset = 0;
    }

    public int Fail(NetError error, int result)
    {
        Error = error;
        return result;
    }

    public int Open()
    {
        Assert.False(IsOpen, "the client opened a second connection beside its first");
        if (ConnectError != NetError.None)
        {
            return Fail(ConnectError, -1);
        }

        IsOpen = true;
        Opened++;
        return Fail(NetError.None, 0);
    }

    public void Close()
    {
        if (IsOpen)
        {
            IsOpen = false;
            Closed++;
        }
    }

    public int Write(ReadOnlySpan<byte> data, int timeout)
    {
        Assert.True(IsOpen, "a Write without a connection");
        var room = WriteLimit - Sent.Count;
        if (data.Length > room)
        {
            Sent.AddRange(data[..room]);
            TestClock.Milliseconds += timeout;
            return Fail(NetError.Timeout, room);
        }

        Sent.AddRange(data);
        Written?.Invoke();
        return Fail(NetError.None, data.Length);
    }

    public int Read(Span<byte> buffer, int timeout)
    {
        Assert.True(IsOpen, "a Read without a connection");
        Assert.NotEqual(0, buffer.Length);
        Looked();
        while (_at < Input.Count && _offset == Input[_at].Bytes.Length)
        {
            _at++;
            _offset = 0;
        }

        if (_at == Input.Count && Closes)
        {
            return Fail(NetError.Closed, -1);
        }

        if (_at == Input.Count || Input[_at].At > TestClock.Milliseconds + timeout)
        {
            TestClock.Milliseconds += timeout;
            return Fail(NetError.Timeout, 0);
        }

        var (at, bytes) = Input[_at];
        TestClock.Milliseconds = Math.Max(TestClock.Milliseconds, at);
        var count = Math.Min(Math.Min(buffer.Length, bytes.Length - _offset), Piece);
        bytes.AsSpan(_offset, count).CopyTo(buffer);
        _offset += count;
        return Fail(NetError.None, count);
    }

    public int Receive(Span<byte> buffer, out IpEndPoint from, int timeout)
    {
        Assert.True(IsOpen, "a Receive without a socket");
        Looked();
        from = default;
        if (Datagrams.Count == 0 || Datagrams[0].At > TestClock.Milliseconds + timeout)
        {
            TestClock.Milliseconds += timeout;
            return Fail(NetError.Timeout, 0);
        }

        (var at, from, var bytes) = Datagrams[0];
        Datagrams.RemoveAt(0);
        TestClock.Milliseconds = Math.Max(TestClock.Milliseconds, at);
        var count = Math.Min(bytes.Length, buffer.Length);
        bytes.AsSpan(0, count).CopyTo(buffer);
        return Fail(NetError.None, count);
    }

    // a client that never stops looking would hold the tests up for ever
    private void Looked() => Assert.True(++_reads < 2_000_000, "the client reads without end");
}

/// <summary>The network part that plays a <see cref="NetworkScript"/>: one connection or UDP socket at a time, number 0.</summary>
internal readonly struct ScriptedNetwork(NetworkScript script) : INetwork
{
    private readonly NetworkScript _script = script;

    public NetError Error => _script.Error;

    public int MaxSockets => 1;

    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000)
    {
        CheckHost(host, timeoutMilliseconds);
        _script.Fail(_script.ConnectError, 0);
        return _script.ConnectError == NetError.None ? IpAddress.Loopback : IpAddress.None;
    }

    public int Connect(string host, int port, int timeoutMilliseconds = 10_000)
    {
        CheckHost(host, timeoutMilliseconds);
        Assert.InRange(port, 1, 65535);
        return _script.Open();
    }

    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) => throw new NotSupportedException();

    public int Listen(int port) => throw new NotSupportedException();

    public int Accept(int listener, int timeoutMilliseconds = 0) => throw new NotSupportedException();

    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000) =>
        _script.Write(data, timeoutMilliseconds);

    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0) => _script.Read(buffer, timeoutMilliseconds);

    public int Available(int socket) => throw new NotSupportedException();

    public bool IsConnected(int socket) => _script.IsOpen;

    public IpEndPoint Remote(int socket) => default;

    public void Close(int socket) => _script.Close();

    public int OpenUdp(int localPort = 0) => _script.Open();

    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram)
    {
        _script.Sent.AddRange(datagram);
        _script.DatagramSent?.Invoke(datagram.ToArray(), to);
        return _script.Fail(NetError.None, 1) == 1;
    }

    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0) =>
        _script.Receive(buffer, out from, timeoutMilliseconds);

    // what INetwork asks of its callers: the clients check a program's arguments before they come here
    private static void CheckHost(string host, int timeout)
    {
        Assert.InRange(host.Length, 1, 253);
        Assert.True(timeout > 0, "a timeout of 0 or less");
    }
}

/// <summary>Changes a good answer in one to four places, for the tests that no answer hangs a client or makes it write outside its buffers.</summary>
internal static class ChangedBytes
{
    private static readonly byte[] Telling = [0, 13, 10, 255, 128, 127, (byte)'9', (byte)'f', (byte)':', (byte)','];

    public static byte[] Of(byte[] bytes, Random random)
    {
        var changed = bytes.ToList();
        for (var n = random.Next(1, 5); n > 0 && changed.Count > 0; n--)
        {
            var at = random.Next(changed.Count);
            var most = changed.Count - at;
            switch (random.Next(7))
            {
                case 0:
                    changed[at] = (byte)random.Next(256);
                    break;
                case 1:
                    changed[at] ^= (byte)(1 << random.Next(8));
                    break;
                case 2:
                    changed.RemoveAt(at);
                    break;
                case 3:
                    changed.Insert(at, (byte)random.Next(256));
                    break;
                case 4:
                    changed.RemoveRange(at, Math.Min(random.Next(1, 20), most));
                    break;
                case 5:
                    var part = changed.GetRange(at, Math.Min(random.Next(1, 30), most));
                    changed.InsertRange(random.Next(changed.Count), part);
                    break;
                default:
                    changed[at] = Telling[random.Next(Telling.Length)];
                    break;
            }
        }

        return [.. changed];
    }
}
