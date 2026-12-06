using System.Reflection;
using System.Text.RegularExpressions;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<see cref="Ws2812Pin"/>) on .NET, with nothing installed: the colour bytes of
/// an LED in each order and RGBW, the brightness scale, the buffer's size, a chain's buffer after Set, Fill and Clear,
/// and the timings' times against the datasheets. And the proof of the times the chips make: the runtimes' search for
/// the PIO's divider and parts (rp2040_bitstream.c's and rp2350_bitstream.c's <c>nearest</c>, the same C at 125 and
/// 150 MHz), worked out the same way here, every time within the tables; and the PIO program the runtimes write,
/// pico-sdk's ws2812.pio, the words pioasm makes of it. Only Show reaches ChipSharp.Hardware, which throws here.
/// </summary>
public sealed partial class Ws2812PinLogicTests
{
    [Fact]
    public void An_LED_is_its_colour_in_the_order_asked_for_GRB_by_default_and_RGBW_with_white_last()
    {
        Assert.Equal([0x22, 0x11, 0x33], Colour(Ws2812Order.Grb));
        Assert.Equal([0x11, 0x22, 0x33], Colour(Ws2812Order.Rgb));
        Assert.Equal([0x33, 0x11, 0x22], Colour(Ws2812Order.Brg));
        Assert.Equal([0x33, 0x22, 0x11], Colour(Ws2812Order.Bgr));
        Assert.Equal([0x11, 0x33, 0x22], Colour(Ws2812Order.Rbg));
        Assert.Equal([0x22, 0x33, 0x11], Colour(Ws2812Order.Gbr));
        Assert.Equal([0x22, 0x11, 0x33, 0x44], Colour(Ws2812Order.Grbw));
        Assert.Equal([0x11, 0x22, 0x33, 0x44], Colour(Ws2812Order.Rgbw));

        // the brightness as Ws2812's: value × (brightness + 1) / 256, clamped
        var bytes = new byte[3];
        Ws2812Pin.Pixel(255, 200, 300, 0, Ws2812Order.Rgb, 63, bytes);
        Assert.Equal([63, 50, 63], bytes);                                   // 255 × 64 / 256; 300 clamped to 255
        Ws2812Pin.Pixel(-1, 255, 1, 0, Ws2812Order.Rgb, 255, bytes);
        Assert.Equal([0, 255, 1], bytes);

        static byte[] Colour(Ws2812Order order)
        {
            var bytes = new byte[Ws2812Pin.BufferSize(1, order)];
            Ws2812Pin.Pixel(0x11, 0x22, 0x33, 0x44, order, 255, bytes);
            return bytes;
        }
    }

    [Fact]
    public void The_buffer_is_3_bytes_an_LED_4_for_RGBW()
    {
        Assert.Equal(3, Ws2812Pin.BytesPerLed);
        Assert.Equal(4, Ws2812Pin.BytesPerRgbwLed);
        Assert.Equal(24, Ws2812Pin.BufferSize(8));
        Assert.Equal(8, Ws2812Pin.BufferSize(2, Ws2812Order.Rgbw));
        Assert.Equal(0, Ws2812Pin.BufferSize(-1));
        Assert.Equal(3, new Ws2812Pin(16, new byte[11]).Count);              // 2 bytes past the last whole LED
        Assert.Equal(2, new Ws2812Pin(16, new byte[11], Ws2812Order.Grbw).Count);
        Assert.Equal(0, default(Ws2812Pin).Count);
    }

