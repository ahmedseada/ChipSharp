namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Ipv6Address"/>: 16 bytes in four uints, as the runtime takes and gives
/// them (<see cref="First"/> to <see cref="Fourth"/>: Thread's addresses). Printed text writes it a few chars at a time,
/// with no string made (<see cref="Print"/>, as IpAddress's); ToString makes a string (<see cref="Text"/>).
/// </summary>
#pragma warning disable CS0660 // no Equals(object): see DateTime
[Substitute(typeof(ChipSharp.Hardware.Ipv6Address))]
internal readonly struct Ipv6Address
#pragma warning restore CS0660
{
    public const int MaxTextLength = 39;

    public const int ByteLength = 16;

    private readonly uint _first;
    private readonly uint _second;
    private readonly uint _third;
    private readonly uint _fourth;

    public Ipv6Address(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteLength)
        {
            Runtime.Throw("System.ArgumentException", "An IPv6 address has 16 bytes.", "bytes");
        }

        _first = Part(bytes, 0);
        _second = Part(bytes, 4);
        _third = Part(bytes, 8);
        _fourth = Part(bytes, 12);
    }

    /// <summary>The address of four parts, four bytes each, the first in the highest 8 bits: as the runtime hands them over.</summary>
    internal Ipv6Address(uint first, uint second, uint third, uint fourth)
    {
        _first = first;
        _second = second;
        _third = third;
        _fourth = fourth;
    }

    public static Ipv6Address None => default;

    // multicast, well known, realm-local scope: ChipSharp.Hardware's says where from
    public static Ipv6Address AllNodes => new(0xFF03_0000, 0, 0, 1);

    public static Ipv6Address AllRouters => new(0xFF03_0000, 0, 0, 2);

    /// <summary>Bytes 0 to 3, the first in the highest 8 bits: what the runtime takes as an address's first part.</summary>
    internal uint First => _first;

    /// <summary>Bytes 4 to 7.</summary>
    internal uint Second => _second;

    /// <summary>Bytes 8 to 11.</summary>
    internal uint Third => _third;

    /// <summary>Bytes 12 to 15.</summary>
    internal uint Fourth => _fourth;

    /// <summary>Eight groups of hex digits between colons, or fewer and "::": as ChipSharp.Hardware's (the same code).</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out Ipv6Address address)
    {
        address = default;
        Span<ushort> groups = stackalloc ushort[8];
        var count = 0;
        var gap = -1; // how many groups come before the two colons
        var i = 0;
        if (text.Length >= 2 && text[0] == ':' && text[1] == ':')
        {
            gap = 0;
            i = 2;
        }

        while (i < text.Length)
        {
            var value = 0;
            var digits = 0;
            while (i < text.Length)
            {
                var digit = Digit(text[i]);
                if (digit < 0)
                {
                    break;
                }

                value = value << 4 | digit;
                digits++;
                i++;
                if (digits > 4)
                {
                    return false;
                }
            }

            if (digits == 0 || count == 8)
            {
                return false;
            }

            groups[count++] = (ushort)value;
            if (i == text.Length)
            {
                break;
            }

            if (text[i++] != ':' || i == text.Length)
            {
                return false; // another character, or a colon at the end
            }

            if (text[i] == ':')
            {
                if (gap >= 0)
                {
                    return false; // two colons a second time
                }

                gap = count;
                i++;
            }
        }

        if (gap < 0 ? count != 8 : count == 8)
        {
            return false;
        }

        if (gap >= 0)
        {
            // the groups after the two colons go to the end, zeros between
            var after = count - gap;
            for (var k = 0; k < after; k++)
            {
                groups[7 - k] = groups[count - 1 - k];
            }

            for (var k = gap; k < 8 - after; k++)
            {
                groups[k] = 0;
            }
        }

        address = new Ipv6Address((uint)groups[0] << 16 | groups[1], (uint)groups[2] << 16 | groups[3],
            (uint)groups[4] << 16 | groups[5], (uint)groups[6] << 16 | groups[7]);
        return true;
    }

    public bool TryWriteBytes(Span<byte> destination)
    {
        if (destination.Length < ByteLength)
        {
            return false;
        }

        for (var i = 0; i < ByteLength; i++)
        {
            destination[i] = (byte)(Group(i >> 1) >> ((i & 1) == 0 ? 8 : 0));
        }

        return true;
    }

    public bool Equals(Ipv6Address other) =>
        _first == other._first && _second == other._second && _third == other._third && _fourth == other._fourth;

    public override int GetHashCode() => (int)(_first ^ _second ^ _third ^ _fourth);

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

    public static bool operator ==(Ipv6Address left, Ipv6Address right) => left.Equals(right);

    public static bool operator !=(Ipv6Address left, Ipv6Address right) => !left.Equals(right);

    /// <summary>Printed text's hole of an address, aligned, with no string made (see FormattedValues).</summary>
    internal void Print(ReadOnlySpan<char> format, int alignment, bool toString)
    {
        Span<char> buffer = stackalloc char[DateTimeText.PrintBuffer];
        var text = DateTimeText.Printing(buffer);
        text.Pad(alignment - Length());
        Write(ref text);
        text.PadTo(-alignment);
        text.Finish();
    }

    /// <summary>Kept text's hole of an address, and ToString: the text as a string, aligned.</summary>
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

    /// <summary>How many chars the text has: 2 to 39.</summary>
    private int Length()
    {
        var counted = DateTimeText.Counting();
        Write(ref counted);
        counted.Finish();
        return counted.Length;
    }

    /// <summary>RFC 5952's text: lower-case groups with no zeros in front, the longest run of zero groups as "::".</summary>
    private void Write(ref DateTimeText text)
    {
        // the longest run of two or more zero groups, the first of the longest
        var start = -1;
        var end = -1;
        for (var i = 0; i < 8; i++)
        {
            var from = i;
            while (i < 8 && Group(i) == 0)
            {
                i++;
            }

            if (i - from > 1 && i - from > end - start)
            {
                start = from;
                end = i;
            }
        }

        for (var i = 0; i < 8; i++)
        {
            if (i == start)
            {
                // a colon here and the one before the next group (or the text's last)
                text.Append(':');
                if (end == 8)
                {
                    text.Append(':');
                }

                i = end - 1;
                continue;
            }

            if (i > 0)
            {
                text.Append(':');
            }

            var group = Group(i);
            for (var shift = group >= 0x1000 ? 12 : group >= 0x100 ? 8 : group >= 0x10 ? 4 : 0; shift >= 0; shift -= 4)
            {
                text.Append(Hex(group >> shift & 15));
            }
        }
    }

    /// <summary>The group <paramref name="index"/> of the eight, two bytes each.</summary>
    private int Group(int index)
    {
        var part = index < 2 ? _first : index < 4 ? _second : index < 6 ? _third : _fourth;
        return (int)(part >> ((index & 1) == 0 ? 16 : 0) & 0xFFFF);
    }

    /// <summary>The four bytes from <paramref name="at"/> on, the first in the highest 8 bits.</summary>
    private static uint Part(ReadOnlySpan<byte> bytes, int at) =>
        (uint)bytes[at] << 24 | (uint)bytes[at + 1] << 16 | (uint)bytes[at + 2] << 8 | bytes[at + 3];

    /// <summary>The value of the hex digit <paramref name="c"/>, either case; -1 for any other char.</summary>
    private static int Digit(char c) =>
        c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

    /// <summary>The lower-case hex digit of <paramref name="value"/>, 0 to 15.</summary>
    private static char Hex(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
