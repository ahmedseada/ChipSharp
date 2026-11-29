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
/// <see cref="Pin.Output"/> and lets it go with <see cref="Pin.Input(int, Pull)"/> and the chip's pull-up, never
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
/// leading zeros, what does not fit, times with the colon). Runs in the simulators and on boards, and its size and RAM on
/// each chip, come later.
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
        Start();
        var answered = Byte(WriteData);
        Stop();
        Start();
        answered &= Byte(Address);
        for (var i = 0; i < digits; i++)
        {
            answered &= Byte(segments[i]);
        }

        Stop();
        Start();
        answered &= Byte(_control);
        Stop();
        return answered;
    }

    /// <summary>
    /// Shows <paramref name="value"/> in decimal on the 4 digits, right-aligned: blank on the left, or zeros when
    /// <paramref name="leadingZeros"/>; '-' before a negative one; "----" for one that does not fit (above 9999, below -999).
    /// </summary>
    public readonly bool Number(int value, bool leadingZeros = false)
    {
        Span<byte> segments = stackalloc byte[4];
        Digits(value, leadingZeros, segments);
        return Show(segments);
    }

    /// <summary>
    /// Shows <paramref name="hours"/> and <paramref name="minutes"/> as "hh:mm" (with the colon when
    /// <paramref name="colon"/>, so it can blink); "--:--" for a value outside 0 to 99.
    /// </summary>
    public readonly bool Time(int hours, int minutes, bool colon = true)
    {
        Span<byte> segments = stackalloc byte[4];
        Digits(hours, minutes, colon, segments);
        return Show(segments);
    }

    /// <summary>
    /// Sets the brightness, 0 (1/16 of the time) to 7 (14/16; clamped), and turns the display on, or off when
    /// <paramref name="on"/> is false (it keeps its digits): sent now, and with each update after.
    /// </summary>
    public bool Brightness(int level, bool on = true)
    {
        _control = Control(level, on);
        if (_clk == 0 || _dio == 0)
        {
            return false;
        }

        Start();
        var answered = Byte(_control);
        Stop();
        return answered;
    }

    /// <summary>Every segment of the 4 digits off.</summary>
    public readonly bool Clear()
    {
        Span<byte> segments = stackalloc byte[4];
        segments[0] = 0;
        segments[1] = 0;
        segments[2] = 0;
        segments[3] = 0;
        return Show(segments);
    }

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
        var magnitude = value < 0 ? 0u - (uint)value : (uint)value;
        var at = segments.Length;
        var fits = true;
        do
        {
            if (at == 0)
            {
                fits = false;
                break;
            }

            segments[--at] = SevenSegment.Pattern((int)(magnitude % 10));
            magnitude /= 10;
        }
        while (magnitude != 0);

        // the minus: right before the digits, or on the first digit before the zeros
        var minus = value < 0 ? (leadingZeros ? 0 : at - 1) : -1;
        if (value < 0 && at == 0)
        {
            fits = false;
        }

        for (var i = 0; i < segments.Length; i++)
        {
            if (!fits)
            {
                segments[i] = Dash;
            }
            else if (i == minus)
            {
                segments[i] = Dash;
            }
            else if (i < at)
            {
                segments[i] = leadingZeros ? SevenSegment.Pattern(0) : (byte)0;
            }
        }
    }

    /// <summary>
    /// The segments of a time on 4 digits: <paramref name="hours"/> and <paramref name="minutes"/> with two digits
    /// each ("09:05"), the colon (bit 7 of digit 1) when <paramref name="colon"/>; '-' on every digit when one is
    /// outside 0 to 99.
    /// </summary>
    public static void Digits(int hours, int minutes, bool colon, Span<byte> segments)
    {
        var fits = (uint)hours < 100 && (uint)minutes < 100;
        segments[0] = fits ? SevenSegment.Pattern(hours / 10) : Dash;
        segments[1] = (byte)((fits ? SevenSegment.Pattern(hours % 10) : Dash) | (colon ? 0x80 : 0));
        segments[2] = fits ? SevenSegment.Pattern(minutes / 10) : Dash;
        segments[3] = fits ? SevenSegment.Pattern(minutes % 10) : Dash;
    }

    /// <summary>A frame's start: DIO falls while CLK is high.</summary>
    private readonly void Start() => Dio(false);

    /// <summary>
    /// One byte, least significant bit first, and its ninth clock; true when the chip pulled DIO low in it (ACK). CLK
    /// is high before it and after it: each line is pulled low only when it is high (or while CLK is low, for DIO),
    /// since pulling a line low again lets it go for a moment on some chips (the RP2040's runtime turns the output
    /// off before it sets it), which on CLK would be a clock.
    /// </summary>
    private readonly bool Byte(int value)
    {
        for (var bit = 0; bit < 8; bit++)
        {
            // DIO changes while CLK is low; the chip reads it as CLK rises
            Clk(false);
            Dio(((value >> bit) & 1) != 0);
            Clk(true);
        }

        // the ninth clock: DIO let go, the chip pulls it low while CLK is high; then hold it low, so that it stays low
        // when the chip lets it go as CLK falls
        Clk(false);
        Dio(true);
        Clk(true);
        var answered = !Pin.Read(_dio - 1);
        if (answered)
        {
            Dio(false);
        }

        return answered;
    }

    /// <summary>A frame's stop: CLK low, DIO low, CLK high, then DIO rises while CLK is high.</summary>
    private readonly void Stop()
    {
        Clk(false);
        Dio(false);
        Clk(true);
        Dio(true);
    }

    /// <summary>CLK let go (high, by its pull-up) or pulled low, then a wait.</summary>
    private readonly void Clk(bool high) => Line(_clk - 1, high);

    /// <summary>DIO let go (high, by its pull-up) or pulled low, then a wait.</summary>
    private readonly void Dio(bool high) => Line(_dio - 1, high);

    /// <summary>A line let go or pulled low, then half a clock's period.</summary>
    private static void Line(int pin, bool high)
    {
        if (high)
        {
            Pin.Input(pin, Pull.Up);
        }
        else
        {
            Pin.Output(pin);
        }

        Timing.DelayMicroseconds(Wait);
    }
}