    [Fact]
    public void A_chain_starts_off_and_Set_Fill_and_Clear_write_the_buffer_at_once()
    {
        var bytes = new byte[11];
        bytes.AsSpan(9).Fill(0x5A);
        var strip = new Ws2812Pin(16, bytes);
        Assert.Equal(255, strip.Brightness);
        Assert.Equal(new byte[9], bytes[..9]);

        strip.Set(1, 255, 0, 0);                                             // red: green 0, red 255, blue 0
        strip.Set(3, 1, 2, 3);                                               // outside the chain: nothing
        strip.Set(-1, 1, 2, 3);
        strip.Set(0, 1, 2, 3, 4);                                            // an RGB chain has no white
        Assert.Equal([2, 1, 3, 0, 255, 0, 0, 0, 0], bytes[..9]);

        strip.Brightness = 63;                                               // the colours set from now on
        strip.Set(2, 0, 0, 200);
        Assert.Equal([2, 1, 3, 0, 255, 0, 0, 0, 50], bytes[..9]);

        strip.Brightness = 999;
        Assert.Equal(255, strip.Brightness);
        strip.Brightness = -1;
        Assert.Equal(0, strip.Brightness);
        strip.Brightness = 255;
        strip.Fill(10, 20, 30);
        Assert.Equal([20, 10, 30, 20, 10, 30, 20, 10, 30], bytes[..9]);
        strip.Clear();
        Assert.Equal(new byte[9], bytes[..9]);
        Assert.Equal([0x5A, 0x5A], bytes[9..]);                              // past the last whole LED: untouched

        var rgbw = new byte[8];
        var lamp = new Ws2812Pin(3, rgbw, Ws2812Order.Rgbw, Ws2812Timing.Classic);
        lamp.Fill(1, 2, 3, 4);
        lamp.Set(1, 5, 6, 7);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 0], rgbw);

        var none = default(Ws2812Pin);
        none.Set(0, 1, 2, 3);
        none.Fill(1, 2, 3);
        none.Clear();
        none.Show();                                                         // no LED: nothing sent, no hardware
        Assert.Equal(0, none.Brightness);
    }

    [Fact]
    public void Show_reaches_ChipSharp_Hardware_which_throws_on_NET()
    {
        var strip = new Ws2812Pin(16, new byte[3]);
        Assert.Equal(1, strip.Count);
        Assert.Throws<PlatformNotSupportedException>(() => new Ws2812Pin(16, new byte[3]).Show());
    }

    [Fact]
    public void It_is_a_ref_struct_over_the_buffer_with_the_pin_the_order_the_timing_and_the_brightness()
    {
        var type = typeof(Ws2812Pin);
        Assert.True(type.IsValueType);
        Assert.True(type.IsByRefLike);
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.Equal(["Span`1", "Int32", "Ws2812Order", "Ws2812Timing", "Byte"], fields.Select(f => f.FieldType.Name));
    }

    // ---- The times: the timings', and what each chip makes of them ----------------------------------------------------

    /// <summary>A datasheet's table, in nanoseconds: each time's lowest and highest (Ws2812LogicTests' tables).</summary>
    internal sealed record Table(string Name, int T0HMin, int T0HMax, int T0LMin, int T0LMax, int T1HMin, int T1HMax,
        int T1LMin, int T1LMax)
    {
        /// <summary>How far inside the table the times are, the least of the eight margins; below 0 when one is outside.</summary>
        public double Margin(double zeroHigh, double zeroLow, double oneHigh, double oneLow) => new[]
        {
            zeroHigh - T0HMin, T0HMax - zeroHigh, zeroLow - T0LMin, T0LMax - zeroLow, oneHigh - T1HMin, T1HMax - oneHigh,
            oneLow - T1LMin, T1LMax - oneLow,
        }.Min();
    }

    // WS2812B-V5/W (Worldsemi), "Data Transfer Time"; SK6812 and SK6812RGBW (0.3, 0.9, 0.6, 0.6 µs, each ± 0.15 µs); the
    // earlier WS2812B (0.4, 0.85, 0.8, 0.45 µs, each ± 150 ns)
    internal static readonly Table V5 = new("WS2812B-V5", 220, 380, 580, 1000, 580, 1000, 580, 1000);
    internal static readonly Table Sk6812 = new("SK6812", 150, 450, 750, 1050, 450, 750, 450, 750);
    internal static readonly Table Earlier = new("WS2812B", 250, 550, 700, 1000, 650, 950, 300, 600);

    [Fact]
    public void The_timings_ask_for_the_middle_of_their_datasheets_times()
    {
        // V5: 300 / 950 and 625 / 625, 800 kHz, at least 45 ns inside the WS2812B-V5's table and the SK6812's both
        Assert.Equal((300, 625, 1250), Times(Ws2812Timing.V5));
        Assert.True(V5.Margin(300, 950, 625, 625) >= 45);
        Assert.True(Sk6812.Margin(300, 950, 625, 625) >= 45);
        Assert.True(Earlier.Margin(300, 950, 625, 625) < 0);                // the earlier WS2812B's 1 is longer

        // Classic: the earlier WS2812B's own 400 / 850 and 800 / 450, which no WS2812B-V5's 1 takes (its low 580 or more)
        Assert.Equal((400, 800, 1250), Times(Ws2812Timing.Classic));
        Assert.Equal(150, Earlier.Margin(400, 850, 800, 450));
        Assert.True(V5.Margin(400, 850, 800, 450) < 0);

        static (int, int, int) Times(Ws2812Timing timing) =>
            (Ws2812Pin.ZeroHigh(timing), Ws2812Pin.OneHigh(timing), Ws2812Pin.Period(timing));
    }

    /// <summary>
    /// The PIO's divider and parts for the times at a clock, as the runtimes' <c>nearest</c> works them out: every
    /// edge (the 0's high, the 1's, the bit's end) on the cycle before or after it, for each whole divider from the
    /// smallest whose parts may be 16 cycles or fewer to four times it and 16 more; the parts 1 to 16 cycles each; the
    /// least of the largest error of the four times (a 0's high and low, a 1's high and low), the smallest divider first.
    /// </summary>
    internal static (int Divider, int T1, int T2, int T3) Nearest(int zeroHigh, int oneHigh, int period, int megahertz)
    {
        long[] edge = [zeroHigh * (long)megahertz, oneHigh * (long)megahertz, period * (long)megahertz];
        var longest = Math.Max(edge[0], Math.Max(edge[1] - edge[0], edge[2] - edge[1]));
        var first = Math.Max(1, longest / 16_000);
        var last = Math.Min(65_535, first * 4 + 16);
        var least = long.MaxValue;
        (int, int, int, int) best = default;
        for (var divider = first; divider <= last; divider++)
        {
            var unit = divider * 1000;
            for (var choice = 0; choice < 8; choice++)
            {
                var n1 = edge[0] / unit + (choice & 1);
                var n2 = edge[1] / unit + ((choice >> 1) & 1);
                var n3 = edge[2] / unit + ((choice >> 2) & 1);
                if (n1 < 1 || n1 > 16 || n2 <= n1 || n2 - n1 > 16 || n3 <= n2 || n3 - n2 > 16)
                {
                    continue;
                }

                var error = new[]
                {
                    Math.Abs(n1 * unit - edge[0]), Math.Abs(n2 * unit - edge[1]),
                    Math.Abs((n3 - n1) * unit - (edge[2] - edge[0])), Math.Abs((n3 - n2) * unit - (edge[2] - edge[1])),
                }.Max();
                if (error < least)
                {
                    least = error;
                    best = ((int)divider, (int)n1, (int)(n2 - n1), (int)(n3 - n2));
                }
            }
        }

        return best;
    }

    /// <summary>A 0's high and low, a 1's high and low, in nanoseconds, of the parts at a clock.</summary>
    internal static (double ZeroHigh, double ZeroLow, double OneHigh, double OneLow) Made(
        (int Divider, int T1, int T2, int T3) parts, int megahertz)
    {
        double Ns(int cycles) => cycles * parts.Divider * 1000.0 / megahertz;
        return (Ns(parts.T1), Ns(parts.T2 + parts.T3), Ns(parts.T1 + parts.T2), Ns(parts.T3));
    }

    [Theory]
    [InlineData(125, Ws2812Timing.V5, 6, 6, 7, 13, 288, 960, 624, 624)]        // the RP2040
    [InlineData(150, Ws2812Timing.V5, 6, 8, 8, 16, 320, 960, 640, 640)]        // the RP2350
    [InlineData(125, Ws2812Timing.Classic, 5, 10, 10, 11, 400, 840, 800, 440)]
    [InlineData(150, Ws2812Timing.Classic, 6, 10, 10, 11, 400, 840, 800, 440)]
    public void Each_chip_makes_the_timings_times_within_20_ns_every_one_inside_the_tables(int megahertz,
        Ws2812Timing timing, int divider, int t1, int t2, int t3, int zeroHigh, int zeroLow, int oneHigh, int oneLow)
    {
        var parts = Nearest(Ws2812Pin.ZeroHigh(timing), Ws2812Pin.OneHigh(timing), Ws2812Pin.Period(timing), megahertz);
        Assert.Equal((divider, t1, t2, t3), parts);

        var made = Made(parts, megahertz);
        Assert.Equal((zeroHigh, zeroLow, oneHigh, oneLow), ((int)made.ZeroHigh, (int)made.ZeroLow, (int)made.OneHigh,
            (int)made.OneLow));
        Assert.True(Math.Abs(made.ZeroHigh - Ws2812Pin.ZeroHigh(timing)) <= 20);
        Assert.True(Math.Abs(made.OneHigh - Ws2812Pin.OneHigh(timing)) <= 20);
        Assert.True(Math.Abs(made.ZeroHigh + made.ZeroLow - Ws2812Pin.Period(timing)) <= 30);

        // the tables each timing is for: at least 40 ns inside each
        Table[] tables = timing == Ws2812Timing.V5 ? [V5, Sk6812] : [Earlier];
        Assert.All(tables, table => Assert.True(table.Margin(made.ZeroHigh, made.ZeroLow, made.OneHigh, made.OneLow) >= 40,
            $"{table.Name}: {made}"));
    }

    [Fact]
    public void The_search_finds_pico_sdks_own_parts_for_its_times_and_none_for_times_a_PIO_cannot_make()
    {
        // ws2812.pio's T1, T2, T3 of 3, 3 and 4 at 800 kHz: 375, 750 and 1250 ns, a divider of 18.75 at 150 MHz, which
        // the whole dividers come near (19: 380, 760, 1267 ns)
        Assert.Equal((19, 3, 3, 4), Nearest(375, 750, 1250, 150));

        // a 0's and a 1's high within one cycle of clk_sys of each other: no part between them, so none
        Assert.Equal(default, Nearest(1, 2, 3, 125));
    }

    [GeneratedRegex(@"^#define (?<name>[A-Z_0-9]+(\([a-z]+\))?) (?<value>.+?)\r?$", RegexOptions.Multiline)]
    private static partial Regex Define();

    [Theory]
    [InlineData("ChipSharp.Runtime.Rp2040", "rp2040_bitstream.c")]
    [InlineData("ChipSharp.Runtime.Rp2350", "rp2350_bitstream.c")]
    public void The_runtimes_write_ws2812_pio_as_pioasm_assembles_it(string project, string file)
    {
        var defines = Define().Matches(File.ReadAllText(Path.Combine(Repository.Root, "src", project, file)))
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value);

        // pico-sdk's pio_instructions.h: OUT 0x6000, destination X (1 << 5), 1 bit; JMP 0x0000, !X (1 << 5); NOP is
        // MOV Y, Y; SET 0xe000, PINS 0 or PINDIRS (4 << 5); one side-set bit, bit 12 (13 - 1), the delay in bits 11-8
        Assert.Equal("0x6021u", defines["OUT_X_1"]);
        Assert.Equal("(0x0020u | (unsigned int)(address))", defines["JMP_NOT_X(address)"]);
        Assert.Equal("(0x0000u | (unsigned int)(address))", defines["JMP(address)"]);
        Assert.Equal("0xa042u", defines["NOP"]);
        Assert.Equal("0xe000u", defines["SET_PINS_0"]);
        Assert.Equal("0xe081u", defines["SET_PINDIRS_1"]);
        Assert.Equal("((unsigned int)(value) << 12)", defines["SIDE(value)"]);
        Assert.Equal("(((unsigned int)(cycles) - 1u) << 8)", defines["DELAY(cycles)"]);

        // ws2812.pio at offset 0 as the runtimes write it, with pico-examples' T1, T2, T3: 3, 3, 4 today, and the 2, 5,
        // 3 of its earlier ws2812.pio.h, whose words pioasm made 0x6221, 0x1123, 0x1400, 0xa442
        Assert.Equal([0x6321, 0x1223, 0x1200, 0xa242], Program(3, 3, 4));
        Assert.Equal([0x6221, 0x1123, 0x1400, 0xa442], Program(2, 5, 3));

        static int[] Program(int t1, int t2, int t3) =>
        [
            0x6021 | (0 << 12) | ((t3 - 1) << 8),             // out x, 1     side 0 [T3 - 1]
            0x0020 | 3 | (1 << 12) | ((t1 - 1) << 8),         // jmp !x, 3    side 1 [T1 - 1]
            0x0000 | 0 | (1 << 12) | ((t2 - 1) << 8),         // jmp 0        side 1 [T2 - 1]
            0xa042 | (0 << 12) | ((t2 - 1) << 8),             // nop          side 0 [T2 - 1]
        ];
    }
}
