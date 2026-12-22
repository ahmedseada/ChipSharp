// ChipSharp's own code: a --boot run's serial port served on a TCP port of the PC, so that a program on the PC talks to
// the simulated board as to the real one through its USB port (chipsharp flash --port socket://127.0.0.1:<port>, a
// terminal): on the ATmega328P USART0 (the Uno's USB serial chip), on the ATmega32U4 the USB CDC serial port (the Pro
// Micro's own). Only 127.0.0.1 is listened on, and no serial or USB device of the PC is opened.
//
//  - ATmega328P: a connection resets the chip (MCUSR EXTRF), as opening an Uno's port does through DTR and the board's
//    capacitor; its bytes go onto USART0's wire, a character's time each at the speed the USART is set to, into the
//    receiver's two-byte FIFO (AvrUsartFifo.cs); what the program writes to UDR goes back.
//  - ATmega32U4: its bytes go out to the USB device as text typed into the port (Usb32u4's host, Host.SendQueue) while
//    the port is open, and are dropped while it is not (the PC has no port then); what the host reads from the console
//    (ConsoleBytes) goes back. With --serial-touch a connection first touches the port at 1200 baud (DTR on, then off a
//    millisecond later), as chipsharp flash does on the board through the program's port: the program resets into
//    Caterina, whose port the connection then reaches.
//  - The time: simulated time does not run ahead of the PC's while the port is served (as tools/rp2040-sim/devices/
//    espat.mjs holds its clock back while a link is open): each simulated millisecond the run takes what came from the
//    socket and waits while it is ahead; a run slower than the PC is not made up for (more than 50 ms behind, it starts
//    counting again from there).
//  - --serial-record writes what came and when (connections, bytes, closes, each at the CPU cycle the chip took it),
//    and --serial-replay plays such a file back with no socket: the same events at the same cycles through the same
//    code, so a replay prints what the run it was recorded from printed (the scenarios of tests/scenarios/avr-boot).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The serial port of a --boot run on TCP (--serial-tcp), or its recorded session played back (--serial-replay): see the
/// file's comment. AtmegaChip makes it once every peripheral is there and disposes of it when the run ends.
/// </summary>
public sealed class AvrSerialTcp : IDisposable
{
    private const string Host = "127.0.0.1";

    private readonly AvrCpu _cpu;
    private readonly double _clockHz;
    private readonly Action<string> _print;
    private readonly AvrBoot _boot;
    private readonly AvrUsartFifo? _fifo;
    private readonly Usb32u4? _usb;
    private readonly bool _touch;
    private readonly int _port;
    private readonly Action _poll;
    private readonly long _pollCycles;
    private readonly List<byte> _out = [];
    private readonly Queue<SessionEvent>? _replay;
    private readonly StringBuilder? _record;
    private readonly string? _recordPath;
    private readonly ConcurrentQueue<SessionEvent> _events = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Stopwatch _clock = new();
    private readonly TcpListener? _listener;
    private volatile Socket? _client;
    private volatile bool _closing;
    private bool _connected;
    private int _consoleSent;
    private int _lost;
    private long _anchorCycles;
    private double _anchorMilliseconds;

    /// <summary>
    /// The port of a --boot run (<paramref name="boot"/>): USART0's <paramref name="usart"/> through its FIFO
    /// <paramref name="fifo"/> on the ATmega328P, or <paramref name="usb"/>'s CDC port on the ATmega32U4, served on TCP
    /// port <paramref name="port"/> (recorded into <paramref name="record"/>), or <paramref name="replay"/> played back.
    /// Throws <see cref="UsageException"/> when the port cannot be listened on or the file read.
    /// </summary>
    public AvrSerialTcp(AvrCpu cpu, double clockHz, Action<string> print, AvrBoot boot, AvrUsart usart, AvrUsartFifo fifo,
        Usb32u4? usb, bool touch, int? port, string? record, string? replay)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(print);
        ArgumentNullException.ThrowIfNull(boot);
        ArgumentNullException.ThrowIfNull(usart);
        _cpu = cpu;
        _clockHz = clockHz;
        _print = print;
        _boot = boot;
        _usb = usb;
        _fifo = usb is null ? fifo : null;
        _touch = touch;
        _pollCycles = Math.Max(1, (long)(clockHz / 1000));
        _poll = Poll;
        var what = usb is null ? "USART0" : "the USB serial port";
        if (replay is not null)
        {
            _replay = new Queue<SessionEvent>(Read(replay));
            print(string.Create(CultureInfo.InvariantCulture, $"serial: {what} plays back {replay} ({_replay.Count} events)"));
        }
        else
        {
            _port = port!.Value;
            _record = record is null ? null : new StringBuilder();
            _recordPath = record;
            _record?.Append(string.Create(CultureInfo.InvariantCulture,
                $"# chipsim's serial session (--serial-record): {what}, {clockHz} Hz, tcp {Host}:{_port}\n"))
                .Append("# a line each: the CPU cycle the chip took it at, then connect, close, or data and the bytes in hex\n");
            _listener = new TcpListener(IPAddress.Loopback, _port);
            try
            {
                _listener.Start(1);
            }
            catch (SocketException e)
            {
                throw new UsageException($"--serial-tcp: tcp {Host}:{_port} cannot be listened on: {e.Message}");
            }

            new Thread(Accept) { IsBackground = true, Name = "chipsim serial tcp" }.Start();
            _clock.Start();
            print(string.Create(CultureInfo.InvariantCulture, $"serial: {what} on tcp {Host}:{_port}") +
                (usb is null ? "; a connection resets the chip, as opening an Uno's port does" : "") +
                (usb is not null && touch ? "; a connection touches the port at 1200 baud first" : ""));
        }

