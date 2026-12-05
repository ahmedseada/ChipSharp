using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A TM1637 4-digit 7-segment module (the common clock display with a colon), on two pins of its own, CLK and DIO:
/// a two-wire bus of the TM1637's, not I2C (no address), which the driver makes with <see cref="Pin"/>. Make one with
/// its pins, then show numbers, a time or raw segments:
/// <code>
/// var display = new Tm1637(clk: 2, dio: 3);
/// display.Number(42);                 // "  42"
/// display.Time(12, 34);               // "12:34"
/// display.Brightness(2);              // dimmer (0 to 7)
/// Span&lt;byte&gt; segments = stackalloc byte[4];
/// segments[0] = SevenSegment.Pattern('E');
/// display.Show(segments);             // "E   "
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol, as Titan Micro's TM1637 datasheet (v2.4, "interface interpretation") has it: a frame starts with DIO
/// falling while CLK is high and stops with DIO rising while CLK is high; between, DIO changes only while CLK is low,
/// each byte least significant bit first, and in a ninth clock the chip pulls DIO low to say it took the byte (ACK).
/// An update is three frames (<see cref="Commands"/>): the data command 0x40 (write, the address going up), then the
/// address command 0xC0 (digit 0) and the digits' segments, then the display control 0x88 + brightness (0x80 off), as
/// TM1637Display's <c>setSegments</c> does, so the brightness is sent with each update and a module that powered up
/// late still shows it. The lines are open drain with the module's 10 kΩ pull-ups: the driver pulls a line low with
/// <see cref="Pin.Low"/> and lets it go with <see cref="Pin.Release"/> and the chip's pull-up, never
/// driving it high (the TM1637 pulls DIO low to answer). A bit takes three waits of 50 us (TM1637Display waits 100),
/// so an update of four digits takes about 10 ms, and an interrupt handler cannot call it.
/// </para>
/// <para>
/// A digit's segments are bit 0 for A to bit 6 for G, as <see cref="SevenSegment.Pattern(int)"/> gives them; bit 7 is
/// the colon on digit 1 of the clock modules (the point on those with points). A 6-digit module wires its digits in
/// the order 2, 1, 0, 5, 4, 3: give <see cref="Show"/> its six bytes in that order. <see cref="Digits(int, bool, Span{byte})"/>
/// and <see cref="Digits(int, int, bool, Span{byte})"/> work numbers and times out, right-aligned, '-' for a minus and
/// dashes for what does not fit; they run on .NET too.
/// </para>
/// <para>
/// Each method says true when the chip took every byte (it answered each ACK); false when nothing answered (no module,
/// a wire off), and then the frames went out all the same. Nothing allocates, nothing stops the program. A struct of 3
/// bytes: the pins and the display control byte (the brightness), which <see cref="Brightness"/> changes, so keep a
/// module in one variable or field (a copy keeps the brightness it had). <c>default</c> drives no pin and says false.
/// It runs on 3.3 V and 5 V; the module's pull-ups go to its own VCC.
/// </para>
/// <para>
/// How it is proven, for now: the PC tests check the bytes of each update against the datasheet and
/// TM1637Display: <see cref="Commands"/>, <see cref="Control"/> and both <c>Digits</c> (numbers right-aligned, minus,
/// leading zeros, what does not fit, times with the colon), and that <see cref="Number"/> and <see cref="Time"/>, which
/// pack their 4 digits in a <c>uint</c> (no span, and 16-bit digits: what keeps them small on the 8-bit chips), send
/// what those give. Its flash on each chip: the table in docs/components/displays.md. Runs in the simulators and on
/// boards come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin"/> and <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls
/// of it with the program; it is meant for every chip with two free pins, the STM8S103 too. The static methods run on
/// .NET too; on .NET itself the constructor reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Tm1637
{
    // the commands (datasheet, "command description")
    private const int WriteData = 0x40;        // data command: write, the address going up after each byte
    private const int Address = 0xC0;          // address command: + the digit, 0 to 5
    private const int DisplayOn = 0x88;        // display control: on, + the brightness, 0 to 7
    private const int DisplayOff = 0x80;

    // the digits of a module, at most
    private const int MaxDigits = 6;

    // '-': G alone
    private const byte Dash = 0x40;

    // half a clock's period, about: 50 us
    private const int Wait = 50;

    // each pin + 1, so that 0 (a module made with default) is pin -1, which Pin ignores
    private readonly byte _clk;
    private readonly byte _dio;
    private byte _control;

    /// <summary>The module with CLK on <paramref name="clk"/> and DIO on <paramref name="dio"/>: lets both lines go (high).</summary>
    public Tm1637(int clk, int dio)
    {
        _clk = (uint)clk < 255 ? (byte)(clk + 1) : (byte)0;
        _dio = (uint)dio < 255 ? (byte)(dio + 1) : (byte)0;
        _control = DisplayOn | 7;              // on, the brightest
        Pin.Input(_clk - 1, Pull.Up);
        Pin.Input(_dio - 1, Pull.Up);
    }

    /// <summary>
    /// Shows <paramref name="segments"/>, a byte for each digit from the left (at most 6), bit 0 for A to bit 6 for G
    /// and bit 7 for the colon or point; true when the chip took them.
    /// </summary>
    public readonly bool Show(ReadOnlySpan<byte> segments)
    {
        if (_clk == 0 || _dio == 0)
        {
            return false;
        }

        // the three frames of Commands: the data command; the address and the digits; the display control
        var digits = segments.Length < MaxDigits ? segments.Length : MaxDigits;
        var answered = Begin();
        for (var i = 0; i < digits; i++)
        {
            answered = Byte(segments[i]) && answered;
        }

        return End(answered);
    }

    /// <summary>
    /// Shows <paramref name="value"/> in decimal on the 4 digits, right-aligned: blank on the left, or zeros when
    /// <paramref name="leadingZeros"/>; '-' before a negative one; "----" for one that does not fit (above 9999, below -999).
    /// </summary>
    public readonly bool Number(int value, bool leadingZeros = false) => ShowPacked(Packed(value, leadingZeros));

    /// <summary>
    /// Shows <paramref name="hours"/> and <paramref name="minutes"/> as "hh:mm" (with the colon when
    /// <paramref name="colon"/>, so it can blink); "--:--" for a value outside 0 to 99.
    /// </summary>
    public readonly bool Time(int hours, int minutes, bool colon = true) => ShowPacked(Packed(hours, minutes, colon));

    /// <summary>
    /// Sets the brightness, 0 (1/16 of the time) to 7 (14/16; clamped), and turns the display on, or off when
    /// <paramref name="on"/> is false (it keeps its digits): sent now, and with each update after.
    /// </summary>
    public bool Brightness(int level, bool on = true)
    {
        _control = Control(level, on);
        return _clk != 0 && _dio != 0 && Frame(_control);
    }

    /// <summary>Every segment of the 4 digits off.</summary>
    public readonly bool Clear() => ShowPacked(0u);

    /// <summary>
    /// The bytes of an update into <paramref name="bytes"/> (at least 9 long): the data command 0x40, the address
    /// command 0xC0 and the segments (at most 6), the display control <paramref name="control"/>; their count. They go
    /// as three frames: the first byte, the bytes between, the last byte.
    /// </summary>
    public static int Commands(ReadOnlySpan<byte> segments, int control, Span<byte> bytes)
    {
        var digits = segments.Length < MaxDigits ? segments.Length : MaxDigits;
        bytes[0] = WriteData;
        bytes[1] = Address;
        for (var i = 0; i < digits; i++)
        {
            bytes[2 + i] = segments[i];
        }

        bytes[2 + digits] = (byte)control;
        return 3 + digits;
    }

    /// <summary>The display control byte: 0x88 + <paramref name="level"/> (0 to 7, clamped) when on, 0x80 when off.</summary>
    public static byte Control(int level, bool on) =>
        (byte)(on ? DisplayOn | (level < 0 ? 0 : level > 7 ? 7 : level) : DisplayOff);

    /// <summary>
    /// The segments of <paramref name="value"/> in decimal on as many digits as <paramref name="segments"/> has, from
    /// the left, right-aligned: blank (0) on the left, or <see cref="SevenSegment.Pattern(int)"/>'s 0 when
    /// <paramref name="leadingZeros"/>; '-' (0x40) right before the digits of a negative one (first, with leading
    /// zeros); a '-' on every digit for one that does not fit.
    /// </summary>
    public static void Digits(int value, bool leadingZeros, Span<byte> segments)
    {
        // from the right, in one pass: the digits, at least one; then the minus (right before them, or on the first
        // digit before the zeros) and blanks or zeros
        var minus = value < 0;
        var magnitude = minus ? 0u - (uint)value : (uint)value;
        var blank = leadingZeros ? SevenSegment.Pattern(0) : (byte)0;
        var first = true;
        var at = segments.Length;
        while (at != 0)
        {
            at--;
            byte shown;
            if (first || magnitude != 0)
            {
                first = false;
                shown = SevenSegment.Pattern((int)(magnitude % 10));
                magnitude /= 10;
            }
            else if (minus && (!leadingZeros || at == 0))
            {
                shown = Dash;
                minus = false;
            }
            else
            {
                shown = blank;
            }

            segments[at] = shown;
        }

        // digits left over, or no room for the minus: it does not fit
        if (magnitude != 0 || minus)
        {
            Dashes(segments);
        }
    }

    /// <summary>
    /// The segments of a time on 4 digits: <paramref name="hours"/> and <paramref name="minutes"/> with two digits
    /// each ("09:05"), the colon (bit 7 of digit 1) when <paramref name="colon"/>; '-' on every digit when one is
    /// outside 0 to 99.
    /// </summary>
    public static void Digits(int hours, int minutes, bool colon, Span<byte> segments)
    {
        var packed = Packed(hours, minutes, colon);
        segments[0] = (byte)packed;
        segments[1] = (byte)(packed >> 8);
        segments[2] = (byte)(packed >> 16);
        segments[3] = (byte)(packed >> 24);
    }

    /// <summary>A '-' on every digit of <paramref name="segments"/>.</summary>
    private static void Dashes(Span<byte> segments) => segments.Fill(Dash);

    /// <summary>'-' on each of 4 digits, packed as <see cref="ShowPacked"/> takes them.</summary>
    private const uint FourDashes = 0x4040_4040;

    /// <summary>
    /// The 4 digits of <paramref name="value"/> as <see cref="Digits(int, bool, Span{byte})"/> works them out, packed
    /// as <see cref="ShowPacked"/> takes them (the leftmost in bits 0 to 7). The values that fit, -999 to 9999, take 16
    /// bits and leave room for a minus, so a program that shows numbers on this module alone has no 32-bit division
    /// and no span to fill.
    /// </summary>
    private static uint Packed(int value, bool leadingZeros)
    {
        if (value < -999 || value > 9999)
        {
            return FourDashes;
        }

        var minus = value < 0;
        var magnitude = minus ? -value : value;
        var blank = leadingZeros ? SevenSegment.Pattern(0) : (byte)0;
        var packed = 0u;
        for (var digit = 1; digit < 16; digit <<= 1)
        {
            // from the right: the digits, at least one; then the minus (right before them, or on the first digit
            // before the zeros) and blanks or zeros
            byte segments;
            if (digit == 1 || magnitude != 0)
            {
                segments = SevenSegment.Pattern(magnitude % 10);
                magnitude /= 10;
            }
            else if (minus && (!leadingZeros || digit == 8))
            {
                segments = Dash;
                minus = false;
            }
            else
            {
                segments = blank;
            }

            packed = (packed << 8) | segments;
        }

        return packed;
    }

    /// <summary>
    /// The 4 digits of a time as <see cref="Digits(int, int, bool, Span{byte})"/> works them out, packed as
    /// <see cref="ShowPacked"/> takes them (the leftmost in bits 0 to 7).
    /// </summary>
    private static uint Packed(int hours, int minutes, bool colon)
    {
        // 0 to 99: divisions of a byte
        var packed = (uint)hours < 100 && (uint)minutes < 100
            ? Pair((byte)hours) | (Pair((byte)minutes) << 16)
            : FourDashes;
        return colon ? packed | 0x8000 : packed;
    }

    /// <summary>The two digits of <paramref name="value"/> (0 to 99), the tens in bits 0 to 7.</summary>
    private static uint Pair(byte value) => SevenSegment.Pattern(value / 10) | ((uint)SevenSegment.Pattern(value % 10) << 8);

    /// <summary>The 4 digits packed in <paramref name="segments"/>, the leftmost in bits 0 to 7, as <see cref="Show(ReadOnlySpan{byte})"/> shows them.</summary>
    private readonly bool ShowPacked(uint segments)
    {
        if (_clk == 0 || _dio == 0)
        {
            return false;
        }

        var answered = Begin();
        for (var digit = 1; digit < 16; digit <<= 1)
        {
            answered = Byte((byte)segments) && answered;
            segments >>= 8;
        }

        return End(answered);
    }

    /// <summary>An update's first frame (the data command) and the start of the second (the address); true when the chip took both.</summary>
    private readonly bool Begin()
    {
        var answered = Frame(WriteData);
        Start();
        return Byte(Address) && answered;
    }

    /// <summary>The end of an update's second frame and the third (the display control); true when that and <paramref name="answered"/>.</summary>
    private readonly bool End(bool answered)
    {
        Stop();
        return Frame(_control) && answered;
    }

    /// <summary>A frame of one byte, <paramref name="value"/>: start, the byte, stop; true when the chip took it.</summary>
    private readonly bool Frame(byte value)
    {
        Start();
        var answered = Byte(value);
        Stop();
        return answered;
    }

    /// <summary>A frame's start: DIO falls while CLK is high.</summary>
    private readonly void Start() => Line(_dio, false);

    /// <summary>
    /// One byte, least significant bit first, and its ninth clock; true when the chip pulled DIO low in it (ACK). CLK
    /// is high before it and after it: each line is pulled low only when it is high (or while CLK is low, for DIO),
    /// since pulling a line low again lets it go for a moment on some chips (the RP2040's runtime turns the output
    /// off before it sets it), which on CLK would be a clock.
    /// </summary>
    private readonly bool Byte(byte value)
    {
        // the eight bits, then the ninth clock as a ninth bit of 1: DIO let go, for the chip to pull it low while CLK is
        // high; then hold it low, so that it stays low when the chip lets it go as CLK falls
        // (a bit above them, 0x200, ends the loop: a loop the compiler cannot count, which it keeps a loop)
        for (var bits = value | 0x300; bits != 1; bits >>= 1)
        {
            Clock((bits & 1) != 0);
        }

        var answered = !Pin.Read(_dio - 1);
        if (answered)
        {
            Line(_dio, false);
        }

        return answered;
    }

    /// <summary>A frame's stop: CLK low, DIO low, CLK high, then DIO rises while CLK is high.</summary>
    private readonly void Stop()
    {
        Clock(false);
        Line(_dio, true);
    }

    /// <summary>One clock: CLK low, DIO let go (high) or pulled low, CLK high again; the chip reads DIO as CLK rises.</summary>
    private readonly void Clock(bool dio)
    {
        Line(_clk, false);
        Line(_dio, dio);
        Line(_clk, true);
    }

    /// <summary>
    /// A line (a pin as the fields keep it: its number + 1) let go (high, by its pull-up) or pulled low, then half a
    /// clock's period.
    /// </summary>
    private static void Line(byte pin, bool high)
    {
        if (high)
        {
            Pin.Release(pin - 1);
        }
        else
        {
            Pin.Low(pin - 1);
        }

        Timing.DelayMicroseconds(Wait);
    }
}
