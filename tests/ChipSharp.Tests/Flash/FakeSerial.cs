using System.Net;
using System.Net.Sockets;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// A device at the other end of a serial line, as ChipSharp's own clients of a bootloader talk to it (the ESP ROM loader,
/// Optiboot's STK500, ArduinoISP, Caterina's AVR109): it takes the bytes the client writes, as they come (whole commands or
/// pieces of them), and answers with bytes of its own through <paramref name="send"/>. No serial port: a
/// <see cref="FakeSerialLink"/> in the test's own thread, or a <see cref="LoopbackSerialPort"/> that a client reaches as
/// <c>socket://127.0.0.1:port</c>.
/// </summary>
internal interface ISerialDevice
{
    /// <summary>The bytes the client wrote; answers go to <paramref name="send"/>.</summary>
    void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send);

    /// <summary>The DTR and RTS lines changed (a serial port's; a TCP one has none).</summary>
    void Lines(bool? dtr, bool? rts)
    {
    }

    /// <summary>The port's speed changed.</summary>
    void Baud(int baud)
    {
    }
}

/// <summary>
/// An <see cref="ISerialLink"/> with a <see cref="ISerialDevice"/> behind it, in the test's thread: what the device answers
/// is read at once, and a read with nothing waiting returns 0 at once (the device's time is the test's, so a timeout costs
/// nothing). It keeps the lines' changes and the speeds it was set to, in order.
/// </summary>
internal sealed class FakeSerialLink(ISerialDevice device, string name = "COM7", bool hasResetLines = true) : ISerialLink
{
    private readonly Queue<byte> _in = new();

    public string Name { get; } = name;

    public bool HasResetLines { get; } = hasResetLines;

    /// <summary>Every SetLines, in order.</summary>
    public List<(bool? Dtr, bool? Rts)> LineChanges { get; } = [];

    /// <summary>Every SetBaudRate, in order.</summary>
    public List<int> Bauds { get; } = [];

    /// <summary>Every byte the client wrote, in order.</summary>
    public List<byte> Written { get; } = [];

    /// <summary>How many times the client dropped what had come.</summary>
    public int Discards { get; private set; }

    public bool Disposed { get; private set; }

    public void Write(ReadOnlySpan<byte> data)
    {
        Written.AddRange(data.ToArray());
        device.Receive(data, bytes =>
        {
            foreach (var b in bytes)
            {
                _in.Enqueue(b);
            }
        });
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var count = 0;
        while (count < buffer.Length && _in.Count > 0)
        {
            buffer[count++] = _in.Dequeue();
        }

        return count;
    }

    public void SetLines(bool? dtr, bool? rts)
    {
        LineChanges.Add((dtr, rts));
        device.Lines(dtr, rts);
    }

    public void SetBaudRate(int baud)
    {
        Bauds.Add(baud);
        device.Baud(baud);
    }

    public void DiscardInput()
    {
        Discards++;
        _in.Clear();
    }

    public void Dispose() => Disposed = true;
}

/// <summary>
/// A TCP serial port on the loopback (<c>socket://127.0.0.1:port</c>, as Espressif's QEMU or a simulated board gives one)
/// with a <see cref="ISerialDevice"/> behind it: each connection's bytes go to the device, its answers back. It is how a
/// whole flasher (<c>chipsharp flash --port socket://...</c>) is run against a device in a test, through the same
/// <see cref="SerialLink"/> it opens for a real board's port, with no serial port anywhere.
/// </summary>
internal sealed class LoopbackSerialPort : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Thread _thread;
    private readonly ISerialDevice _device;
    private volatile bool _stopping;

    public LoopbackSerialPort(ISerialDevice device)
    {
        _device = device;
        _listener.Start();
        _thread = new Thread(Serve) { IsBackground = true, Name = "loopback serial port" };
        _thread.Start();
    }

    /// <summary>The port as chipsharp flash takes it: "socket://127.0.0.1:50123".</summary>
    public string Name => $"socket://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>How many connections came.</summary>
    public int Connections { get; private set; }

    /// <summary>What went wrong in the device, if anything (rethrown by <see cref="Dispose"/> is not done: the test asserts it).</summary>
    public Exception? Failure { get; private set; }

    public void Dispose()
    {
        _stopping = true;
        _listener.Stop();
        _thread.Join(TimeSpan.FromSeconds(5));
    }

    private void Serve()
    {
        var buffer = new byte[4096];
        while (!_stopping)
        {
            Socket client;
            try
            {
                client = _listener.AcceptSocket();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            Connections++;
            using (client)
            {
                client.NoDelay = true;
                try
                {
                    while (!_stopping)
                    {
                        if (!client.Poll(50_000, SelectMode.SelectRead))
                        {
                            continue;
                        }

                        var count = client.Receive(buffer);
                        if (count == 0)
                        {
                            break;
                        }

                        lock (_device)
                        {
                            _device.Receive(buffer.AsSpan(0, count), bytes => client.Send(bytes));
                        }
                    }
                }
                catch (SocketException)
                {
                    // the client went away
                }
                catch (Exception e)
                {
                    Failure = e;
                }
            }
        }
    }
}
