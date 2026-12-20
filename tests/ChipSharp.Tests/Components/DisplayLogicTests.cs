using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Abstractions;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The display drivers' logic, on .NET: every byte stream they put on a wire is a public static function, checked here
/// against the datasheets and the libraries they follow. Font5x7's 95 glyphs, drawn and compared dot for dot with the
/// HD44780's ROM A00; Ssd1306's set-up and windows (SSD1306 and SH1106) and Frame's drawing; Max7219's chain transfers,
/// matrix rows (FC-16 and Parola) and 7-segment bits; Tm1637's commands, digits and times; Tft's set-up tables (parsed
/// back to commands), windows with each panel's offsets in each rotation, MADCTL, RGB565 and text rows. And, through
/// the compiler's front end only (checked and lowered for the Uno, a chip without a heap; nothing built or linked):
/// each driver is heap-free, the font is a constant table of 475 bytes, and a program that draws no text has none of
/// it. Runs in the simulators and on boards, and the sizes per chip, come later.
/// </summary>
public sealed class DisplayLogicTests
{
    /// <summary>The font as the HD44780's ROM A00 draws it (with '\' and '~' drawn alike), 16 glyphs a block.</summary>
    private static readonly string[] Drawn =
    [
        //  !"#$%&'()*+,-./
        "..... ..#.. .#.#. .#.#. ..#.. ##... .##.. .##.. ...#. .#... ..... ..... ..... ..... ..... .....",
        "..... ..#.. .#.#. .#.#. .#### ##..# #..#. ..#.. ..#.. ..#.. ..#.. ..#.. ..... ..... ..... ....#",
        "..... ..#.. .#.#. ##### #.#.. ...#. #.#.. .#... .#... ...#. #.#.# ..#.. ..... ..... ..... ...#.",
        "..... ..#.. ..... .#.#. .###. ..#.. .#... ..... .#... ...#. .###. ##### ..... ##### ..... ..#..",
        "..... ..... ..... ##### ..#.# .#... #.#.# ..... .#... ...#. #.#.# ..#.. .##.. ..... ..... .#...",
        "..... ..... ..... .#.#. ####. #..## #..#. ..... ..#.. ..#.. ..#.. ..#.. ..#.. ..... .##.. #....",
        "..... ..#.. ..... .#.#. ..#.. ...## .##.# ..... ...#. .#... ..... ..... .#... ..... .##.. .....",
        // 0123456789:;<=>?
        ".###. ..#.. .###. ##### ...#. ##### ..##. ##### .###. .###. ..... ..... ...#. ..... .#... .###.",
        "#...# .##.. #...# ...#. ..##. #.... .#... ....# #...# #...# .##.. .##.. ..#.. ..... ..#.. #...#",
        "#..## ..#.. ....# ..#.. .#.#. ####. #.... ...#. #...# #...# .##.. .##.. .#... ##### ...#. ....#",
        "#.#.# ..#.. ...#. ...#. #..#. ....# ####. ..#.. .###. .#### ..... ..... #.... ..... ....# ...#.",
        "##..# ..#.. ..#.. ....# ##### ....# #...# .#... #...# ....# .##.. .##.. .#... ##### ...#. ..#..",
        "#...# ..#.. .#... #...# ...#. #...# #...# .#... #...# ...#. .##.. ..#.. ..#.. ..... ..#.. .....",
        ".###. .###. ##### .###. ...#. .###. .###. .#... .###. .##.. ..... .#... ...#. ..... .#... ..#..",
        // @ABCDEFGHIJKLMNO
        ".###. .###. ####. .###. ###.. ##### ##### .###. #...# .###. ..### #...# #.... #...# #...# .###.",
        "#...# #...# #...# #...# #..#. #.... #.... #...# #...# ..#.. ...#. #..#. #.... ##.## #...# #...#",
        "....# #...# #...# #.... #...# #.... #.... #.... #...# ..#.. ...#. #.#.. #.... #.#.# ##..# #...#",
        ".##.# #...# ####. #.... #...# ####. ####. #.### ##### ..#.. ...#. ##... #.... #.#.# #.#.# #...#",
        "#.#.# ##### #...# #.... #...# #.... #.... #...# #...# ..#.. ...#. #.#.. #.... #...# #..## #...#",
        "#.#.# #...# #...# #...# #..#. #.... #.... #...# #...# ..#.. #..#. #..#. #.... #...# #...# #...#",
        ".###. #...# ####. .###. ###.. ##### #.... .#### #...# .###. .##.. #...# ##### #...# #...# .###.",
        // PQRSTUVWXYZ[\]^_
        "####. .###. ####. .#### ##### #...# #...# #...# #...# #...# ##### .###. ..... .###. ..#.. .....",
        "#...# #...# #...# #.... ..#.. #...# #...# #...# #...# #...# ....# .#... #.... ...#. .#.#. .....",
        "#...# #...# #...# #.... ..#.. #...# #...# #...# .#.#. #...# ...#. .#... .#... ...#. #...# .....",
        "####. #...# ####. .###. ..#.. #...# #...# #.#.# ..#.. .#.#. ..#.. .#... ..#.. ...#. ..... .....",
        "#.... #.#.# #.#.. ....# ..#.. #...# #...# #.#.# .#.#. ..#.. .#... .#... ...#. ...#. ..... .....",
        "#.... #..#. #..#. ....# ..#.. #...# .#.#. #.#.# #...# ..#.. #.... .#... ....# ...#. ..... .....",
        "#.... .##.# #...# ####. ..#.. .###. ..#.. .#.#. #...# ..#.. ##### .###. ..... .###. ..... #####",
        // `abcdefghijklmno
        ".#... ..... #.... ..... ....# ..... ..##. ..... #.... ..#.. ...#. #.... .##.. ..... ..... .....",
        "..#.. ..... #.... ..... ....# ..... .#..# .#### #.... ..... ..... #.... ..#.. ..... ..... .....",
        "...#. .###. #.##. .###. .##.# .###. .#... #...# #.##. .##.. ..##. #..#. ..#.. ##.#. #.##. .###.",
        "..... ....# ##..# #.... #..## #...# ###.. #...# ##..# ..#.. ...#. #.#.. ..#.. #.#.# ##..# #...#",
        "..... .#### #...# #.... #...# ##### .#... .#### #...# ..#.. ...#. ##... ..#.. #.#.# #...# #...#",
        "..... #...# #...# #...# #...# #.... .#... ....# #...# ..#.. #..#. #.#.. ..#.. #...# #...# #...#",
        "..... .#### ####. .###. .#### .###. .#... .###. #...# .###. .##.. #..#. .###. #...# #...# .###.",
        // pqrstuvwxyz{|}~
        "..... ..... ..... ..... .#... ..... ..... ..... ..... ..... ..... ...#. ..#.. .#... .....",
        "..... ..... ..... ..... .#... ..... ..... ..... ..... ..... ..... ..#.. ..#.. ..#.. .....",
        "####. .##.# #.##. .###. ###.. #...# #...# #...# #...# #...# ##### ..#.. ..#.. ..#.. .#...",
        "#...# #..## ##..# #.... .#... #...# #...# #...# .#.#. #...# ...#. .#... ..#.. ...#. #.#.#",
        "####. .#### #.... .###. .#... #...# #...# #.#.# ..#.. .#### ..#.. ..#.. ..#.. ..#.. ...#.",
        "#.... ....# #.... ....# .#..# #..## .#.#. #.#.# .#.#. ....# .#... ..#.. ..#.. ..#.. .....",
        "#.... ....# #.... ####. ..##. .##.# ..#.. .#.#. #...# .###. ##### ...#. ..#.. .#... .....",
    ];

