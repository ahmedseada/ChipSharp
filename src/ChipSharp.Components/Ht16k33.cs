using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Holtek HT16K33 LED driver with key scan on an I2C bus: the chip of the 8x8 LED matrix backpacks and the 4-digit
/// 7-segment backpacks (Adafruit's, and the boards made like them), and of bare HT16K33 boards for a matrix of your own,
/// up to 16 by 8 LEDs and 39 keys. <see cref="I2c.Open"/> the bus, make one, then <see cref="Open"/> it:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var digits = new Ht16k33(bus: 0);                  // A0 to A2 low; new Ht16k33(bus: 0, AddressPins.A0) for A0 high
/// if (digits.Open())                                 // false when nothing answers
/// {
///     digits.Time(12, 34);                           // "12:34" on a 7-segment backpack
///     digits.Brightness(8);                          // 0 to 15
/// }
///
/// var matrix = new Ht16k33(bus: 0, AddressPins.A1);  // an 8x8 matrix backpack at the next address but one
/// matrix.Open();
/// matrix.Show(Picture.Row("..####.."), Picture.Row(".#....#."), Picture.Row("..####.."));
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The chip, as Holtek's HT16K33 datasheet (rev. 1.10, May 2011) has it: the address 1110 A2 A1 A0 on the 28-pin chip
/// (112 to 119; "Slave Addressing"), pins not wired being 0. Each command is one byte written alone: the system setup
/// 32 + S (the oscillator on, 33), the display setup 128 + blink × 2 + D (on: 129), the dimming 224 + 0 to 15 (1/16 to
/// 16/16 of the time) and the ROW/INT setup 160 (the shared pin a row output). The display memory is 16 bytes, from
/// address 0: two for each of COM0 to COM7, the first for ROW0 to ROW7 (bit 0 ROW0), the second for ROW8 to ROW15
/// ("Display Memory - RAM Structure"); a write of the address and then the bytes fills it, the address going up. The key
/// memory is 6 bytes from address 64, two for each of KS0 to KS2, K1 to K8 in the first (bit 0 K1) and K9 to K13 in
/// bits 0 to 4 of the second; it is read in one go from 64, and reading it clears it, so a key pressed since the last
/// read is 1 once ("Key Data Memory - RAM Structure"). Address 96 is the interrupt flag: not 0 once a key has been
/// pressed, until the keys are read.
/// </para>
/// <para>
/// <see cref="Open"/> turns the oscillator on, makes the shared pin a row output, sets the brightness to 16/16, clears the
/// display memory (it powers up with what it had) and only then turns the display on, with no blinking. The rest write
/// the memory: <see cref="Row"/> two bytes of one COM line, as the datasheet lays them; <see cref="Show"/> an 8x8
/// picture as the 8x8 matrix backpacks are wired (Adafruit_LEDBackpack's 8x8 matrix: row y on COM y, the pixel at x on
/// ROW (x + 7) % 8, so the leftmost on ROW7), each row a byte with bit 7 the leftmost pixel, as
/// <see cref="Picture.Row"/> draws it; <see cref="Segments"/>, <see cref="Number"/> and <see cref="Time"/> 4 digits as
/// the 4-digit 7-segment backpacks are wired (Adafruit_7segment: the digits on COM0, COM1, COM3 and COM4, the colon bit
/// 1 of COM2), each digit's segments bit 0 A to bit 6 G and bit 7 the point, as <see cref="SevenSegment.Pattern(int)"/>
/// draws them. A board wired otherwise takes <see cref="Row"/>.
/// </para>
/// <para>
/// The keys: <see cref="Keys"/> reads the 6 bytes of the key memory, <see cref="Pressed"/> says whether a key of them
/// is 1, and <see cref="KeysWaiting"/> reads the interrupt flag. The key lines share the row pins (K1 is ROW3 on the
/// 28-pin chip), each key wired through a diode as the datasheet's key matrix shows; the backpacks above have no keys.
/// </para>
/// <para>
/// Each method says true when the chip took every byte, false when nothing answered (no board, a wire off): nothing
/// allocates, nothing stops the program, nothing waits but the bus. A struct of 2 bytes, the bus and the address: one
/// for each board. <c>default</c> is the address 0, which nothing answers. The backpacks take 3.3 V or 5 V (the chip
/// 4.5 to 5.5 V by its datasheet; Adafruit's backpacks run it from 3.3 V as well).
/// </para>
/// <para>
/// How far it is proven: <see cref="MatrixRow"/> and <see cref="Pressed"/> run on .NET too; the whole driver runs on
/// the simulated Pico and Uno with a model of the chip written from the datasheet (tools/rp2040-sim/devices/ht16k33.mjs:
/// <c>--i2c 0:0x70=ht16k33</c>), which prints its memory as a matrix or as digits and holds keys. It has not been tried
/// with a real board.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/>, <see cref="I2c.ReadRegisters"/> and <see cref="I2c.ReadByte(int, int, int)"/>: ChipSharp compiles what a program calls of it
/// with the program, for a chip whose target has I2C.
/// </para>
/// </remarks>
public readonly struct Ht16k33
{
    /// <summary>The chip's first address, every address pin low: 112, which datasheets write 0x70.</summary>
    public const int FirstAddress = 0x70;

    /// <summary>The bytes of the display memory: 16, two for each of the 8 COM lines.</summary>
    public const int MemorySize = 16;

    /// <summary>The bytes of the key memory: 6, two for each of the 3 KS lines (<see cref="Keys"/>).</summary>
    public const int KeyBytes = 6;

    // the commands (datasheet, "Command Summary")
    private const byte Oscillator = 0x21;      // system setup: S, the oscillator on
    private const byte Standby = 0x20;         // system setup: the oscillator off
    private const byte DisplaySetup = 0x80;    // + blink << 1 + D (on)
    private const byte RowOutput = 0xA0;       // ROW/INT setup: the shared pin a row output
    private const byte Dimming = 0xE0;         // + 0 to 15
    private const byte KeyMemory = 0x40;       // the key memory's first address
    private const byte InterruptFlag = 0x60;   // the INT flag's address

    // Adafruit_7segment's layout: the COM lines of the 4 digits, and the colon's (bit 1)
    private const byte Colon = 0x02;

    private readonly byte _bus;
    private readonly byte _address;

    /// <summary>
    /// The chip at <paramref name="address"/> (112 to 119) on <paramref name="bus"/>, which <see cref="I2c.Open"/> has
    /// set up. Sends nothing yet.
    /// </summary>
    public Ht16k33(int bus, int address = FirstAddress)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
    }

    /// <summary>
    /// The chip on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low:
    /// <c>new Ht16k33(bus: 0, AddressPins.A0)</c> for the A0 pad bridged (1110 A2 A1 A0). Sends nothing yet.
    /// </summary>
    public Ht16k33(int bus, AddressPins pins)
        : this(bus, FirstAddress | ((int)pins & 7))
    {
    }

    /// <summary>
    /// Sets the chip up: the oscillator on, the shared pin a row output, the brightness 16/16, the display memory
    /// cleared, then the display on with no blinking. True when it took it all; false, at once, when nothing answers.
    /// </summary>
    public bool Open()
    {
        if (!Command(Oscillator))
        {
            return false;
        }

        return Command(RowOutput) && Command(Dimming | 15) && Clear() && Command(DisplaySetup | 1);
    }

    /// <summary>Every LED off: the 16 bytes of the display memory 0.</summary>
    public bool Clear()
    {
        Span<byte> bytes = stackalloc byte[1 + MemorySize];
        return Send(bytes);
    }

    /// <summary>The brightness, 0 (1/16 of the time) to 15 (16/16, after <see cref="Open"/>); clamped.</summary>
    public bool Brightness(int level) => Command(Dimming | (level < 0 ? 0 : level > 15 ? 15 : level));

    /// <summary>The display on, blinking at <paramref name="blink"/>, or off when <paramref name="on"/> is false (it keeps what it shows).</summary>
    public bool On(bool on, Ht16k33Blink blink = Ht16k33Blink.Off) =>
        Command(DisplaySetup | (((int)blink & 3) << 1) | (on ? 1 : 0));

    /// <summary>
    /// Stops the oscillator (standby: the display off, little current, the memory kept) when <paramref name="standby"/>,
    /// or starts it again; the display setup is sent again after it.
    /// </summary>
    public bool Sleep(bool standby) => Command(standby ? Standby : Oscillator);

    /// <summary>
    /// COM line <paramref name="com"/> (0 to 7): bit n of <paramref name="rows"/> lights the LED of ROW n (0 to 15), as the
    /// datasheet lays out the memory; for a matrix or digits of your own.
    /// </summary>
    public bool Row(int com, int rows)
    {
        if ((uint)com >= 8)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[3];
        bytes[0] = (byte)(2 * com);
        bytes[1] = (byte)rows;
        bytes[2] = (byte)(rows >> 8);
        return Send(bytes);
    }

    /// <summary>
    /// Shows an 8x8 picture on a matrix backpack: <paramref name="rows"/> from the top (at most 8; the rest blank), each a
    /// byte with bit 7 the leftmost pixel, as <see cref="Picture.Row"/> draws it.
    /// </summary>
    public bool Show(params ReadOnlySpan<byte> rows)
    {
        Span<byte> bytes = stackalloc byte[1 + MemorySize];
        for (var y = 0; y < 8 && y < rows.Length; y++)
        {
            bytes[1 + 2 * y] = MatrixRow(rows[y]);
        }

        return Send(bytes);
    }

    /// <summary>
    /// Shows 4 digits on a 7-segment backpack: <paramref name="digits"/> from the left (at most 4; the rest blank), bit 0
    /// for A to bit 6 for G and bit 7 for the point, and the colon when <paramref name="colon"/>.
    /// </summary>
    public bool Segments(ReadOnlySpan<byte> digits, bool colon = false)
    {
        Span<byte> bytes = stackalloc byte[1 + 10];
        for (var i = 0; i < 4 && i < digits.Length; i++)
        {
            bytes[1 + 2 * (i < 2 ? i : i + 1)] = digits[i];
        }

        bytes[1 + 4] = colon ? Colon : (byte)0;
        return Send(bytes);
    }

    /// <summary>
    /// Shows <paramref name="value"/> in decimal on a 7-segment backpack, right-aligned: blank on the left, or zeros when
    /// <paramref name="leadingZeros"/>; '-' before a negative one; "----" for one that does not fit (above 9999, below
    /// -999).
    /// </summary>
    public bool Number(int value, bool leadingZeros = false)
    {
        Span<byte> digits = stackalloc byte[4];
        Tm1637.Digits(value, leadingZeros, digits);
        return Segments(digits);
    }

    /// <summary>
    /// Shows <paramref name="hours"/> and <paramref name="minutes"/> as "hh:mm" on a 7-segment backpack, with the colon
    /// when <paramref name="colon"/> (so it can blink); "--:--" for a value outside 0 to 99.
    /// </summary>
    public bool Time(int hours, int minutes, bool colon = true)
    {
        Span<byte> digits = stackalloc byte[4];
        Tm1637.Digits(hours, minutes, false, digits);
        return Segments(digits, colon);
    }

    /// <summary>
    /// Reads the key memory into the first 6 bytes of <paramref name="keys"/> (and clears it in the chip): two bytes for
    /// each of KS0 to KS2, K1 to K8 in the first, K9 to K13 in bits 0 to 4 of the second; a key pressed since the last
    /// read is 1. True when it read them; false for a span of fewer than 6, or when nothing answered.
    /// </summary>
    public bool Keys(Span<byte> keys)
    {
        if (keys.Length < KeyBytes || _address == 0)
        {
            return false;
        }

        return I2c.ReadRegisters(_bus, _address, KeyMemory, keys[..KeyBytes]);
    }

    /// <summary>
    /// True when a key has been pressed since the keys were last read: the interrupt flag (address 96) not 0; false when
    /// none has, or when nothing answered.
    /// </summary>
    public bool KeysWaiting() => _address != 0 && I2c.ReadByte(_bus, _address, InterruptFlag) > 0;

    /// <summary>
    /// True when key <paramref name="key"/> (1 to 13, the line K1 to K13) of <paramref name="line"/> (0 to 2, the line
    /// KS0 to KS2) is 1 in <paramref name="keys"/>, the 6 bytes <see cref="Keys"/> read; false for one outside them.
    /// </summary>
    public static bool Pressed(ReadOnlySpan<byte> keys, int line, int key)
    {
        if ((uint)line >= 3 || key < 1 || key > 13)
        {
            return false;
        }

        var at = 2 * line + ((key - 1) >> 3);
        return at < keys.Length && (keys[at] & (1 << ((key - 1) & 7))) != 0;
    }

    /// <summary>
    /// The byte of COM y of an 8x8 matrix backpack for a row of a picture, <paramref name="row"/>, bit 7 the leftmost
    /// pixel: the pixel at x goes to ROW (x + 7) % 8, as the backpack is wired (Adafruit_LEDBackpack's 8x8 matrix), so the
    /// bits are turned round and then rotated one place to the right.
    /// </summary>
    public static byte MatrixRow(byte row)
    {
        var bits = 0;
        for (var x = 0; x < 8; x++)
        {
            if ((row & (0x80 >> x)) != 0)
            {
                bits |= 1 << ((x + 7) & 7);
            }
        }

        return (byte)bits;
    }

    /// <summary>One command byte; true when the chip took it.</summary>
    private bool Command(int command)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = (byte)command;
        return Send(bytes);
    }

    /// <summary>One write to the chip; true when it took every byte, false at once for the address 0 (default).</summary>
    private bool Send(ReadOnlySpan<byte> bytes) => _address != 0 && I2c.Write(_bus, _address, bytes);
}

/// <summary>How fast an <see cref="Ht16k33"/>'s display blinks (its display setup's B1 B0).</summary>
public enum Ht16k33Blink
{
    /// <summary>Steady: no blinking.</summary>
    Off = 0,

    /// <summary>Twice a second.</summary>
    TwoHertz = 1,

    /// <summary>Once a second.</summary>
    OneHertz = 2,

    /// <summary>Once every two seconds.</summary>
    HalfHertz = 3,
}
