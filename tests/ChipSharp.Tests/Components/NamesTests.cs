using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The no-hex wave's names on .NET (2026-12-22: docs/hardware/names.md): ChipSharp.Hardware's Bits, which names the
/// shifts and masks of a register's bits, and ChipSharp.Components' colours (Color, the CSS colours by name; Rgb, with
/// Scale, Blend, ToRgb565 and ToHsv; Hsv in whole numbers), which the parts that take a colour (Ws2812, Ws2812Pin, Tft)
/// take as they take their red, green and blue. The same values on the chips and the PC: NamesProgramTests,
/// UnoNamesSimulatorTests.
/// </summary>
public sealed class NamesTests
{
    [Fact]
    public void Bits_reads_and_writes_bits_fields_and_bytes_by_name()
    {
        Assert.True(Bits.IsSet(128, 7));
        Assert.False(Bits.IsSet(128, 6));
        Assert.Equal(4, Bits.With(0, 2, true));
        Assert.Equal(254, Bits.With(255, 0, false));
        Assert.Equal((255, 0, -1), (Bits.Mask(8), Bits.Mask(0), Bits.Mask(32)));
        Assert.Equal(3, Bits.Field(96, 5, 2));
        Assert.Equal(96, Bits.WithField(0, 5, 2, 3));
        Assert.Equal((220, 5), (Bits.LowByte(1500), Bits.HighByte(1500)));
        Assert.Equal(192, Bits.ByteAt(3232235818u, 3));      // 192.168.1.42's first byte
        Assert.Equal(42, Bits.ByteAt(3232235818u, 0));
        Assert.Equal(1500, Bits.Word(5, 220));
    }

    [Fact]
    public void Rgb_and_Hsv_convert_as_the_names_say_and_clamp_what_is_out_of_range()
    {
        Assert.Equal((255, 165, 0), Channels(Color.Orange));
        Assert.Equal((0, 170, 255), Channels(new Hsv(200)));
        Assert.Equal((255, 0, 255), Channels(new Hsv(300)));
        Assert.Equal(300, new Hsv(-60).Hue);
        Assert.Equal(0, new Hsv(360).Hue);

        var red = new Rgb(255, 0, 0);
        var hsv = red.ToHsv();
        Assert.Equal((0, 255, 255), (hsv.Hue, (int)hsv.Saturation, (int)hsv.Value));
        Assert.Equal(16, ((Rgb)Color.Coral).ToHsv().Hue);
        Assert.Equal(63488, red.ToRgb565());
        Assert.Equal(Tft.Rgb565(255, 0, 0), red.ToRgb565());
        Assert.Equal(Tft.Red, red.ToRgb565());

        var clamped = new Rgb(300, -5, 128);
        Assert.Equal((255, 0, 128), Channels(clamped));
        Assert.Equal(127, clamped.Scale(127).Red);
        Assert.Equal((Rgb)Color.White, ((Rgb)Color.Black).Blend(Color.White, 255));
        Assert.Equal((Rgb)Color.Black, ((Rgb)Color.Black).Blend(Color.White, 0));
    }

    [Fact]
    public void Every_Color_is_its_CSS_value_in_red_green_and_blue()
    {
        foreach (var color in Enum.GetValues<Color>())
        {
            Rgb rgb = color;
            Assert.True((uint)color == (uint)(rgb.Red << 16 | rgb.Green << 8 | rgb.Blue), $"{color}");
        }

        Assert.Equal("Orange", Color.Orange.ToString());
    }

    [Fact]
    public void A_strip_given_a_colour_by_name_holds_the_bytes_it_holds_given_its_red_green_and_blue()
    {
        Span<byte> named = stackalloc byte[3 * 4 * 8];
        Span<byte> numbers = stackalloc byte[3 * 4 * 8];
        var byName = new Ws2812(0, named);
        var byNumbers = new Ws2812(0, numbers);
        byName.Set(1, Color.Red);
        byNumbers.Set(1, 255, 0, 0);
        byName.Set(2, new Hsv(200));
        byNumbers.Set(2, 0, 170, 255);
        Assert.True(named.SequenceEqual(numbers));
        byName.Fill(Color.Teal);
        byNumbers.Fill(0, 128, 128);
        Assert.True(named.SequenceEqual(numbers));

        Span<byte> pinNamed = stackalloc byte[3 * 4];
        Span<byte> pinNumbers = stackalloc byte[3 * 4];
        var onPin = new Ws2812Pin(38, pinNamed);
        var onPinNumbers = new Ws2812Pin(38, pinNumbers);
        onPin.Set(0, Color.Red);
        onPinNumbers.Set(0, 255, 0, 0);
        Assert.True(pinNamed.SequenceEqual(pinNumbers));
        onPin.Fill(Color.Orange);
        onPinNumbers.Fill(255, 165, 0);
        Assert.True(pinNamed.SequenceEqual(pinNumbers));
        Assert.Equal([0xA5, 0xFF, 0x00], pinNamed[..3].ToArray());        // green, red, blue: the strip's order
    }

    [Fact]
    public void The_named_flags_are_the_numbers_their_parts_took()
    {
        Assert.Equal(6, (int)(Segments.B | Segments.C));                    // a 1 on a seven-segment display
        Assert.Equal(64, (int)Segments.G);
        Assert.Equal(9, (int)(I2cMuxChannels.Channel0 | I2cMuxChannels.Channel3));
        Assert.Equal(7, (int)(AddressPins.A0 | AddressPins.A1 | AddressPins.A2));
    }

    private static (int Red, int Green, int Blue) Channels(Rgb rgb) => (rgb.Red, rgb.Green, rgb.Blue);
}
