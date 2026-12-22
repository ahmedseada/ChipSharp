namespace ChipSharp.Hardware;

/// <summary>
/// A Zigbee device's own address (its IEEE address), eight bytes, e.g. 00:12:4b:00:1c:a1:b2:c3: this board's is
/// <see cref="Zigbee.Address"/>, and whoever runs the network enters it beside the board's install code.
/// <c>Console.WriteLine(address)</c> and <c>$"{address}"</c> print it so, in lower case, with no heap;
/// <see cref="ToString"/> makes the same text as a string (which needs one), <see cref="TryFormat"/> writes it into a span.
/// <c>default</c> is all zeros, which no device has.
/// </summary>
/// <remarks>Its members work on .NET as well.</remarks>
public readonly struct ZigbeeAddress
{
    /// <summary>The characters of the text: eight pairs of digits, and a colon between two.</summary>
    private const int Length = 23;

    private readonly uint _high;
    private readonly uint _low;

    /// <summary>
    /// The address of these eight bytes, in the order it is written. A span of another length stops the program with an
    /// <see cref="ArgumentException"/>'s message.
    /// </summary>
    public ZigbeeAddress(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 8)
        {
            throw new ArgumentException("A Zigbee address has 8 bytes.", nameof(bytes));
        }

        _high = (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
        _low = (uint)bytes[4] << 24 | (uint)bytes[5] << 16 | (uint)bytes[6] << 8 | bytes[7];
    }

    /// <summary>True when both are the same address.</summary>
    public bool Equals(ZigbeeAddress other) => _high == other._high && _low == other._low;

    /// <summary>True when <paramref name="obj"/> is the same address (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is ZigbeeAddress other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)(_high ^ _low);

    /// <summary>
    /// The eight bytes as pairs of lower-case hex digits between colons, e.g. "00:12:4b:00:1c:a1:b2:c3": 23 characters.
    /// </summary>
    public override string ToString()
    {
        Span<char> text = stackalloc char[Length];
        TryFormat(text, out var length);
        return new string(text[..length]);
    }

    /// <summary>
    /// Writes the text of <see cref="ToString"/> into <paramref name="destination"/>: true, and the 23 characters it took,
    /// when they fit; else false and 0.
    /// </summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        if (destination.Length < Length)
        {
            charsWritten = 0;
            return false;
        }

        for (var i = 0; i < 8; i++)
        {
            var value = (int)((i < 4 ? _high : _low) >> (24 - (i & 3) * 8) & 255);
            destination[i * 3] = Hex(value >> 4);
            destination[i * 3 + 1] = Hex(value & 15);
            if (i < 7)
            {
                destination[i * 3 + 2] = ':';
            }
        }

        charsWritten = Length;
        return true;
    }

    /// <summary>True when both are the same address.</summary>
    public static bool operator ==(ZigbeeAddress left, ZigbeeAddress right) => left.Equals(right);

    /// <summary>True when they are different addresses.</summary>
    public static bool operator !=(ZigbeeAddress left, ZigbeeAddress right) => !left.Equals(right);

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
