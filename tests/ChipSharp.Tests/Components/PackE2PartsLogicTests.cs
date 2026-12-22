using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack E2's parts (wave 3) on .NET: the ST7796's and ILI9488's MADCTL in four rotations and with their options, their
/// set-up tables with their notices kept, RGB565 to the ILI9488's colours and back, its rows of text; and the SX1262's core
/// over a device of the tests' own (<see cref="FakeChip"/>): the sync word's registers, the image calibration of each band,
/// the amplifier's settings, the time on air, the TCXO, nothing before Open, and a radio that is always busy, reads its sync
/// word back wrong or has no clock. And their sizes. (Runs on the simulated Pico and Uno are
/// <see cref="PackE2PartsProgramTests"/>.)
/// </summary>
public sealed class PackE2PartsLogicTests
{
    [Fact]
    public void The_large_TFTs_MADCTL_turns_the_picture_and_their_options_flip_a_bit_each()
    {
        foreach (var access in new Func<int, TftOptions, byte>[] { St7796.MemoryAccessFor, Ili9488.MemoryAccessFor })
        {
            Assert.Equal([0x48, 0x28, 0x88, 0xE8, 0x48], Enumerable.Range(0, 5).Select(rotation => access(rotation, TftOptions.None)));
            Assert.Equal([0x08, 0x68, 0xC8, 0xA8], Enumerable.Range(0, 4).Select(rotation => access(rotation, TftOptions.Mirrored)));
            Assert.Equal([0x40, 0x20, 0x80, 0xE0], Enumerable.Range(0, 4).Select(rotation => access(rotation, TftOptions.RedFirst)));
            Assert.Equal([0x00, 0x60, 0xC0, 0xA0],
                Enumerable.Range(0, 4).Select(rotation => access(rotation, TftOptions.Mirrored | TftOptions.RedFirst)));
            Assert.Equal(access(1, TftOptions.None), access(1, TftOptions.Inverted));    // inverting is a command of its own
        }
    }

    [Fact]
    public void The_large_TFTs_set_up_tables_are_10_and_12_commands_with_their_notices_kept()
    {
        var st7796 = Commands(St7796.InitTable);
        Assert.Equal(10, st7796.Count);
        Assert.Equal([0xF0, 0xF0, 0xC5, 0x3A, 0xB0, 0xB4, 0xB6, 0xB7, 0xF0, 0xF0], st7796.Select(command => command.Command));
        Assert.Equal([0x55], st7796[3].Values);                                     // 16 bits a pixel
        var ili9488 = Commands(Ili9488.InitTable);
        Assert.Equal(12, ili9488.Count);
        Assert.Equal([0xE0, 0xE1, 0xC0, 0xC1, 0xC5, 0x3A, 0xB0, 0xB1, 0xB4, 0xB6, 0xB7, 0xF7], ili9488.Select(command => command.Command));
        Assert.Equal([0x66], ili9488[5].Values);                                    // 18 bits a pixel: what it takes over SPI
        Assert.Equal(15, ili9488[0].Values.Length);
        foreach (var commands in new[] { st7796, ili9488 })
        {
            Assert.DoesNotContain(commands, command => command.Command is 0x01 or 0x11 or 0x29 or 0x36);   // LargeTft.Open's own
        }

        var notices = File.ReadAllText(Path.Combine(Repository.Root, "THIRD-PARTY-NOTICES.txt"));
        var st = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Components", "St7796Settings.cs"));
        Assert.Contains("Copyright (c) 2025 Limor Fried/Ladyada for Adafruit Industries", st, StringComparison.Ordinal);
        Assert.Contains("23. Adafruit's ST7796S driver: the ST7796 TFT's settings (MIT)", notices, StringComparison.Ordinal);
        Assert.Contains("src/ChipSharp.Components/St7796Settings.cs", notices, StringComparison.Ordinal);
        var ili = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Components", "Ili9488Settings.cs"));
        Assert.Contains("Copyright (c) 2022 Mike Dunston", ili, StringComparison.Ordinal);
        Assert.Contains("24. esp_lcd_ili9488: the ILI9488 TFT's settings (MIT)", notices, StringComparison.Ordinal);
        Assert.Contains("src/ChipSharp.Components/Ili9488Settings.cs", notices, StringComparison.Ordinal);
    }

