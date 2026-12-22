using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A character LCD wired straight to the chip's pins, with no I2C backpack: an HD44780 (or a chip that works like one: a
/// 16×2 "1602", a 20×4 "2004") on six pins, RS, E and D4 to D7, its RW pin tied to GND and its D0 to D3 left open; a
/// seventh pin can switch the backlight. It has <see cref="Lcd"/>'s members, on a struct: make one with its pins,
/// <see cref="Open"/> it, then write on it:
/// <code>
/// var lcd = new LcdPins(rs: 12, enable: 11, d4: 5, d5: 4, d6: 3, d7: 2);
/// lcd.Open();                           // a 16x2; lcd.Open(columns: 20, rows: 4) for a 2004
/// lcd.Write(0, 0, "Hello");
/// lcd.Write(6, 0, 42);
/// lcd.Line(1, "ready");
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Columns, rows, text cut at the end of its row, the chars shown and the program's own characters are as
/// <see cref="Lcd"/> has them. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one
/// that said false) the other methods do nothing. A struct of 9 bytes, so a program has as many displays as it has
/// pins; it keeps the display's size, so pass it by <c>ref</c> (or keep it in a static field), not as a copy made before
/// <see cref="Open"/>.
/// </para>
/// <para>
/// How it drives it, as the HD44780U's datasheet has it (Hitachi, HD44780U (LCD-II), ADE-207-272(Z), '99.9, Rev. 0.0):
/// RS says what the byte is (low an instruction, high a character), and a byte goes as its upper four bits, then its
/// lower four, on D4 to D7 ("Interfacing to the MPU"), each four taken as E falls. Around each edge of E it waits 1 us,
/// more than any of "Bus Timing Characteristics" asks at 2.7 V or 5 V: RS set 60 ns before E rises (tAS), E high for 450
/// ns (PWEH), the data set 195 ns before E falls (tDSW) and held 10 ns after (tH), and 1 us from one rise of E to the
/// next (tcycE).
/// </para>
/// <para>
/// With RW tied low the program cannot read the busy flag, so each byte is followed by the longest time the display can
/// take. "Table 6 Instructions" gives 37 us, and 1.52 ms for clearing the display, with its oscillator at 270 kHz, and
/// says both grow as the oscillator slows; "Clock Characteristics" lets it run at 190 kHz, where they are 53 us and 2.16
/// ms, and its address counter moves up to 8 us after that (tADD, 1.5 of its periods). So a byte waits 61 us and
/// <see cref="Clear"/> 3 ms. A row of 16 takes about 1.2 ms. <see cref="Open"/> starts the display as "Figure 24 4-Bit
/// Interface" ("Initializing by Instruction") says, which works from any state, also after a reset of the chip alone in
/// the middle of a byte. <see cref="Open"/> and <see cref="Clear"/> wait longer (about 60 ms and 3 ms), so an interrupt
/// handler cannot call them.
/// </para>
/// <para>
/// Nothing the display sends comes back, so <see cref="Open"/> cannot tell whether one is there: it says true for pins
/// and a size that can be a display's.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/> and <see cref="Timing"/>: ChipSharp compiles what a
/// program calls of it with the program, for any chip. On .NET itself <see cref="Open"/> reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there. It shares <see cref="Lcd"/>'s instructions and
/// characters, not its code: <see cref="Lcd"/> run through a type of its own for each wiring made every program that uses
/// the backpack bigger, and no longer fit the STM8S103.
/// </para>
/// </remarks>
public struct LcdPins
{
    // the waits after each byte and after clearing the display, at the slowest oscillator: 37 us × 270 / 190 + 1.5 / 190
    // kHz, and 1.52 ms × 270 / 190
    private const int ByteMicroseconds = 61;
    private const int ClearMilliseconds = 3;
    private const int EdgeMicroseconds = 1;    // before E rises, while it is high, and after it falls

    // each pin + 1, so that 0 (a display made with default) is none
    private readonly byte _rs, _enable, _d4, _d5, _d6, _d7, _backlight;
    private byte _columns;                     // 0 until Open
    private byte _rows;

    /// <summary>
    /// A display whose RS, E and D4 to D7 are on these pins (the order of Arduino's LiquidCrystal), its RW on GND.
    /// <paramref name="backlight"/>, when there is one, is a pin that lights the backlight when it is high, through a
    /// transistor: the backlight takes more current than a pin gives (-1: none, the backlight wired to the supply).
    /// Touches no pin: <see cref="Open"/> does.
    /// </summary>
    public LcdPins(int rs, int enable, int d4, int d5, int d6, int d7, int backlight = -1)
    {
        _rs = Stored(rs);
        _enable = Stored(enable);
        _d4 = Stored(d4);
        _d5 = Stored(d5);
        _d6 = Stored(d6);
        _d7 = Stored(d7);
        _backlight = Stored(backlight);
        _columns = 0;
        _rows = 0;
    }

