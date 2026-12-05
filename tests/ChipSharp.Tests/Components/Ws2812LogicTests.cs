using System.Reflection;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' WS2812 on .NET, with nothing installed: the bytes the bus sends for each channel value (both
/// timings), the colour orders and the RGBW ones, the brightness scale, the buffer's size, and a chain's buffer after
/// Set, Fill and Clear. And the proof of the encoding: each chip's SPI clock for <see cref="Ws2812.Frequency"/>, as its
/// runtime works it out, and the pulses the bytes make at that clock, held against each datasheet's table (WS2812B-V5,
/// SK6812 and SK6812RGBW, the earlier WS2812B) and decoded back, for every value: which chips' buses can draw the bits,
/// and with which timing. Only Show reaches ChipSharp.Hardware, which throws here.
/// </summary>
public sealed class Ws2812LogicTests
{
    [Fact]
    public void A_channel_is_4_bytes_two_bits_each_1000_for_a_0_and_1100_or_1110_for_a_1()
    {
        Assert.Equal([0x88, 0x88, 0x88, 0x88], Encode(0, Ws2812Timing.V5));
        Assert.Equal([0xCC, 0xCC, 0xCC, 0xCC], Encode(255, Ws2812Timing.V5));
        Assert.Equal([0xEE, 0xEE, 0xEE, 0xEE], Encode(255, Ws2812Timing.Classic));
        Assert.Equal([0xC8, 0x88, 0x88, 0x88], Encode(0x80, Ws2812Timing.V5));        // the high bit first
        Assert.Equal([0x88, 0x88, 0x88, 0x8C], Encode(0x01, Ws2812Timing.V5));
        Assert.Equal([0xC8, 0xC8, 0x8C, 0x8C], Encode(0xA5, Ws2812Timing.V5));        // 10 10 01 01
        Assert.Equal([0xE8, 0xE8, 0x8E, 0x8E], Encode(0xA5, Ws2812Timing.Classic));
        Assert.Equal(Encode(255, Ws2812Timing.V5), Encode(300, Ws2812Timing.V5));     // clamped
        Assert.Equal(Encode(0, Ws2812Timing.V5), Encode(-5, Ws2812Timing.V5));

        // every value, both timings: each byte starts high and ends low, and decodes back
        foreach (var timing in new[] { Ws2812Timing.V5, Ws2812Timing.Classic })
        {
            for (var value = 0; value < 256; value++)
            {
                var bytes = Encode(value, timing);
                Assert.All(bytes, b => Assert.True((b & 0x80) != 0 && (b & 0x01) == 0, $"0x{b:X2}"));
                Assert.Equal(value, Decode(bytes)[0]);
            }
        }
    }

    [Fact]
    public void An_LED_sends_its_channels_in_the_order_asked_for_GRB_by_default_and_RGBW_with_white_last()
    {
        Assert.Equal([0x22, 0x11, 0x33], Channels(Ws2812Order.Grb));
        Assert.Equal([0x11, 0x22, 0x33], Channels(Ws2812Order.Rgb));
        Assert.Equal([0x33, 0x11, 0x22], Channels(Ws2812Order.Brg));
        Assert.Equal([0x33, 0x22, 0x11], Channels(Ws2812Order.Bgr));
        Assert.Equal([0x11, 0x33, 0x22], Channels(Ws2812Order.Rbg));
        Assert.Equal([0x22, 0x33, 0x11], Channels(Ws2812Order.Gbr));
        Assert.Equal([0x22, 0x11, 0x33, 0x44], Channels(Ws2812Order.Grbw));
        Assert.Equal([0x11, 0x22, 0x33, 0x44], Channels(Ws2812Order.Rgbw));     // the SK6812RGBW's, section 13
        Assert.Equal(Ws2812Order.Grb, default);

        static int[] Channels(Ws2812Order order)
        {
            var bytes = new byte[Ws2812.BufferSize(1, order)];
            Ws2812.Pixel(0x11, 0x22, 0x33, 0x44, order, Ws2812Timing.V5, 255, bytes);
            return Decode(bytes);
        }
    }

