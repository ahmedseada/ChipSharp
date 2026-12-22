using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack B's SPI parts (wave 3) on .NET: their public static methods, which never reach ChipSharp.Hardware, against the
/// datasheets' bits and worked examples (the MAX6675's and MAX31855's words, tables 4 and 5 of the MAX31855's, the
/// XPT2046's control bytes, pressure and touch resistance, the touch calibration's map and its taps, the PCD8544's set-up,
/// the SSD1680's set-up, its pixels in four rotations and its first band, the GC9A01's set-up table and MADCTL); their
/// shape (structs of the sizes their pages give; one made with <c>default</c> does nothing and says no). Runs on the
/// simulated Pico are <see cref="PackBPartsProgramTests"/>.
/// </summary>
public sealed class PackBPartsLogicTests
{
    // ---- MAX6675 (19-2235, figure 2: bit 15 always 0, 14 to 3 the temperature, 2 open, 1 always 0, 0 not driven)

    [Theory]
    [InlineData(0x03, 0x39, true, 103, false)]     // 0x0339: 103 quarters, 25.75 C
    [InlineData(0x03, 0x38, true, 103, false)]     // bit 0 does not matter
    [InlineData(0x7F, 0xF8, true, 4095, false)]    // 1023.75 C, the most
    [InlineData(0x00, 0x00, true, 0, false)]       // 0 C (a line held low reads the same)
    [InlineData(0x7F, 0xFD, false, 0, true)]       // 0x7FFD: open
    [InlineData(0x00, 0x04, false, 0, true)]
    [InlineData(0xFF, 0xFF, false, 0, false)]      // bit 15 set: no chip (a line held high)
    [InlineData(0x83, 0x38, false, 0, false)]      // bit 15 alone
    [InlineData(0x03, 0x3A, false, 0, false)]      // bit 1 alone
    public void Max6675_takes_its_two_bytes_apart(byte high, byte low, bool good, int quarters, bool open)
    {
        Assert.Equal(good, Max6675.Decode([high, low], out var q, out var o));
        Assert.Equal((quarters, open), (q, o));
    }

    // ---- MAX31855 (19-5793, tables 2 to 5)

    /// <summary>Its 32 bits: the thermocouple in 14 signed bits of quarters, the chip in 12 of sixteenths, the faults.</summary>
    private static byte[] Max31855Word(int quarters, int sixteenths, int faults = 0, bool faultBit = false, int extra = 0)
    {
        var word = (quarters & 0x3FFF) << 18 | (faultBit ? 1 << 16 : 0) | (sixteenths & 0xFFF) << 4 | faults | extra;
        return [(byte)(word >> 24), (byte)(word >> 16), (byte)(word >> 8), (byte)word];
    }

    [Theory]
    // table 4, the thermocouple's temperatures: +1600.00, +1000.00, +100.75, +25.00, -0.25, -1.00, -250.00 C
    [InlineData(0b0110_0100_0000_00, 6400)]
    [InlineData(0b0011_1110_1000_00, 4000)]
    [InlineData(0b0000_0110_0100_11, 403)]
    [InlineData(0b0000_0001_1001_00, 100)]
    [InlineData(0b1111_1111_1111_11, -1)]
    [InlineData(0b1111_1111_1111_00, -4)]
    [InlineData(0b1111_0000_0110_00, -1000)]
    public void Max31855_reads_the_thermocouples_temperatures_of_table_4(int bits, int quarters)
    {
        Assert.True(Max31855.Decode(Max31855Word(bits, 0x190), out var q, out var s, out var faults));
        Assert.Equal((quarters, 400, Max31855Faults.None), (q, s, faults));
    }

    [Theory]
    // table 5, the chip's own temperatures: +127.0000, +100.5625, +25.0000, -0.0625, -1.0000, -20.0000, -55.0000 C
    [InlineData(0b0111_1111_0000, 2032)]
    [InlineData(0b0110_0100_1001, 1609)]
    [InlineData(0b0001_1001_0000, 400)]
    [InlineData(0b1111_1111_1111, -1)]
    [InlineData(0b1111_1111_0000, -16)]
    [InlineData(0b1110_1100_0000, -320)]
    [InlineData(0b1100_1001_0000, -880)]
    public void Max31855_reads_the_chips_own_temperatures_of_table_5(int bits, int sixteenths)
    {
        Assert.True(Max31855.Decode(Max31855Word(100, bits), out var q, out var s, out _));
        Assert.Equal((100, sixteenths), (q, s));
    }

