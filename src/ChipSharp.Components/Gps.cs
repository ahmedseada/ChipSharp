using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A GPS receiver on a serial port, such as a u-blox NEO-6M module: it sends where it is, as NMEA sentences, once a
/// second, and this parser takes them char by char, into whole numbers (degrees x 10^7, centimetres, hundredths).
/// <see cref="Uart.Open(int, int, int, int)"/> the port at the module's 9600 baud, then call <see cref="Update"/> often:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);   // the module's TX to the Pico's GPIO 5
/// var gps = new Gps();
/// while (true)
/// {
///     if (gps.Update(1) > 0 &amp;&amp; gps.Fix)
///         Console.WriteLine($"{gps.Latitude} {gps.Longitude} {gps.Satellites}");   // 481173000 115166666 8
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it reads, as u-blox's protocol specification (GPS.G6-SW-10018, the NMEA messages) and NMEA 0183 have it. A
/// sentence is <c>$</c>, an address of a talker (two letters: GP for GPS, GN for several systems on newer modules; any
/// two are taken) and a type (three letters), fields after commas, <c>*</c> and two hex digits (upper or lower case),
/// CR LF; at most 82 chars with the <c>$</c> and the CR LF. The two digits are the XOR of every char between the
/// <c>$</c> and the <c>*</c>. A NEO-6M sends GGA, GLL, GSA, GSV, RMC and VTG at 9600 baud, 8N1, once a second; this
/// parser takes two of them and skips the rest. RMC: 1 the time (UTC, hhmmss.ss), 2 the status (A valid, V a warning:
/// no fix), 3 and 4 the latitude (ddmm.mmmmm) and N or S, 5 and 6 the longitude (dddmm.mmmmm) and E or W, 7 the speed
/// over the ground in knots, 8 the course in degrees, 9 the date (ddmmyy). GGA: 1 the time, 2 to 5 the position, 6 the
/// fix quality (0 none, 1 GPS, 2 differential GPS, 6 estimated), 7 the satellites used, 8 the horizontal dilution of
/// precision (HDOP), 9 the altitude above mean sea level in metres. An empty field (<c>,,</c>, normal before a fix)
/// leaves the value as it was.
/// </para>
/// <para>
/// The parser keeps no line: as TinyGPS++ does (Mikal Hart, TinyGPS++.cpp, <c>encode</c> and <c>commit</c>), it works
/// out each field it wants as its chars come, into whole numbers it holds aside, and takes them only when the sentence
/// ends with the checksum right; a sentence with a wrong one changes nothing and counts in <see cref="BadChecksums"/>.
/// A <c>$</c> in the middle starts a new sentence (the one before is cut and dropped), as does a line longer than 82
/// chars or one with no checksum. The position counts only with a fix (RMC status A, GGA quality above 0); the time,
/// the date, the satellites and the HDOP count with or without. A latitude of ddmm.mmmmm is degrees x 10^7 as
/// dd x 10^7 + mm.mmmmm x 10^7 / 60 (<see cref="Degrees"/>: 4807.03800 is 481173000, 48.1173 degrees), negative to the
/// south and west, so an int holds it (180 x 10^7 is below 2^31) and no floating-point code is linked unless a program
/// asks for <see cref="LatitudeDegrees"/> or <see cref="LongitudeDegrees"/>; digits past the fifth decimal are dropped.
/// </para>
/// <para>
/// <see cref="Feed"/> takes one byte and never waits; <see cref="Update"/> feeds it every byte the port has received:
/// the port's buffer holds 256 bytes (Uart), about a quarter of a second at 9600 baud, so call it at least that
/// often, or sentences are lost. On the Arduino Uno the one serial port is the console's too: the module's TX to the
/// Uno's RX (pin 0) at 9600 baud, and the console printing at 9600 on the same port (the module ignores what it
/// receives). On the Raspberry Pi Pico, UART1 (UART0 is the console's).
/// </para>
/// <para>
/// A struct of about 100 bytes (the fields, the values held aside and the parser's state) with no constructor of its
/// own: <c>new Gps()</c> and <c>default</c> are the same, an empty parser. No heap, nothing allocates, nothing stops the
/// program; <see cref="When"/> is the one member that makes a <see cref="DateTime"/> (its code comes with it).
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Feed"/> runs on .NET too, so PC unit tests give it u-blox's own example
/// sentences and others (south and west, no fix yet, GN, a bad checksum, a sentence cut by a <c>$</c>, an over-long
/// line, empty fields, lower-case hex), char by char; the struct by a PC test that checks and lowers a program of it
/// as chipsharp does for the Uno and the CH32V003 (no heap; one that reads only the whole numbers has no floating-point
/// code, one that reads <see cref="LatitudeDegrees"/> has). Builds for each chip, their sizes, and runs in the
/// simulators and on a board come later: a real module on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Uart.ReadByte"/>: ChipSharp compiles what a program calls of it with the program, and
/// nothing of it into one that does not. On .NET itself <see cref="Update"/> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there; <see cref="Feed"/> runs.
/// </para>
/// </remarks>
public struct Gps
{
    // the sentences it takes
    private const int Rmc = 1;
    private const int Gga = 2;