    private static readonly TargetDescription Uno = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("uno");

    // ---- Font5x7 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Font5x7_draws_every_char_from_space_to_tilde_as_the_HD44780_ROM_A00_does()
    {
        var rows = new List<string>();
        for (var first = 0x20; first <= 0x7E; first += 16)
        {
            var chars = Enumerable.Range(first, Math.Min(16, 0x7F - first)).Select(code => (char)code).ToList();
            for (var y = 0; y < Font5x7.Height; y++)
            {
                rows.Add(string.Join(' ', chars.Select(c => new string([.. Enumerable.Range(0, Font5x7.Width)
                    .Select(x => (Font5x7.Glyph(c)[x] >> y & 1) != 0 ? '#' : '.')]))));
            }
        }

        Assert.Equal(Drawn, rows);
    }

    [Fact]
    public void Font5x7_glyphs_are_5_column_bytes_with_bit_0_the_top_row_and_bit_7_always_clear()
    {
        Assert.True(typeof(Font5x7).IsAbstract && typeof(Font5x7).IsSealed);
        Assert.Equal((5, 7, 6, ' ', '~'), (Font5x7.Width, Font5x7.Height, Font5x7.Advance, Font5x7.First, Font5x7.Last));

        // a few glyphs written out from the ROM's dot patterns
        Assert.Equal([0x7F, 0x08, 0x08, 0x08, 0x7F], Font5x7.Glyph('H').ToArray());
        Assert.Equal([0x00, 0x41, 0x7F, 0x41, 0x00], Font5x7.Glyph('I').ToArray());
        Assert.Equal([0x3E, 0x51, 0x49, 0x45, 0x3E], Font5x7.Glyph('0').ToArray());
        Assert.Equal([0x00, 0x42, 0x7F, 0x40, 0x00], Font5x7.Glyph('1').ToArray());
        Assert.Equal([0x02, 0x01, 0x51, 0x09, 0x06], Font5x7.Glyph('?').ToArray());
        Assert.Equal([0x00, 0x44, 0x7D, 0x40, 0x00], Font5x7.Glyph('i').ToArray());
        Assert.Equal([0, 0, 0, 0, 0], Font5x7.Glyph(' ').ToArray());

        // 95 glyphs of 7 rows: bit 7 clear in all 475 bytes; Column is the glyph's bytes, then blank
        var all = Enumerable.Range(' ', 95).SelectMany(code => Font5x7.Glyph((char)code).ToArray()).ToList();
        Assert.Equal(475, all.Count);
        Assert.All(all, b => Assert.Equal(0, b & 0x80));
        for (var code = ' '; code <= '~'; code++)
        {
            Assert.Equal(Font5x7.Glyph(code).ToArray(), Enumerable.Range(0, 5).Select(x => Font5x7.Column(code, x)));
            Assert.Equal(0, Font5x7.Column(code, 5));
            Assert.Equal(0, Font5x7.Column(code, -1));
        }
    }

    [Fact]
    public void Font5x7_shows_any_char_it_does_not_have_as_a_question_mark()
    {
        var question = Font5x7.Glyph('?').ToArray();
        foreach (var c in new[] { 'é', '°', '\x7F', '\n', '\0', '\x1F', 'Ω', char.MaxValue })
        {
            Assert.Equal(question, Font5x7.Glyph(c).ToArray());
        }

        // and every char of ' ' to '~' but '?' itself has a glyph of its own
        var glyphs = Enumerable.Range(' ', 95).Select(code => Convert.ToHexString(Font5x7.Glyph((char)code))).ToList();
        Assert.Equal(95, glyphs.Distinct().Count());
    }

