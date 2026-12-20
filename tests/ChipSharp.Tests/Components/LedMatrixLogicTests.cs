using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The bare 8x8 matrix's logic on .NET, over fake pins: the rows scanned one at a time (each refresh the lit row off,
/// the next row's bits on the columns, that row on), column 1 the leftmost pixel and bit 7 of a row; the 1088AS's
/// levels (rows are cathodes) and the 1088BS's (rows are anodes), with and without transistors; the two bytes a 74HC595
/// chain is sent; and rows, pictures, chars and pixels drawn as <see cref="Max7219"/> draws them.
/// </summary>
public sealed class LedMatrixLogicTests
{
    private static readonly byte[] Heart = [0x00, 0x66, 0xFF, 0xFF, 0x7E, 0x3C, 0x18, 0x00];

    [Fact]
    public void A_matrix_is_a_struct_of_its_pins_and_rows_and_new_touches_no_pin()
    {
        Assert.Equal(32, Unsafe.SizeOf<LedMatrix>());
        Assert.Equal(8, LedMatrix.Size);
        var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);
        matrix.Show(Heart);
        matrix.Pixel(0, 0, true);
        matrix.Char('A');
        matrix.Clear();
        Assert.StartsWith("ChipSharp.Hardware.Pin.Write runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new LedMatrix(2, 10).Refresh()).Message);
    }

    [Fact]
    public void The_1088AS_is_scanned_row_by_row_each_row_low_while_its_lit_columns_are_high_column_1_bit_7()
    {
        // rows 1 to 8 on D2 to D9, columns 1 to 8 on D10 to D13 and A0 to A3 (14 to 17)
        var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);
        matrix.Show(Heart);
        matrix.Row(0, 0x81);                             // columns 1 and 8
        var log = new PinLog();
        var pins = new FakePins(log);

        matrix.Refresh(ref pins);

        // the columns first (column 8 to column 1, bit 0 to bit 7), each low then an output; the rows high (off)
        string[] setup =
        [
            "17-", "out 17", "16-", "out 16", "15-", "out 15", "14-", "out 14", "13-", "out 13", "12-", "out 12",
            "11-", "out 11", "10-", "out 10",
            "2+", "out 2", "3+", "out 3", "4+", "out 4", "5+", "out 5", "6+", "out 6", "7+", "out 7", "8+", "out 8",
            "9+", "out 9",
        ];
        Assert.Equal([.. setup, .. Columns(0x81), "2-"], log.Calls);

