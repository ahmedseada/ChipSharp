namespace ChipSharp.Components;

/// <summary>
/// What the cores of the serial Bluetooth modules share (<see cref="Hm10Core{TPort, TPins}"/>,
/// <see cref="Hc05Core{TPort, TPins}"/>, <see cref="Hc06Core{TPort, TPins}"/>): the port and the pins, a clock made of the
/// waits, the commands' bytes, and the readers of the three kinds of reply the modules give: a reply with no line end
/// (the HM-10's <c>OK+Set:1</c>, the HC-06's <c>OKsetname</c>), an address in such a reply, and lines ending in CR LF
/// (the HC-05's <c>+ADDR:98d3:31:fd1234</c> then <c>OK</c>). And the HM-10's two notices, <c>OK+CONN</c> and
/// <c>OK+LOST</c>, wherever a command's reply is read.
/// </summary>
/// <remarks>
/// A struct of the port, the pins and a few fields, with no buffer: each reader matches the bytes as they come. Time is
/// <see cref="Clock"/>, the milliseconds of <see cref="IModulePins.Wait"/> it has asked for, so every time-out is at least
/// its length on a chip (the bytes' own handling comes on top), and a test runs it on a clock of its own.
/// </remarks>
internal struct ModuleLink<TPort, TPins> where TPort : struct, ISerialPort where TPins : struct, IModulePins
{
    /// <summary>What <see cref="Lines"/> says: the time ran out first.</summary>
    public const int Timeout = -1;

    /// <summary>What <see cref="Lines"/> says: a line that starts with E or F (<c>ERROR</c>, <c>ERROR:(0)</c>, <c>FAIL</c>).</summary>
    public const int Failed = 0;

    /// <summary>What <see cref="Lines"/> says: a line <c>OK</c>.</summary>
    public const int Ok = 1;

    public TPort Port;
    public TPins Pins;

    /// <summary>The milliseconds waited so far: the clock every time-out is counted on.</summary>
    public int Clock;

    /// <summary>The HM-10's <c>OK+CONN</c> and <c>OK+LOST</c> are looked for in what the readers read.</summary>
    public bool Notices;

    /// <summary>As the last of those notices said.</summary>
    public bool Connected;

    /// <summary>The byte before the start of what <see cref="Expect(ReadOnlySpan{byte}, string, int, int)"/> found last: a <c>+</c> before <c>OK</c> is the JDY-08's.</summary>
    public int Before;

    /// <summary>The first field of the last <c>+</c> line <see cref="Lines"/> read (the HC-05's <c>+ROLE:0</c>: 0), and how many it had.</summary>
    public int Value;

    public int Fields;

    /// <summary>The last <c>+</c> line <see cref="Lines"/> read made a Bluetooth address, now in the span it was given.</summary>
    public bool Addressed;

    private int _watch;                        // how much of a notice the readers have seen
    private int _word;                         // which: 1 OK+CONN, 2 OK+LOST (0 while it may be either)

    // the + line Lines is reading: its fields so far, the first field's digits, the first three fields
    private int _count;
    private int _first;
    private int _one;
    private int _two;
    private int _three;

    public ModuleLink(TPort port, TPins pins)
    {
        Port = port;
        Pins = pins;
    }

    /// <summary>Waits <paramref name="milliseconds"/> and counts them on <see cref="Clock"/>.</summary>
    public void Wait(int milliseconds)
    {
        Pins.Wait(milliseconds);
        Clock += milliseconds;
    }

    /// <summary>The next byte, waiting for it until <see cref="Clock"/> reaches <paramref name="until"/>; -1 when none came by then.</summary>
    public int Next(int until)
    {
        while (true)
        {
            var c = Port.ReadByte();
            if (c >= 0)
            {
                return c;
            }

            if (Clock - until >= 0)
            {
                return -1;
            }

            Wait(1);
        }
    }

    /// <summary>Reads what the module has sent (a reply that came late, a notice) and keeps none of it.</summary>
    public void Drain()
    {
        for (var c = Port.ReadByte(); c >= 0; c = Port.ReadByte())
        {
            Watch(c);
        }
    }

