namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.MacAddress"/>: six bytes, the first two in a ushort and the last four
/// in a uint, as the runtime hands them over (<see cref="High"/>, <see cref="Low"/>: ESP-NOW's peer and sender). Printed
/// text writes "24:0a:c4:12:34:56" a few chars at a time, with no string made (<see cref="Print"/>, as IpAddress's);
/// ToString makes a string (<see cref="Text"/>).
/// </summary>
#pragma warning disable CS0660 // no Equals(object): see DateTime
[Substitute(typeof(ChipSharp.Hardware.MacAddress))]
internal readonly struct MacAddress
#pragma warning restore CS0660
{
    private readonly ushort _high;
    private readonly uint _low;

    public MacAddress(byte first, byte second, byte third, byte fourth, byte fifth, byte sixth)
    {
        _high = (ushort)(first << 8 | second);
        _low = (uint)third << 24 | (uint)fourth << 16 | (uint)fifth << 8 | sixth;
    }

    /// <summary>The address whose first two bytes are <paramref name="high"/>'s low 16 bits and last four <paramref name="low"/>'s.</summary>
    internal MacAddress(int high, uint low)
    {
        _high = (ushort)high;
        _low = low;
    }

    public static MacAddress Broadcast => new(255, 255, 255, 255, 255, 255);

    /// <summary>The first two bytes, the first in bits 8-15: what the runtime takes as a peer's high part.</summary>
    internal int High => _high;

    /// <summary>The last four bytes, the third in the highest 8 bits: the runtime's low part.</summary>
    internal uint Low => _low;

    /// <summary>Six pairs of hex digits between ':' or between '-': as ChipSharp.Hardware's (the same code).</summary>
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

    public bool Equals(MacAddress other) => _high == other._high && _low == other._low;

    public override int GetHashCode() => (int)_low ^ _high << 16;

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

    public static bool operator ==(MacAddress left, MacAddress right) => left.Equals(right);

    public static bool operator !=(MacAddress left, MacAddress right) => !left.Equals(right);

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

    /// <summary>How many chars the text has: always 17.</summary>
    private const int Length = 17;

    /// <summary>The six bytes as pairs of lower-case hex digits, a ':' between.</summary>
    private void Write(ref DateTimeText text)
    {
        for (var i = 0; i < 6; i++)
        {
            var value = i < 2 ? _high >> (8 - i * 8) & 255 : (int)(_low >> (40 - i * 8) & 255);
            text.Append(Hex(value >> 4));
            text.Append(Hex(value & 15));
            if (i < 5)
            {
                text.Append(':');
            }
        }
    }

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Digit(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
