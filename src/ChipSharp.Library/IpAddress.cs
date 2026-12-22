namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.IpAddress"/>: the same one uint, the first byte in its highest 8
/// bits. Printed text writes its dotted form a few chars at a time, with no string made (<see cref="Print"/>, as
/// DateTime's), so <c>Console.WriteLine(Wifi.Address)</c> needs no heap; ToString makes a string (<see cref="Text"/>).
/// A format a hole gives (<c>$"{address:X}"</c>) changes nothing, as on .NET, where the struct has no formats.
/// </summary>
#pragma warning disable CS0660 // no Equals(object): see DateTime
[Substitute(typeof(ChipSharp.Hardware.IpAddress))]
internal readonly struct IpAddress
#pragma warning restore CS0660
{
    private readonly uint _value;

    public IpAddress(uint value) => _value = value;

    public IpAddress(byte first, byte second, byte third, byte fourth) =>
        _value = (uint)first << 24 | (uint)second << 16 | (uint)third << 8 | fourth;

    public static IpAddress None => default;

    public static IpAddress Loopback => new(127, 0, 0, 1);

    public static IpAddress Broadcast => new(255, 255, 255, 255);

    public uint Value => _value;

    /// <summary>Four decimal numbers of 0 to 255 between dots, nothing else: as ChipSharp.Hardware's (the same code).</summary>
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

    public bool Equals(IpAddress other) => _value == other._value;

    public override int GetHashCode() => (int)_value;

    /// <summary>The dotted form as a string. It makes a string: a heap.</summary>
    public override string ToString() => Text(default, 0, true);

    /// <summary>The dotted form into <paramref name="destination"/>, with no heap: false and 0 when it does not fit.</summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        var text = DateTimeText.Into(destination);
        Write(ref text);
        text.Finish();
        return text.Result(out charsWritten);
    }

    public static bool operator ==(IpAddress left, IpAddress right) => left._value == right._value;

    public static bool operator !=(IpAddress left, IpAddress right) => left._value != right._value;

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

    /// <summary>How many chars the dotted form has: 7 to 15.</summary>
    private int Length()
    {
        var counted = DateTimeText.Counting();
        Write(ref counted);
        counted.Finish();
        return counted.Length;
    }

    /// <summary>The dotted form: each byte in decimal with no leading zeros, a '.' between (IpEndPoint's text too).</summary>
    internal void Write(ref DateTimeText text)
    {
        for (var shift = 24; shift >= 0; shift -= 8)
        {
            var part = (_value >> shift) & 0xFF;
            if (part >= 100)
            {
                text.Append((char)('0' + part / 100));
            }

            if (part >= 10)
            {
                text.Append((char)('0' + part / 10 % 10));
            }

            text.Append((char)('0' + part % 10));
            if (shift > 0)
            {
                text.Append('.');
            }
        }
    }
}