    /// <summary>
    /// Sets up the display of <paramref name="columns"/> by <paramref name="rows"/> characters (16 and 2 for a 1602, 20
    /// and 4 for a 2004; 1 to 4 rows, at most 40 columns, and 20 on more than two rows): makes the pins outputs, waits
    /// for the display to power up (50 ms), puts it in 4-bit mode the datasheet's way, clears it and turns it and the
    /// backlight on, with no cursor. False, with no pin touched, when a pin is missing (one outside 0 to 254, a display
    /// made with <c>default</c>) or the size is not one an HD44780 has, and then the other methods do nothing; else
    /// true, whether a display is there or not (it has no way to answer).
    /// </summary>
    public bool Open(int columns = 16, int rows = 2)
    {
        _columns = 0;
        _rows = 0;
        if (_rs == 0 || _enable == 0 || _d4 == 0 || _d5 == 0 || _d6 == 0 || _d7 == 0 || !Lcd.Fits(columns, rows))
        {
            return false;
        }

        // E low before anything else, so that no level on the other pins is taken for a byte
        Low(_enable);
        Low(_rs);
        Low(_d4);
        Low(_d5);
        Low(_d6);
        Low(_d7);
        _columns = (byte)columns;
        _rows = (byte)rows;
        Backlight(true);
        if (_backlight != 0)
        {
            Pin.Output(_backlight - 1);
        }

        // figure 24: more than 40 ms after the supply reaches 2.7 V; a function set of 8-bit data three times, more than
        // 4.1 ms after the first and 100 us after the second, which puts it in 8-bit mode from any state, also from the
        // middle of a byte in 4-bit mode; then one of 4-bit data
        Timing.DelayMilliseconds(50);
        Half(Lcd.EightBits);
        Timing.DelayMicroseconds(4500);
        Half(Lcd.EightBits);
        Timing.DelayMicroseconds(100);
        Half(Lcd.EightBits);
        Half(Lcd.FourBits >> 4);

        // in 4-bit mode: the lines and the font, the display off, cleared, the address moving right; then on
        Send(Lcd.FourBits | (rows > 1 ? Lcd.TwoLines : 0), false);
        Send(Lcd.DisplayOff, false);
        Clear();
        Send(Lcd.EntryMode, false);
        Send(Lcd.DisplayOn, false);
        return true;
    }

