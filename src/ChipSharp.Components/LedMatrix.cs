using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A bare 8x8 LED matrix with 16 pins and no driver chip (the 1088AS and the 1088BS, and their kin): 8 row pins and 8
/// column pins, the rows lit one at a time (a scan), on 16 pins of the chip or through two 74HC595s. Make one with its
/// pins, draw on it as on a <see cref="Max7219"/> matrix (rows of 8 bits, bit 7 the leftmost pixel), and call
/// <see cref="Refresh()"/> over and over, so fast that the eye sees every row lit at once:
/// <code>
/// var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);   // rows 1 to 8 on D2 to D9, columns 1 to 8 on D10 to A3
/// matrix.Show(                                               // a heart, drawn as text
///     Picture.Row("........"),
///     Picture.Row(".##..##."),
///     Picture.Row("########"),
///     Picture.Row("########"),
///     Picture.Row(".######."),
///     Picture.Row("..####.."),
///     Picture.Row("...##..."),
///     Picture.Row("........"));
/// matrix.Pixel(0, 0, true);                                   // the top left corner too
/// while (true)
/// {
///     matrix.Refresh();                                       // the next row on: every 1 to 2 ms, or more often
///     Timing.DelayMicroseconds(1000);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The two kinds differ in which way their LEDs point, not in their pins. The 1088AS is "Row Cathode Column Anode"
/// (OASIS's 1088AS sheet): a row pin is the cathode of its 8 LEDs, so a row is on when its pin is low and a column lights
/// its LED when high; say nothing (<c>commonAnode: false</c>). The 1088BS is the other way round (a Chinese vendor's
/// sheet of both, "total yang 1088BS, total yin 1088AS", draws its LEDs reversed; SunFounder's page for the 788BS of the
/// same family: "ROW represents the anode of the LED, and COL is cathode"): say <c>commonAnode: true</c>. Both sheets
/// number the pins alike: rows 1 to 8 (top to bottom) on pins 9, 14, 8, 12, 1, 7, 2, 5 and columns 1 to 8 (left to
/// right) on pins 13, 3, 4, 10, 6, 11, 15, 16; seen from the front, as the vendor's sheet draws it, pins 1 to 8 run
/// along the bottom edge from the left and 9 to 16 along the top edge from the right.
/// </para>
/// <para>
/// Each refresh turns the lit row off, puts the next row's bits on the column pins, then turns that row on, as
/// <see cref="SevenSegmentDigits"/> scans its digits and for the same reasons (the program calls <see cref="Refresh()"/>,
/// not a timer). Every row has to come round some 60 to 100 times a second not to flicker: a refresh every 2 ms or less.
/// A row is lit an eighth of the time. Put a resistor on each column pin (each lights one LED at a time); a row pin
/// carries up to 8 LEDs at once: at 5 V through 1 kOhm a column, some 3 mA an LED and 24 mA a row, within the
/// ATmega328P's 40 mA a pin. For brighter rows put a transistor on each row pin (an NPN under the 1088AS's cathode rows,
/// a PNP over the 1088BS's anode rows) and say <c>transistors: true</c>, which turns the row pins' level round.
/// </para>
/// <para>
/// Through two 74HC595s in a chain (<see cref="Shifted"/>, <see cref="Refresh(ref Hc595)"/>) the matrix takes three
/// pins: the first chip (its SER on the board) drives the columns, Q7 column 1 (the leftmost) to Q0 column 8, so each
/// output Qn shows bit n of a row; the second chip's Q0 to Q7 drive rows 1 to 8.
/// </para>
/// <para>
/// As on a <see cref="Max7219"/>: <see cref="Row(int, int)"/>, <see cref="Show"/>, <see cref="Char"/> and
/// <see cref="Clear"/> take and draw the same rows (bit 7 the leftmost pixel, row 0 the top; a char is
/// <see cref="Max7219.Dots"/>, <see cref="Font5x7"/>'s glyph in columns 1 to 5), without the MAX7219's device number;
/// <see cref="Pixel(int, int, bool)"/> sets one pixel. A struct of 27 bytes on a chip, no heap; <c>new</c> keeps the pins
/// and touches none of them, the first refresh drives each to its off level and then makes it an output. Keep a matrix
/// in one place and pass it with <c>ref</c>: a copy keeps its own pixels. One made with <c>default</c> drives nothing; a
/// pin below 0 or above 254 is no pin; a pixel or row outside the matrix is ignored. Nothing waits, nothing allocates.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, with fake pins, the order of every pin change of a full scan and the levels of
/// both kinds, with and without transistors; the bytes a 74HC595 chain is sent; rows, pixels and chars against
/// <see cref="Max7219"/>'s; <c>chipsharp check</c> passes it, with no heap, in a program for the Uno. Runs in the
/// simulators and on boards come later. Plain C# over <see cref="Pin"/> (through <see cref="BoardPins"/>): ChipSharp
/// compiles what a program calls of it with the program; everything but <see cref="Refresh()"/> runs on .NET too.
/// </para>
/// </remarks>
public struct LedMatrix
{
    /// <summary>The rows and the columns.</summary>
    public const int Size = 8;

    private LedScan _scan;