        if (usb is null)
        {
            var transmit = usart.OnByteTransmit;
            usart.OnByteTransmit = value =>
            {
                transmit?.Invoke(value);
                if (_connected && _listener is not null)
                {
                    _out.Add(value);
                }
            };
        }

        cpu.AddClockEvent(_poll, _pollCycles);
    }

    private enum Kind
    {
        Connect,
        Data,
        Close,
    }

    /// <summary>Stops listening, closes the connection and writes the --serial-record file.</summary>
    public void Dispose()
    {
        _closing = true;
        _listener?.Stop();
        _client?.Dispose();
        if (_record is not null && _recordPath is not null)
        {
            File.WriteAllText(_recordPath, _record.ToString());
        }

        _signal.Dispose();
    }

    // Each simulated millisecond: the next one first (so that a reset in this one keeps it, as it keeps the events
    // after the running one), what came, what goes back, the clock held back to the PC's.
    private void Poll()
    {
        _cpu.AddClockEvent(_poll, _pollCycles);
        while (_replay is not null ? _replay.TryPeek(out var next) && next.Cycle <= _cpu.Cycles : _events.TryPeek(out next))
        {
            if (_replay is not null)
            {
                _replay.Dequeue();
            }
            else
            {
                _events.TryDequeue(out _);
            }

            _record?.Append(_cpu.Cycles.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(next.Kind.ToString().ToLowerInvariant())
                .Append(next.Data is { } bytes ? " " + Convert.ToHexString(bytes).ToLowerInvariant() : "").Append('\n');
            Take(next);
            if (next.Kind == Kind.Connect && _usb is null)
            {
                // the chip has reset in this clock event: AvrCpu.Reset dropped the clock events and Tick puts back the
                // ones after this one, so nothing more may be scheduled in it; the rest waits for the next millisecond
                break;
            }
        }

        if (_fifo is not null && _fifo.LostWhileOff != _lost)
        {
            _print(string.Create(CultureInfo.InvariantCulture,
                $"serial: {Bytes(_fifo.LostWhileOff - _lost)} from tcp lost: USART0's receiver was off when they came"));
            _lost = _fifo.LostWhileOff;
        }

        if (_listener is null)
        {
            return;
        }

        Flush();
        var ahead = Ahead();
        if (ahead > 0)
        {
            // a segment that comes ends a wait early (the event is set): wait on, so that the simulated time never runs
            // ahead of the PC's however often the client sends
            while (ahead > 0 && !_closing)
            {
                _signal.WaitOne(TimeSpan.FromMilliseconds(Math.Min(ahead, 1000)));
                ahead = Ahead();
            }
        }
        else if (ahead < -50)
        {
            _anchorCycles = _cpu.Cycles;
            _anchorMilliseconds = _clock.Elapsed.TotalMilliseconds;
        }
    }

    // How far the simulated time is ahead of the PC's since the anchor, in milliseconds.
    private double Ahead() =>
        (_cpu.Cycles - _anchorCycles) * 1000.0 / _clockHz - (_clock.Elapsed.TotalMilliseconds - _anchorMilliseconds);

    // Wakes the run's thread; a thread that comes after Dispose has nothing to wake.
    private void Wake()
    {
        try
        {
            _signal.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Take(SessionEvent next)
    {
        switch (next.Kind)
        {
            case Kind.Connect:
                _connected = true;
                _out.Clear();
                if (_usb is null)
                {
                    _boot.ExternalReset("a client connected on tcp, as DTR resets an Uno when its port opens");
                }
                else
                {
                    _consoleSent = _usb.ConsoleBytes.Count;
                    _print("serial: a client connected on tcp");
                    if (_touch)
                    {
                        _usb.ChangeLine(1200, true);
                        _cpu.AddClockEvent(() => _usb.ChangeLine(1200, false), _pollCycles);
                    }
                }

                break;
            case Kind.Data:
                if (_fifo is not null)
                {
                    _fifo.Send(next.Data!);
                }
                else if (_usb!.Host.Open)
                {
                    _usb.Host.SendQueue.AddRange(next.Data!);
                }
                else
                {
                    _print(string.Create(CultureInfo.InvariantCulture,
                        $"serial: {Bytes(next.Data!.Length)} from tcp dropped: the USB serial port is not open"));
                }

                break;
            default:
                _connected = false;
                _print("serial: the client closed the connection");
                break;
        }
    }

    // What the chip sent since the last poll, to the client
    private void Flush()
    {
        byte[] bytes;
        if (_usb is null)
        {
            bytes = [.. _out];
            _out.Clear();
        }
        else
        {
            var console = _usb.ConsoleBytes;
            bytes = [.. console.Skip(_consoleSent)];
            _consoleSent = console.Count;
        }

        if (bytes.Length == 0 || !_connected || _client is not { } client)
        {
            return;
        }

        try
        {
            client.Send(bytes);
        }
        catch (SocketException)
        {
            // the client has gone, or stopped reading for SendTimeout: let it go; its close comes through the reader
            client.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // the client has gone: its close comes through the reader
        }
    }

    // The listener's thread: one client at a time (another is closed at once), each read in a thread of its own.
    private void Accept()
    {
        while (!_closing)
        {
            Socket socket;
            try
            {
                socket = _listener!.AcceptSocket();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            if (_client is not null)
            {
                socket.Dispose();
                continue;
            }

            socket.NoDelay = true;
            socket.SendTimeout = 5000; // a client that stops reading is let go, not waited for
            _client = socket;
            _events.Enqueue(new SessionEvent(Kind.Connect, null, 0));
            Wake();
            new Thread(() => Receive(socket)) { IsBackground = true, Name = "chipsim serial tcp client" }.Start();
        }
    }

    private void Receive(Socket socket)
    {
        var buffer = new byte[4096];
        while (true)
        {
            int count;
            try
            {
                count = socket.Receive(buffer);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                count = 0;
            }

            if (count <= 0)
            {
                break;
            }

            _events.Enqueue(new SessionEvent(Kind.Data, buffer[..count], 0));
            Wake();
        }

        // the close queued before the slot is freed: a client that connects next comes after it, in order
        if (!_closing)
        {
            _events.Enqueue(new SessionEvent(Kind.Close, null, 0));
            Wake();
        }

        _client = null;
        socket.Dispose();
    }

    private static string Bytes(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} byte{(count == 1 ? "" : "s")}");

    // A --serial-record file's events.
    private static List<SessionEvent> Read(string path)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new UsageException($"--serial-replay: cannot read '{path}': {e.Message}");
        }

        var events = new List<SessionEvent>();
        for (var number = 1; number <= lines.Length; number++)
        {
            var line = lines[number - 1].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(' ');
            var kind = parts.Length > 1 ? parts[1] switch
            {
                "connect" => Kind.Connect,
                "data" => Kind.Data,
                "close" => Kind.Close,
                _ => (Kind?)null,
            } : null;
            byte[]? data = null;
            if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var cycle) || kind is null ||
                parts.Length != (kind == Kind.Data ? 3 : 2) ||
                (kind == Kind.Data && !TryHex(parts[2], out data)))
            {
                throw new UsageException(string.Create(CultureInfo.InvariantCulture,
                    $"--serial-replay: line {number} of '{path}' is not '<cycle> connect', '<cycle> close' or '<cycle> data <hex>': '{line}'."));
            }

            events.Add(new SessionEvent(kind.Value, data, cycle));
        }

        return events;

        static bool TryHex(string text, out byte[]? bytes)
        {
            try
            {
                bytes = Convert.FromHexString(text);
                return bytes.Length > 0;
            }
            catch (FormatException)
            {
                bytes = null;
                return false;
            }
        }
    }

    private sealed record SessionEvent(Kind Kind, byte[]? Data, long Cycle);
}