    [Fact]
    public void RGB565_spreads_over_the_ILI9488s_colours_with_full_staying_full_and_comes_back_unchanged()
    {
        Assert.Equal((255, 255, 255), Channels(Rgb.FromRgb565(0xFFFF)));
        Assert.Equal((255, 0, 0), Channels(Rgb.FromRgb565(0xF800)));
        Assert.Equal((0, 255, 0), Channels(Rgb.FromRgb565(0x07E0)));
        Assert.Equal((0, 0, 255), Channels(Rgb.FromRgb565(0x001F)));
        Assert.Equal((0, 0, 0), Channels(Rgb.FromRgb565(0)));
        Assert.Equal((132, 130, 132), Channels(Rgb.FromRgb565(0x8410)));     // 16, 32, 16 of 31, 63, 31
        for (var value = 0; value <= 0xFFFF; value++)
        {
            Assert.Equal(value, Rgb.FromRgb565((ushort)value).ToRgb565());
        }
    }

    [Fact]
    public void An_ILI9488_row_of_text_is_18_bytes_a_scale_from_the_font()
    {
        var white = new Rgb(255, 255, 255);
        var blue = new Rgb(0, 0, 255);
        var pixels = new byte[3 * 6 * 4];

        Assert.Equal(18, Ili9488.TextRow('A', 3, 1, white, blue, pixels));
        for (var column = 0; column < Font5x7.Advance; column++)
        {
            var on = (Font5x7.Column('A', column) >> 3 & 1) != 0;
            Assert.Equal(on ? new byte[] { 255, 255, 255 } : [0, 0, 255], pixels[(3 * column)..(3 * column + 3)]);
        }

        Assert.Equal(36, Ili9488.TextRow('A', 3, 2, white, blue, pixels));
        Assert.Equal(pixels[..3], pixels[3..6]);                                     // each column twice
        Assert.Equal(72, Ili9488.TextRow('A', 0, 4, white, blue, pixels));
        Assert.Equal(18, Ili9488.TextRow('A', 7, 1, white, blue, pixels));          // below the glyph: background
        Assert.All(Enumerable.Range(0, 6), column => Assert.Equal([0, 0, 255], pixels[(3 * column)..(3 * column + 3)]));
        Assert.Equal(0, Ili9488.TextRow('A', 0, 0, white, blue, pixels));           // no scale
        Assert.Equal(0, Ili9488.TextRow('A', 0, 2, white, blue, new byte[35]));     // too short
        Assert.Equal(0, Ili9488.TextRow('A', 0, 1, white, blue, new byte[17]));
    }

    // ---- SX1262 (datasheet DS.SX1261-2.W.APP, chapter 13)

    /// <summary>
    /// An SX1262 of the test's: its registers written and read back, the device errors it reports, and the commands it took
    /// (each transfer's bytes).
    /// </summary>
    private static (FakeChip Chip, Dictionary<int, byte> Registers) Sx1262(int errors = 0, bool echo = true)
    {
        var registers = new Dictionary<int, byte>();
        var chip = new FakeChip();
        chip.Device = bytes =>
        {
            switch (bytes[0])
            {
                case 0x0D:                                       // WriteRegister: the address, then its values
                    for (var i = 3; i < bytes.Length; i++)
                    {
                        registers[(bytes[1] << 8 | bytes[2]) + i - 3] = bytes[i];
                    }

                    break;
                case 0x1D:                                       // ReadRegister: the address, a status, then the values
                    for (var i = 4; i < bytes.Length; i++)
                    {
                        bytes[i] = echo ? registers.GetValueOrDefault((bytes[1] << 8 | bytes[2]) + i - 4) : (byte)0;
                    }

                    break;
                case 0x17:                                       // GetDeviceErrors: a status, then the 16 bits
                    bytes[2] = (byte)(errors >> 8);
                    bytes[3] = (byte)errors;
                    break;
            }
        };
        return (chip, registers);
    }

    private static byte[] Command(FakeChip chip, int command) => chip.Sent.Last(bytes => bytes[0] == command);