    /// <summary>
    /// A matrix whose rows 1 to 8 (top to bottom) are on the pins <paramref name="firstRow"/> to
    /// <paramref name="firstRow"/> + 7 and whose columns 1 to 8 (left to right) are on <paramref name="firstColumn"/> to
    /// <paramref name="firstColumn"/> + 7: on the Uno, <c>firstRow: 2, firstColumn: 10</c> is rows on D2 to D9 and
    /// columns on D10 to D13 and A0 to A3 (pins 14 to 17). Touches no pin.
    /// </summary>
    public LedMatrix(int firstRow, int firstColumn, bool commonAnode = false, bool transistors = false)
    {
        Span<int> rows = stackalloc int[Size];
        Span<int> columns = stackalloc int[Size];
        for (var i = 0; i < Size; i++)
        {
            rows[i] = firstRow + i;
            columns[i] = firstColumn + i;
        }

        _scan = Scan(rows, columns, commonAnode, transistors);
    }

    /// <summary>
    /// A matrix whose rows 1 to 8 (top to bottom) are on <paramref name="rows"/> and whose columns 1 to 8 (left to right)
    /// are on <paramref name="columns"/> (-1 for one not wired): <c>new LedMatrix(rows: [2, 3, 4, 5, 6, 7, 8, 9],
    /// columns: [10, 11, 12, 13, 14, 15, 16, 17])</c>. Touches no pin.
    /// </summary>
    public LedMatrix(ReadOnlySpan<int> rows, ReadOnlySpan<int> columns, bool commonAnode = false, bool transistors = false)
    {
        _scan = Scan(rows, columns, commonAnode, transistors);
    }

    private LedMatrix(LedScan scan) => _scan = scan;

    /// <summary>
    /// A matrix through two 74HC595s in a chain, with no pins of its own: the program makes the chain
    /// (<c>Hc595.Pins(data, clock, latch, count: 2)</c>, or over SPI) and refreshes the matrix with
    /// <see cref="Refresh(ref Hc595)"/>. The first chip's Q7 to Q0 drive columns 1 to 8, the second's Q0 to Q7 rows 1 to 8.
    /// </summary>
    public static LedMatrix Shifted(bool commonAnode = false, bool transistors = false) =>
        new(LedScan.Shifted(Size, commonAnode, transistors));

    /// <summary>
    /// The next row on: the lit one off, the next row's bits on the column pins, that row on. The first call sets every pin
    /// up (its off level, then an output) and lights row 0. Call it every 1 to 2 ms, or more often.
    /// </summary>
    public void Refresh()
    {
        var pins = default(BoardPins);
        _scan.Refresh(ref pins);
    }

    /// <summary>
    /// The next row on, through the 74HC595s of <paramref name="chain"/> (two in a chain; a matrix made with
    /// <see cref="Shifted"/>): its bits to the first chip, its select to the second, latched together.
    /// </summary>
    public void Refresh(ref Hc595 chain) => _scan.Refresh(ref chain);

    /// <summary><see cref="Refresh()"/> through <paramref name="pins"/>: on .NET, fake pins that record what a refresh does.</summary>
    public void Refresh<TPins>(ref TPins pins) where TPins : struct, IPins => _scan.Refresh(ref pins);

    /// <summary>Row <paramref name="row"/> (0 at the top): <paramref name="bits"/>, bit 7 the leftmost pixel.</summary>
    public void Row(int row, int bits) => _scan.Show(row, bits);

    /// <summary>The bits row <paramref name="row"/> (0 at the top) shows, bit 7 the leftmost pixel; 0 for a row outside the matrix.</summary>
    public readonly byte Row(int row) => _scan.Shown(row);

    /// <summary>
    /// A picture: 8 rows, top to bottom, bit 7 of each the leftmost pixel; blank where <paramref name="rows"/> is shorter,
    /// as <see cref="Max7219.Show"/> takes a picture of one 8x8. The rows may be given one by one, each drawn as text
    /// with <see cref="Picture.Row"/>, as the example above does.
    /// </summary>
    public void Show(params ReadOnlySpan<byte> rows) => _scan.Show(rows);

    /// <summary><paramref name="character"/> as <see cref="Max7219.Char"/> draws it ('?' for a char the font does not have).</summary>
    public void Char(char character)
    {
        Span<byte> rows = stackalloc byte[Size];
        for (var row = 0; row < Size; row++)
        {
            rows[row] = Max7219.Dots(character, row);
        }

        _scan.Show(rows);
    }

    /// <summary>
    /// The pixel at column <paramref name="x"/> (0 the leftmost) of row <paramref name="y"/> (0 the top) on (true) or
    /// off; nothing for a pixel outside the matrix.
    /// </summary>
    public void Pixel(int x, int y, bool on)
    {
        if ((uint)x < Size)
        {
            var bit = 0x80 >> x;
            var bits = _scan.Shown(y);
            _scan.Show(y, on ? bits | bit : bits & ~bit);
        }
    }

    /// <summary>True when the pixel at column <paramref name="x"/> of row <paramref name="y"/> is on; false outside the matrix.</summary>
    public readonly bool Pixel(int x, int y) => (uint)x < Size && (_scan.Shown(y) & (0x80 >> x)) != 0;

    /// <summary>Every pixel off: dark from the next refresh on.</summary>
    public void Clear() => _scan.Clear();

    /// <summary>
    /// The scan of the matrix: the rows its selects, the columns its lines from column 8 to column 1, so that a row's
    /// bit n is line n and bit 7 is column 1, the leftmost.
    /// </summary>
    private static LedScan Scan(ReadOnlySpan<int> rows, ReadOnlySpan<int> columns, bool commonAnode, bool transistors)
    {
        Span<int> lines = stackalloc int[Size];
        for (var line = 0; line < Size; line++)
        {
            var column = Size - 1 - line;
            lines[line] = column < columns.Length ? columns[column] : -1;
        }

        return new LedScan(lines, rows, commonAnode, transistors);
    }
}