    [Theory]
    [InlineData(1, Max31855Faults.Open)]
    [InlineData(2, Max31855Faults.ShortToGround)]
    [InlineData(4, Max31855Faults.ShortToSupply)]
    [InlineData(6, Max31855Faults.ShortToGround | Max31855Faults.ShortToSupply)]
    public void Max31855_says_each_fault_with_the_chips_temperature(int bits, Max31855Faults faults)
    {
        Assert.True(Max31855.Decode(Max31855Word(0, 401, bits, faultBit: true), out _, out var s, out var f));
        Assert.Equal((401, faults), (s, f));
    }

    [Fact]
    public void Max31855_takes_no_word_that_no_chip_sent()
    {
        Assert.False(Max31855.Decode([0, 0, 0, 0], out var q, out var s, out var f));            // nothing on the bus
        Assert.Equal((0, 0, Max31855Faults.None), (q, s, f));
        Assert.False(Max31855.Decode(Max31855Word(100, 400, extra: 1 << 17), out _, out _, out f));   // bit 17 is always 0
        Assert.Equal(Max31855Faults.None, f);
        Assert.False(Max31855.Decode(Max31855Word(100, 400, extra: 1 << 3), out _, out _, out _));    // and bit 3
        Assert.False(Max31855.Decode(Max31855Word(100, 400, faultBit: true), out _, out _, out _));   // a fault, but none of the three
        Assert.False(Max31855.Decode(Max31855Word(100, 400, 1), out _, out _, out _));                // one of the three, no fault bit
        Assert.False(Max31855.Decode([0xFF, 0xFF, 0xFF, 0xFF], out _, out _, out _));                 // a line held high
        Assert.Equal([0xFF, 0xFC, 0x19, 0x10], Max31855Word(-1, 401));   // the simulator's "read fffc1910" is -0.25 C, the chip 25.0625 C
    }

    // ---- XPT2046 (the control byte: start, A2 to A0, 12 bits, differential, PD1 PD0)

    [Fact]
    public void Xpt2046_asks_for_each_measurement_with_its_control_byte_and_decodes_12_bits()
    {
        Assert.Equal([0x90, 0xB0, 0xC0, 0xD0], new[] { TouchMeasurement.Y, TouchMeasurement.Z1, TouchMeasurement.Z2, TouchMeasurement.X }
            .Select(what => Xpt2046.Command(what, stayOn: false)));
        Assert.Equal([0x91, 0xB1, 0xC1, 0xD1], new[] { TouchMeasurement.Y, TouchMeasurement.Z1, TouchMeasurement.Z2, TouchMeasurement.X }
            .Select(what => Xpt2046.Command(what, stayOn: true)));

        Assert.Equal(4095, Xpt2046.Decode(0x7F, 0xF8));
        Assert.Equal(2049, Xpt2046.Decode(0x40, 0x08));
        Assert.Equal(0, Xpt2046.Decode(0x80, 0x07));      // the busy bit before them and the three after them are no part of it
        Assert.Equal(4095, Xpt2046.Decode(0xFF, 0xFF));

        Assert.Equal([2, 2, 2, 5, 7], new[] { (1, 2, 3), (3, 1, 2), (2, 3, 1), (5, 5, 1), (9, 7, 7) }
            .Select(three => Xpt2046.Middle(three.Item1, three.Item2, three.Item3)));
    }

    [Theory]
    [InlineData(2048, 1000, 3000, 2047)]      // X x (Z2 - Z1) / Z1 = 4096: half the most
    [InlineData(0, 1000, 3000, 4095)]
    [InlineData(4095, 500, 3500, 585)]
    [InlineData(2048, 16, 4079, 32)]          // Z1 + 4095 - Z2 = 32: still a press
    [InlineData(2048, 0, 3000, 0)]            // Z1 0
    [InlineData(2048, 3000, 3000, 0)]         // Z1 not below Z2
    [InlineData(2048, 3500, 3000, 0)]
    [InlineData(2048, 15, 4079, 0)]           // within 32 of no press
    [InlineData(2048, 10, 4080, 0)]
    public void A_touchs_pressure_is_none_when_nothing_presses(int x, int z1, int z2, int pressure)
    {
        Assert.Equal(pressure, TouchPoint.Press(x, z1, z2));
        Assert.Equal(pressure, new TouchPoint(x, 100, z1, z2).Pressure);
    }

