namespace ChipSharp.Hardware;

/// <summary>
/// A device's MAC address, six bytes, e.g. 24:0a:c4:12:34:56: an ESP-NOW peer (<see cref="EspNow.Send"/>,
/// <see cref="EspNow.Receive"/>) and the chip's own (<see cref="EspNow.Address"/>). <c>Console.WriteLine(mac)</c> and
/// <c>$"{mac}"</c> print it so, in lower case as ESP-IDF prints one, with no heap; <see cref="ToString"/> makes the same
/// text as a string (which needs one), <see cref="TryFormat"/> writes it into a span. <c>default</c> is 00:00:00:00:00:00.
/// </summary>
/// <remarks>Its members work on .NET as well.</remarks>
public readonly struct MacAddress
{
    private readonly ushort _high;
    private readonly uint _low;

    /// <summary>
    /// The address <paramref name="first"/>:<paramref name="second"/>:...:<paramref name="sixth"/>, the bytes in the
    /// order it is written: <c>new MacAddress(36, 10, 196, 18, 52, 86)</c> is 24:0a:c4:12:34:56.
    /// </summary>
    public MacAddress(byte first, byte second, byte third, byte fourth, byte fifth, byte sixth)
    {
        _high = (ushort)(first << 8 | second);
        _low = (uint)third << 24 | (uint)fourth << 16 | (uint)fifth << 8 | sixth;
    }

    /// <summary>ff:ff:ff:ff:ff:ff: every device in reach, for an ESP-NOW message to all (which nobody acknowledges).</summary>
    public static MacAddress Broadcast => new(255, 255, 255, 255, 255, 255);

    /// <summary>
    /// Reads an address written as six pairs of hex digits, either case, between colons or between hyphens
    /// ("24:0A:C4:12:34:56", "24-0a-c4-12-34-56"): true, and the address, when <paramref name="text"/> is one; else false
    /// and <c>default</c>. One kind of separator throughout; nothing else, no spaces; null is false.
    /// </summary>
    public static bool TryParse(string text, out MacAddress mac)
    {
        mac = default;
        if (text is null || text.Length != 17)
        {
            return false;
        }

        var separator = text[2];
        if (separator != ':' && separator != '-')
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[6];
        for (var i = 0; i < 6; i++)
        {
            var high = Digit(text[i * 3]);
            var low = Digit(text[i * 3 + 1]);
            if (high < 0 || low < 0 || (i < 5 && text[i * 3 + 2] != separator))
            {
                return false;
            }

            bytes[i] = (byte)(high << 4 | low);
        }

        mac = new MacAddress(bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5]);
        return true;
    }

    /// <summary>True when both are the same address.</summary>
    public bool Equals(MacAddress other) => _high == other._high && _low == other._low;

    /// <summary>True when <paramref name="obj"/> is the same address (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is MacAddress other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)_low ^ _high << 16;

    /// <summary>The six bytes as pairs of lower-case hex digits between colons, e.g. "24:0a:c4:12:34:56": 17 characters.</summary>
    public override string ToString()
    {
        Span<char> text = stackalloc char[17];
        TryFormat(text, out var length);
        return new string(text[..length]);
    }

    /// <summary>
    /// Writes the text of <see cref="ToString"/> into <paramref name="destination"/>: true, and the 17 characters it took,
    /// when they fit; else false and 0.
    /// </summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        if (destination.Length < 17)
        {
            charsWritten = 0;
            return false;
        }

        for (var i = 0; i < 6; i++)
        {
            var value = i < 2 ? _high >> (8 - i * 8) & 255 : (int)(_low >> (40 - i * 8) & 255);
            destination[i * 3] = Hex(value >> 4);
            destination[i * 3 + 1] = Hex(value & 15);
            if (i < 5)
            {
                destination[i * 3 + 2] = ':';
            }
        }

        charsWritten = 17;
        return true;
    }

    /// <summary>True when both are the same address.</summary>
    public static bool operator ==(MacAddress left, MacAddress right) => left.Equals(right);

    /// <summary>True when they are different addresses.</summary>
    public static bool operator !=(MacAddress left, MacAddress right) => !left.Equals(right);

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Digit(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
