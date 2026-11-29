namespace ChipSharp.Hardware;

/// <summary>
/// An IPv4 address, e.g. 192.168.1.42 (<see cref="Wifi.Address"/>): its four bytes in one uint, the first in the
/// highest 8 bits. <c>Console.WriteLine(address)</c> and <c>$"{address}"</c> print it in its dotted form, with no heap;
/// <see cref="ToString"/> makes the same text as a string (which needs one), <see cref="TryFormat"/> writes it into a
/// span (for an LCD's line, say). <c>default</c> is <see cref="None"/>, 0.0.0.0: no address.
/// </summary>
/// <remarks>
/// A struct of 4 bytes: it costs a program nothing it does not use, and a chip without Wi-Fi may have it too (for a
/// modem's address). Its members work on .NET as well.
/// </remarks>
public readonly struct IpAddress
{
    private readonly uint _value;

    /// <summary>The address whose four bytes are <paramref name="value"/>'s, the first in its highest 8 bits: 0xC0A8012A is 192.168.1.42.</summary>
    public IpAddress(uint value) => _value = value;

    /// <summary>The address <paramref name="first"/>.<paramref name="second"/>.<paramref name="third"/>.<paramref name="fourth"/>: <c>new IpAddress(192, 168, 1, 42)</c>.</summary>
    public IpAddress(byte first, byte second, byte third, byte fourth) =>
        _value = (uint)first << 24 | (uint)second << 16 | (uint)third << 8 | fourth;

    /// <summary>0.0.0.0: no address (<see cref="Wifi.Address"/> while not connected).</summary>
    public static IpAddress None => default;

    /// <summary>The four bytes, the first in the highest 8 bits: 192.168.1.42 is 0xC0A8012A.</summary>
    public uint Value => _value;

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