    [Fact]
    public void Brightness_scales_each_channel_by_its_value_plus_1_over_256()
    {
        Assert.Equal(255, Ws2812.Scale(255, 255));
        Assert.Equal(0, Ws2812.Scale(255, 0));
        Assert.Equal(127, Ws2812.Scale(255, 127));
        Assert.Equal(50, Ws2812.Scale(200, 63));
        Assert.Equal(255, Ws2812.Scale(1000, 1000));                            // both clamped
        Assert.Equal(0, Ws2812.Scale(-1, 255));
        for (var value = 0; value < 256; value++)
        {
            Assert.Equal(value, Ws2812.Scale(value, 255));
            Assert.Equal(value * 64 / 256, Ws2812.Scale(value, 63));
        }

        var bytes = new byte[12];
        Ws2812.Pixel(200, 100, 40, 0, Ws2812Order.Grb, Ws2812Timing.V5, 127, bytes);
        Assert.Equal([50, 100, 20], Decode(bytes));
    }

    [Fact]
    public void The_buffer_is_12_bytes_an_LED_16_for_RGBW()
    {
        Assert.Equal(4, Ws2812.BytesPerChannel);
        Assert.Equal(12, Ws2812.BytesPerLed);
        Assert.Equal(16, Ws2812.BytesPerRgbwLed);
        Assert.Equal(96, Ws2812.BufferSize(8));
        Assert.Equal(128, Ws2812.BufferSize(8, Ws2812Order.Rgbw));
        Assert.Equal(16, Ws2812.BufferSize(1, Ws2812Order.Grbw));
        Assert.Equal(0, Ws2812.BufferSize(0));
        Assert.Equal(0, Ws2812.BufferSize(-3));
        Assert.Equal(3, Ws2812.Channels(Ws2812Order.Bgr));
        Assert.Equal(4, Ws2812.Channels(Ws2812Order.Rgbw));

        Assert.Equal(3, new Ws2812(0, new byte[36]).Count);
        Assert.Equal(3, new Ws2812(0, new byte[47]).Count);                     // a part of an LED does not count
        Assert.Equal(2, new Ws2812(0, new byte[47], Ws2812Order.Rgbw).Count);
        Assert.Equal(0, new Ws2812(0, new byte[11]).Count);
        Assert.Equal(0, default(Ws2812).Count);
    }