    // the parser's states
    private const int Waiting = 0;              // for a '$'
    private const int Fields = 1;               // in the address and the fields
    private const int Checksum = 2;             // after the '*'

    // the fields it takes, by what they hold
    private const int Ignored = 0;
    private const int TimeField = 1;
    private const int Status = 2;
    private const int LatitudeField = 3;
    private const int NorthSouth = 4;
    private const int LongitudeField = 5;
    private const int EastWest = 6;
    private const int SpeedField = 7;
    private const int CourseField = 8;
    private const int DateField = 9;
    private const int Quality = 10;
    private const int SatellitesField = 11;
    private const int HdopField = 12;
    private const int AltitudeField = 13;

    // the chars between '$' and CR at most: 82 with them and the LF
    private const int Longest = 79;

    // in _held: the fields of the sentence that had a value; in _flags: what the letters said
    private const int South = 1;
    private const int West = 2;
    private const int Active = 4;               // RMC's status A
    private const int FixNow = 8;               // in _flags of what was taken: there is a fix

    // a field's digits and letters as they come
    private byte _state, _sentence, _field, _length, _sum, _given, _digits, _decimals, _keep, _letter;
    private bool _dot, _overflow;
    private int _value;

    // the values of the sentence, held aside until its checksum is right; which it had, as bits by field (1 << field)
    private int _heldTime, _heldDate, _heldLatitude, _heldLongitude, _heldSpeed, _heldCourse, _heldAltitude, _heldHdop;
    private byte _heldSatellites, _heldQuality, _heldFlags;
    private ushort _held;

    // the values taken
    private int _time, _date, _latitude, _longitude, _speed, _course, _altitude, _hdop;
    private byte _satellites, _flags;
    private int _sentences, _badChecksums;

    /// <summary>
    /// Whether the receiver has a fix, as the last RMC or GGA taken said (RMC status A, GGA quality above 0): then
    /// <see cref="Latitude"/> and <see cref="Longitude"/> are where it is.
    /// </summary>
    public readonly bool Fix => (_flags & FixNow) != 0;

    /// <summary>The latitude, in degrees x 10^7 (481173000 for 48.1173 degrees north), negative to the south; 0 before a fix.</summary>
    public readonly int Latitude => _latitude;

    /// <summary>The longitude, in degrees x 10^7 (115166666 for 11.5166666 degrees east), negative to the west; 0 before a fix.</summary>
    public readonly int Longitude => _longitude;

    /// <summary>The latitude in degrees (48.1173), negative to the south: a double, whose code comes with it.</summary>
    public readonly double LatitudeDegrees => _latitude / 10_000_000.0;

    /// <summary>The longitude in degrees (11.5166666), negative to the west: a double, whose code comes with it.</summary>
    public readonly double LongitudeDegrees => _longitude / 10_000_000.0;

    /// <summary>The satellites the fix uses (GGA's field 7).</summary>
    public readonly int Satellites => _satellites;

    /// <summary>The horizontal dilution of precision x 100 (GGA's field 8: 101 for 1.01); lower is better, 1 to 2 good.</summary>
    public readonly int Hdop100 => _hdop;

    /// <summary>The altitude above mean sea level in centimetres (GGA's field 9: 49960 for 499.6 m), with a fix.</summary>
    public readonly int AltitudeCentimeters => _altitude;

    /// <summary>The speed over the ground in hundredths of a knot (RMC's field 7: 2 for 0.022 knots; a knot is 1.852 km/h).</summary>
    public readonly int SpeedKnots100 => _speed;

    /// <summary>The course over the ground in hundredths of a degree from true north (RMC's field 8: 7752 for 77.52).</summary>
    public readonly int Course100 => _course;

    /// <summary>The time of day, UTC, as hhmmss (83559 for 08:35:59); 0 until a sentence gives one (and at midnight).</summary>
    public readonly int Time => _time;

    /// <summary>The date, UTC, as ddmmyy (291126 for 29 November 2026); 0 until an RMC gives one.</summary>
    public readonly int Date => _date;

