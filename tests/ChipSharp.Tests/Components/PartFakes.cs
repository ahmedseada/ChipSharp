using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A serial line of the tests' own for the parts' cores (<see cref="ISerialLine"/>): what the driver writes, what a device
/// sends back and when, and a clock in microseconds that moves when the driver waits, and a little each time it looks for
/// a byte that has not come, as a polling loop on a chip spends its time.
/// </summary>
internal sealed class FakeWire
{
    private readonly Queue<(long At, byte Value)> _coming = new();

    /// <summary>The bytes the driver wrote, in order.</summary>
    public List<byte> Written { get; } = [];

    /// <summary>The clock, in microseconds.</summary>
    public long Now { get; set; }

    /// <summary>Told each byte the driver writes, with the wire: a device of the test's.</summary>
    public Action<FakeWire, byte>? Device { get; set; }

    /// <summary>Microseconds each look at an empty line takes.</summary>
    public int Look { get; set; } = 20;

    /// <summary>How many times the driver looked at the line.</summary>
    public int Looks { get; private set; }

    /// <summary>Bytes the device sends, the first <paramref name="after"/> microseconds from now, one each 1040 (9600 baud).</summary>
    public void Send(long after, params byte[] bytes)
    {
        var at = Math.Max(Now + after, _coming.Count > 0 ? _coming.Last().At + 1040 : 0);
        foreach (var value in bytes)
        {
            _coming.Enqueue((at, value));
            at += 1040;
        }
    }

    public int Read()
    {
        Looks++;
        if (_coming.Count > 0 && _coming.Peek().At <= Now)
        {
            Now += 1;
            return _coming.Dequeue().Value;
        }

        Now += Look;
        return -1;
    }

    public void Write(byte value)
    {
        Written.Add(value);
        Now += 1;
        Device?.Invoke(this, value);
    }

    public FakeLine Line => new(this);
}

/// <summary>The struct the cores take (<c>where TLine : struct, ISerialLine</c>), over a <see cref="FakeWire"/>.</summary>
internal readonly struct FakeLine(FakeWire wire) : ISerialLine
{
    public int ReadByte() => wire.Read();

    public void WriteByte(byte value) => wire.Write(value);

    public int Microseconds() => (int)wire.Now;

    public void Wait(int microseconds) => wire.Now += microseconds;

    public void WaitSent()
    {
    }
}

/// <summary>
/// An SPI device of the tests' own for the parts' cores (<see cref="ISpiDevice"/>, <see cref="ISx1262Device"/>): each
/// transfer from chip select low to high is handed to <see cref="Device"/>, which answers in place; the waits move a clock.
/// </summary>
internal sealed class FakeChip
{
    /// <summary>Each transfer, as the driver sent it.</summary>
    public List<byte[]> Sent { get; } = [];

    /// <summary>Answers a transfer in place.</summary>
    public Action<byte[]>? Device { get; set; }

    public long Now { get; set; }

    /// <summary>The level of the enable (reset) pin, low first.</summary>
    public bool Enabled { get; set; }

    /// <summary>What an SX1262's BUSY reads.</summary>
    public Func<bool> Busy { get; set; } = () => false;

    public void Transfer(Span<byte> bytes)
    {
        Sent.Add(bytes.ToArray());
        var answer = bytes.ToArray();
        Device?.Invoke(answer);
        answer.CopyTo(bytes);
        Now += 10;
    }

    public FakeSpiChip Spi => new(this);
}

/// <summary>The struct the cores take, over a <see cref="FakeChip"/>.</summary>
internal readonly struct FakeSpiChip(FakeChip chip) : ISx1262Device
{
    public bool Busy
    {
        get
        {
            chip.Now += 1;
            return chip.Busy();
        }
    }

    public void Transfer(Span<byte> bytes) => chip.Transfer(bytes);

    public void Enable(bool high) => chip.Enabled = high;

    public void Wait(int microseconds) => chip.Now += microseconds;

    public void Antenna(bool receive, bool transmit)
    {
    }
}
