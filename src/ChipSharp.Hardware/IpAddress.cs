namespace ChipSharp.Hardware;

/// <summary>
/// An IPv4 address, e.g. 192.168.1.42 (<see cref="Wifi.Address"/>): its four bytes in one uint, the first in the
/// highest 8 bits. <c>Console.WriteLine(address)</c> and <c>$"{address}"</c> print it in its dotted form, with no heap;
/// <see cref="ToString"/> makes the same text as a string (which needs one), <see cref="TryFormat"/> writes it into a
/// span (for an LCD's line, say). <c>default</c> is <see cref="None"/>, 0.0.0.0: no address.
/// </summary>
/// <remarks>
/// A struct of 4 bytes: it costs a program nothing it does not use, and a chip without Wi-Fi may have it too (for a
/// modem's address). Its members work on .NET as well. With a port it is an <see cref="IpEndPoint"/>.
/// </remarks>
public readonly struct IpAddress
{
    private readonly uint _value;

    /// <summary>The address whose four bytes are <paramref name="value"/>'s, the first in its highest 8 bits: 3232235818 is 192.168.1.42.</summary>
    public IpAddress(uint value) => _value = value;

    /// <summary>The address <paramref name="first"/>.<paramref name="second"/>.<paramref name="third"/>.<paramref name="fourth"/>: <c>new IpAddress(192, 168, 1, 42)</c>.</summary>
    public IpAddress(byte first, byte second, byte third, byte fourth) =>
        _value = (uint)first << 24 | (uint)second << 16 | (uint)third << 8 | fourth;

    /// <summary>0.0.0.0: no address (<see cref="Wifi.Address"/> while not connected).</summary>
    public static IpAddress None => default;

    /// <summary>127.0.0.1: this device itself (the loopback; on the PC, the PC's own servers).</summary>
    public static IpAddress Loopback => new(127, 0, 0, 1);

    /// <summary>255.255.255.255: every device of the local network, for a UDP datagram (<see cref="Net.Send"/>).</summary>
    public static IpAddress Broadcast => new(255, 255, 255, 255);

    /// <summary>The four bytes, the first in the highest 8 bits: 192.168.1.42 is 3232235818.</summary>
    public uint Value => _value;

    /// <summary>
    /// Reads an address in its dotted form, four decimal numbers of 0 to 255 between dots ("192.168.1.42"): true, and
    /// the address, when <paramref name="text"/> is one; else false and <see cref="None"/>. Nothing else is taken: no
    /// spaces, no names, no fewer or more numbers, no number above 255 or of more than 3 digits; null is false.
    /// </summary>
    public static bool TryParse(string text, out IpAddress address)
    {
        address = None;
        if (text is null)
        {
            return false;
        }

        uint value = 0;
        var part = 0;
        var digits = 0;
        var dots = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c >= '0' && c <= '9')
            {
                part = part * 10 + (c - '0');
                digits++;
                if (digits > 3 || part > 255)
                {
                    return false;
                }
            }
            else if (c == '.' && digits > 0 && dots < 3)
            {
                value = value << 8 | (uint)part;
                part = 0;
                digits = 0;
                dots++;
            }
            else
            {
                return false;
            }
        }

        if (digits == 0 || dots != 3)
        {
            return false;
        }

        address = new IpAddress(value << 8 | (uint)part);
        return true;
    }

    /// <summary>True when both are the same address.</summary>
    public bool Equals(IpAddress other) => _value == other._value;

    /// <summary>True when <paramref name="obj"/> is the same address (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is IpAddress other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)_value;

    /// <summary>The dotted form, e.g. "192.168.1.42": 7 to 15 characters.</summary>
    public override string ToString()
    {
        Span<char> text = stackalloc char[15];
        TryFormat(text, out var length);
        return new string(text[..length]);
    }

    /// <summary>
    /// Writes the dotted form into <paramref name="destination"/>: true, and the characters it took, when it fits (15
    /// always do); else false and 0.
    /// </summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        Span<char> text = stackalloc char[15];
        var length = 0;
        for (var shift = 24; shift >= 0; shift -= 8)
        {
            var part = (_value >> shift) & 0xFF;
            if (part >= 100)
            {
                text[length++] = (char)('0' + part / 100);
            }

            if (part >= 10)
            {
                text[length++] = (char)('0' + part / 10 % 10);
            }

            text[length++] = (char)('0' + part % 10);
            if (shift > 0)
            {
                text[length++] = '.';
            }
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

    /// <summary>True when both are the same address.</summary>
    public static bool operator ==(IpAddress left, IpAddress right) => left._value == right._value;

    /// <summary>True when they are different addresses.</summary>
    public static bool operator !=(IpAddress left, IpAddress right) => left._value != right._value;
}
