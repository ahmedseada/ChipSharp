using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A serial line with breaks for the logic of DMX512 and LIN (<see cref="DmxLogicTests"/>, <see cref="LinLogicTests"/>): every
/// port on it hears what each sends. Its time, in microseconds, moves when a port is used or by <see cref="Run"/>.
/// </summary>
internal sealed class BreakLine(double bit, int characterBits = 10)
{
    private readonly PriorityQueue<Action, (double, int)> _events = new();
    private int _order;
    private double _held;
    private bool _inside;

    /// <summary>What went over the line: when, the byte or <see cref="Break"/>, from which port, and how long.</summary>
    internal readonly record struct Sent(double At, int What, BreakLinePort By, double Length);

    /// <summary>A break in <see cref="Log"/>, and among the bytes a test feeds.</summary>
    public const int Break = -1;

    public double Bit => bit;

    public double Character => characterBits * bit;

    public double Time { get; private set; }

    public List<BreakLinePort> Ports { get; } = [];

    public List<Sent> Log { get; } = [];

    /// <summary>Changes a byte on its way: another value, null for none.</summary>
    public Func<int, BreakLinePort, int?>? Damage { get; set; }

    /// <summary>What the other end does whenever time has passed.</summary>
    public Action? Meanwhile { get; set; }

    /// <summary>In a handler: time passes, and what comes in it is heard after it.</summary>
    public bool InHandler { get; set; }

    public double Clock => Time + _held;

    public BreakLinePort Add(bool hearsItself = true, int capacity = 256, double cost = 2, int quiet = 0, int depth = 2)
    {
        var port = new BreakLinePort(this, hearsItself, capacity, cost, quiet, depth);
        Ports.Add(port);
        return port;
    }

    public void At(double time, Action action) => _events.Enqueue(action, (time, _order++));

    public void Run(double microseconds)
    {
        if (InHandler)
        {
            _held += microseconds;
            return;
        }

        var end = Time + microseconds + _held;
        _held = 0;
        while (_events.TryPeek(out var action, out var at) && at.Item1 <= end)
        {
            _events.Dequeue();
            Time = Math.Max(Time, at.Item1);
            action();
        }

        Time = end;
        if (!_inside && Meanwhile is { } meanwhile)
        {
            _inside = true;
            meanwhile();
            _inside = false;
        }
    }

    public void Deliver(BreakLinePort? by, int what)
    {
        foreach (var port in Ports.Where(port => port != by || port.HearsItself))
        {
            port.Hear(what);
        }
    }
}

/// <summary>
/// One port on a <see cref="BreakLine"/>, received as the runtimes do: a buffer that drops bytes when it is full and keeps one
/// break with its place. With <c>quiet</c> the bytes come out of the hardware's queue only sixteen at a time or once the line
/// was quiet for so many bits, as by the event of the RP2040's and the ESP32s' ports.
/// </summary>
internal sealed class BreakLinePort(BreakLine line, bool hearsItself, int capacity, double cost, int quiet, int depth)
{
    private readonly Queue<int> _queue = [];
    private readonly List<int> _buffer = [];
    private int _breakAt = -1;
    private double _lastByte;
    private double _busyUntil;

    public bool HearsItself => hearsItself;

    public void Hear(int what)
    {
        if (what == BreakLine.Break)
        {
            Flush();
            if (_breakAt >= 0)
            {
                _buffer.RemoveRange(_breakAt, _buffer.Count - _breakAt);         // a second one: the bytes between are gone
            }

            _breakAt = _buffer.Count;
            return;
        }

        if (quiet == 0)
        {
            Keep(what);
            return;
        }

        _queue.Enqueue(what);
        var heard = _lastByte = line.Time;
        if (_queue.Count == 16)
        {
            Flush();
        }
        else
        {
            line.At(heard + quiet * line.Bit, () =>
            {
                if (_lastByte == heard)
                {
                    Flush();
                }
            });
        }
    }

    private void Flush()
    {
        while (_queue.TryDequeue(out var value))
        {
            Keep(value);
        }
    }

    private void Keep(int value)
    {
        if (_buffer.Count < capacity)
        {
            _buffer.Add(value);
        }
    }

    public int Read()
    {
        line.Run(cost);
        if (_buffer.Count == 0 || _breakAt == 0)
        {
            return -1;
        }

        _breakAt -= _breakAt > 0 ? 1 : 0;
        var value = _buffer[0];
        _buffer.RemoveAt(0);
        return value;
    }

    public int Available()
    {
        line.Run(cost);
        return _breakAt >= 0 ? _breakAt : _buffer.Count;
    }

    public bool TakeBreak()
    {
        line.Run(cost);
        if (_breakAt != 0)
        {
            return false;
        }

        _breakAt = -1;
        return true;
    }

    public void Write(int value)
    {
        line.Run(cost);
        while (_busyUntil - line.Time > (depth - 1) * line.Character)
        {
            line.Run(1);
        }

        var start = Math.Max(line.Time, _busyUntil);
        _busyUntil = start + line.Character;
        line.At(start + 9.5 * line.Bit, () =>
        {
            if ((line.Damage is { } damage ? damage(value, this) : value) is { } there)
            {
                line.Log.Add(new(start, there, this, line.Character));
                line.Deliver(this, there);
            }
        });
    }

    public bool IsSending()
    {
        line.Run(cost);
        return line.Time < _busyUntil;
    }

    public void Wait()
    {
        while (line.Time < _busyUntil)
        {
            line.Run(Math.Min(1, _busyUntil - line.Time + 0.001));
        }
    }

    public void SendBreak(int low, int high)
    {
        Wait();
        if (low > 0)
        {
            line.Log.Add(new(line.Time, BreakLine.Break, this, low));
            if (low >= 9.5 * line.Bit)
            {
                line.At(line.Time + 10 * line.Bit, () => line.Deliver(this, BreakLine.Break));
            }
        }

        line.Run(Math.Max(low, 0) + Math.Max(high, 0));
        _busyUntil = line.Time;
    }

    public int Now()
    {
        line.Run(cost);
        return unchecked((int)(long)line.Clock);
    }
}

/// <summary>The port as the protocols' cores take it.</summary>
internal readonly struct BreakLineUart(BreakLinePort port) : IBreakPort
{
    private readonly BreakLinePort _port = port;

    public int ReadByte() => _port.Read();

    public void WriteByte(byte value) => _port.Write(value);

    public int Available() => _port.Available();

    public bool BreakReceived() => _port.TakeBreak();

    public void SendBreak(int breakMicroseconds, int markMicroseconds) => _port.SendBreak(breakMicroseconds, markMicroseconds);

    public bool Sending() => _port.IsSending();

    public void WaitSent() => _port.Wait();

    public int Now() => _port.Now();
}