    [Theory]
    [InlineData(400, 2048, 1000, 3000, 400)]       // the datasheet's: plate x X / 4096 x (Z2 / Z1 - 1)
    [InlineData(400, 4095, 1000, 2000, 399)]
    [InlineData(300, 1024, 500, 3500, 450)]
    [InlineData(400, 2048, 1000, 1000, 0)]
    [InlineData(400, 2048, 0, 3000, -1)]           // no Z1: none
    [InlineData(400, 2048, 3001, 3000, -1)]        // Z2 below Z1: none
    public void A_touchs_resistance_is_the_datasheets(int plate, int x, int z1, int z2, int ohms)
    {
        Assert.Equal(ohms, new TouchPoint(x, 0, z1, z2).Ohms(plate));
    }

    [Theory]
    [InlineData(200, 200, 3800, 320, 0)]
    [InlineData(3800, 200, 3800, 320, 319)]
    [InlineData(2000, 200, 3800, 320, 160)]
    [InlineData(4000, 200, 3800, 320, 319)]       // beyond the far end: clamped
    [InlineData(100, 200, 3800, 320, 0)]          // before the near one
    [InlineData(3800, 3800, 200, 320, 0)]         // a reversed axis
    [InlineData(200, 3800, 200, 320, 319)]
    [InlineData(2000, 3800, 200, 320, 160)]
    [InlineData(100, 3800, 200, 320, 319)]
    [InlineData(4000, 3800, 200, 320, 0)]
    [InlineData(2000, 500, 500, 320, 0)]          // equal ends: no span to map
    [InlineData(500, 500, 500, 320, 0)]
    public void The_calibration_maps_a_raw_value_to_a_pixel_on_either_axis(int raw, int first, int last, int size, int pixel)
    {
        Assert.Equal(pixel, TouchCalibration.Map(raw, first, last, size));
    }

    [Fact]
    public void The_calibration_from_three_taps_finds_the_edges_beyond_them_and_swapped_axes()
    {
        // the touch paint example's taps (its "map: left 285, right 3715, top 3932, bottom 78, swapped False"), 20 pixels in
        var map = TouchCalibration.FromTaps(new TouchPoint(500, 3600, 400, 3000), new TouchPoint(3500, 3610, 400, 3000),
            new TouchPoint(3490, 400, 400, 3000), 320, 240, 20);
        Assert.Equal((285, 3715, 3932, 78, false), (map.Left, map.Right, map.Top, map.Bottom, map.Swapped));
        // each tap some 20 pixels in from its corner
        Assert.Equal((20, 21), (map.X(new TouchPoint(500, 3600, 0, 0)), map.Y(new TouchPoint(500, 3600, 0, 0))));
        Assert.Equal((299, 20), (map.X(new TouchPoint(3500, 3610, 0, 0)), map.Y(new TouchPoint(3500, 3610, 0, 0))));
        Assert.Equal((298, 219), (map.X(new TouchPoint(3490, 400, 0, 0)), map.Y(new TouchPoint(3490, 400, 0, 0))));

        // a panel turned a quarter: its X runs down the screen
        var turned = TouchCalibration.FromTaps(new TouchPoint(600, 500, 400, 3000), new TouchPoint(610, 3500, 400, 3000),
            new TouchPoint(3400, 3490, 400, 3000), 320, 240, 20);
        Assert.Equal((285, 3715, 330, 3680, true), (turned.Left, turned.Right, turned.Top, turned.Bottom, turned.Swapped));
        Assert.Equal((299, 20), (turned.X(new TouchPoint(610, 3500, 0, 0)), turned.Y(new TouchPoint(610, 3500, 0, 0))));

        // no margin: the taps are the edges
        var edges = TouchCalibration.FromTaps(new TouchPoint(200, 300, 1, 2), new TouchPoint(3800, 300, 1, 2),
            new TouchPoint(3800, 3700, 1, 2), 320, 240, 0);
        Assert.Equal((200, 3800, 300, 3700), (edges.Left, edges.Right, edges.Top, edges.Bottom));
    }

    // ---- PCD8544 (table 1: function set, then the extended commands)