    [Fact]
    public void A_chain_starts_off_and_Set_Fill_and_Clear_write_the_buffer_at_once()
    {
        var bytes = new byte[40];
        bytes.AsSpan(36).Fill(0x5A);
        var strip = new Ws2812(0, bytes);
        Assert.Equal(255, strip.Brightness);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0, 0], Decode(bytes.AsSpan(0, 36)));
        Assert.All(bytes.AsSpan(0, 36).ToArray(), b => Assert.Equal(0x88, b));

        strip.Set(1, 255, 0, 0);                                                 // red: green 0, red 255, blue 0
        Assert.Equal([0, 0, 0, 0, 255, 0, 0, 0, 0], Decode(bytes.AsSpan(0, 36)));
        strip.Set(3, 1, 2, 3);                                                   // outside the chain: nothing
        strip.Set(-1, 1, 2, 3);
        strip.Set(0, 1, 2, 3, 4);                                                // an RGB chain has no white
        Assert.Equal([2, 1, 3, 0, 255, 0, 0, 0, 0], Decode(bytes.AsSpan(0, 36)));

        strip.Brightness = 63;                                                   // the colours set from now on
        strip.Set(2, 0, 0, 200);
        Assert.Equal([2, 1, 3, 0, 255, 0, 0, 0, 50], Decode(bytes.AsSpan(0, 36)));

        strip.Brightness = 999;
        Assert.Equal(255, strip.Brightness);
        strip.Brightness = -1;
        Assert.Equal(0, strip.Brightness);
        strip.Brightness = 255;
        strip.Fill(10, 20, 30);
        Assert.Equal([20, 10, 30, 20, 10, 30, 20, 10, 30], Decode(bytes.AsSpan(0, 36)));
        strip.Clear();
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0, 0], Decode(bytes.AsSpan(0, 36)));
        Assert.All(bytes.AsSpan(36).ToArray(), b => Assert.Equal(0x5A, b));     // past the last whole LED: untouched

        var rgbw = new byte[32];
        var lamp = new Ws2812(1, rgbw, Ws2812Order.Rgbw, Ws2812Timing.Classic);
        lamp.Fill(1, 2, 3, 4);
        lamp.Set(1, 5, 6, 7);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 0], Decode(rgbw));
        Assert.Contains((byte)0xE8, rgbw);                                       // the 1110 of a 1

        var none = default(Ws2812);
        none.Set(0, 1, 2, 3);
        none.Fill(1, 2, 3);
        none.Clear();
        none.Show();                                                             // no LED: nothing sent, no hardware
        Assert.Equal(0, none.Brightness);
    }

    [Fact]
    public void Show_reaches_ChipSharp_Hardware_which_throws_on_NET()
    {
        var strip = new Ws2812(0, new byte[12]);
        Assert.Throws<PlatformNotSupportedException>(() => new Ws2812(0, new byte[12]).Show());
        Assert.Equal(1, strip.Count);
    }

    [Fact]
    public void It_is_a_ref_struct_over_the_buffer_with_4_bytes_of_its_own()
    {
        var type = typeof(Ws2812);
        Assert.True(type.IsValueType);
        Assert.True(type.IsByRefLike);
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.Equal(["Span`1", "Byte", "Ws2812Order", "Ws2812Timing", "Byte"], fields.Select(f => f.FieldType.Name));
        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(Ws2812Order)));
        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(Ws2812Timing)));
        Assert.Equal(3_400_000, Ws2812.Frequency);
        Assert.Equal(1, Ws2812.Mode);
        Assert.Equal(300, Ws2812.ResetMicroseconds);
    }

    // ---- The proof: each chip's clock, and the datasheets' tables -----------------------------------------------------

    /// <summary>A datasheet's table, in nanoseconds: each time's lowest and highest.</summary>
    private sealed record Table(string Name, int T0HMin, int T0HMax, int T0LMin, int T0LMax, int T1HMin, int T1HMax,
        int T1LMin, int T1LMax, int ResetMicroseconds);

    // WS2812B-V5/W (Worldsemi), "Data Transfer Time": T0H 220~380 ns, T1H 580 ns~1 µs, T0L and T1L 580 ns~1 µs, RES > 280 µs
    private static readonly Table V5 = new("WS2812B-V5", 220, 380, 580, 1000, 580, 1000, 580, 1000, 280);

    // SK6812 (LED Color SPC/SK6812 rev. 01) and SK6812RGBW (Opsco SPC/SK6812RGBW rev. 01, section 10): 0.3, 0.9, 0.6 and
    // 0.6 µs, each ± 0.15 µs; Trst 80 µs
    private static readonly Table Sk6812 = new("SK6812", 150, 450, 750, 1050, 450, 750, 450, 750, 80);

    // the earlier WS2812B (Worldsemi), "Data transfer time": T0H 0.4 µs, T1H 0.8 µs, T0L 0.85 µs, T1L 0.45 µs, each
    // ± 150 ns; RES above 50 µs
    private static readonly Table Earlier = new("WS2812B", 250, 550, 700, 1000, 650, 950, 300, 600, 50);

    /// <summary>
    /// Each chip's SPI clock for <see cref="Ws2812.Frequency"/>, as its runtime works it out (the nearest at or below):
    /// rp2040_spi.c's prescale and divisor, esp32_spi.c's and espressif_spi.c's pre × n of the APB or the crystal, the
    /// power-of-two dividers of the AVRs', the STM8S103's, the CH32V003's and the STM32F103's.
    /// </summary>
    public static TheoryData<string, int> Clocks() => new()
    {
        { "RP2040", Rp2040(Ws2812.Frequency) },
        { "ESP32", Espressif(40_000_000, 8192, Ws2812.Frequency) },     // the APB at 40 MHz (esp32_bus.h)
        { "ESP32-S3", Espressif(40_000_000, 16, Ws2812.Frequency) },    // the 40 MHz crystal
        { "ESP32-C6", Espressif(40_000_000, 16, Ws2812.Frequency) },
        { "ESP32-C5", Espressif(48_000_000, 16, Ws2812.Frequency) },    // the 48 MHz crystal
        { "CH32V003", PowerOfTwo(48_000_000, 1, Ws2812.Frequency) },    // 48 MHz / 2 to 256
        { "STM32F103", PowerOfTwo(72_000_000, 2, Ws2812.Frequency) },   // 72 MHz / 4 to 256
        { "ATmega328P", PowerOfTwo(16_000_000, 1, Ws2812.Frequency) },  // 16 MHz / 2 to 128 (the ATmega32U4 too)
        { "STM8S103", PowerOfTwo(16_000_000, 1, Ws2812.Frequency) },
    };

    [Fact]
    public void Each_chip_takes_the_frequency_to_the_clock_its_runtime_makes()
    {
        var clocks = Clocks().ToDictionary(row => (string)row[0], row => (int)row[1]);
        Assert.Equal(3_289_473, clocks["RP2040"]);                               // 125 MHz / (2 × 19)
        Assert.Equal(3_333_333, clocks["ESP32"]);                                // 40 MHz / 12
        Assert.Equal(3_333_333, clocks["ESP32-S3"]);
        Assert.Equal(3_200_000, clocks["ESP32-C5"]);                             // 48 MHz / 15
        Assert.Equal(3_000_000, clocks["CH32V003"]);                             // 48 MHz / 16
        Assert.Equal(2_250_000, clocks["STM32F103"]);                            // 72 MHz / 32
        Assert.Equal(2_000_000, clocks["ATmega328P"]);                           // 16 MHz / 8
    }

    [Theory]
    [MemberData(nameof(Clocks))]
    public void At_each_chips_clock_the_bits_meet_these_datasheets_and_no_others(string chip, int clock)
    {
        var met = new List<string>();
        foreach (var (table, timing) in new[] { (V5, Ws2812Timing.V5), (Sk6812, Ws2812Timing.V5), (Earlier, Ws2812Timing.Classic),
            (Earlier, Ws2812Timing.V5), (V5, Ws2812Timing.Classic), (Sk6812, Ws2812Timing.Classic) })
        {
            if (Meets(table, timing, clock))
            {
                met.Add($"{table.Name} {timing}");
            }
        }

        string[] expected = chip switch
        {
            // 304, 300 and 312.5 ns a bit of the bus: every datasheet, each with its timing
            "RP2040" or "ESP32" or "ESP32-S3" or "ESP32-C6" or "ESP32-C5" => ["WS2812B-V5 V5", "SK6812 V5", "WS2812B Classic"],
            // 333 ns: a 0's low 1 µs, the V5's limit; a Classic 1's high 1 µs, past the earlier WS2812B's 950 ns
            "CH32V003" => ["WS2812B-V5 V5", "SK6812 V5"],
            // 444 and 500 ns: a 0's high is too long for every datasheet
            _ => [],
        };
        Assert.Equal(expected, met);
    }

    [Fact]
    public void Every_datasheets_reset_is_shorter_than_the_wait_after_the_bits()
    {
        Assert.All(new[] { V5, Sk6812, Earlier }, table => Assert.True(table.ResetMicroseconds < Ws2812.ResetMicroseconds));
    }

    /// <summary>
    /// Whether every channel value's bytes, sent at <paramref name="clock"/>, make pulses within the table's times and
    /// decode back to the value: each high and the low after it, measured in bits of the bus (1 / clock), is a 0 or a 1
    /// by the table; the last low of the channel runs on into the next byte's start or the reset, so only its least is
    /// held. Worked out in whole numbers: n bits last n × 10^9 / clock ns.
    /// </summary>
    private static bool Meets(Table table, Ws2812Timing timing, int clock)
    {
        for (var value = 0; value < 256; value++)
        {
            var bits = Bits(Encode(value, timing));
            var decoded = 0;
            var at = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                var high = Run(bits, ref at, true);
                var low = Run(bits, ref at, false);
                var last = bit == 7;
                bool Within(int count, int min, int max, bool open) =>
                    (long)count * 1_000_000_000 >= (long)min * clock && (open || (long)count * 1_000_000_000 <= (long)max * clock);
                if (Within(high, table.T0HMin, table.T0HMax, false) && Within(low, table.T0LMin, table.T0LMax, last))
                {
                    decoded <<= 1;
                }
                else if (Within(high, table.T1HMin, table.T1HMax, false) && Within(low, table.T1LMin, table.T1LMax, last))
                {
                    decoded = (decoded << 1) | 1;
                }
                else
                {
                    return false;
                }
            }

            if (decoded != value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The bits of <paramref name="bytes"/> as the bus sends them, the highest of each byte first.</summary>
    private static bool[] Bits(byte[] bytes) =>
        [.. bytes.SelectMany(b => Enumerable.Range(0, 8).Select(i => ((b >> (7 - i)) & 1) != 0))];

    /// <summary>The length of the run of <paramref name="level"/> from <paramref name="at"/>, which moves past it.</summary>
    private static int Run(bool[] bits, ref int at, bool level)
    {
        var start = at;
        while (at < bits.Length && bits[at] == level)
        {
            at++;
        }

        return at - start;
    }

    /// <summary>rp2040_spi.c's prescale and divisor of clk_peri (125 MHz): the clock they make.</summary>
    private static int Rp2040(int wanted)
    {
        const uint peri = 125_000_000;
        var prescale = peri / 256 / (uint)wanted + 1;
        prescale += prescale & 1;
        var divisor = Math.Min(peri / (prescale * ((uint)wanted + 1)) + 1, 256u);
        return (int)(peri / (prescale * divisor));
    }

    /// <summary>esp32_spi.c's and espressif_spi.c's find_clock: the source over pre (1 to the most) × n (2 to 64), the highest at or below.</summary>
    private static int Espressif(int source, int most, int wanted)
    {
        var best = 0;
        for (var n = 2; n <= 64; n++)
        {
            var pre = Math.Max(1, (source + n * wanted - 1) / (n * wanted));
            if (pre <= most && source / (pre * n) <= wanted)
            {
                best = Math.Max(best, source / (pre * n));
            }
        }

        return best;
    }

    /// <summary>The source over 2 to the (shift + 1), the first at or below: from source / 2^(first + 1) down to / 256.</summary>
    private static int PowerOfTwo(int source, int first, int wanted)
    {
        var shift = first;
        while (shift < 8 && (source >> shift) > wanted)
        {
            shift++;
        }

        return source >> shift;
    }

    private static byte[] Encode(int value, Ws2812Timing timing)
    {
        var bytes = new byte[Ws2812.BytesPerChannel];
        Ws2812.Encode(value, timing, bytes);
        return bytes;
    }

    /// <summary>The channel values in the bus's bytes: each nibble 1000 a 0, 1100 or 1110 a 1 (any other fails the test).</summary>
    internal static int[] Decode(ReadOnlySpan<byte> bytes)
    {
        var values = new int[bytes.Length / Ws2812.BytesPerChannel];
        for (var i = 0; i < bytes.Length; i++)
        {
            foreach (var nibble in new[] { bytes[i] >> 4, bytes[i] & 0x0F })
            {
                Assert.True(nibble is 0b1000 or 0b1100 or 0b1110, $"byte {i}: 0x{bytes[i]:X2}");
                values[i / Ws2812.BytesPerChannel] = (values[i / Ws2812.BytesPerChannel] << 1) | (nibble == 0b1000 ? 0 : 1);
            }
        }

        return values;
    }
}
