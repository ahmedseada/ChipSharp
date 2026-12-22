namespace ChipSharp.Hardware;

/// <summary>
/// An IPv4 address and a port, e.g. 10.0.2.2:8080: where a UDP datagram goes (<see cref="Net.Send"/>), where one came
/// from (<see cref="Net.Receive"/>), and the other end of a connection (<see cref="Net.Remote"/>).
/// <c>Console.WriteLine(endPoint)</c> and <c>$"{endPoint}"</c> print it so, with no heap; <see cref="ToString"/> makes the
/// same text as a string (which needs one), <see cref="TryFormat"/> writes it into a span. <c>default</c> is 0.0.0.0:0.
/// </summary>
/// <remarks>
/// A struct of 8 bytes: it costs a program nothing it does not use, and a chip without a network of its own may have it
/// too (for a modem's sockets). Its members work on .NET as well.
/// </remarks>
public readonly struct IpEndPoint
{
    private readonly IpAddress _address;
    private readonly int _port;

    /// <summary>The end point <paramref name="address"/>:<paramref name="port"/>: <c>new IpEndPoint(new IpAddress(10, 0, 2, 2), 8080)</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is not 0 to 65535.</exception>
    public IpEndPoint(IpAddress address, int port)
    {
        if (port < 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "A port is 0 to 65535.");
        }

        _address = address;
        _port = port;
    }

    /// <summary>The address.</summary>
    public IpAddress Address => _address;

    /// <summary>The port, 0 to 65535.</summary>
    public int Port => _port;

    /// <summary>True when both are the same address and port.</summary>
    public bool Equals(IpEndPoint other) => _address == other._address && _port == other._port;

    /// <summary>True when <paramref name="obj"/> is the same address and port (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is IpEndPoint other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)_address.Value ^ _port;

    /// <summary>The address in its dotted form, a colon and the port, e.g. "10.0.2.2:8080": 9 to 21 characters.</summary>
    public override string ToString()
    {
        Span<char> text = stackalloc char[21];
        TryFormat(text, out var length);
        return new string(text[..length]);
    }

    /// <summary>
    /// Writes the text of <see cref="ToString"/> into <paramref name="destination"/>: true, and the characters it took,
    /// when it fits (21 always do); else false and 0.
    /// </summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        Span<char> text = stackalloc char[21];
        _address.TryFormat(text, out var length);
        text[length++] = ':';
        Span<char> digits = stackalloc char[5];
        var count = 0;
        var port = _port;
        do
        {
            digits[count++] = (char)('0' + port % 10);
            port /= 10;
        }
        while (port > 0);

        while (count > 0)
        {
            text[length++] = digits[--count];
        }

        if (length > destination.Length)
        {
            charsWritten = 0;
            return false;
        }

        text[..length].CopyTo(destination);
        charsWritten = length;
        return true;
    }

    /// <summary>True when both are the same address and port.</summary>
    public static bool operator ==(IpEndPoint left, IpEndPoint right) => left.Equals(right);

    /// <summary>True when the address or the port differs.</summary>
    public static bool operator !=(IpEndPoint left, IpEndPoint right) => !left.Equals(right);
}