    /// <summary>Sends <paramref name="bytes"/>.</summary>
    public void Write(params ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            Port.WriteByte(bytes[i]);
        }
    }

    /// <summary>Sends <paramref name="text"/>, a byte for each character (it holds only ASCII: <see cref="Printable"/>, <see cref="Digits"/>).</summary>
    public void Write(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Port.WriteByte((byte)text[i]);
        }
    }

    /// <summary>Sends <paramref name="value"/> (0 or more) in decimal digits.</summary>
    public void Number(int value)
    {
        var power = 1;
        while (value / power >= 10)
        {
            power *= 10;
        }

        for (; power > 0; power /= 10)
        {
            Port.WriteByte((byte)('0' + value / power % 10));
        }
    }

    /// <summary>
    /// Waits, at most <paramref name="limit"/> ms, for <paramref name="reply"/>, then a <c>:</c> or not, then
    /// <paramref name="text"/> (when not null), then the byte <paramref name="last"/> (when 0 or more), anywhere in what the
    /// module sends: true when they came, all of them (a reply with no line end, the HM-10's <c>OK+Set:1</c>).
    /// </summary>
    public bool Expect(ReadOnlySpan<byte> reply, string? text, int last, int limit)
    {
        var length = reply.Length + (text is null ? 0 : text.Length) + (last >= 0 ? 1 : 0);
        var until = Clock + limit;
        var at = 0;
        var colon = false;
        var previous = 0;
        while (true)
        {
            var c = Next(until);
            if (c < 0)
            {
                return false;
            }

            Watch(c);
            if (at == reply.Length && !colon && c == ':')
            {
                colon = true;                      // OK+Set:<value>; the HM-10's table has OK+Set<value> for some
                previous = c;
                continue;
            }

            var index = at - reply.Length;
            var want = at < reply.Length ? reply[at] : text is not null && index < text.Length ? text[index] : last;
            if (c == want)
            {
                if (at == 0)
                {
                    Before = previous;
                }

                at++;
            }
            else
            {
                at = 0;
                colon = false;
                if (c == reply[0])
                {
                    Before = previous;
                    at = 1;
                }
            }

            if (at == length)
            {
                return true;
            }

            previous = c;
        }
    }

    /// <summary>
    /// Waits, at most <paramref name="limit"/> ms, for <paramref name="reply"/> and then the decimal digits of
    /// <paramref name="number"/> (the HC-06's <c>OK9600</c>): true when they came.
    /// </summary>
    public bool Expect(ReadOnlySpan<byte> reply, int number, int limit)
    {
        var until = Clock + limit;
        if (!Expect(reply, null, -1, limit))
        {
            return false;
        }

        var value = 0;
        while (true)
        {
            var c = Next(until);
            if (c < '0' || c > '9')
            {
                return false;
            }

            Watch(c);
            value = value * 10 + (c - '0');
            if (value == number)
            {
                return true;
            }

            if (value > number)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Waits, at most <paramref name="limit"/> ms, for a <c>:</c> or <c>=</c> and then 12 hex digits (a <c>:</c>,
    /// <c>-</c> or space between them skipped), a reply with no line end (the HM-10's <c>OK+ADDR:606405D138A3</c>): true
    /// when they came, the address's 6 bytes in <paramref name="address"/>, the first the most significant; false, and the
    /// bytes not to be used, when the time ran out or something else came.
    /// </summary>
    public bool Address(Span<byte> address, int limit)
    {
        var until = Clock + limit;
        var started = false;
        var digits = 0;
        while (digits < 12)
        {
            var c = Next(until);
            if (c < 0)
            {
                return false;
            }

            Watch(c);
            if (!started)
            {
                started = c is ':' or '=';
                continue;
            }

            var nibble = Hex(c);
            if (nibble < 0)
            {
                if (c is ':' or '-' or ' ')
                {
                    continue;
                }

                return false;
            }

            Put(address, digits++, nibble);
        }

        return true;
    }

    /// <summary>
    /// Reads the module's lines, each ending in CR, LF or both, until one that is <c>OK</c> (<see cref="Ok"/>) or starts
    /// with E or F (<c>ERROR</c>, <c>ERROR:(0)</c>, <c>FAIL</c>: <see cref="Failed"/>), at most <paramref name="limit"/> ms
    /// (<see cref="Timeout"/>). A line that starts with <c>+</c> gives the hex numbers after its first <c>:</c> or
    /// <c>=</c>, between <c>:</c>s, up to anything else: <see cref="Fields"/>, <see cref="Value"/> (the first), and, when
    /// <paramref name="address"/> has 6 bytes and they make a Bluetooth address (12 digits in one; NAP:UAP:LAP, the
    /// HC-05's, its leading zeros left out; six bytes), the address in it, the first byte the most significant
    /// (<see cref="Addressed"/>). Any other line (an echo of the command) is passed over.
    /// </summary>
    public int Lines(int limit, Span<byte> address)
    {
        var until = Clock + limit;
        var column = 0;
        var kind = 0;                              // 0 another line, 1 a + line, 2 O, 3 OK, 4 E or F, 5 a + line past its fields
        var started = false;                       // past the : or = of a + line
        var field = 0;                             // the number so far
        var digits = 0;                            // its digits
        var whole = address.Length >= 6;
        Fields = 0;
        Value = 0;
        Addressed = false;
        while (true)
        {
            var c = Next(until);
            if (c < 0)
            {
                return Timeout;
            }

            Watch(c);
            if (c is '\r' or '\n')
            {
                if (column == 0)
                {
                    continue;
                }

                if (kind is 3 or 4)
                {
                    if (c == '\r')
                    {
                        // the LF after the CR, so that it does not come in among the phone's bytes later
                        var lf = Next(Clock + 5);
                        if (lf >= 0)
                        {
                            Watch(lf);
                        }
                    }

                    return kind == 3 ? Ok : Failed;
                }

                if (kind is 1 or 5)
                {
                    if (digits > 0)
                    {
                        Field(address, field, digits);
                    }

                    Fields = _count;
                    Value = _one;
                    if (whole && Fields == 3)
                    {
                        // NAP:UAP:LAP, the HC-05's +ADDR:1234:56:abcdef
                        address[0] = (byte)(_one >> 8);
                        address[1] = (byte)_one;
                        address[2] = (byte)_two;
                        address[3] = (byte)(_three >> 16);
                        address[4] = (byte)(_three >> 8);
                        address[5] = (byte)_three;
                    }

                    Addressed = whole && (Fields is 3 or 6 || (Fields == 1 && _first == 12));
                }

                column = 0;
                kind = 0;
                continue;
            }

            if (column++ == 0)
            {
                kind = c switch { '+' => 1, 'O' => 2, 'E' or 'F' => 4, _ => 0 };
                started = false;
                field = digits = _first = _one = _two = _three = _count = 0;
                continue;
            }

            if (kind == 2)
            {
                kind = c == 'K' ? 3 : 0;
            }
            else if (kind == 3)
            {
                kind = 0;                          // OK and more: not the line OK
            }
            else if (kind == 1)
            {
                if (!started)
                {
                    started = c is ':' or '=';
                    continue;
                }

                var nibble = Hex(c);
                if (nibble >= 0)
                {
                    if (_count == 0 && whole && digits < 12)
                    {
                        Put(address, digits, nibble);  // 12 digits in one field: the address as they come
                    }

                    if (digits < 7)
                    {
                        field = field << 4 | nibble;
                    }

                    digits++;
                }
                else if (c == ':')
                {
                    Field(address, field, digits);
                    field = digits = 0;
                }
                else if (c != ' ' || digits > 0)
                {
                    if (digits > 0)
                    {
                        Field(address, field, digits);
                        field = digits = 0;
                    }

                    kind = 5;                      // +UART:9600,0,0: the fields end at the ,
                }
            }
        }
    }

    /// <summary>
    /// The STATE pin: 1 when it reads high and goes on reading high for <paramref name="milliseconds"/> (read every
    /// millisecond; 0 ms: as it reads now), 0 when it reads low, -1 when it is not wired.
    /// </summary>
    public int Steady(int milliseconds)
    {
        var level = Pins.State();
        for (var waited = 0; level == 1 && waited < milliseconds; waited++)
        {
            Wait(1);
            level = Pins.State();
        }

        return level;
    }

    /// <summary>Byte <paramref name="at"/> of the HM-10's notice <paramref name="word"/>: 2 <c>OK+LOST</c>, else <c>OK+CONN</c> (the two share <c>OK+</c>).</summary>
    public static int Notice(int word, int at) => word == 2 ? "OK+LOST"u8[at] : "OK+CONN"u8[at];

    /// <summary>The value of hex digit <paramref name="c"/>; -1 for anything else.</summary>
    public static int Hex(int c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    /// <summary>True for <paramref name="text"/> of <paramref name="least"/> to <paramref name="most"/> characters, each printable ASCII (a space to <c>~</c>).</summary>
    public static bool Printable(string? text, int least, int most)
    {
        if (text is null || text.Length < least || text.Length > most)
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] < ' ' || text[i] > '~')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True for <paramref name="text"/> of exactly <paramref name="count"/> digits 0 to 9.</summary>
    public static bool Digits(string? text, int count)
    {
        if (text is null || text.Length != count)
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] < '0' || text[i] > '9')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Hex digit <paramref name="digit"/> of an address, <paramref name="nibble"/>, into its byte.</summary>
    private static void Put(Span<byte> address, int digit, int nibble)
    {
        var i = digit >> 1;
        address[i] = (digit & 1) == 0 ? (byte)(nibble << 4) : (byte)(address[i] | nibble);
    }

    /// <summary>The end of a field of a + line: the first three kept, each from the second on also an address's byte (six bytes).</summary>
    private void Field(Span<byte> address, int field, int digits)
    {
        _count++;
        if (_count == 1)
        {
            _one = field;
            _first = digits;
        }
        else if (_count == 2)
        {
            _two = field;
        }
        else if (_count == 3)
        {
            _three = field;
        }

        if (address.Length >= 6 && _count is >= 2 and <= 6)
        {
            address[_count - 1] = (byte)field;
        }
    }

    /// <summary>Follows the HM-10's notices in what a reader read: <c>OK+CONN</c> sets <see cref="Connected"/>, <c>OK+LOST</c> clears it.</summary>
    private void Watch(int c)
    {
        if (!Notices)
        {
            return;
        }

        if (_watch == 3 && c is 'C' or 'L')
        {
            _word = c == 'C' ? 1 : 2;
            _watch = 4;
            return;
        }

        if (_watch != 3 && c == Notice(_word, _watch))
        {
            if (++_watch == 7)
            {
                Connected = _word == 1;
                _watch = 0;
            }

            return;
        }

        _watch = c == 'O' ? 1 : 0;
        _word = 0;
    }
}
