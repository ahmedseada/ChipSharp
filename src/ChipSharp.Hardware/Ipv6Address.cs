namespace ChipSharp.Hardware;

/// <summary>
/// An IPv6 address, 16 bytes: a board of a Thread network (<see cref="ThreadNetwork.Address"/>, <see cref="ThreadNetwork.Send"/>,
/// <see cref="ThreadNetwork.Receive(Span{byte}, out Ipv6Address)"/>), or all of them at once (<see cref="AllNodes"/>,
/// <see cref="AllRouters"/>), so a program needs no address written out. <c>Console.WriteLine(address)</c> and
/// <c>$"{address}"</c> print it, with no heap; <see cref="ToString"/> makes the same text as a string (which needs one),
/// <see cref="TryFormat"/> writes it into a span. <c>default</c> is <see cref="None"/>, no address.
/// <code>
/// Console.WriteLine(ThreadNetwork.Address);                    // this board's, to type in on another one
///
/// Span&lt;byte&gt; message = stackalloc byte[32];
/// if (ThreadNetwork.Receive(message, out var from) >= 0)
///     ThreadNetwork.Send(from, 5683, "got it"u8);              // back to the board it came from
/// </code>
/// </summary>
/// <remarks>
/// The text is the one RFC 5952 recommends, which .NET's IPAddress prints too: eight groups of hex digits between colons,
/// in lower case, no zeros in front, and the longest run of zero groups as two colons. A struct of 16 bytes that costs a
/// program nothing it does not use, on any chip. Its members work on .NET as well. The IPv4 one is <see cref="IpAddress"/>.
/// </remarks>
public readonly struct Ipv6Address
{
    /// <summary>The most characters an address's text has: eight groups of four digits and the seven colons between.</summary>
    public const int MaxTextLength = 39;

    /// <summary>How many bytes an address has.</summary>
    public const int ByteLength = 16;

    // the 16 bytes, four in each, the first in the highest 8 bits
    private readonly uint _first;
    private readonly uint _second;
    private readonly uint _third;
    private readonly uint _fourth;

    /// <summary>
    /// The address whose 16 bytes are <paramref name="bytes"/>, in the order they are sent (as <see cref="TryWriteBytes"/>
    /// writes them: into Storage, say, to know a board again after a restart). Another number of bytes is an
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public Ipv6Address(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteLength)
        {
            throw new ArgumentException("An IPv6 address has 16 bytes.", nameof(bytes));
        }

        _first = Part(bytes, 0);
        _second = Part(bytes, 4);
        _third = Part(bytes, 8);
        _fourth = Part(bytes, 12);
    }

    private Ipv6Address(uint first, uint second, uint third, uint fourth)
    {
        _first = first;
        _second = second;
        _third = third;
        _fourth = fourth;
    }

    /// <summary>No address: all zeros, <c>default</c> (<see cref="ThreadNetwork.Address"/> before the board joined).</summary>
    public static Ipv6Address None => default;

    /// <summary>
    /// Every board of the Thread network whose radio is always on, however many boards away: the realm-local all-nodes
    /// address. A <see cref="ThreadRole.SleepyEndDevice"/> does not hear it: send to its own address.
    /// </summary>
    public static Ipv6Address AllNodes => new(MeshGroup, 0, 0, 1);

    /// <summary>Every router of the Thread network: the realm-local all-routers address.</summary>
    public static Ipv6Address AllRouters => new(MeshGroup, 0, 0, 2);

    /// <summary>
    /// The first four bytes of a group address that reaches the whole mesh: multicast, well known, realm-local scope
    /// (RFC 4291, 2.7; RFC 7346, 2: scope 3, which is a Thread network's mesh; RFC 4291, 2.7.1: group 1 all nodes, 2 all
    /// routers).
    /// </summary>
    private const uint MeshGroup = 0xFF03_0000;

    /// <summary>
    /// Reads an address as text, e.g. what another board printed and someone typed in: true, and the address, when
    /// <paramref name="text"/> is one; else false and <see cref="None"/>. Eight groups of 1 to 4 hex digits, either case,
    /// between colons, two colons once for one or more groups of zeros. Nothing else: no spaces, no zone, port or
    /// brackets, no ending written as an IPv4 address. A string fits here too (null is false).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> text, out Ipv6Address address)
    {
        address = None;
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
            while (i < text.Length && Digit(text[i]) is var digit and >= 0)
            {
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

    /// <summary>
    /// Writes the 16 bytes, in the order they are sent, into <paramref name="destination"/>: true when they fit, else
    /// false and nothing written.
    /// </summary>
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

    /// <summary>True when both are the same address.</summary>
    public bool Equals(Ipv6Address other) =>
        _first == other._first && _second == other._second && _third == other._third && _fourth == other._fourth;

    /// <summary>True when <paramref name="obj"/> is the same address (on .NET; a ChipSharp program compares two with ==).</summary>
    public override bool Equals(object? obj) => obj is Ipv6Address other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)(_first ^ _second ^ _third ^ _fourth);

    /// <summary>The address as text (see the remarks), at most <see cref="MaxTextLength"/> characters.</summary>
    public override string ToString()
    {
        Span<char> text = stackalloc char[MaxTextLength];
        TryFormat(text, out var length);
        return new string(text[..length]);
    }

    /// <summary>
    /// Writes the text of <see cref="ToString"/> into <paramref name="destination"/>: true, and how many characters it
    /// took, when they fit; else false and 0. <see cref="MaxTextLength"/> characters are always enough.
    /// </summary>
    public bool TryFormat(Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        var (start, end) = Zeros();
        var count = 0;
        for (var i = 0; i < 8; i++)
        {
            if (i == start)
            {
                // the run of zeros: a colon here and the one before the next group (or the text's last)
                if (!Put(destination, ref count, ':') || (end == 8 && !Put(destination, ref count, ':')))
                {
                    return false;
                }

                i = end - 1;
                continue;
            }

            if (i > 0 && !Put(destination, ref count, ':'))
            {
                return false;
            }

            var group = Group(i);
            for (var shift = group >= 0x1000 ? 12 : group >= 0x100 ? 8 : group >= 0x10 ? 4 : 0; shift >= 0; shift -= 4)
            {
                if (!Put(destination, ref count, Hex(group >> shift & 15)))
                {
                    return false;
                }
            }
        }

        charsWritten = count;
        return true;
    }

    /// <summary>True when both are the same address.</summary>
    public static bool operator ==(Ipv6Address left, Ipv6Address right) => left.Equals(right);

    /// <summary>True when they are different addresses.</summary>
    public static bool operator !=(Ipv6Address left, Ipv6Address right) => !left.Equals(right);

    /// <summary>The group <paramref name="index"/> of the eight, two bytes each.</summary>
    private int Group(int index)
    {
        var part = index < 2 ? _first : index < 4 ? _second : index < 6 ? _third : _fourth;
        return (int)(part >> ((index & 1) == 0 ? 16 : 0) & 0xFFFF);
    }

    /// <summary>The longest run of two or more zero groups, the first of the longest: from Start up to End; -1 and -1 without one.</summary>
    private (int Start, int End) Zeros()
    {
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

        return (start, end);
    }

    private static bool Put(Span<char> destination, ref int count, char c)
    {
        if (count == destination.Length)
        {
            return false;
        }

        destination[count++] = c;
        return true;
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