    /// <summary>
    /// The date and time, UTC (Kind Unspecified), from <see cref="Date"/> and <see cref="Time"/>, the years 2000 to
    /// 2099; <c>default(DateTime)</c> until an RMC gave a date, or when they hold no real date.
    /// </summary>
    public readonly DateTime When
    {
        get
        {
            int day = _date / 10000, month = _date / 100 % 100, year = 2000 + _date % 100;
            int hour = _time / 10000, minute = _time / 100 % 100, second = _time % 100;
            if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23
                || minute > 59 || second > 59)
            {
                return default;
            }

            return new DateTime(year, month, day, hour, minute, second);
        }
    }

    /// <summary>The RMC and GGA sentences taken: with the checksum right.</summary>
    public readonly int Sentences => _sentences;

    /// <summary>The sentences (of any type) that ended with a wrong checksum: changed nothing.</summary>
    public readonly int BadChecksums => _badChecksums;

    /// <summary>
    /// Feeds every byte <see cref="Uart"/> port <paramref name="port"/> has received to <see cref="Feed"/>: the RMC and
    /// GGA sentences taken. It does not wait. The port must be open (<see cref="Uart.Open(int, int, int, int)"/>).
    /// </summary>
    public int Update(int port)
    {
        var taken = 0;
        for (var value = Uart.ReadByte(port); value >= 0; value = Uart.ReadByte(port))
        {
            if (Feed((byte)value))
            {
                taken++;
            }
        }

        return taken;
    }

    /// <summary>
    /// Takes the next byte of what the receiver sends: true when it ended an RMC or GGA sentence whose checksum is
    /// right, and its values were taken. It does not wait, and it runs on .NET too.
    /// </summary>
    public bool Feed(byte c)
    {
        if (c == '$')
        {
            _state = Fields;
            _sentence = 0;
            _field = 0;
            _length = 0;
            _sum = 0;
            _held = 0;
            _heldFlags = 0;
            Begin();
            return false;
        }

        if (_state == Waiting)
        {
            return false;
        }

        if (c is (byte)'\r' or (byte)'\n')
        {
            var good = _state == Checksum && _digits == 2;
            var right = good && _given == _sum;
            _state = Waiting;
            if (good && !right)
            {
                _badChecksums++;
            }

            return right && Take();
        }

        if (++_length > Longest)
        {
            _state = Waiting;
            return false;
        }

        if (_state == Checksum)
        {
            var digit = Hex(c);
            if (digit < 0 || _digits == 2)
            {
                _state = Waiting;
                return false;
            }

            _given = (byte)(_given << 4 | digit);
            _digits++;
            return false;
        }

        if (c == '*')
        {
            End();
            _state = Checksum;
            _given = 0;
            _digits = 0;
            return false;
        }

        _sum ^= c;
        if (c == ',')
        {
            End();
            _field++;
            Begin();
            return false;
        }

        if (_field == 0)
        {
            // the address: its last three chars, which say the type
            _value = (_value << 8 | c) & 0xFFFFFF;
            _digits++;
        }
        else if (c is >= (byte)'0' and <= (byte)'9')
        {
            if (_dot && _decimals >= _keep)
            {
                return false;                  // a digit past the ones it keeps
            }

            if (_value > 199_999_999)
            {
                _overflow = true;
                return false;
            }

            _value = _value * 10 + (c - '0');
            _digits++;
            if (_dot)
            {
                _decimals++;
            }
        }
        else if (c == '.')
        {
            _dot = true;
        }
        else
        {
            _letter = c;
        }

        return false;
    }

    /// <summary>
    /// Degrees x 10^7 from an NMEA latitude or longitude, ddmm.mmmmm or dddmm.mmmmm, given as its digits with five
    /// decimals (480703800 for 4807.03800): dd x 10^7 + mm.mmmmm x 10^7 / 60, rounded down (481173000).
    /// </summary>
    public static int Degrees(int value) => value / 10_000_000 * 10_000_000 + value % 10_000_000 * 10 / 6;

    /// <summary>The NMEA checksum of <paramref name="text"/>, the chars between the '$' and the '*': the XOR of them all.</summary>
    public static int ChecksumOf(ReadOnlySpan<byte> text)
    {
        var sum = 0;
        foreach (var c in text)
        {
            sum ^= c;
        }

        return sum;
    }

    /// <summary>A field starts: nothing of it yet; the decimals it keeps by what it holds.</summary>
    private void Begin()
    {
        _value = 0;
        _digits = 0;
        _decimals = 0;
        _dot = false;
        _overflow = false;
        _letter = 0;
        _keep = (byte)(FieldOf(_sentence, _field) switch
        {
            LatitudeField or LongitudeField => 5,
            SpeedField or CourseField or HdopField or AltitudeField => 2,
            _ => 0,
        });
    }

    /// <summary>A field ended: the address says the type; a field of a sentence it takes is held aside.</summary>
    private void End()
    {
        if (_field == 0)
        {
            _sentence = (byte)(_digits != 5 ? 0
                : _value == ('R' << 16 | 'M' << 8 | 'C') ? Rmc
                : _value == ('G' << 16 | 'G' << 8 | 'A') ? Gga
                : 0);
            return;
        }

        var field = FieldOf(_sentence, _field);
        if (field == Ignored)
        {
            return;
        }

        if (field is Status or NorthSouth or EastWest)
        {
            var flag = field == Status ? (_letter == 'A' ? Active : 0)
                : field == NorthSouth ? (_letter == 'S' ? South : 0)
                : _letter == 'W' ? West : 0;
            _heldFlags |= (byte)flag;
            return;
        }

        if (_digits == 0 || _overflow)
        {
            return;                            // empty: the value stays as it was
        }

        var value = _value;
        for (var i = _decimals; i < _keep; i++)
        {
            value *= 10;
        }

        _held |= (ushort)(1 << field);
        switch (field)
        {
            case TimeField: _heldTime = value; break;
            case LatitudeField: _heldLatitude = Degrees(value); break;
            case LongitudeField: _heldLongitude = Degrees(value); break;
            case SpeedField: _heldSpeed = value; break;
            case CourseField: _heldCourse = value; break;
            case DateField: _heldDate = value; break;
            case Quality: _heldQuality = (byte)value; break;
            case SatellitesField: _heldSatellites = (byte)value; break;
            case HdopField: _heldHdop = value; break;
            default: _heldAltitude = value; break;
        }
    }

    /// <summary>The checksum was right: takes what the sentence held aside; true for an RMC or a GGA.</summary>
    private bool Take()
    {
        if (_sentence == 0)
        {
            return false;
        }

        _sentences++;
        if (Has(TimeField))
        {
            _time = _heldTime;
        }

        bool fix;
        if (_sentence == Rmc)
        {
            fix = (_heldFlags & Active) != 0;
            if (Has(DateField))
            {
                _date = _heldDate;
            }

            if (fix && Has(SpeedField))
            {
                _speed = _heldSpeed;
            }

            if (fix && Has(CourseField))
            {
                _course = _heldCourse;
            }
        }
        else
        {
            fix = Has(Quality) && _heldQuality > 0;
            if (Has(SatellitesField))
            {
                _satellites = _heldSatellites;
            }

            if (Has(HdopField))
            {
                _hdop = _heldHdop;
            }

            if (fix && Has(AltitudeField))
            {
                _altitude = _heldAltitude;
            }
        }

        if (fix && Has(LatitudeField) && Has(LongitudeField))
        {
            _latitude = (_heldFlags & South) != 0 ? -_heldLatitude : _heldLatitude;
            _longitude = (_heldFlags & West) != 0 ? -_heldLongitude : _heldLongitude;
        }

        _flags = (byte)(fix ? FixNow : 0);
        return true;
    }

    /// <summary>Whether the sentence had a value in <paramref name="field"/>.</summary>
    private readonly bool Has(int field) => (_held & (1 << field)) != 0;

    /// <summary>What field <paramref name="number"/> of <paramref name="sentence"/> holds, or <see cref="Ignored"/>.</summary>
    private static int FieldOf(int sentence, int number)
    {
        if (sentence == Rmc)
        {
            return number <= 9 ? number : Ignored;      // time, status, latitude, N/S, longitude, E/W, speed, course, date
        }

        if (sentence == Gga)
        {
            return number switch
            {
                1 => TimeField,
                2 => LatitudeField,
                3 => NorthSouth,
                4 => LongitudeField,
                5 => EastWest,
                6 => Quality,
                7 => SatellitesField,
                8 => HdopField,
                9 => AltitudeField,
                _ => Ignored,
            };
        }

        return Ignored;
    }

    /// <summary>The value of a hex digit, upper or lower case; -1 for another char.</summary>
    private static int Hex(byte c) =>
        c is >= (byte)'0' and <= (byte)'9' ? c - '0'
        : c is >= (byte)'A' and <= (byte)'F' ? c - 'A' + 10
        : c is >= (byte)'a' and <= (byte)'f' ? c - 'a' + 10
        : -1;
}