    [Fact]
    public void Pcd8544s_set_up_is_extended_commands_its_contrast_its_bias_and_blank()
    {
        Span<byte> commands = stackalloc byte[Pcd8544.InitLength];
        Assert.Equal(6, Pcd8544.Init(56, commands));
        Assert.Equal([0x21, 0xB8, 0x04, 0x13, 0x20, 0x08], commands.ToArray());
        Pcd8544.Init(200, commands);
        Assert.Equal(0xFF, commands[1]);     // clamped to 127
        Pcd8544.Init(-5, commands);
        Assert.Equal(0x80, commands[1]);
        Assert.Equal(0, Pcd8544.Init(56, stackalloc byte[5]));

        Assert.Equal(2, Pcd8544.Address(10, 3, commands));
        Assert.Equal([0x43, 0x8A], commands[..2].ToArray());
        Pcd8544.Address(83, 5, commands);
        Assert.Equal([0x45, 0xD3], commands[..2].ToArray());
        Assert.Equal((84, 48, 14, 6, 504), (Pcd8544.Width, Pcd8544.Height, Pcd8544.Columns, Pcd8544.Rows, Pcd8544.FrameLength));
    }

    // ---- SSD1680 (table 7-1)

    [Fact]
    public void Ssd1680s_set_up_is_18_bytes_with_the_panels_last_gate()
    {
        Span<byte> commands = stackalloc byte[Ssd1680.InitLength];
        Assert.Equal(18, Ssd1680.Init(Ssd1680Panel.Size122x250, commands));
        Assert.Equal([0x01, 3, 249, 0, 0, 0x11, 1, 0x03, 0x21, 2, 0x40, 0x80, 0x3C, 1, 0x05, 0x18, 1, 0x80], commands.ToArray());
        Assert.Equal(18, Ssd1680.Init(Ssd1680Panel.Size128x296, commands));
        Assert.Equal([0x01, 3, 0x27, 0x01, 0], commands[..5].ToArray());    // gate 295
        Assert.Equal(0, Ssd1680.Init(Ssd1680Panel.Size122x250, stackalloc byte[17]));
    }

    [Theory]
    [InlineData(Ssd1680Panel.Size122x250, 0, 0, 0, 0, 0)]
    [InlineData(Ssd1680Panel.Size122x250, 1, 0, 0, 0, 121)]
    [InlineData(Ssd1680Panel.Size122x250, 2, 0, 0, 121, 249)]
    [InlineData(Ssd1680Panel.Size122x250, 3, 0, 0, 249, 0)]
    [InlineData(Ssd1680Panel.Size122x250, 0, 10, 20, 10, 20)]
    [InlineData(Ssd1680Panel.Size122x250, 1, 10, 20, 20, 111)]
    [InlineData(Ssd1680Panel.Size122x250, 2, 10, 20, 111, 229)]
    [InlineData(Ssd1680Panel.Size122x250, 3, 10, 20, 229, 10)]
    [InlineData(Ssd1680Panel.Size128x296, 1, 127, 295, 295, 0)]
    [InlineData(Ssd1680Panel.Size128x296, 2, 127, 295, 0, 0)]
    [InlineData(Ssd1680Panel.Size128x296, 3, 0, 295, 0, 0)]
    public void Ssd1680_places_a_source_and_a_gate_on_the_picture_in_each_rotation(Ssd1680Panel panel, int rotation, int source,
        int gate, int x, int y)
    {
        Ssd1680.PixelOf(source, gate, panel, rotation, out var px, out var py);
        Assert.Equal((x, y), (px, py));
    }

    [Fact]
    public void Ssd1680s_first_band_is_6_rows_above_the_picture_only_for_122_sources_turned_once()
    {
        Assert.Equal([0, -6, 0, 0], Enumerable.Range(0, 4).Select(rotation => Ssd1680.FirstBandOf(Ssd1680Panel.Size122x250, rotation)));
        Assert.Equal([0, 0, 0, 0], Enumerable.Range(0, 4).Select(rotation => Ssd1680.FirstBandOf(Ssd1680Panel.Size128x296, rotation)));
    }

    // ---- GC9A01 (6.2.18 and Zephyr's table)