    [Fact]
    public void An_SX1262_opens_with_the_sync_word_the_bands_calibration_and_22_dBms_amplifier()
    {
        var (chip, registers) = Sx1262();
        var radio = new Sx1262Core<FakeSpiChip>(chip.Spi);

        Assert.True(radio.Open(868_100_000));
        Assert.Equal(Sx1262Error.None, radio.Error);
        Assert.Equal([0x0D, 0x07, 0x40, 0x14, 0x24], chip.Sent.First(bytes => bytes[0] == 0x0D));   // the first register written
        Assert.Equal((0x14, 0x24), (registers[0x0740], registers[0x0741]));    // the sync word 18
        Assert.Equal([0x98, 0xD7, 0xDB], Command(chip, 0x98));                  // the image calibration of 863 to 870 MHz
        Assert.Equal([0x95, 0x04, 0x07, 0x00, 0x01], Command(chip, 0x95));      // SetPaConfig: 22 dBm's (table 13-21)
        Assert.Equal([0x8E, 0x02, 0x04], Command(chip, 0x8E));                  // SetTxParams: 2 dBm, 200 us ramp
        Assert.Equal([0x86, 0x36, 0x41, 0x99, 0x99], Command(chip, 0x86));      // 868.1 MHz x 2^25 / 32 MHz
        Assert.Equal([0x8B, 0x07, 0x04, 0x01, 0x00], Command(chip, 0x8B));      // SF7, 125 kHz, 4/5, no slow symbols
        Assert.Equal([0x8C, 0x00, 0x08, 0x00, 0xFF, 0x01, 0x00], Command(chip, 0x8C));   // 8 symbols, 255 bytes, CRC on
        Assert.Equal([0x8A, 0x01], Command(chip, 0x8A));                        // LoRa
        Assert.Equal([0x9D, 0x01], Command(chip, 0x9D));                        // DIO2 the antenna switch
        Assert.DoesNotContain(chip.Sent, bytes => bytes[0] == 0x97);            // no TCXO
        Assert.True(chip.Enabled);

        Assert.True(radio.SyncWord(52));
        Assert.Equal((0x34, 0x44), (registers[0x0740], registers[0x0741]));
        Assert.True(radio.SyncWord(18));
        Assert.Equal((0x14, 0x24), (registers[0x0740], registers[0x0741]));
        Assert.False(radio.SyncWord(256));
        Assert.Equal(Sx1262Error.Argument, radio.Error);
    }

    [Theory]
    [InlineData(433_000_000, 0x6B, 0x6F)]
    [InlineData(490_000_000, 0x75, 0x81)]
    [InlineData(783_000_000, 0xC1, 0xC5)]
    [InlineData(868_000_000, 0xD7, 0xDB)]
    [InlineData(915_000_000, 0xE1, 0xE9)]
    [InlineData(600_000_000, 149, 152)]       // another: MHz / 4 - 1 to MHz / 4 + 2
    public void An_SX1262_calibrates_its_image_for_the_band_it_opens_in(int frequency, int from, int to)
    {
        var (chip, _) = Sx1262();
        Assert.True(new Sx1262Core<FakeSpiChip>(chip.Spi).Open(frequency));
        Assert.Equal([0x98, (byte)from, (byte)to], Command(chip, 0x98));
    }

    [Fact]
    public void An_SX1262s_time_on_air_is_the_SX1276s_and_nothing_before_Open()
    {
        var (chip, _) = Sx1262();
        var radio = new Sx1262Core<FakeSpiChip>(chip.Spi);

        // before Open: false or 0, and nothing sent
        Assert.Equal(0, radio.TimeOnAir(10));
        Assert.False(radio.Send(1, 2, 3));
        Assert.Equal(Sx1262Error.NotOpen, radio.Error);
        Assert.False(radio.SyncWord(52));
        Assert.Equal(Sx1262Error.NotOpen, radio.Error);
        radio.StartListening();
        Assert.Equal(Sx1262Error.NotOpen, radio.Error);
        Assert.False(radio.Available);
        Assert.Equal((0, 0, 0, 0), (radio.Receive(new byte[8]), radio.Rssi, radio.Snr, radio.Damaged));
        radio.StopListening();
        radio.Sleep();
        Assert.Empty(chip.Sent);

        Assert.True(radio.Open(868_100_000));
        Assert.Equal((41_216, 399_616, 0, 0), (radio.TimeOnAir(10), radio.TimeOnAir(255), radio.TimeOnAir(0), radio.TimeOnAir(256)));
        Assert.True(radio.Open(868_100_000, 12, LoRaBandwidth.Khz125, 8));
        Assert.Equal(1_187_840, radio.TimeOnAir(10));
        Assert.Equal([0x8B, 0x0C, 0x04, 0x04, 0x01], Command(chip, 0x8B));      // slow symbols at SF12
    }

