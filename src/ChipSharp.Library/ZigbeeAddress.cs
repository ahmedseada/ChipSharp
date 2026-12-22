namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.ZigbeeAddress"/>: eight bytes in two uints, as the runtime hands them
/// over. Printed text writes "00:12:4b:00:1c:a1:b2:c3" a few chars at a time, with no string made (<see cref="Print"/>, as
/// MacAddress's); ToString makes a string (<see cref="Text"/>).
/// </summary>
#pragma warning disable CS0660 // no Equals(object): see DateTime
[Substitute(typeof(ChipSharp.Hardware.ZigbeeAddress))]
internal readonly struct ZigbeeAddress
#pragma warning restore CS0660
{
    /// <summary>How many chars the text has: always 23.</summary>
    private const int Length = 23;

    private readonly uint _high;
    private readonly uint _low;

    public ZigbeeAddress(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 8)
        {
            Runtime.Throw("System.ArgumentException", "A Zigbee address has 8 bytes.", "bytes");
        }

        _high = (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
        _low = (uint)bytes[4] << 24 | (uint)bytes[5] << 16 | (uint)bytes[6] << 8 | bytes[7];
    }

    /// <summary>The address of two times four bytes, the first in the highest 8 bits.</summary>
    internal ZigbeeAddress(uint high, uint low)
    {
        _high = high;
        _low = low;
    }

    public bool Equals(ZigbeeAddress other) => _high == other._high && _low == other._low;

    public override int GetHashCode() => (int)(_high ^ _low);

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

    public static bool operator ==(ZigbeeAddress left, ZigbeeAddress right) => left.Equals(right);

    public static bool operator !=(ZigbeeAddress left, ZigbeeAddress right) => !left.Equals(right);

    /// <summary>Printed text's hole of an address, aligned, with no string made (see FormattedValues).</summary>
    internal void Print(ReadOnlySpan<char> format, int alignment, bool toString)
    {
        Span<char> buffer = stackalloc char[DateTimeText.PrintBuffer];
        var text = DateTimeText.Printing(buffer);
        text.Pad(alignment - Length);
        Write(ref text);
        text.PadTo(-alignment);
        text.Finish();
    }

    /// <summary>Kept text's hole of an address, and ToString: the text as a string, aligned.</summary>
    internal string Text(ReadOnlySpan<char> format, int alignment, bool toString)
    {
        int width = alignment < 0 ? -alignment : alignment;
        var chars = new char[width > Length ? width : Length];
        var text = DateTimeText.Into(chars);
        text.Pad(alignment - Length);
        Write(ref text);
        text.PadTo(-alignment);
        text.Finish();
        return new string(chars);
    }

    /// <summary>The eight bytes as pairs of lower-case hex digits, a ':' between.</summary>
    private void Write(ref DateTimeText text)
    {
        for (var i = 0; i < 8; i++)
        {
            var value = (int)((i < 4 ? _high : _low) >> (24 - (i & 3) * 8) & 255);
            text.Append(Hex(value >> 4));
            text.Append(Hex(value & 15));
            if (i < 7)
            {
                text.Append(':');
            }
        }
    }

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
