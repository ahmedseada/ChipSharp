using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The scanned multi-digit display's logic on .NET, over fake pins that record every change in order: <c>new</c>
/// touching no pin, the first refresh driving each pin to its off level before making it an output, each refresh
/// turning the lit digit off before the segments change and the next digit on after, round and round; the levels of a
/// common cathode or anode with or without transistors; the two bytes a 74HC595 chain is sent; numbers, times, text
/// (SevSeg's letters, points), digits, points and blanking; and a display made with <c>default</c> doing nothing.
/// (<see cref="KitPartsProgramTests"/> checks and lowers it in a program for the Uno.)
/// </summary>
public sealed class SevenSegmentDigitsLogicTests
{
    [Fact]
    public void A_display_is_a_struct_of_its_pins_and_digits_and_new_touches_no_pin()
    {
        // six uints (segment pins, digit pins, the digits' segments, four bytes each) and three bytes: 27, 28 with .NET's
        // padding
        Assert.Equal(28, Unsafe.SizeOf<SevenSegmentDigits>());
        Assert.Null(typeof(SevenSegmentDigits).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(8, SevenSegmentDigits.MaxDigits);

        // on .NET a pin touched would throw: none is, by new or by any member but Refresh
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
        display.Number(1234);
        display.Text("Hi");
        display.Point(1, true);
        display.Blank();
        Assert.Equal(4, display.Count);
        Assert.Equal(3, new SevenSegmentDigits(segments: [2, 3, 4, 5, 6, 7, 8], digits: [9, 10, 11]).Count);
        Assert.Equal(8, new SevenSegmentDigits(segments: [], digits: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]).Count);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Write runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new SevenSegmentDigits(2, 10, 4).Refresh()).Message);
    }

    [Fact]
    public void The_first_refresh_drives_every_pin_to_its_off_level_before_it_makes_it_an_output_then_lights_digit_0()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
        display.Number(1234);
        var log = new PinLog();
        var pins = new FakePins(log);

        display.Refresh(ref pins);

        // common cathode: a segment off is low, a digit off is high; then digit 0's "1" (B and C) and digit 0 on
        Assert.Equal(
            [
                "2-", "out 2", "3-", "out 3", "4-", "out 4", "5-", "out 5", "6-", "out 6", "7-", "out 7", "8-", "out 8",
                "9-", "out 9", "10+", "out 10", "11+", "out 11", "12+", "out 12", "13+", "out 13",
                "2-", "3+", "4+", "5-", "6-", "7-", "8-", "9-", "10-",
            ],
            log.Calls);
    }

    [Fact]
    public void Each_refresh_turns_the_lit_digit_off_puts_the_next_ones_segments_on_then_turns_it_on_round_and_round()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
        display.Number(1234);
        var log = new PinLog();
        var pins = new FakePins(log);
        display.Refresh(ref pins);

        string[][] rounds =
        [
            ["10+", .. Segments(0x5B), "11-"],             // digit 1: "2"
            ["11+", .. Segments(0x4F), "12-"],             // digit 2: "3"
            ["12+", .. Segments(0x66), "13-"],             // digit 3: "4"
            ["13+", .. Segments(0x06), "10-"],             // and digit 0 again: "1"
            ["10+", .. Segments(0x5B), "11-"],
        ];
        foreach (var round in rounds)
        {
            log.Clear();
            display.Refresh(ref pins);
            Assert.Equal(round, log.Calls);
        }

        // what a refresh shows is what the digits are at that moment
        display.Write(2, 0xFF);
        log.Clear();
        display.Refresh(ref pins);
        Assert.Equal(["11+", .. Segments(0xFF), "12-"], log.Calls);
    }

    [Theory]
    [InlineData(false, false, true, false)]       // common cathode: a segment lit high, a digit on low
    [InlineData(false, true, true, true)]         // with an NPN on each digit: on high
    [InlineData(true, false, false, true)]        // common anode: a segment lit low, a digit on high
    [InlineData(true, true, false, false)]        // with a PNP on each digit: on low
    public void The_levels_follow_the_common_pin_and_a_transistor_turns_the_digit_pins_round(bool commonAnode,
        bool transistors, bool segmentLit, bool digitOn)
    {
        var display = new SevenSegmentDigits(segments: [2, 3, 4, 5, 6, 7, 8, 9], digits: [10, 11], commonAnode, transistors);
        display.Write(0, 0x01);                          // A alone
        var log = new PinLog();
        var pins = new FakePins(log);

        display.Refresh(ref pins);

        Assert.Equal([$"10{Level(!digitOn)}", "out 10", $"11{Level(!digitOn)}", "out 11"], log.Calls[16..20]);
        Assert.Equal($"2{Level(segmentLit)}", log.Calls[20]);
        Assert.Equal($"3{Level(!segmentLit)}", log.Calls[21]);
        Assert.Equal($"10{Level(digitOn)}", log.Calls[^1]);
    }

    [Fact]
    public void A_segment_or_digit_pin_not_wired_is_left_alone_and_a_display_made_with_default_drives_nothing()
    {
        // no DP (7 segment pins), and B not wired
        var display = new SevenSegmentDigits(segments: [2, -1, 4, 5, 6, 7, 8], digits: [10, 11]);
        display.Write(0, 0xFF);
        var log = new PinLog();
        var pins = new FakePins(log);
        display.Refresh(ref pins);
        Assert.DoesNotContain(log.Calls, call => call.StartsWith("3", StringComparison.Ordinal) || call.StartsWith("9", StringComparison.Ordinal));
        Assert.Equal(["2+", "4+", "5+", "6+", "7+", "8+", "10-"], log.Calls[^7..]);

        var none = default(SevenSegmentDigits);
        log.Clear();
        none.Refresh(ref pins);
        none.Number(42);
        none.Text("ok");
        Assert.Empty(log.Calls);
        Assert.Equal(0, none.Count);
        Assert.Equal(0, none.Segments(0));
    }

    [Fact]
    public void Number_right_aligns_with_blanks_or_zeros_a_minus_and_dashes_for_what_does_not_fit()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);

        display.Number(42);
        Assert.Equal([0x00, 0x00, 0x66, 0x5B], Shown(display));
        display.Number(42, leadingZeros: true);
        Assert.Equal([0x3F, 0x3F, 0x66, 0x5B], Shown(display));
        display.Number(-12);
        Assert.Equal([0x00, 0x40, 0x06, 0x5B], Shown(display));
        display.Number(-999);
        Assert.Equal([0x40, 0x6F, 0x6F, 0x6F], Shown(display));
        display.Number(12345);
        Assert.Equal([0x40, 0x40, 0x40, 0x40], Shown(display));
        display.Number(int.MinValue);
        Assert.Equal([0x40, 0x40, 0x40, 0x40], Shown(display));

        var eight = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 8);
        eight.Number(-1234567);
        Assert.Equal([0x40, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07], Shown(eight));
        var two = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 2);
        two.Number(7);
        Assert.Equal([0x00, 0x07], Shown(two));
    }

    [Fact]
    public void Time_shows_hours_and_minutes_with_the_point_of_digit_1_between_them_and_blanks_after()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
        display.Time(9, 5);
        Assert.Equal([0x3F, 0x6F | 0x80, 0x3F, 0x6D], Shown(display));
        display.Time(23, 59, colon: false);
        Assert.Equal([0x5B, 0x4F, 0x6D, 0x6F], Shown(display));
        display.Time(100, 0);
        Assert.Equal([0x40, 0x40 | 0x80, 0x40, 0x40], Shown(display));

        var six = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 6);
        six.Time(12, 34);
        Assert.Equal([0x06, 0x5B | 0x80, 0x4F, 0x66, 0x00, 0x00], Shown(six));
    }

    [Fact]
    public void Text_shows_a_char_a_digit_from_the_left_a_point_on_the_digit_before_blank_after_and_cut_off_past_the_end()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);

        display.Text("HELP");
        Assert.Equal([0x76, 0x79, 0x38, 0x73], Shown(display));
        display.Text("on");
        Assert.Equal([0x3F, 0x54, 0x00, 0x00], Shown(display));
        display.Text("1.2.3.4.");
        Assert.Equal([0x86, 0xDB, 0xCF, 0xE6], Shown(display));
        display.Text(".5..");                            // a point at the start, and a second one: digits of their own
        Assert.Equal([0x80, 0xED, 0x80, 0x00], Shown(display));
        display.Text("abcdefgh");
        Assert.Equal([0x77, 0x7C, 0x39, 0x5E], Shown(display));
        display.Text(" -_?");
        Assert.Equal([0x00, 0x40, 0x08, 0x40], Shown(display));
        display.Text((string)null!);
        Assert.Equal([0x00, 0x00, 0x00, 0x00], Shown(display));
        display.Text("Er".AsSpan());
        Assert.Equal([0x79, 0x50, 0x00, 0x00], Shown(display));
    }

    [Fact]
    public void The_letters_are_SevSegs_table_A_to_F_and_the_digits_SevenSegments_shapes()
    {
        // SevSeg.cpp's digitCodeMap, entries 10 to 35 ('A' to 'Z'), bit 0 for A
        byte[] sevSeg =
        [
            0x77, 0x7C, 0x39, 0x5E, 0x79, 0x71, 0x3D, 0x76, 0x30, 0x0E, 0x76, 0x38, 0x00,
            0x54, 0x3F, 0x73, 0x67, 0x50, 0x6D, 0x78, 0x3E, 0x3E, 0x00, 0x76, 0x6E, 0x5B,
        ];
        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            Assert.Equal(sevSeg[letter - 'A'], SevenSegmentDigits.Pattern(letter));
            Assert.Equal(sevSeg[letter - 'A'], SevenSegmentDigits.Pattern(char.ToLowerInvariant(letter)));
        }

        foreach (var same in "0123456789ABCDEFabcdef -_")
        {
            Assert.Equal(SevenSegment.Pattern(same), SevenSegmentDigits.Pattern(same));
        }

        Assert.Equal(0x80, SevenSegmentDigits.Pattern('.'));
        Assert.Equal(0x63, SevenSegmentDigits.Pattern('*'));
        Assert.Equal(0x63, SevenSegmentDigits.Pattern('°'));
        foreach (var other in "?!@[`{~\u00C1\u00E9")
        {
            Assert.Equal(0x40, SevenSegmentDigits.Pattern(other));
        }
    }

    [Fact]
    public void Digit_Write_Point_and_Blank_change_one_digit_or_all_and_a_position_outside_is_ignored()
    {
        var display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);

        display.Digit(0, 7);
        display.Digit(1, 12, point: true);               // 10 to 15: A b C d E F
        display.Digit(2, 16);                            // no shape: '-'
        display.Write(3, 0b0111_1111);
        Assert.Equal([0x07, 0x39 | 0x80, 0x40, 0x7F], Shown(display));
        display.Point(0, true);
        display.Point(1, false);
        Assert.Equal([0x87, 0x39, 0x40, 0x7F], Shown(display));
        display.Digit(4, 1);
        display.Write(-1, 0xFF);
        display.Point(9, true);
        Assert.Equal([0x87, 0x39, 0x40, 0x7F], Shown(display));
        Assert.Equal(0, display.Segments(4));
        display.Blank();
        Assert.Equal([0x00, 0x00, 0x00, 0x00], Shown(display));
    }

    [Theory]
    [InlineData(false, false, 0x5B, 0xFD)]        // common cathode: digit 1's "2" as it is, its select (Q1) low
    [InlineData(false, true, 0x5B, 0x02)]         // an NPN on each digit: its select high
    [InlineData(true, false, 0xA4, 0x02)]         // common anode: the segments turned round, the select high
    [InlineData(true, true, 0xA4, 0xFD)]
    public void Through_two_74HC595s_a_refresh_sends_the_segments_to_the_first_chip_and_the_digit_to_the_second(
        bool commonAnode, bool transistors, int segments, int select)
    {
        var display = SevenSegmentDigits.Shifted(digits: 4, commonAnode, transistors);
        display.Number(1234);
        Assert.Equal(4, display.Count);

        Assert.Equal(segments | (select << 8), Chain(display, 1));
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>The 8 segment writes of a refresh showing <paramref name="bits"/> on a common cathode, A (pin 2) to DP (pin 9).</summary>
    private static string[] Segments(int bits) =>
        [.. Enumerable.Range(0, 8).Select(segment => $"{2 + segment}{Level(((bits >> segment) & 1) != 0)}")];

    private static char Level(bool high) => high ? '+' : '-';

    private static byte[] Shown(SevenSegmentDigits display) =>
        [.. Enumerable.Range(0, display.Count).Select(display.Segments)];

    /// <summary>The two bytes the display's scan sends a 74HC595 chain to light <paramref name="position"/> (its internal Chain).</summary>
    internal static int Chain(object display, int position)
    {
        var scan = display.GetType().GetField("_scan", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(display)!;
        return (int)scan.GetType().GetMethod("Chain", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(scan, [position])!;
    }
}