    [Fact]
    public void An_SX1262_with_a_TCXO_powers_it_from_DIO3_for_5_ms_first()
    {
        var (chip, _) = Sx1262();
        var radio = new Sx1262Core<FakeSpiChip>(chip.Spi, Sx1262Tcxo.Millivolts1700, dio2Switch: false, dcDc: true);

        Assert.True(radio.Open(433_500_000, power: -9));
        Assert.Equal([0x97, 0x01, 0x00, 0x01, 0x40], Command(chip, 0x97));      // 1.7 V, 320 steps of 15.625 us
        var order = chip.Sent.Select(bytes => bytes[0]).ToList();
        Assert.True(order.IndexOf(0x97) < order.IndexOf(0x89), "the TCXO before the calibration");
        Assert.Equal([0x96, 0x01], Command(chip, 0x96));                        // the DC-DC converter
        Assert.DoesNotContain(chip.Sent, bytes => bytes[0] == 0x9D);
        Assert.Equal([0x8E, 0xF7, 0x04], Command(chip, 0x8E));                  // -9 dBm
    }

    [Theory]
    [InlineData(399_999_999, 7, 5, 2)]
    [InlineData(960_000_001, 7, 5, 2)]
    [InlineData(868_100_000, 6, 5, 2)]
    [InlineData(868_100_000, 13, 5, 2)]
    [InlineData(868_100_000, 7, 9, 2)]
    [InlineData(868_100_000, 7, 5, 23)]
    [InlineData(868_100_000, 7, 5, -10)]
    public void An_SX1262_refuses_what_it_cannot_do_without_touching_the_chip(int frequency, int spreading, int coding, int power)
    {
        var (chip, _) = Sx1262();
        var radio = new Sx1262Core<FakeSpiChip>(chip.Spi);

        Assert.False(radio.Open(frequency, spreading, LoRaBandwidth.Khz125, coding, power));
        Assert.Equal(Sx1262Error.Argument, radio.Error);
        Assert.Empty(chip.Sent);
        Assert.False(new Sx1262Core<FakeSpiChip>(chip.Spi, (Sx1262Tcxo)9).Open(868_100_000));
        Assert.Empty(chip.Sent);
    }

    [Fact]
    public void An_SX1262_that_is_always_busy_reads_its_word_back_wrong_or_has_no_clock_says_so()
    {
        // BUSY held high: each command waits 100 ms at most, and the first ends it
        var (chip, _) = Sx1262();
        chip.Busy = () => true;
        var radio = new Sx1262Core<FakeSpiChip>(chip.Spi);
        Assert.False(radio.Open(868_100_000));
        Assert.Equal(Sx1262Error.Busy, radio.Error);
        Assert.Single(chip.Sent);                                               // GetStatus goes without waiting
        Assert.InRange(chip.Now, 100_000, 130_000);

        // a bus with nothing on it: the sync word reads back 0
        (chip, _) = Sx1262(echo: false);
        radio = new Sx1262Core<FakeSpiChip>(chip.Spi);
        Assert.False(radio.Open(868_100_000));
        Assert.Equal(Sx1262Error.NoAnswer, radio.Error);
        Assert.DoesNotContain(chip.Sent, bytes => bytes[0] == 0x86);

        // the crystal does not start (XOSC_START_ERR), or a calibration failed
        (chip, _) = Sx1262(errors: 0x20);
        radio = new Sx1262Core<FakeSpiChip>(chip.Spi);
        Assert.False(radio.Open(868_100_000));
        Assert.Equal(Sx1262Error.Clock, radio.Error);
        (chip, _) = Sx1262(errors: 0x04);
        radio = new Sx1262Core<FakeSpiChip>(chip.Spi);
        Assert.False(radio.Open(868_100_000));
        Assert.Equal(Sx1262Error.Calibration, radio.Error);
        Assert.Equal(0, radio.TimeOnAir(10));                                   // not open
    }

    [Fact]
    public void Each_part_is_a_struct_of_the_size_its_page_gives_and_one_made_with_default_does_nothing()
    {
        Assert.Equal(16, Unsafe.SizeOf<St7796>());
        Assert.Equal(16, Unsafe.SizeOf<Ili9488>());
        Assert.Equal(32, Unsafe.SizeOf<Sx1262>());
        Assert.Equal(6, Unsafe.SizeOf<Sx1262Device>());

        var none = default(Ili9488);
        none.Open();
        none.Fill(new Rgb(255, 0, 0));
        none.Write(0, 0, "nothing", Tft.White, Tft.Black);
        var other = default(St7796);
        other.Open();
        other.Rect(0, 0, 10, 10, Tft.Red);
        Assert.Equal((0, 0), (none.Width, other.Height));
        var device = default(Sx1262Device);
        Assert.True(device.Busy);                                               // no pins: always busy, nothing sent
    }

    private static (int, int, int) Channels(Rgb color) => (color.Red, color.Green, color.Blue);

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
