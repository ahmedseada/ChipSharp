using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A TM1638 LED and key board on three pins of its own, STB, CLK and DIO (the TM1638's own serial bus, not SPI or
/// I2C): the common "LED&amp;KEY" board, with 8 digits of 7 segments, 8 LEDs and 8 buttons, or any board of the chip's.
/// Make one with its pins, then show numbers, text or raw segments, light the LEDs and read the buttons:
/// <code>
/// var board = new Tm1638(stb: 2, clk: 3, dio: 4);
/// board.Clear();                       // every digit and LED off
/// board.Number(-1250);                 // "   -1250", right-aligned on the 8 digits
/// board.Text("C0FFEE.5");              // "C0FFEE.5 ": the chars SevenSegment.Pattern draws, '.' the point
/// board.Led(0, true);                  // the leftmost LED
/// var buttons = board.Buttons();       // bit 0 S1 (the leftmost) to bit 7 S8, 1 while pressed
/// board.Brightness(2);                 // dimmer (0 to 7)
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol, as Titan Micro's TM1638 datasheet has it ("LED Driver Controller TM1638", www.titanmec.com: sections 7
/// and 8, and the timing charts of section 10): STB low starts a command, its first byte the instruction; each byte goes
/// least significant bit first on DIO, which the chip reads as CLK rises; STB high ends the command. A data instruction
/// (64: write, the address going up; 68: write, the address fixed; 66: read the keys), an address instruction (192 +
/// the address, 0 to 15) followed by the bytes for the display memory, and the display control (136 + brightness 0 to
/// 7; 128 off). The memory's 16 bytes drive the segment and grid pins; on the LED&amp;KEY board (Handson Technology's
/// "TM1638 7 Segment Display Keypad &amp; LED Module" user guide, MDU1093) the even addresses are the 8 digits from the
/// left, their segments bit 0 A to bit 6 G and bit 7 the point (<see cref="SevenSegment.Pattern(int)"/>'s bits), and
/// the odd ones the 8 LEDs, bit 0 each. <see cref="Show"/>, <see cref="Led"/> and <see cref="Leds"/> write single
/// addresses (the datasheet's fixed-address flow), so the digits and the LEDs are written apart; each update ends with
/// the display control, so a board that powered up late still lights.
/// </para>
/// <para>
/// The keys: after the read instruction (66) the chip sends 4 bytes, least significant bit first, the data changing as
/// CLK falls and steady as it rises, after a wait of at least 1 us (section 8.2, Twait); a byte n (0 to 3) holds the
/// keys of KS(2n + 1) in its bits 0 to 2 and of KS(2n + 2) in bits 4 to 6, one bit for each of the lines K1 to K3, 1
/// while the key is pressed (section 6, chart 4). <see cref="Keys"/> gives those 4 bytes; <see cref="Buttons()"/> the
/// LED&amp;KEY board's 8 buttons as one byte, each byte's bits 0 and 4 moved to bits n and n + 4, as the board's user
/// guide reads them, so bit 0 is S1 (the leftmost) and bit 7 S8.
/// </para>
/// <para>
/// DIO is open drain both ways, as the datasheet's note asks for the keys ("DIO output data is N pipe open-drain output,
/// when read key demand connect 1K-10K rising resistance"; its application circuits pull STB, CLK and DIO up with 10
/// kOhm): the driver pulls it low with <see cref="Pin.Low"/> and lets it go with <see cref="Pin.Release"/>, with the
/// chip's pull-up on, never driving it high, so the chip's answer never meets a high output. STB and CLK are driven
/// both ways (<see cref="Pin.Write"/>). Each half of a clock waits 2 us, a quarter of the 1 MHz the chip takes: an
/// update of the 8 digits takes about 1 ms. The TM1638 is a 5 V part (VDD 5 V ± 10 %); a 3.3 V board drives its
/// inputs from below their datasheet's high level, which most boards take (as the TM1637's do), and a board with 10
/// kOhm pull-ups to 5 V puts 5 V on DIO: on a chip whose pins do not take 5 V (the Pico, the ESP32s), power the board
/// from 3.3 V.
/// </para>
/// <para>
/// The TM1638 never answers what it is sent, so nothing tells a missing board: the methods return nothing, and
/// <see cref="Buttons()"/> reads what the pull-up gives (every button pressed, 255) with no board there. Nothing
/// allocates and nothing stops the program; the waits are the bus's, so an interrupt handler cannot call it. A struct of
/// 4 bytes, the pins and the display control (the brightness), which <see cref="Brightness"/> changes, so keep a board in
/// one variable or field. <c>default</c> drives no pin.
/// </para>
/// <para>
/// How far it is proven: the static members run on .NET too (<see cref="Control"/>, <see cref="Buttons(ReadOnlySpan{byte})"/>,
/// <see cref="Digits(int, bool, Span{byte})"/>); the whole driver runs on the simulated Pico and Uno with a model of the
/// chip written from the datasheet (tools/rp2040-sim/devices/tm1638.mjs: <c>--tm1638 stb,clk,dio</c>, in tools/avr-sim
/// too), which decodes the pins' edges and answers the key reads. It has not been tried with a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin"/> and <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls
/// of it with the program, for any chip with three free pins.
/// </para>
/// </remarks>
public struct Tm1638
{
    /// <summary>The digits of the LED&amp;KEY board: 8.</summary>
    public const int DigitCount = 8;

    /// <summary>The bytes of the display memory: 16 (addresses 0 to 15).</summary>
    public const int MemorySize = 16;

    /// <summary>The bytes of a key scan: 4 (<see cref="Keys"/>).</summary>
    public const int KeyBytes = 4;

    // the instructions (datasheet section 7)
    private const int WriteUp = 0x40;          // data: write, the address going up after each byte
    private const int ReadKeys = 0x42;         // data: read the key scan
    private const int WriteFixed = 0x44;       // data: write, the address fixed
    private const int Address = 0xC0;          // address: + 0 to 15
    private const int DisplayOn = 0x88;        // display control: on, + the brightness, 0 to 7
    private const int DisplayOff = 0x80;

    // the point of a digit: bit 7
    private const byte Point = 0x80;

    // half a clock's period, about, and the wait before the keys' first bit (Twait, at least 1 us): microseconds
    private const int Wait = 2;

    // each pin + 1, so that 0 (a board made with default) is pin -1, which Pin ignores
    private readonly byte _stb;
    private readonly byte _clk;
    private readonly byte _dio;
    private byte _control;

    /// <summary>
    /// The board with STB on <paramref name="stb"/>, CLK on <paramref name="clk"/> and DIO on <paramref name="dio"/>:
    /// STB and CLK driven high, DIO let go (high, by the pull-up). Sends nothing yet.
    /// </summary>
    public Tm1638(int stb, int clk, int dio)
    {
        _stb = (uint)stb < 255 ? (byte)(stb + 1) : (byte)0;
        _clk = (uint)clk < 255 ? (byte)(clk + 1) : (byte)0;
        _dio = (uint)dio < 255 ? (byte)(dio + 1) : (byte)0;
        _control = DisplayOn | 7;              // on, the brightest
        Pin.Write(_stb - 1, true);
        Pin.Output(_stb - 1);
        Pin.Write(_clk - 1, true);
        Pin.Output(_clk - 1);
        Pin.Input(_dio - 1, Pull.Up);
    }

    /// <summary>
    /// Shows <paramref name="segments"/>, a byte for each digit from the left (at most 8), bit 0 for A to bit 6 for G and
    /// bit 7 for the point; the LEDs keep what they show.
    /// </summary>
    public readonly void Show(params ReadOnlySpan<byte> segments)
    {
        if (_stb == 0)
        {
            return;
        }

        var digits = segments.Length < DigitCount ? segments.Length : DigitCount;
        Command(WriteFixed);
        for (var i = 0; i < digits; i++)
        {
            Single(2 * i, segments[i]);
        }

        Command(_control);
    }

    /// <summary>
    /// Shows <paramref name="value"/> in decimal on the 8 digits, right-aligned: blank on the left, or zeros when
    /// <paramref name="leadingZeros"/>; '-' before a negative one; a '-' on every digit for one that does not fit
    /// (above 99999999, below -9999999).
    /// </summary>
    public readonly void Number(int value, bool leadingZeros = false)
    {
        Span<byte> segments = stackalloc byte[DigitCount];
        Digits(value, leadingZeros, segments);
        Show(segments);
    }

    /// <summary>
    /// Shows <paramref name="text"/> on the digits from the left, each char as <see cref="SevenSegment.Pattern(char)"/>
    /// draws it ('0' to '9', 'A' to 'F' in either case, '-', '_', ' '; '-' for the others); a '.' lights the point of
    /// the char before it. The digits past the text are blank; what does not fit (past 16 chars) is left out. Blank for
    /// null.
    /// </summary>
    public readonly void Text(string text)
    {
        Span<char> chars = stackalloc char[2 * DigitCount];
        var length = text is null ? 0 : text.Length < chars.Length ? text.Length : chars.Length;
        for (var i = 0; i < length; i++)
        {
            chars[i] = text![i];
        }

        Text((ReadOnlySpan<char>)chars[..length]);
    }

    /// <summary>Shows the chars of <paramref name="text"/>, as <see cref="Text(string)"/> does.</summary>
    public readonly void Text(ReadOnlySpan<char> text)
    {
        Span<byte> segments = stackalloc byte[DigitCount];
        Segments(text, segments);
        Show(segments);
    }

    /// <summary>Lights LED <paramref name="index"/> (0, the leftmost, to 7) when <paramref name="on"/>, or turns it off.</summary>
    public readonly void Led(int index, bool on)
    {
        if (_stb == 0 || (uint)index >= DigitCount)
        {
            return;
        }

        Command(WriteFixed);
        Single(2 * index + 1, (byte)(on ? 1 : 0));
        Command(_control);
    }

    /// <summary>The 8 LEDs at once: bit 0 of <paramref name="bits"/> for the leftmost to bit 7 for the rightmost, 1 lit.</summary>
    public readonly void Leds(int bits)
    {
        if (_stb == 0)
        {
            return;
        }

        Command(WriteFixed);
        for (var i = 0; i < DigitCount; i++)
        {
            Single(2 * i + 1, (byte)((bits >> i) & 1));
        }

        Command(_control);
    }

    /// <summary>
    /// Writes <paramref name="values"/> into the display memory from <paramref name="address"/> (0 to 15) on, the
    /// address going up after each byte (at most to 15): for boards wired otherwise than the LED&amp;KEY board.
    /// </summary>
    public readonly void Write(int address, params ReadOnlySpan<byte> values)
    {
        if (_stb == 0 || (uint)address >= MemorySize)
        {
            return;
        }

        var count = values.Length < MemorySize - address ? values.Length : MemorySize - address;
        Command(WriteUp);
        Begin();
        Byte(Address | address);
        for (var i = 0; i < count; i++)
        {
            Byte(values[i]);
        }

        End();
        Command(_control);
    }

    /// <summary>Every digit and LED off: the 16 bytes of the display memory 0.</summary>
    public readonly void Clear()
    {
        if (_stb == 0)
        {
            return;
        }

        Command(WriteUp);
        Begin();
        Byte(Address);
        for (var i = 0; i < MemorySize; i++)
        {
            Byte(0);
        }

        End();
        Command(_control);
    }

    /// <summary>
    /// Sets the brightness, 0 (1/16 of the time) to 7 (14/16; clamped), and turns the display on, or off when
    /// <paramref name="on"/> is false (it keeps what it shows): sent now, and with each update after.
    /// </summary>
    public void Brightness(int level, bool on = true)
    {
        _control = Control(level, on);
        if (_stb != 0)
        {
            Command(_control);
        }
    }

    /// <summary>
    /// The LED&amp;KEY board's buttons, read now: bit 0 for S1 (the leftmost) to bit 7 for S8, 1 while pressed
    /// (<see cref="Buttons(ReadOnlySpan{byte})"/> of the 4 bytes <see cref="Keys"/> reads). 0 for a board made with
    /// <c>default</c>.
    /// </summary>
    public readonly int Buttons()
    {
        Span<byte> scan = stackalloc byte[KeyBytes];
        return Keys(scan) ? Buttons(scan) : 0;
    }

    /// <summary>
    /// Reads the key scan into the first 4 bytes of <paramref name="scan"/>: byte n holds the keys of KS(2n + 1) in bits 0
    /// to 2 and of KS(2n + 2) in bits 4 to 6, one bit for each line K1 to K3, 1 while pressed. True when it read them;
    /// false for a span of fewer than 4 or a board made with <c>default</c>.
    /// </summary>
    public readonly bool Keys(Span<byte> scan)
    {
        if (_stb == 0 || scan.Length < KeyBytes)
        {
            return false;
        }

        Begin();
        Byte(ReadKeys);
        Line(_dio, true);                       // let DIO go: the chip drives it from the next fall of CLK
        Timing.DelayMicroseconds(Wait);         // Twait, at least 1 us
        for (var i = 0; i < KeyBytes; i++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                Line(_clk, false);
                Line(_clk, true);
                if (Pin.Read(_dio - 1))
                {
                    value |= 1 << bit;
                }
            }

            scan[i] = (byte)value;
        }

        End();
        return true;
    }

    /// <summary>
    /// The LED&amp;KEY board's 8 buttons from the 4 bytes of a key scan (<see cref="Keys"/>): bits 0 and 4 of byte n
    /// become bits n and n + 4, so bit 0 is S1 and bit 7 S8, as the board's user guide reads them. The other bits are
    /// left out.
    /// </summary>
    public static int Buttons(ReadOnlySpan<byte> scan)
    {
        var buttons = 0;
        var count = scan.Length < KeyBytes ? scan.Length : KeyBytes;
        for (var i = 0; i < count; i++)
        {
            buttons |= (scan[i] & 0x11) << i;
        }

        return buttons;
    }

    /// <summary>The display control byte: 136 + <paramref name="level"/> (0 to 7, clamped) when on, 128 when off.</summary>
    public static byte Control(int level, bool on) =>
        (byte)(on ? DisplayOn | (level < 0 ? 0 : level > 7 ? 7 : level) : DisplayOff);

    /// <summary>
    /// The segments of <paramref name="value"/> in decimal on as many digits as <paramref name="segments"/> has, as
    /// <see cref="Tm1637.Digits(int, bool, Span{byte})"/> works them out: right-aligned, blank or zeros on the left, '-'
    /// before a negative one, a '-' on every digit for one that does not fit.
    /// </summary>
    public static void Digits(int value, bool leadingZeros, Span<byte> segments) =>
        Tm1637.Digits(value, leadingZeros, segments);

    /// <summary>
    /// The segments of <paramref name="text"/> on the digits of <paramref name="segments"/> from the left: each char's
    /// <see cref="SevenSegment.Pattern(char)"/>, a '.' as the point of the char before it (or a digit of its own when it
    /// comes first or after another '.'); the digits past the text 0.
    /// </summary>
    public static void Segments(ReadOnlySpan<char> text, Span<byte> segments)
    {
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = 0;
        }

        var at = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '.' && at > 0 && (segments[at - 1] & Point) == 0)
            {
                segments[at - 1] |= Point;     // the point of the digit before
                continue;
            }

            if (at == segments.Length)
            {
                break;
            }

            segments[at++] = c == '.' ? Point : SevenSegment.Pattern(c);
        }
    }

    /// <summary>A command of one byte: STB low, the byte, STB high.</summary>
    private readonly void Command(int value)
    {
        Begin();
        Byte(value);
        End();
    }

    /// <summary>A write of one byte at one address (after the fixed-address instruction): STB low, the address, the byte, STB high.</summary>
    private readonly void Single(int address, byte value)
    {
        Begin();
        Byte(Address | address);
        Byte(value);
        End();
    }

    /// <summary>STB low: a command starts, its next byte the instruction.</summary>
    private readonly void Begin() => Line(_stb, false);

    /// <summary>STB high, DIO let go: the command ends.</summary>
    private readonly void End()
    {
        Line(_stb, true);
        Line(_dio, true);
    }

    /// <summary>One byte, least significant bit first: each bit on DIO while CLK is low, read by the chip as CLK rises.</summary>
    private readonly void Byte(int value)
    {
        // a bit above the byte, 0x100, ends the loop: a loop the compiler cannot count, which it keeps a loop
        for (var bits = (value & 0xFF) | 0x100; bits != 1; bits >>= 1)
        {
            Line(_clk, false);
            Line(_dio, (bits & 1) != 0);
            Line(_clk, true);
        }
    }

    /// <summary>
    /// A line (a pin as the fields keep it: its number + 1) high or low, then half a clock's period: DIO let go (high, by
    /// the pull-up) or pulled low; STB and CLK driven.
    /// </summary>
    private readonly void Line(byte pin, bool high)
    {
        if (pin == _dio)
        {
            if (high)
            {
                Pin.Release(pin - 1);
            }
            else
            {
                Pin.Low(pin - 1);
            }
        }
        else
        {
            Pin.Write(pin - 1, high);
        }

        Timing.DelayMicroseconds(Wait);
    }
}