        // then row 2 to row 8 and row 1 again, each with its bits
        for (var row = 1; row <= 8; row++)
        {
            log.Clear();
            matrix.Refresh(ref pins);
            var bits = row == 8 ? 0x81 : Heart[row];
            Assert.Equal([$"{1 + row}+", .. Columns(bits), $"{2 + row % 8}-"], log.Calls);
        }
    }

    [Theory]
    [InlineData(false, false, true, false)]       // 1088AS: a column lights high, a row is on low
    [InlineData(false, true, true, true)]         // an NPN under each row: on high
    [InlineData(true, false, false, true)]        // 1088BS: a column lights low, a row is on high
    [InlineData(true, true, false, false)]        // a PNP over each row: on low
    public void The_1088BS_turns_the_levels_round_and_a_transistor_on_each_row_turns_the_rows_round(bool commonAnode,
        bool transistors, bool columnLit, bool rowOn)
    {
        var matrix = new LedMatrix(rows: [2, 3, 4, 5, 6, 7, 8, 9], columns: [10, 11, 12, 13, 14, 15, 16, 17], commonAnode,
            transistors);
        matrix.Pixel(0, 0, true);
        var log = new PinLog();
        var pins = new FakePins(log);

        matrix.Refresh(ref pins);

        Assert.Equal($"17{(columnLit ? '-' : '+')}", log.Calls[0]);            // off first
        Assert.Equal($"2{(rowOn ? '-' : '+')}", log.Calls[16]);
        Assert.Equal($"17{(columnLit ? '-' : '+')}", log.Calls[32]);           // column 8: not lit
        Assert.Equal($"10{(columnLit ? '+' : '-')}", log.Calls[39]);           // column 1: lit
        Assert.Equal($"2{(rowOn ? '+' : '-')}", log.Calls[^1]);
    }

    [Fact]
    public void Rows_pictures_and_chars_are_what_a_Max7219_draws_and_a_pixel_is_bit_7_minus_x_of_row_y()
    {
        var matrix = new LedMatrix(firstRow: 2, firstColumn: 10);

        matrix.Char('A');
        for (var row = 0; row < 8; row++)
        {
            Assert.Equal(Max7219.Dots('A', row), matrix.Row(row));
        }

        matrix.Show(Heart);
        Assert.Equal(Heart, Rows(matrix));
        matrix.Show([0x18, 0x18]);                       // shorter: blank below
        Assert.Equal([0x18, 0x18, 0, 0, 0, 0, 0, 0], Rows(matrix));
        matrix.Clear();
        matrix.Pixel(0, 0, true);
        matrix.Pixel(7, 7, true);
        matrix.Pixel(3, 4, true);
        Assert.Equal([0x80, 0, 0, 0, 0x10, 0, 0, 0x01], Rows(matrix));
        Assert.True(matrix.Pixel(3, 4));
        Assert.False(matrix.Pixel(4, 4));
        matrix.Pixel(3, 4, false);
        Assert.False(matrix.Pixel(3, 4));

        // outside the matrix: ignored
        matrix.Pixel(8, 0, true);
        matrix.Pixel(0, 8, true);
        matrix.Pixel(-1, 2, true);
        matrix.Row(8, 0xFF);
        Assert.Equal([0x80, 0, 0, 0, 0, 0, 0, 0x01], Rows(matrix));
        Assert.False(matrix.Pixel(9, 0));
        Assert.Equal(0, matrix.Row(-1));
    }

    [Fact]
    public void A_column_not_wired_is_left_alone_and_a_matrix_made_with_default_drives_nothing()
    {
        var matrix = new LedMatrix(rows: [2, 3, 4, 5, 6, 7, 8, 9], columns: [10, 11, 12, 13, 14, 15, 16]);   // no column 8
        matrix.Row(0, 0xFF);
        var log = new PinLog();
        var pins = new FakePins(log);
        matrix.Refresh(ref pins);
        Assert.DoesNotContain(log.Calls, call => call.StartsWith("17", StringComparison.Ordinal));
        Assert.Equal(["16+", "15+", "14+", "13+", "12+", "11+", "10+", "2-"], log.Calls[^8..]);

        var none = default(LedMatrix);
        log.Clear();
        none.Refresh(ref pins);
        none.Show(Heart);
        Assert.Empty(log.Calls);
        Assert.Equal(0, none.Row(0));
    }

    [Theory]
    [InlineData(false, 0x81, 0xF7)]               // 1088AS: the columns as they are, row 4's select low
    [InlineData(true, 0x7E, 0x08)]                // 1088BS: the columns turned round, the select high
    public void Through_two_74HC595s_a_refresh_sends_the_row_to_the_first_chip_Qn_bit_n_and_the_select_to_the_second(
        bool commonAnode, int columns, int select)
    {
        var matrix = LedMatrix.Shifted(commonAnode);
        matrix.Row(3, 0x81);

        Assert.Equal(columns | (select << 8), SevenSegmentDigitsLogicTests.Chain(matrix, 3));
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>The 8 column writes of a refresh showing <paramref name="bits"/> on a 1088AS: column 8 (pin 17, bit 0) to column 1 (pin 10, bit 7).</summary>
    private static string[] Columns(int bits) =>
        [.. Enumerable.Range(0, 8).Select(bit => $"{17 - bit}{(((bits >> bit) & 1) != 0 ? '+' : '-')}")];

    private static byte[] Rows(LedMatrix matrix) => [.. Enumerable.Range(0, 8).Select(matrix.Row)];
}