    // ---- Ssd1306 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Ssd1306_is_a_readonly_struct_of_4_bytes_whose_default_is_no_panel()
    {
        Assert.True(typeof(Ssd1306).IsValueType);
        Assert.NotNull(typeof(Ssd1306).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(4, Unsafe.SizeOf<Ssd1306>());
        Assert.Equal((128, 21), (Ssd1306.Width, Ssd1306.Columns));
        Assert.Equal((64, 8), (new Ssd1306(0).Height, new Ssd1306(0).Rows));
        Assert.Equal((32, 4), (new Ssd1306(0, height: 32).Height, new Ssd1306(0, height: 32).Rows));
        Assert.Equal(0, new Ssd1306(0, height: 48).Height);

        // no panel says false before it reaches the bus; a panel reaches I2c, which runs on a chip
        Assert.False(default(Ssd1306).Open());
        Assert.False(new Ssd1306(0, height: 16).Open());
        Assert.False(default(Ssd1306).Show(new byte[1024]));
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Ssd1306(0).Open()).Message);
    }

    [Fact]
    public void Ssd1306_Init_is_Adafruits_sequence_for_128x64_and_128x32_with_the_panel_left_off()
    {
        var commands = new byte[Ssd1306.InitLength];
        Assert.Equal(26, Ssd1306.Init(64, commands));
        Assert.Equal(
            "00 AE D5 80 A8 3F D3 00 40 8D 14 20 00 A1 C8 DA 12 81 CF D9 F1 DB 40 A4 A6 2E",
            Hex(commands));

        Assert.Equal(26, Ssd1306.Init(32, commands));
        Assert.Equal(
            "00 AE D5 80 A8 1F D3 00 40 8D 14 20 00 A1 C8 DA 02 81 8F D9 F1 DB 40 A4 A6 2E",
            Hex(commands));

        // another height, or a span too short: nothing
        Assert.Equal(0, Ssd1306.Init(48, commands));
        Assert.Equal(0, Ssd1306.Init(64, new byte[25]));
        Assert.DoesNotContain((byte)0xAF, commands);
    }

    [Fact]
    public void Ssd1306_Window_sets_columns_and_pages_and_the_SH1106_its_page_and_column_2_on()
    {
        var bytes = new byte[7];
        Assert.Equal(7, Ssd1306.Window(0, 127, 0, 7, sh1106: false, bytes));
        Assert.Equal("00 21 00 7F 22 00 07", Hex(bytes));

        // text: the rest of a row from its column's pixel on (column 3 of row 2 is x 18)
        Assert.Equal(7, Ssd1306.Window(3 * Font5x7.Advance, 127, 2, 2, sh1106: false, bytes));
        Assert.Equal("00 21 12 7F 22 02 02", Hex(bytes));

        // the SH1106: B0 + page, then x + 2 as its low and high halves
        Assert.Equal(4, Ssd1306.Window(0, 127, 0, 7, sh1106: true, bytes));
        Assert.Equal("00 B0 02 10", Hex(bytes.AsSpan(0, 4)));
        Assert.Equal(4, Ssd1306.Window(18, 127, 5, 5, sh1106: true, bytes));
        Assert.Equal("00 B5 04 11", Hex(bytes.AsSpan(0, 4)));
        Assert.Equal(4, Ssd1306.Window(126, 127, 7, 7, sh1106: true, bytes));
        Assert.Equal("00 B7 00 18", Hex(bytes.AsSpan(0, 4)));
    }

    // ---- Frame -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Frame_Pixel_sets_bit_y_mod_8_of_byte_page_times_width_plus_x_and_ignores_pixels_outside()
    {
        var frame = new byte[1024];
        Frame.Pixel(frame, 128, 0, 0, on: true);
        Frame.Pixel(frame, 128, 127, 63, on: true);
        Frame.Pixel(frame, 128, 5, 13, on: true);
        Assert.Equal(0x01, frame[0]);
        Assert.Equal(0x80, frame[7 * 128 + 127]);
        Assert.Equal(0x20, frame[128 + 5]);
        Assert.Equal(3, frame.Count(b => b != 0));
        Assert.True(Frame.Get(frame, 128, 5, 13));
        Assert.False(Frame.Get(frame, 128, 5, 12));

        // outside: left alone, read as off
        foreach (var (x, y) in new[] { (-1, 0), (0, -1), (128, 0), (0, 64), (1000, 1000), (int.MinValue, int.MaxValue) })
        {
            Frame.Pixel(frame, 128, x, y, on: true);
            Assert.False(Frame.Get(frame, 128, x, y));
        }

        Assert.Equal(3, frame.Count(b => b != 0));

        // off again; a shorter buffer is a lower picture (128x32: 4 pages)
        Frame.Pixel(frame, 128, 0, 0, on: false);
        Assert.Equal(0, frame[0]);
        var low = new byte[512];
        Frame.Pixel(low, 128, 10, 40, on: true);
        Assert.All(low, b => Assert.Equal(0, b));
        Frame.Clear(frame);
        Assert.All(frame, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Frame_Line_draws_Bresenhams_pixels_both_ways_and_Rect_its_edge_or_all_of_it()
    {
        var frame = new byte[1024];
        Frame.Line(frame, 128, 0, 0, 7, 7, on: true);
        Assert.Equal([0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80], frame[..8]);
        var backwards = new byte[1024];
        Frame.Line(backwards, 128, 7, 7, 0, 0, on: true);
        Assert.Equal(frame, backwards);

        // the whole diagonal of the panel: 128 pixels, one in each column, rising a row every 2 columns
        Frame.Clear(frame);
        Frame.Line(frame, 128, 0, 0, 127, 63, on: true);
        Assert.Equal(Enumerable.Range(0, 128), Pixels(frame).Select(p => p.X));
        Assert.All(Pixels(frame), p => Assert.InRange(p.Y - p.X * 63.0 / 127, -0.5, 0.5));
        Assert.Equal([(0, 0), (127, 63)], new[] { Pixels(frame)[0], Pixels(frame)[^1] });

        // a shallow line: a pixel in each column, the rows Bresenham picks
        Frame.Clear(frame);
        Frame.Line(frame, 128, 0, 0, 5, 2, on: true);
        Assert.Equal([(0, 0), (1, 0), (2, 1), (3, 1), (4, 2), (5, 2)], Pixels(frame));

        // a line off the panel draws what is on it
        Frame.Clear(frame);
        Frame.Line(frame, 128, -10, 3, 200, 3, on: true);
        Assert.Equal(128, Pixels(frame).Count);

        Frame.Clear(frame);
        Frame.Rect(frame, 128, 2, 2, 5, 4, fill: false, on: true);
        Assert.Equal(2 * 5 + 2 * 2, Pixels(frame).Count);
        Frame.Rect(frame, 128, 2, 2, 5, 4, fill: true, on: true);
        Assert.Equal(5 * 4, Pixels(frame).Count);
        Frame.Rect(frame, 128, 3, 3, 3, 2, fill: true, on: false);
        Assert.Equal(5 * 4 - 3 * 2, Pixels(frame).Count);
        Frame.Rect(frame, 128, 0, 0, 0, 10, fill: true, on: true);
        Assert.Equal(14, Pixels(frame).Count);
    }

    [Fact]
    public void Frame_Text_draws_6_by_8_cells_at_any_pixel_its_glyphs_on_the_rest_off_cut_at_the_edges()
    {
        // at a page's top, the cells are the glyphs' bytes and a blank column, as the OLED's text mode sends them
        var frame = new byte[1024];
        Array.Fill(frame, (byte)0xFF);
        Frame.Text(frame, 128, 0, 0, "Hi");
        Assert.Equal([0x7F, 0x08, 0x08, 0x08, 0x7F, 0x00, 0x00, 0x44, 0x7D, 0x40, 0x00, 0x00], frame[..12]);
        Assert.Equal(0xFF, frame[12]);
        Assert.Equal(0xFF, frame[128]);

        // 4 rows down: each column split over two pages, the cell's rows 4 to 7 in page 0 (off below the glyph)
        Array.Clear(frame);
        Frame.Text(frame, 128, 10, 4, "H".AsSpan());
        Assert.Equal([0xF0, 0x80, 0x80, 0x80, 0xF0, 0x00], frame[10..16]);
        Assert.Equal([0x07, 0x00, 0x00, 0x00, 0x07, 0x00], frame[138..144]);

        // inverse, and cut at the right edge and the bottom; null writes nothing
        Array.Clear(frame);
        Frame.Text(frame, 128, 125, 60, "H", on: false);
        Assert.Equal([0x00, 0x70, 0x70], frame[(7 * 128 + 125)..]);
        Assert.Equal(2, frame.Count(b => b != 0));
        Frame.Text(frame, 128, -3, 0, "H");
        Assert.Equal([0x08, 0x7F, 0x00], frame[..3]);
        Frame.Text(frame, 128, 0, 0, (string)null!);
    }

    // ---- Max7219 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Max7219_is_a_readonly_struct_of_4_bytes_over_Spi_and_Pin()
    {
        Assert.True(typeof(Max7219).IsValueType);
        Assert.NotNull(typeof(Max7219).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(4, Unsafe.SizeOf<Max7219>());
        Assert.Equal(0, default(Max7219).Count);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Max7219(0, 17, 4)).Message);
    }

    [Fact]
    public void Max7219_Frame_is_a_word_for_each_chip_the_first_for_the_far_end_and_no_ops_for_the_others()
    {
        var words = new byte[8];
        Max7219.Frame(0, 0x0A, 0x07, 4, words);
        Assert.Equal("00 00 00 00 00 00 0A 07", Hex(words));
        Max7219.Frame(3, 0x01, 0x81, 4, words);
        Assert.Equal("01 81 00 00 00 00 00 00", Hex(words));
        Max7219.Frame(1, 0x08, 0xFF, 4, words);
        Assert.Equal("00 00 00 00 08 FF 00 00", Hex(words));
        Max7219.Frame(Max7219.Every, 0x0C, 0x01, 4, words);
        Assert.Equal("0C 01 0C 01 0C 01 0C 01", Hex(words));

        // one chip; the register's 4 bits only; a device past the chain gets nothing
        Max7219.Frame(0, 0x0F, 0x00, 1, words);
        Assert.Equal("0F 00", Hex(words.AsSpan(0, 2)));
        Max7219.Frame(0, 0x1B, 0x07, 1, words);
        Assert.Equal("0B 07", Hex(words.AsSpan(0, 2)));
        Max7219.Frame(4, 0x01, 0xFF, 4, words);
        Assert.All(words, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Max7219_shows_the_7_segment_shapes_with_D6_for_A_and_D0_for_G_as_the_datasheets_table_6_has_them()
    {
        // the digits as the chip's own Code B draws them (table 5), here with no decoding: 0 is ABCDEF, 7 is ABC
        Assert.Equal([0x7E, 0x30, 0x6D, 0x79, 0x33, 0x5B, 0x5F, 0x70, 0x7F, 0x7B],
            Enumerable.Range(0, 10).Select(d => Max7219.Segments(SevenSegment.Pattern(d))));
        Assert.Equal(0x01, Max7219.Segments(SevenSegment.Pattern('-')));
        Assert.Equal(0x80, Max7219.Segments(0x80));
        Assert.Equal(0xFF, Max7219.Segments(0xFF));
        Assert.Equal(0x40, Max7219.Segments(0x01));          // A
        Assert.Equal(0x08, Max7219.Segments(0x08));          // D: D3 both ways
        Assert.Equal(0x77, Max7219.Segments(SevenSegment.Pattern('A')));
    }

    [Fact]
    public void Max7219_Digit_shows_0_to_9_as_digits_10_to_15_as_A_b_C_d_E_F_and_a_dash_for_anything_else()
    {
        // Digit's documented range: it used to give '-' for 10 to 15 (SevenSegment.Pattern(int) stops at 9)
        var shape = typeof(Max7219).GetMethod("Shape", BindingFlags.NonPublic | BindingFlags.Static, [typeof(int)])!;
        byte Of(int value) => (byte)shape.Invoke(null, [value])!;
        Assert.Equal(Enumerable.Range(0, 10).Select(d => SevenSegment.Pattern(d)), Enumerable.Range(0, 10).Select(Of));
        Assert.Equal("ABCDEF".Select(c => SevenSegment.Pattern(c)), Enumerable.Range(10, 6).Select(Of));
        Assert.Equal([0x77, 0x7C, 0x39, 0x5E, 0x79, 0x71], Enumerable.Range(10, 6).Select(Of));
        Assert.All(new[] { -1, 16, 100, int.MinValue, int.MaxValue }, value => Assert.Equal(SevenSegment.Pattern('-'), Of(value)));
    }

    [Fact]
    public void Max7219_matrix_rows_put_the_glyph_in_columns_1_to_5_bit_7_left_on_FC16_and_bit_0_left_on_Parola()
    {
        string[] a =
        [
            "..###...",
            ".#...#..",
            ".#...#..",
            ".#...#..",
            ".#####..",
            ".#...#..",
            ".#...#..",
            "........",
        ];
        Assert.Equal(a, Enumerable.Range(0, 8).Select(row => Bits(Max7219.Dots('A', row))));
        Assert.Equal([0x38, 0x44, 0x44, 0x44, 0x7C, 0x44, 0x44, 0x00],
            Enumerable.Range(0, 8).Select(row => Max7219.Bits(Max7219.Dots('A', row), Max7219Layout.Fc16)));
        Assert.Equal([0x1C, 0x22, 0x22, 0x22, 0x3E, 0x22, 0x22, 0x00],
            Enumerable.Range(0, 8).Select(row => Max7219.Bits(Max7219.Dots('A', row), Max7219Layout.Parola)));
        Assert.Equal(0, Max7219.Dots('A', 8));
        Assert.Equal(0, Max7219.Dots('A', -1));
        Assert.Equal(Max7219.Dots('?', 3), Max7219.Dots('é', 3));

        // Parola turns every row round: bit n to bit 7 - n
        for (var bits = 0; bits < 256; bits++)
        {
            var turned = Max7219.Bits(bits, Max7219Layout.Parola);
            Assert.All(Enumerable.Range(0, 8), n => Assert.Equal((bits >> n) & 1, (turned >> (7 - n)) & 1));
            Assert.Equal(bits, Max7219.Bits(bits, Max7219Layout.Fc16));
        }
    }

    // ---- Tm1637 ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Tm1637_is_a_struct_of_3_bytes_and_its_default_drives_no_pin()
    {
        Assert.True(typeof(Tm1637).IsValueType);
        Assert.Equal(3, Unsafe.SizeOf<Tm1637>());
        Assert.False(default(Tm1637).Show(new byte[4]));
        Assert.False(default(Tm1637).Number(42));
        var none = default(Tm1637);
        Assert.False(none.Brightness(3));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Tm1637(2, 3)).Message);
    }

    [Fact]
    public void Tm1637_Commands_are_the_data_command_the_address_and_digits_and_the_display_control()
    {
        var bytes = new byte[9];
        byte[] digits = [0x06, 0x5B | 0x80, 0x4F, 0x66];
        Assert.Equal(7, Tm1637.Commands(digits, Tm1637.Control(7, on: true), bytes));
        Assert.Equal("40 C0 06 DB 4F 66 8F", Hex(bytes.AsSpan(0, 7)));
        Assert.Equal(9, Tm1637.Commands(new byte[8], 0x80, bytes));
        Assert.Equal("40 C0 00 00 00 00 00 00 80", Hex(bytes));
        Assert.Equal(3, Tm1637.Commands([], 0x88, bytes));
        Assert.Equal("40 C0 88", Hex(bytes.AsSpan(0, 3)));

        // brightness 0 to 7 is 0x88 to 0x8F, clamped; off is 0x80 whatever the level
        Assert.Equal(Enumerable.Range(0x88, 8).Select(b => (byte)b), Enumerable.Range(0, 8).Select(l => Tm1637.Control(l, true)));
        Assert.Equal((0x88, 0x8F, 0x80, 0x80), (Tm1637.Control(-5, true), Tm1637.Control(99, true), Tm1637.Control(3, false),
            Tm1637.Control(7, false)));
    }

    [Fact]
    public void Tm1637_Digits_right_aligns_numbers_with_blanks_or_zeros_a_minus_and_dashes_for_what_does_not_fit()
    {
        Assert.Equal("   0", Shown(0));
        Assert.Equal("   7", Shown(7));
        Assert.Equal("  42", Shown(42));
        Assert.Equal("  -5", Shown(-5));
        Assert.Equal("1234", Shown(1234));
        Assert.Equal("9999", Shown(9999));
        Assert.Equal("-999", Shown(-999));
        Assert.Equal("----", Shown(10000));
        Assert.Equal("----", Shown(-1000));
        Assert.Equal("----", Shown(int.MinValue));
        Assert.Equal("----", Shown(int.MaxValue));
        Assert.Equal("0042", Shown(42, leadingZeros: true));
        Assert.Equal("-005", Shown(-5, leadingZeros: true));
        Assert.Equal("0000", Shown(0, leadingZeros: true));
        Assert.Equal("-999", Shown(-999, leadingZeros: true));

        // any number of digits: 8 for a MAX7219 module, 6, 1
        Assert.Equal("   -1234", Shown(-1234, digits: 8));
        Assert.Equal("99999999", Shown(99_999_999, digits: 8));
        Assert.Equal("--------", Shown(100_000_000, digits: 8));
        Assert.Equal("--------", Shown(int.MinValue, digits: 8));
        Assert.Equal("  1000", Shown(1000, digits: 6));
        Assert.Equal("5", Shown(5, digits: 1));
        Assert.Equal("-", Shown(-5, digits: 1));
        Assert.Equal("", Shown(5, digits: 0));
    }

    [Fact]
    public void Tm1637_time_digits_are_two_and_two_with_the_colon_as_bit_7_of_digit_1()
    {
        var segments = new byte[4];
        Tm1637.Digits(12, 34, colon: true, segments);
        Assert.Equal([0x06, 0x5B | 0x80, 0x4F, 0x66], segments);
        Tm1637.Digits(9, 5, colon: false, segments);
        Assert.Equal([0x3F, 0x6F, 0x3F, 0x6D], segments);
        Tm1637.Digits(0, 0, colon: true, segments);
        Assert.Equal([0x3F, 0xBF, 0x3F, 0x3F], segments);
        Tm1637.Digits(100, 5, colon: true, segments);
        Assert.Equal([0x40, 0xC0, 0x40, 0x40], segments);
        Tm1637.Digits(5, -1, colon: false, segments);
        Assert.Equal([0x40, 0x40, 0x40, 0x40], segments);
    }

    [Fact]
    public void Tm1637_Digits_in_one_pass_shows_what_the_two_pass_digits_showed_for_every_length()
    {
        // the digits as they were worked out before they took one pass (all the digits, then the blanks, the minus or
        // the dashes): the same segments for numbers around every power of ten, both signs, on 0 to 10 digits
        var values = new List<int> { 0, int.MinValue, int.MinValue + 1, int.MaxValue, -1, 1 };
        for (var power = 1L; power <= 1_000_000_000L; power *= 10)
        {
            foreach (var near in new[] { power - 1, power, power + 1, 2 * power - 1, 5 * power })
            {
                if (near <= int.MaxValue)
                {
                    values.Add((int)near);
                    values.Add((int)-near);
                }
            }
        }

        for (var digits = 0; digits <= 10; digits++)
        {
            foreach (var value in values)
            {
                foreach (var leadingZeros in new[] { false, true })
                {
                    var segments = new byte[digits];
                    Tm1637.Digits(value, leadingZeros, segments);
                    Assert.True(TwoPassDigits(value, leadingZeros, digits).SequenceEqual(segments),
                        $"{value} on {digits}, leading zeros {leadingZeros}: {Hex(segments)}");
                }
            }
        }
    }

    [Fact]
    public void A_Max7219_or_Tm1637_made_with_default_touches_no_pin_and_sends_nothing()
    {
        // on .NET any pin or bus call throws: none of these makes one
        var matrix = default(Max7219);
        matrix.Open();
        matrix.Text("Hi!");
        matrix.Text("Hi!".AsSpan());
        matrix.Show(new byte[32]);
        matrix.Number(-1234);
        matrix.Char(0, 'A');
        matrix.Row(0, 0, 0xFF);
        matrix.Digit(0, 7);
        matrix.Write(0, 0x3F);
        matrix.Brightness(3);
        matrix.On(false);
        matrix.Clear();

        var display = default(Tm1637);
        Assert.False(display.Time(12, 34));
        Assert.False(display.Clear());
        Assert.False(display.Number(-5, leadingZeros: true));
    }

    [Fact]
    public void Tm1637_Number_and_Time_pack_the_segments_Digits_works_out()
    {
        // Number and Time send 4 digits packed in a uint, the leftmost in bits 0 to 7, without a span: the same bytes
        // as Digits for every number from -1100 to 10100 and some that do not fit, and every time of 0 to 101
        var number = typeof(Tm1637).GetMethod("Packed", BindingFlags.NonPublic | BindingFlags.Static, [typeof(int), typeof(bool)])!;
        var time = typeof(Tm1637).GetMethod("Packed", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(int), typeof(int), typeof(bool)])!;
        var segments = new byte[4];
        foreach (var value in Enumerable.Range(-1100, 11_201).Concat([int.MinValue, int.MaxValue, 99_999, -10_000]))
        {
            foreach (var leadingZeros in new[] { false, true })
            {
                Tm1637.Digits(value, leadingZeros, segments);
                Assert.Equal(BitConverter.ToUInt32(segments), (uint)number.Invoke(null, [value, leadingZeros])!);
            }
        }

        for (var hours = -1; hours <= 101; hours++)
        {
            for (var minutes = -1; minutes <= 101; minutes++)
            {
                Tm1637.Digits(hours, minutes, colon: (hours + minutes) % 2 == 0, segments);
                Assert.Equal(BitConverter.ToUInt32(segments), (uint)time.Invoke(null, [hours, minutes, (hours + minutes) % 2 == 0])!);
                var fits = (uint)hours < 100 && (uint)minutes < 100;
                Assert.Equal(fits ? SevenSegment.Pattern(hours / 10) : 0x40, segments[0]);
                Assert.Equal(fits ? SevenSegment.Pattern(minutes % 10) : 0x40, segments[3]);
            }
        }
    }

    /// <summary>Tm1637.Digits as it was: the digits from the right, then the blanks or zeros, the minus or the dashes.</summary>
    private static byte[] TwoPassDigits(int value, bool leadingZeros, int length)
    {
        var segments = new byte[length];
        var magnitude = value < 0 ? 0u - (uint)value : (uint)value;
        var at = length;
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

        var minus = value < 0 ? (leadingZeros ? 0 : at - 1) : -1;
        if (value < 0 && at == 0)
        {
            fits = false;
        }

        for (var i = 0; i < length; i++)
        {
            if (!fits || i == minus)
            {
                segments[i] = 0x40;
            }
            else if (i < at)
            {
                segments[i] = leadingZeros ? SevenSegment.Pattern(0) : (byte)0;
            }
        }

        return segments;
    }

    // ---- Tft -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Tft_is_a_readonly_struct_of_12_bytes_and_Rgb565_keeps_the_top_5_6_5_bits_high_byte_first()
    {
        Assert.True(typeof(Tft).IsValueType);
        Assert.NotNull(typeof(Tft).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(12, Unsafe.SizeOf<Tft>());
        Assert.Equal((0, 0), (default(Tft).Width, default(Tft).Height));
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Tft(0, cs: 17, dc: 20)).Message);

        Assert.Equal(Tft.Red, Tft.Rgb565(255, 0, 0));
        Assert.Equal(Tft.Green, Tft.Rgb565(0, 255, 0));
        Assert.Equal(Tft.Blue, Tft.Rgb565(0, 0, 255));
        Assert.Equal(Tft.White, Tft.Rgb565(255, 255, 255));
        Assert.Equal(Tft.Black, Tft.Rgb565(0, 0, 0));
        Assert.Equal((0xF800, 0x07E0, 0x001F, 0xFFFF), (Tft.Red, Tft.Green, Tft.Blue, Tft.White));
        Assert.Equal(0xFC00, Tft.Rgb565(255, 128, 0));
        Assert.Equal(0x8410, Tft.Rgb565(128, 128, 128));
        Assert.Equal(0x0000, Tft.Rgb565(7, 3, 7));                    // below each channel's lowest step
        Assert.Equal(Tft.White, Tft.Rgb565(1000, 300, 256));          // clamped
        Assert.Equal(Tft.Black, Tft.Rgb565(-1, -100, int.MinValue));
    }

    [Fact]
    public void Tft_InitTable_parses_back_to_Adafruits_commands_SWRESET_and_SLPOUT_first_with_their_waits()
    {
        Assert.Equal(
            [
                "01 (150 ms)", "EF 03 80 02", "CF 00 C1 30", "ED 64 03 12 81", "E8 85 00 78", "CB 39 2C 00 34 02", "F7 20",
                "EA 00 00", "C0 23", "C1 10", "C5 3E 28", "C7 86", "36 48", "37 00", "3A 55", "B1 00 18", "B6 08 82 27",
                "F2 00", "26 01", "E0 0F 31 2B 0C 0E 08 4E F1 37 07 10 03 0E 09 00",
                "E1 00 0E 14 03 11 07 31 C1 48 08 0F 0C 31 36 0F", "11 (150 ms)", "29 (150 ms)",
            ],
            Parse(Tft.InitTable(TftPanel.Ili9341)));
        Assert.Equal(
            [
                "01 (150 ms)", "11 (500 ms)", "B1 01 2C 2D", "B2 01 2C 2D", "B3 01 2C 2D 01 2C 2D", "B4 07", "C0 A2 02 84",
                "C1 C5", "C2 0A 00", "C3 8A 2A", "C4 8A EE", "C5 0E", "20", "36 C8", "3A 05",
                "E0 02 1C 07 12 37 32 29 2D 29 25 2B 39 00 01 03 10", "E1 03 1D 07 06 2E 2C 29 2D 2E 2E 37 3F 00 00 02 10",
                "13 (10 ms)", "29 (100 ms)",
            ],
            Parse(Tft.InitTable(TftPanel.St7735)));
        Assert.Equal(
            ["01 (150 ms)", "11 (10 ms)", "3A 55 (10 ms)", "36 08", "21 (10 ms)", "13 (10 ms)", "29 (10 ms)"],
            Parse(Tft.InitTable(TftPanel.St7789)));

        // each panel takes its chip's table
        foreach (var panel in Enum.GetValues<TftPanel>())
        {
            var chip = panel.ToString()[..6];
            var table = chip == "Ili934" ? TftPanel.Ili9341 : chip == "St7735" ? TftPanel.St7735 : TftPanel.St7789;
            Assert.Equal(Tft.InitTable(table).ToArray(), Tft.InitTable(panel).ToArray());
        }
    }

    [Fact]
    public void Tft_MADCTL_turns_each_rotation_with_the_ILI9341s_MY_the_other_way_and_BGR_where_the_panel_has_it()
    {
        Assert.Equal([0x48, 0x28, 0x88, 0xE8], Enumerable.Range(0, 4).Select(r => Tft.MemoryAccessFor(TftPanel.Ili9341, r)));
        Assert.Equal([0xC0, 0xA0, 0x00, 0x60], Enumerable.Range(0, 4).Select(r => Tft.MemoryAccessFor(TftPanel.St7789, r)));
        Assert.Equal([0xC8, 0xA8, 0x08, 0x68], Enumerable.Range(0, 4).Select(r => Tft.MemoryAccessFor(TftPanel.St7735, r)));
        Assert.Equal([0xC0, 0xA0, 0x00, 0x60], Enumerable.Range(0, 4).Select(r => Tft.MemoryAccessFor(TftPanel.St7735Black, r)));
        Assert.Equal([0xC0, 0xA0, 0x00, 0x60], Enumerable.Range(0, 4).Select(r => Tft.MemoryAccessFor(TftPanel.St7735Mini, r)));
        Assert.Equal(0xC8, Tft.MemoryAccessFor(TftPanel.St7735MiniPlugin, 0));
        Assert.Equal(0x48, Tft.MemoryAccessFor(TftPanel.Ili9341, 4));
    }

    [Theory]
    [InlineData(TftPanel.Ili9341, 240, 320, "0 0", "0 0", "0 0", "0 0")]
    [InlineData(TftPanel.St7789, 240, 320, "0 0", "0 0", "0 0", "0 0")]
    [InlineData(TftPanel.St7789Square, 240, 240, "0 80", "80 0", "0 0", "0 0")]
    [InlineData(TftPanel.St7789Small, 135, 240, "53 40", "40 52", "52 40", "40 53")]
    [InlineData(TftPanel.St7735, 128, 160, "0 0", "0 0", "0 0", "0 0")]
    [InlineData(TftPanel.St7735Black, 128, 160, "0 0", "0 0", "0 0", "0 0")]
    [InlineData(TftPanel.St7735Green, 128, 160, "2 1", "1 2", "2 1", "1 2")]
    [InlineData(TftPanel.St7735Square, 128, 128, "2 3", "3 2", "2 1", "1 2")]
    [InlineData(TftPanel.St7735Mini, 80, 160, "24 0", "0 24", "24 0", "0 24")]
    [InlineData(TftPanel.St7735MiniPlugin, 80, 160, "26 1", "1 26", "26 1", "1 26")]
    public void Tft_Window_adds_each_panels_offsets_as_Adafruits_setRotation_has_them(TftPanel panel, int width, int height,
        string rotation0, string rotation1, string rotation2, string rotation3)
    {
        string[] offsets = [rotation0, rotation1, rotation2, rotation3];
        for (var rotation = 0; rotation < 4; rotation++)
        {
            var (w, h) = rotation % 2 == 0 ? (width, height) : (height, width);
            Assert.Equal((w, h), (Tft.WidthOf(panel, rotation), Tft.HeightOf(panel, rotation)));

            // the whole screen: CASET x0 x1, RASET y0 y1 (16 bits, high byte first), RAMWR
            var bytes = new byte[Tft.WindowLength];
            Assert.Equal(11, Tft.Window(0, 0, w - 1, h - 1, panel, rotation, bytes));
            var dx = int.Parse(offsets[rotation].Split(' ')[0]);
            var dy = int.Parse(offsets[rotation].Split(' ')[1]);
            Assert.Equal(new byte[]
            {
                0x2A, (byte)(dx >> 8), (byte)dx, (byte)((w - 1 + dx) >> 8), (byte)(w - 1 + dx),
                0x2B, (byte)(dy >> 8), (byte)dy, (byte)((h - 1 + dy) >> 8), (byte)(h - 1 + dy),
                0x2C,
            }, bytes);
        }
    }

    [Fact]
    public void Tft_Window_of_a_rectangle_and_TextRow_of_A_are_the_bytes_the_panel_takes()
    {
        var bytes = new byte[Tft.WindowLength];
        Tft.Window(10, 300, 309, 319, TftPanel.Ili9341, 0, bytes);
        Assert.Equal("2A 00 0A 01 35 2B 01 2C 01 3F 2C", Hex(bytes));

        // 'A' at scale 1: 6 pixels a row (12 bytes), the glyph's dots in the colour, the rest and the gap behind
        const ushort Fg = 0xF800, Bg = 0x001F;
        var row = new byte[12];
        string[] a = [".###..", "#...#.", "#...#.", "#...#.", "#####.", "#...#.", "#...#.", "......"];
        for (var y = 0; y < 8; y++)
        {
            Assert.Equal(12, Tft.TextRow('A', y, 1, Fg, Bg, row));
            Assert.Equal(a[y], new string([.. Enumerable.Range(0, 6).Select(x =>
                (row[2 * x] << 8 | row[2 * x + 1]) switch { Fg => '#', Bg => '.', _ => '?' })]));
        }

        Assert.Equal(12, Tft.TextRow('A', 0, 1, Fg, Bg, row));
        Assert.Equal("00 1F F8 00 F8 00 F8 00 00 1F 00 1F", Hex(row));

        // scale 2: each pixel twice (24 bytes); a span too short, or scale 0: nothing
        var twice = new byte[24];
        Assert.Equal(24, Tft.TextRow('A', 0, 2, Fg, Bg, twice));
        Assert.Equal("00 1F 00 1F F8 00 F8 00 F8 00 F8 00 F8 00 F8 00 00 1F 00 1F 00 1F 00 1F", Hex(twice));
        Assert.Equal(0, Tft.TextRow('A', 0, 2, Fg, Bg, row));
        Assert.Equal(0, Tft.TextRow('A', 0, 0, Fg, Bg, row));
        Assert.Equal(12, Tft.TextRow('é', 0, 1, Fg, Bg, row));
        var question = new byte[12];
        Tft.TextRow('?', 0, 1, Fg, Bg, question);
        Assert.Equal(question, row);
    }

    // ---- compiled for a chip ---------------------------------------------------------------------------------------

    [Fact]
    public void On_the_Uno_the_OLEDs_text_compiles_heap_free_with_the_font_a_constant_table_of_475_bytes()
    {
        var (problems, module) = Compile("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 18, scl: 19, frequency: 400_000);
            var oled = new Ssd1306(0);
            if (oled.Open())
            {
                oled.Write(0, 0, "Hi");
                oled.Line(1, "ready");
                oled.Write(0, 2, 42);
            }
            """);

        Assert.Empty(problems);
        Assert.False(module.UsesHeap);
        var font = Assert.Single(module.Globals, global => global.Elements is { Count: 475 });
        Assert.True(font.IsConstant);
        Assert.Equal(Enumerable.Range(' ', 95).SelectMany(code => Font5x7.Glyph((char)code).ToArray()),
            font.Elements!.Select(element => (byte)element.IntegerValue));

        // the bus's runtime functions, and none of a pin's or of SPI
        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Contains("ChipSharp.Runtime.I2cWrite", externals);
        Assert.DoesNotContain(externals, name => name.Contains("Spi", StringComparison.Ordinal));
    }

    [Fact]
    public void A_picture_drawn_with_Frame_and_shown_has_no_font_and_a_program_without_a_display_none_of_them()
    {
        var (problems, module) = Compile("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 18, scl: 19, frequency: 400_000);
            var oled = new Ssd1306(0, height: 32);
            if (oled.Open())
            {
                Frame.Rect(Program.Picture, 128, 0, 0, 128, 32, fill: false, on: true);
                Frame.Line(Program.Picture, 128, 0, 0, 127, 31, on: true);
                oled.Show(Program.Picture);
            }

            partial class Program
            {
                public static byte[] Picture = new byte[512];
            }
            """);

        Assert.Empty(problems);
        Assert.False(module.UsesHeap);
        Assert.DoesNotContain(module.Globals, global => global.Elements is { Count: 475 });
        Assert.DoesNotContain(module.Functions, f => f.Name.Contains("Font5x7", StringComparison.Ordinal));

        var (_, none) = Compile("""
            using ChipSharp.Hardware;

            Pin.Output(13);
            Pin.Write(13, true);
            """);
        Assert.DoesNotContain(none.Functions, f => f.Name.Contains("Components", StringComparison.Ordinal));
        Assert.Empty(none.Globals);
    }

    [Fact]
    public void On_the_Uno_the_MAX7219_the_TM1637_and_the_TFT_compile_heap_free_their_tables_constant_data()
    {
        var (problems, module) = Compile("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: 8_000_000, mode: 0);
            var matrix = new Max7219(0, cs: 10, count: 4, layout: Max7219Layout.Parola);
            matrix.Open();
            matrix.Text("Hi!");
            matrix.Row(1, 3, 0x81);
            matrix.Number(-42);

            var clock = new Tm1637(clk: 2, dio: 3);
            clock.Time(12, 34);
            clock.Brightness(3);

            var tft = new Tft(0, cs: 9, dc: 8, reset: 7, panel: TftPanel.St7735Green, rotation: 1);
            tft.Open();
            tft.Fill(Tft.Black);
            tft.Write(0, 0, "Hello", Tft.White, Tft.Black, scale: 2);
            tft.Line(0, 0, 10, 20, Tft.Red);
            """);

        Assert.Empty(problems);
        Assert.False(module.UsesHeap);
        Assert.All(module.Globals.Where(global => global.Elements is { Count: > 16 }), global => Assert.True(global.IsConstant));

        // the panels' rows (10 of 7 bytes) and the three set-up tables, in flash
        Assert.Contains(module.Globals, global => global.Elements is { Count: 70 } && global.IsConstant);
        foreach (var panel in new[] { TftPanel.Ili9341, TftPanel.St7735, TftPanel.St7789 })
        {
            var table = Tft.InitTable(panel).ToArray();
            Assert.Contains(module.Globals, global => global.IsConstant && global.Elements is { } elements &&
                elements.Select(element => (byte)element.IntegerValue).SequenceEqual(table));
        }
    }

    /// <summary>The bytes as hex, two digits each, a space between.</summary>
    private static string Hex(ReadOnlySpan<byte> bytes) => string.Join(' ', bytes.ToArray().Select(b => b.ToString("X2")));

    /// <summary>The 8 bits of <paramref name="bits"/>, bit 7 first: '#' for a 1.</summary>
    private static string Bits(int bits) => new([.. Enumerable.Range(0, 8).Select(i => (bits >> (7 - i) & 1) != 0 ? '#' : '.')]);

    /// <summary>The pixels on in a 128-wide frame, column by column, each column's from the top.</summary>
    private static List<(int X, int Y)> Pixels(byte[] frame) =>
    [
        .. from x in Enumerable.Range(0, 128)
           from y in Enumerable.Range(0, frame.Length / 128 * 8)
           where Frame.Get(frame, 128, x, y)
           select (x, y),
    ];

    /// <summary>What <see cref="Tm1637.Digits(int, bool, Span{byte})"/> shows for <paramref name="value"/>, as text.</summary>
    private static string Shown(int value, bool leadingZeros = false, int digits = 4)
    {
        var segments = new byte[digits];
        Tm1637.Digits(value, leadingZeros, segments);
        return new string([.. segments.Select(Char)]);

        static char Char(byte segments)
        {
            if (segments == 0)
            {
                return ' ';
            }

            if (segments == 0x40)
            {
                return '-';
            }

            var digit = Enumerable.Range(0, 10).FirstOrDefault(d => SevenSegment.Pattern(d) == segments, -1);
            return digit < 0 ? '?' : (char)('0' + digit);
        }
    }

    /// <summary>A table of <see cref="Tft.InitTable"/> as its commands: "command parameters (wait)", in hex.</summary>
    private static List<string> Parse(ReadOnlySpan<byte> table)
    {
        var commands = new List<string>();
        var at = 0;
        while (at < table.Length)
        {
            var count = table[at + 1];
            var text = Hex(table.Slice(at, 1)) + (count % 0x80 > 0 ? " " + Hex(table.Slice(at + 2, count % 0x80)) : "");
            at += 2 + count % 0x80;
            if (count >= 0x80)
            {
                text += $" ({(table[at] == 255 ? 500 : table[at])} ms)";
                at++;
            }

            commands.Add(text);
        }

        return commands;
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, checked and lowered for the Uno.</summary>
    private static (IReadOnlyList<Problem> Problems, TirModule Module) Compile(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Display");
        var assembly = IlAssembly.Load(bytes, "Display.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
        var problems = WholeProgramPass.Check(assembly, Uno).Problems;
        return (problems, IlToTir.Lower(WholeProgramPass.Analyze(assembly, Uno)));
    }
}