    [Fact]
    public void Gc9a01s_set_up_is_43_commands_with_both_notices_kept()
    {
        var commands = Commands(Gc9a01.InitTable);
        Assert.Equal(43, commands.Count);
        Assert.Equal((0xFE, 0), (commands[0].Command, commands[0].Values.Length));
        Assert.Equal(0x98, commands[^1].Command);
        Assert.Equal([0x3E, 0x07], commands[^1].Values);
        Assert.Equal([0x55], commands.Single(command => command.Command == 0x3A).Values);    // COLMOD: 16 bits a pixel
        Assert.DoesNotContain(commands, command => command.Command is 0x36 or 0x11 or 0x29);  // MADCTL, SLPOUT, DISPON: Open's own

        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Components", "Gc9a01Settings.cs"));
        Assert.Contains("Copyright (c) 2023 Mr Beam Lasers GmbH.", source, StringComparison.Ordinal);
        Assert.Contains("SPDX-License-Identifier: Apache-2.0", source, StringComparison.Ordinal);
        var notices = File.ReadAllText(Path.Combine(Repository.Root, "THIRD-PARTY-NOTICES.txt"));
        Assert.Contains("15. Zephyr's GC9A01 driver: the round TFT's settings", notices, StringComparison.Ordinal);
        Assert.Contains("src/ChipSharp.Components/Gc9a01Settings.cs", notices, StringComparison.Ordinal);
    }

    [Fact]
    public void Gc9a01s_MADCTL_turns_the_picture_with_the_colours_in_BGR()
    {
        Assert.Equal([0x08, 0x68, 0xC8, 0xA8, 0x08], Enumerable.Range(0, 5).Select(Gc9a01.MemoryAccessFor));
        Assert.Equal((240, 240), (Gc9a01.Width, Gc9a01.Height));
    }

    // ---- their shape

    [Fact]
    public void Each_part_is_a_struct_of_the_size_its_page_gives_and_one_made_with_default_does_nothing()
    {
        Assert.Equal(12, Unsafe.SizeOf<Max6675>());
        Assert.Equal(8, Unsafe.SizeOf<Max31855>());
        Assert.Equal(6, Unsafe.SizeOf<Xpt2046>());
        Assert.Equal(8, Unsafe.SizeOf<TouchPoint>());
        Assert.Equal(14, Unsafe.SizeOf<TouchCalibration>());
        Assert.Equal(5, Unsafe.SizeOf<Pcd8544>());
        Assert.Equal(7, Unsafe.SizeOf<Ssd1680>());
        Assert.Equal(14, Unsafe.SizeOf<Gc9a01>());

        // no pins: nothing reaches ChipSharp.Hardware (which would throw here), and each says no
        var oven = default(Max6675);
        Assert.False(oven.Read());
        Assert.Equal((0, false), (oven.CelsiusQuarters, oven.IsOpen));
        var kiln = default(Max31855);
        Assert.False(kiln.Read());
        Assert.Equal(Max31855Faults.None, kiln.Faults);
        var touch = default(Xpt2046);
        touch.Open();
        Assert.False(touch.IsTouched);
        Assert.False(touch.Read(out var point));
        Assert.Equal((0, 0), (point.X, point.Y));
        var lcd = default(Pcd8544);
        lcd.Open();
        lcd.Line(0, "nothing");
        lcd.Write(0, 1, 42);
        lcd.Show(new byte[Pcd8544.FrameLength]);
        var paper = default(Ssd1680);
        Assert.False(paper.Open());
        Assert.True(paper.IsBusy);           // no BUSY pin: no panel
        default(Gc9a01).Open();
    }

    [Fact]
    public void An_e_paper_band_has_whole_rows_of_bytes_from_the_first_band_on()
    {
        // what Write takes is checked before anything is sent: here, with no pins, nothing is
        var paper = default(Ssd1680);      // 122 x 250, not turned: 122 bytes a band of 8 rows
        Assert.Equal((122, 250, 0), (paper.Width, paper.Height, paper.FirstBand));
        Assert.True(paper.Write(0, new byte[122]));
        Assert.True(paper.Write(248, new byte[122 * 3]));     // past the bottom: cut
        Assert.True(paper.Write(8, new byte[122 * 3]));
        Assert.False(paper.Write(4, new byte[122]));          // not on a band
        Assert.False(paper.Write(-8, new byte[122]));
        Assert.False(paper.Write(250, new byte[122]));        // below the picture
        Assert.False(paper.Write(0, new byte[121]));          // short
        Assert.False(paper.Write(0, new byte[123]));
        Assert.False(paper.Write(0, default));
    }

    private static List<(int Command, byte[] Values)> Commands(ReadOnlySpan<byte> table)
    {
        var commands = new List<(int, byte[])>();
        for (var at = 0; at < table.Length; at += 2 + table[at + 1])
        {
            commands.Add((table[at], table.Slice(at + 2, table[at + 1]).ToArray()));
        }

        return commands;
    }
}