    /// <summary>Clears the display (every character a space) and waits the 3 ms it may take.</summary>
    public readonly void Clear()
    {
        if (_columns > 0)
        {
            Send(Lcd.ClearDisplay, false);
            Timing.DelayMilliseconds(ClearMilliseconds);
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> from <paramref name="column"/> on, in <paramref name="row"/>; what is there after it
    /// stays. Nothing for null.
    /// </summary>
    public readonly void Write(int column, int row, string text)
    {
        var length = text is null ? 0 : text.Length;
        var end = End(column, row, length);
        var first = column < 0 ? -column : 0;
        if (first < end)
        {
            MoveTo(column + first, row);
            for (var i = first; i < end; i++)
            {
                Send(Lcd.Code(text![i]), true);
            }
        }
    }

    /// <summary>Writes the chars of <paramref name="text"/> from <paramref name="column"/> on, in <paramref name="row"/>.</summary>
    public readonly void Write(int column, int row, ReadOnlySpan<char> text)
    {
        var end = End(column, row, text.Length);
        var first = column < 0 ? -column : 0;
        if (first < end)
        {
            MoveTo(column + first, row);
            for (var i = first; i < end; i++)
            {
                Send(Lcd.Code(text[i]), true);
            }
        }
    }

    /// <summary>Writes one char at <paramref name="column"/> in <paramref name="row"/>.</summary>
    public readonly void Write(int column, int row, char character)
    {
        if (column >= 0 && End(column, row, 1) > 0)
        {
            MoveTo(column, row);
            Send(Lcd.Code(character), true);
        }
    }

    /// <summary>
    /// Writes <paramref name="number"/> in decimal, from <paramref name="column"/> on, in <paramref name="row"/>: '-' and
    /// its digits, as many as it has ("7", "-120"), with no string made.
    /// </summary>
    public readonly void Write(int column, int row, int number)
    {
        // the digits from the last, then '-': int.MinValue's magnitude is a uint
        Span<char> digits = stackalloc char[11];
        var magnitude = number < 0 ? 0u - (uint)number : (uint)number;
        var at = digits.Length;
        do
        {
            digits[--at] = (char)('0' + (int)(magnitude % 10));
            magnitude /= 10;
        }
        while (magnitude != 0);

        if (number < 0)
        {
            digits[--at] = '-';
        }

        Write(column, row, (ReadOnlySpan<char>)digits[at..]);
    }

    /// <summary>
    /// Writes <paramref name="text"/> as the whole of <paramref name="row"/>: from column 0, then spaces to the end, so
    /// nothing of what was there before is left (the way to show a status line). Spaces only for null.
    /// </summary>
    public readonly void Line(int row, string text)
    {
        if (row >= 0 && row < _rows)
        {
            var length = text is null ? 0 : text.Length;
            MoveTo(0, row);
            for (var i = 0; i < _columns; i++)
            {
                Send(i < length ? Lcd.Code(text![i]) : ' ', true);
            }
        }
    }

    /// <summary>Writes the chars of <paramref name="text"/> as the whole of <paramref name="row"/>, then spaces to its end.</summary>
    public readonly void Line(int row, ReadOnlySpan<char> text)
    {
        if (row >= 0 && row < _rows)
        {
            MoveTo(0, row);
            for (var i = 0; i < _columns; i++)
            {
                Send(i < text.Length ? Lcd.Code(text[i]) : ' ', true);
            }
        }
    }

    /// <summary>
    /// Makes character <paramref name="code"/> (0 to 7) a picture of your own, <paramref name="rows"/> its 8 rows of 5
    /// pixels, each drawn as text with <see cref="Picture.Row"/>, as <see cref="Lcd.Character"/> does; a row not given is
    /// blank. <see cref="WriteCharacter"/> shows it. The display keeps it until its power goes off.
    /// </summary>
    public readonly void Character(int code, params ReadOnlySpan<byte> rows)
    {
        if (_columns > 0 && code >= 0 && code < Lcd.Characters)
        {
            Send(Lcd.SetCharacterAddress | (code * Lcd.CharacterRows), false);
            for (var row = 0; row < Lcd.CharacterRows; row++)
            {
                Send(row < rows.Length ? rows[row] : 0, true);
            }
        }
    }

    /// <summary>
    /// Shows character <paramref name="code"/> (0 to 7), the picture <see cref="Character"/> made, at
    /// <paramref name="column"/> in <paramref name="row"/>; nothing for a code outside 0 to 7 or a place outside the
    /// display.
    /// </summary>
    public readonly void WriteCharacter(int column, int row, int code)
    {
        if (column >= 0 && code >= 0 && code < Lcd.Characters && End(column, row, 1) > 0)
        {
            MoveTo(column, row);
            Send(code, true);
        }
    }

    /// <summary>
    /// Turns the backlight on (true, as <see cref="Open"/> leaves it) or off; the text stays. Nothing for a display made
    /// without a backlight pin.
    /// </summary>
    public readonly void Backlight(bool on)
    {
        if (_columns > 0 && _backlight != 0)
        {
            Pin.Write(_backlight - 1, on);
        }
    }

    /// <summary>
    /// Where a text of <paramref name="length"/> chars at <paramref name="column"/> in <paramref name="row"/> stops being
    /// on the display: the index of the first char past the row's end (or past the text); 0 when the row is not there.
    /// </summary>
    private readonly int End(int column, int row, int length)
    {
        if (row < 0 || row >= _rows || column >= _columns)
        {
            return 0;
        }

        return _columns - column < length ? _columns - column : length;
    }

    /// <summary>
    /// The HD44780's address of the column in the row (both on the display): row 0 from 0x00, row 1 from 0x40, rows 2 and
    /// 3 going on after them.
    /// </summary>
    private readonly void MoveTo(int column, int row)
    {
        var start = (row & 1) == 0 ? 0x00 : 0x40;
        if (row >= 2)
        {
            start += _columns;
        }

        Send(Lcd.SetAddress | (start + column), false);
    }

    /// <summary>
    /// One byte for the HD44780, an instruction or a <paramref name="character"/> (RS high): its upper four bits, then its
    /// lower four; then the wait for it.
    /// </summary>
    private readonly void Send(int value, bool character)
    {
        Pin.Write(_rs - 1, character);
        Pulse(value >> 4);
        Pulse(value);
        Timing.DelayMicroseconds(ByteMicroseconds);
    }

    /// <summary>
    /// The upper four bits of an instruction alone, while the HD44780 may be in 8-bit mode (RS is low then); then the wait
    /// for it.
    /// </summary>
    private readonly void Half(int bits)
    {
        Pulse(bits);
        Timing.DelayMicroseconds(ByteMicroseconds);
    }

    /// <summary>The lowest four of <paramref name="bits"/> on D4 to D7, E high, then low, when the HD44780 takes them.</summary>
    private readonly void Pulse(int bits)
    {
        Pin.Write(_d4 - 1, (bits & 1) != 0);
        Pin.Write(_d5 - 1, (bits & 2) != 0);
        Pin.Write(_d6 - 1, (bits & 4) != 0);
        Pin.Write(_d7 - 1, (bits & 8) != 0);
        Timing.DelayMicroseconds(EdgeMicroseconds);
        Pin.Write(_enable - 1, true);
        Timing.DelayMicroseconds(EdgeMicroseconds);
        Pin.Write(_enable - 1, false);
        Timing.DelayMicroseconds(EdgeMicroseconds);
    }

    /// <summary>Makes a pin (as the fields keep it) an output that starts low.</summary>
    private static void Low(byte stored)
    {
        Pin.Write(stored - 1, false);
        Pin.Output(stored - 1);
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
