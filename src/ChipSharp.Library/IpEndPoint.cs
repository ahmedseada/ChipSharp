namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.IpEndPoint"/>: an address and a port, 8 bytes. Printed text writes
/// "10.0.2.2:8080" a few chars at a time, with no string made (<see cref="Print"/>, as IpAddress's), so
/// <c>Console.WriteLine(endPoint)</c> needs no heap; ToString makes a string (<see cref="Text"/>). A format a hole gives
/// changes nothing, as on .NET, where the struct has no formats.
/// </summary>
#pragma warning disable CS0660 // no Equals(object): see DateTime
[Substitute(typeof(ChipSharp.Hardware.IpEndPoint))]
internal readonly struct IpEndPoint
#pragma warning restore CS0660
{
    private readonly IpAddress _address;
    private readonly int _port;

    public IpEndPoint(IpAddress address, int port)
    {
        if (port < 0 || port > 65535)
        {
            Runtime.ThrowValue("A port is 0 to 65535.", "port", port);
        }

        _address = address;
        _port = port;
    }

    public IpAddress Address => _address;

    public int Port => _port;

    public bool Equals(IpEndPoint other) => _address == other._address && _port == other._port;

    public override int GetHashCode() => (int)_address.Value ^ _port;

    /// <summary>The text as a string. It makes a string: a heap.</summary>
    public override string ToString() => Text(default, 0, true);

    /// <summary>The text into <paramref name="destination"/>, with no heap: false and 0 when it does not fit.</summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        var text = DateTimeText.Into(destination);
        Write(ref text);
        text.Finish();
        return text.Result(out charsWritten);
    }

    public static bool operator ==(IpEndPoint left, IpEndPoint right) => left.Equals(right);

    public static bool operator !=(IpEndPoint left, IpEndPoint right) => !left.Equals(right);

    /// <summary>Printed text's hole of an end point, aligned, with no string made (see FormattedValues).</summary>
    internal void Print(ReadOnlySpan<char> format, int alignment, bool toString)
    {
        Span<char> buffer = stackalloc char[DateTimeText.PrintBuffer];
        var text = DateTimeText.Printing(buffer);
        text.Pad(alignment - Length());
        Write(ref text);
        text.PadTo(-alignment);
        text.Finish();
    }

    /// <summary>Kept text's hole of an end point, and ToString: the text as a string, aligned.</summary>
    internal string Text(ReadOnlySpan<char> format, int alignment, bool toString)
    {
        var length = Length();
        int width = alignment < 0 ? -alignment : alignment;
        var chars = new char[width > length ? width : length];
        var text = DateTimeText.Into(chars);
        text.Pad(alignment - length);
        Write(ref text);
        text.PadTo(-alignment);
        text.Finish();
        return new string(chars);
    }

    /// <summary>How many chars the text has: 9 to 21.</summary>
    private int Length()
    {
        var counted = DateTimeText.Counting();
        Write(ref counted);
        counted.Finish();
        return counted.Length;
    }

    /// <summary>The address's dotted form, a ':' and the port in decimal with no leading zeros.</summary>
    private void Write(ref DateTimeText text)
    {
        _address.Write(ref text);
        text.Append(':');
        var started = false;
        for (var power = 10000; power > 0; power /= 10)
        {
            var digit = _port / power % 10;
            if (digit != 0 || started || power == 1)
            {
                text.Append((char)('0' + digit));
                started = true;
            }
        }
    }
}
