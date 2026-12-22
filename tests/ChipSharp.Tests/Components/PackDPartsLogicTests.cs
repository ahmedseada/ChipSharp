using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ChipSharp.Components;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack D's sensors and NFC reader (wave 3) on .NET: their conversions against the datasheets' examples and ends (the
/// ENS160's inputs and MISR, the MLX90614's temperatures and PEC, the MPU-9250's temperature and field, the SCD4x's words,
/// the SGP30's absolute humidity against its formula, the VEML7700's correction against the application note's polynomial,
/// the LTR-390's light and UV index); NDEF records of every shape and every length that does not fit; the PMS5003's,
/// MH-Z19's and PN532's cores over lines of the tests' own (<see cref="FakeWire"/> and a PN532 here) as the manuals describe
/// them; the check's hints for the three addresses with names; their sizes, and Read before Open. Runs on the simulated Pico
/// are <see cref="PackDPartsProgramTests"/>.
/// </summary>
public sealed class PackDPartsLogicTests
{
    // ---- conversions

    [Theory]
    [InlineData(2500, 0x4A89)]           // the datasheet's example rounds to 0x4A8A; cut toward 0
    [InlineData(-4000, 14921)]
    [InlineData(-5000, 14921)]           // clamped at -40 C
    [InlineData(8500, 22921)]
    [InlineData(9000, 22921)]            // and at 85 C
    public void Ens160_takes_a_temperature_as_kelvin_times_64(int hundredths, int value)
    {
        Assert.Equal(value, Ens160.ToTemperatureIn(hundredths));
    }

    [Fact]
    public void Ens160_takes_humidity_as_percent_times_512_and_checks_its_data_with_its_MISR()
    {
        Assert.Equal((0x6400, 0, 0, 51200, 51200), (Ens160.ToHumidityIn(5000), Ens160.ToHumidityIn(0), Ens160.ToHumidityIn(-1),
            Ens160.ToHumidityIn(10_000), Ens160.ToHumidityIn(12_000)));
        // shifted left, the byte XORed in, 0x1D (x^8 + x^4 + x^3 + x^2 + 1) when a 1 falls out (16.2.14)
        Assert.Equal(0, Ens160.Misr(0));
        Assert.Equal(0x5A, Ens160.Misr(0, 0x5A));
        Assert.Equal(0x1D, Ens160.Misr(0x80, 0x00));
        Assert.Equal(0x9D, Ens160.Misr(0x80, 0x80));
        Assert.Equal(Ens160.Misr(Ens160.Misr(Ens160.Misr(0x12, 0x01), 0xF0), 0x33), Ens160.Misr(0x12, 0x01, 0xF0, 0x33));
        var random = new Random(160);
        for (var i = 0; i < 100; i++)
        {
            var data = new byte[random.Next(1, 24)];
            random.NextBytes(data);
            int byteWise = 0x55;
            foreach (var value in data)
            {
                byteWise = (byteWise << 1 ^ value ^ ((byteWise & 0x80) != 0 ? 0x1D : 0)) & 0xFF;
            }

            Assert.Equal(byteWise, Ens160.Misr(0x55, data));
        }
    }

    [Fact]
    public void Mlx90614s_temperatures_and_PEC_are_the_datasheets()
    {
        Assert.Equal(2875, Mlx90614.ToHundredths(0x3AF7));       // 28.75 C, the datasheet's
        Assert.Equal(-7001, Mlx90614.ToHundredths(0x27AD));
        Assert.Equal(2437, Mlx90614.ToHundredths(0x3A1C));
        Assert.Equal(-27315, Mlx90614.ToHundredths(0));
        Assert.Equal(Mlx90614.ToHundredths(0x3AF7), Mlx90614.ToHundredths(0xBAF7));   // the error flag is no part of it
        Assert.Equal(0x30, Mlx90614.Pec(0xB4, 0x07, 0xB5, 0xD2, 0x3A));                // the datasheet's read (figure 6)
        Assert.Equal(0xF4, Mlx90614.Pec("123456789"u8));                                // CRC-8/SMBUS's check value
        Assert.Equal(0, Mlx90614.Pec([]));
    }

    [Fact]
    public void Mpu9250s_temperature_and_field_and_SCD4xs_words_are_the_datasheets()
    {
        Assert.Equal((2100, 2499, 1800), (Mpu9250.ToCelsiusHundredths(0), Mpu9250.ToCelsiusHundredths(1335),
            Mpu9250.ToCelsiusHundredths(-1002)));
        Assert.Equal((356, 0, -356, 300), (Mpu9250.ToMilliGauss(200, 176), Mpu9250.ToMilliGauss(0, 176), Mpu9250.ToMilliGauss(-200, 176),
            Mpu9250.ToMilliGauss(200, 128)));
        Assert.Equal((2500, -4500, 13000), (Scd4x.ToCelsiusHundredths(0x6667), Scd4x.ToCelsiusHundredths(0), Scd4x.ToCelsiusHundredths(65535)));
        Assert.Equal((3700, 0, 10000), (Scd4x.ToHumidityHundredths(0x5EB9), Scd4x.ToHumidityHundredths(0), Scd4x.ToHumidityHundredths(65535)));
        Assert.Equal(Scd4x.ToCelsiusHundredths(0x6667), Scd4x.ToCelsiusHundredths(0x16667));   // 16 bits
    }

    [Fact]
    public void Sgp30s_absolute_humidity_is_its_formula_and_clamps_at_minus_10_and_60_C()
    {
        Assert.Equal(2940, Sgp30.ToAbsoluteHumidity(2500, 5000));   // 11.48 g/m3
        for (var celsius = -10; celsius <= 60; celsius += 5)
        {
            // 216.7 x 6.112 x exp(17.62 T / (243.12 + T)) / (273.15 + T) g/m3 (datasheet 6.3), in 256ths
            var exact = 256 * 216.7 * 6.112 * Math.Exp(17.62 * celsius / (243.12 + celsius)) / (273.15 + celsius);
            Assert.Equal((int)Math.Round(exact), Sgp30.ToAbsoluteHumidity(celsius * 100, 10_000));
        }

        for (var hundredths = -1000; hundredths <= 6000; hundredths += 37)
        {
            var celsius = hundredths / 100.0;
            var exact = 256 * 216.7 * 6.112 * Math.Exp(17.62 * celsius / (243.12 + celsius)) / (273.15 + celsius);
            Assert.InRange(Sgp30.ToAbsoluteHumidity(hundredths, 10_000), exact * 0.98, exact * 1.02);   // between the steps of 5 C
        }

        Assert.Equal(Sgp30.ToAbsoluteHumidity(-1000, 10_000), Sgp30.ToAbsoluteHumidity(-3000, 10_000));
        Assert.Equal(Sgp30.ToAbsoluteHumidity(6000, 10_000), Sgp30.ToAbsoluteHumidity(9000, 10_000));
        Assert.Equal((605, 33292), (Sgp30.ToAbsoluteHumidity(-1000, 10_000), Sgp30.ToAbsoluteHumidity(6000, 10_000)));
        Assert.Equal(Sgp30.ToAbsoluteHumidity(2500, 10_000), Sgp30.ToAbsoluteHumidity(2500, 15_000));
        Assert.Equal(0, Sgp30.ToAbsoluteHumidity(2500, -5));
    }

    [Fact]
    public void Veml7700s_lux_is_the_application_notes_with_its_correction_at_the_small_gains()
    {
        Assert.Equal(1_658_324, Veml7700.ToMilliLux(5581, Veml7700Gain.Quarter, Veml7700Time.Milliseconds100));    // the note's example
        Assert.Equal(140_658_325, Veml7700.ToMilliLux(65535, Veml7700Gain.Eighth, Veml7700Time.Milliseconds25));  // the most
        Assert.Equal(4200, Veml7700.ToMilliLux(1000, Veml7700Gain.Two, Veml7700Time.Milliseconds800));            // 0.0042 lx a count
        Assert.Equal(67_200, Veml7700.ToMilliLux(1000, Veml7700Gain.One, Veml7700Time.Milliseconds100));          // no correction
        Assert.Equal(0, Veml7700.ToMilliLux(0, Veml7700Gain.Eighth, Veml7700Time.Milliseconds25));

        // 6.0135E-13 x^4 - 9.3924E-9 x^3 + 8.1488E-5 x^2 + 1.0023 x, over the uncorrected lux, within 0.05 %; up to 24000 lx
        // uncorrected, 140000 corrected: the most the chip can tell
        foreach (var (gain, time) in new[] { (Veml7700Gain.Quarter, Veml7700Time.Milliseconds100), (Veml7700Gain.Eighth, Veml7700Time.Milliseconds25),
            (Veml7700Gain.Eighth, Veml7700Time.Milliseconds800) })
        {
            for (var counts = 1; counts < 65536; counts += 997)
            {
                var x = Math.Min((counts * 42 << ((int)gain + (int)time)) / 10 / 1000.0, 24_000);
                var lux = 6.0135E-13 * Math.Pow(x, 4) - 9.3924E-9 * Math.Pow(x, 3) + 8.1488E-5 * x * x + 1.0023 * x;
                Assert.InRange(Veml7700.ToMilliLux(counts, gain, time) / 1000.0, lux * 0.9995 - 0.01, lux * 1.0005 + 0.01);
            }
        }
    }

    [Fact]
    public void Ltr390s_light_and_UV_index_are_the_datasheets()
    {
        Assert.Equal(200_000, Ltr390.ToMilliLux(1000, Ltr390Gain.Three));       // 600 x count / gain
        Assert.Equal((600_000, 100_000, 66_666, 33_333), (Ltr390.ToMilliLux(1000, Ltr390Gain.One), Ltr390.ToMilliLux(1000, Ltr390Gain.Six),
            Ltr390.ToMilliLux(1000, Ltr390Gain.Nine), Ltr390.ToMilliLux(1000, Ltr390Gain.Eighteen)));
        Assert.Equal(157_285_800, Ltr390.ToMilliLux(0x3FFFF, Ltr390Gain.One));   // 18 bits, the most
        Assert.Equal(Ltr390.ToMilliLux(0x3FFFF, Ltr390Gain.One), Ltr390.ToMilliLux(0x7FFFF, Ltr390Gain.One));
        Assert.Equal((100, 550, 0, 45_590), (Ltr390.ToUvIndexHundredths(2300), Ltr390.ToUvIndexHundredths(12_650), Ltr390.ToUvIndexHundredths(0),
            Ltr390.ToUvIndexHundredths(0xFFFFF)));
    }

    // ---- NDEF (NFC Forum NDEF 1.0, 3.2; RTD Text 1.0; RTD URI 1.0)

    private static readonly byte[] Link = [0xD1, 0x01, 0x10, (byte)'U', 0x04, .. "chipsharp.dev/a"u8];   // MB ME SR, well known

    [Fact]
    public void Ndef_reads_a_link_a_text_and_a_long_record_in_place()
    {
        var at = 0;
        Assert.True(Ndef.Next(Link, ref at, out var record));
        Assert.Equal((NdefKind.Uri, 5, 15, 4), (record.Kind, record.Start, record.Length, record.UriCode));
        Assert.Equal("https://chipsharp.dev/a", Ndef.UriPrefix(record.UriCode) + Text(Link, record));
        Assert.Equal(Link.Length, at);
        Assert.False(Ndef.Next(Link, ref at, out record));                     // the end
        Assert.Equal(default, record);

        // two short records, the text's language "en" before it; then one with a payload length of four bytes
        byte[] two = [0x91, 0x01, 0x04, (byte)'U', 0x05, .. "123"u8, 0x51, 0x01, 0x08, (byte)'T', 0x02, .. "en"u8, .. "Hello"u8];
        at = 0;
        Assert.True(Ndef.Next(two, ref at, out record));
        Assert.Equal((NdefKind.Uri, "tel:123"), (record.Kind, Ndef.UriPrefix(record.UriCode) + Text(two, record)));
        Assert.Equal(8, at);
        Assert.True(Ndef.Next(two, ref at, out record));
        Assert.Equal((NdefKind.Text, "Hello"), (record.Kind, Text(two, record)));
        Assert.False(Ndef.Next(two, ref at, out _));

        byte[] wide = [0xC1, 0x01, 0, 0, 0, 0x06, (byte)'T', 0x02, .. "en"u8, .. "abc"u8, 0xFF];
        at = 0;
        Assert.True(Ndef.Next(wide, ref at, out record));
        Assert.Equal((NdefKind.Text, "abc"), (record.Kind, Text(wide, record)));
        Assert.Equal(wide.Length, at);                                         // the last record: whatever follows is no record
    }

    [Fact]
    public void Ndef_takes_an_id_and_passes_a_chunk_UTF_16_and_other_types_as_Other()
    {
        byte[] id = [0xD9, 0x01, 0x04, 0x02, (byte)'U', 0x07, 0x08, 0x06, .. "a@b"u8];            // IL: an id of 2 bytes
        var at = 0;
        Assert.True(Ndef.Next(id, ref at, out var record));
        Assert.Equal((NdefKind.Uri, "mailto:a@b", 7), (record.Kind, Ndef.UriPrefix(record.UriCode) + Text(id, record), record.Start - 1));

        foreach (var (shape, bytes) in new (string, byte[])[]
        {
            ("a chunk of a longer record", [0xF1, 0x01, 0x03, (byte)'T', 0x02, .. "en"u8]),
            ("a text in UTF-16", [0xD1, 0x01, 0x05, (byte)'T', 0x82, .. "en"u8, 0x00, 0x41]),
            ("a language as long as the text", [0xD1, 0x01, 0x03, (byte)'T', 0x03, .. "en"u8]),
            ("a link with nothing", [0xD1, 0x01, 0x00, (byte)'U']),
            ("a media type", [0xD2, 0x0A, 0x02, .. "text/plain"u8, .. "hi"u8]),
            ("a type of two letters", [0xD1, 0x02, 0x01, (byte)'S', (byte)'p', 0x00]),
        })
        {
            at = 0;
            Assert.True(Ndef.Next(bytes, ref at, out record), shape);
            Assert.Equal(NdefKind.Other, record.Kind);
            Assert.Equal(bytes.Length, record.Start + record.Length);
        }
    }

    [Fact]
    public void Ndef_ends_at_a_length_beyond_the_message_and_at_a_start_outside_it()
    {
        foreach (var (shape, bytes, start) in new (string, byte[], int)[]
        {
            ("a payload beyond the message", [0xD1, 0x01, 0x32, (byte)'U', 0x04, .. "short"u8], 0),
            ("a long length beyond it", [0xC1, 0x01, 0x7F, 0xFF, 0xFF, 0xFF, (byte)'T', 0x02], 0),
            ("a long length cut off", [0xC1, 0x01, 0x00, 0x00], 0),
            ("a type beyond it", [0xD1, 0x09, 0x00, (byte)'U'], 0),
            ("an id length missing", [0xD9, 0x01, 0x00], 0),
            ("an id beyond it", [0xD9, 0x01, 0x00, 0x09, (byte)'U'], 0),
            ("a negative start", [.. Link], -1),
            ("a start past the end", [.. Link], 40),
            ("two bytes", [0xD1, 0x01], 0),
            ("nothing", [], 0),
        })
        {
            var at = start;
            Assert.False(Ndef.Next(bytes, ref at, out var record), shape);
            Assert.Equal(bytes.Length, at);
            Assert.Equal(default, record);
        }

        Assert.Equal(["", "http://www.", "https://www.", "http://", "https://", "tel:", "mailto:"],
            Enumerable.Range(0, 7).Select(Ndef.UriPrefix));
        Assert.Null(Ndef.UriPrefix(7));
        Assert.Null(Ndef.UriPrefix(-1));
        Assert.Null(Ndef.UriPrefix(35));
    }

    // ---- PMS5003 (Plantower's manual V2.3, appendices I and II)

    private static byte[] PmsFrame(params int[] words)
    {
        var frame = new List<byte> { 0x42, 0x4D, 0, 28 };
        foreach (var word in words.Concat(Enumerable.Repeat(0, 13 - words.Length)))
        {
            frame.Add((byte)(word >> 8));
            frame.Add((byte)word);
        }

        var sum = frame.Sum(value => value);
        frame.Add((byte)(sum >> 8));
        frame.Add((byte)sum);
        return [.. frame];
    }

    private static readonly int[] Dust = [12, 25, 31, 11, 23, 30, 1980, 612, 98, 11, 3, 1];

    [Fact]
    public void A_PMS5003_wakes_sends_by_itself_and_is_steady_from_30_s_on()
    {
        var wire = new FakeWire();
        var dust = new Pms5003Core<FakeLine>(wire.Line);
        wire.Send(1_000_000, PmsFrame(Dust));

        Assert.True(dust.Open());
        // wake (E4 1) and send by itself (E1 1), each with its sum
        Assert.Equal([0x42, 0x4D, 0xE4, 0x00, 0x01, 0x01, 0x74, 0x42, 0x4D, 0xE1, 0x00, 0x01, 0x01, 0x71], wire.Written);
        Assert.InRange(wire.Now, 1_030_000, 1_100_000);
        Assert.True(dust.WarmingUp);
        Assert.Equal((12, 25, 31, 11, 23, 30), (dust.Word(0), dust.Word(1), dust.Word(2), dust.Word(3), dust.Word(4), dust.Word(5)));
        Assert.Equal([1980, 612, 98, 11, 3, 1], Enumerable.Range(6, 6).Select(dust.Word));

        wire.Send(800_000, PmsFrame(Dust));
        wire.Now += 900_000;
        Assert.False(dust.Read());                       // a frame, but the fan has not run 30 s
        wire.Send(800_000, PmsFrame(Dust));
        wire.Now += 900_000;
        Assert.True(dust.Read(early: true));
        Assert.False(dust.Read(early: true));            // no new frame
        wire.Now = 31_000_000;
        wire.Send(0, PmsFrame(5, 6, 7, 8, 9, 10));
        wire.Now += 40_000;
        Assert.True(dust.Read());
        Assert.False(dust.WarmingUp);
        Assert.Equal((8, 9, 10), (dust.Word(3), dust.Word(4), dust.Word(5)));

        wire.Written.Clear();
        dust.Sleep();
        Assert.Equal([0x42, 0x4D, 0xE4, 0x00, 0x00, 0x01, 0x73], wire.Written);
        Assert.True(dust.WarmingUp);                     // asleep, its fan stopped: 30 s again once woken
    }

    [Fact]
    public void A_PMS5003_frame_is_found_after_a_false_start_whole_in_two_halves_and_not_with_a_wrong_sum()
    {
        var wire = new FakeWire();
        var dust = new Pms5003Core<FakeLine>(wire.Line);
        wire.Send(10_000, [0x42, 0x00, 0x42, 0x4D, 0x00, 0x05, 0x42, .. PmsFrame(Dust)]);    // false starts, the second a frame's start
        Assert.True(dust.Open());
        Assert.Equal(23, dust.Word(4));

        var spoilt = PmsFrame(7, 7, 7, 7, 7, 7);
        spoilt[^1] ^= 1;
        wire.Send(0, spoilt);
        wire.Now += 40_000;
        Assert.False(dust.Read(early: true));
        Assert.Equal(23, dust.Word(4));                   // kept

        var frame = PmsFrame(1, 2, 3, 4, 5, 6);
        wire.Send(0, frame[..16]);
        wire.Now += 20_000;
        Assert.False(dust.Read(early: true));
        wire.Send(0, frame[16..]);
        wire.Now += 20_000;
        Assert.True(dust.Read(early: true));
        Assert.Equal(5, dust.Word(4));

        // nothing: Open gives up after its time
        wire = new FakeWire();
        dust = new Pms5003Core<FakeLine>(wire.Line);
        Assert.False(dust.Open(2000));
        Assert.InRange(wire.Now, 2_000_000, 2_010_000);
        Assert.False(dust.Read(early: true));
        Assert.False(dust.WarmingUp);
    }

    // ---- MH-Z19B (Winsen's manual 1.2, section 7)

    private static byte[] MhzAnswer(int ppm, bool spoil = false)
    {
        byte[] answer = [0xFF, 0x86, (byte)(ppm >> 8), (byte)ppm, 0x40, 0, 0, 0, 0];
        answer[8] = (byte)(-answer[1..8].Sum(value => value) + (spoil ? 1 : 0));
        return answer;
    }

    private static (FakeWire Wire, MhZ19Core<FakeLine> Sensor) MhZ19(Func<int> ppm)
    {
        var wire = new FakeWire();
        var request = new List<byte>();
        wire.Device = (line, value) =>
        {
            request.Add(value);
            if (request.Count == 9)
            {
                if (request[2] == 0x86)
                {
                    line.Send(20_000, MhzAnswer(ppm()));
                }

                request.Clear();
            }
        };
        return (wire, new MhZ19Core<FakeLine>(wire.Line));
    }

    [Fact]
    public void An_MH_Z19_asks_with_the_manuals_bytes_and_is_steady_from_180_s_and_zeroed_from_1200()
    {
        var (wire, sensor) = MhZ19(() => 544);

        Assert.True(sensor.Open());
        Assert.Equal([0xFF, 0x01, 0x86, 0x00, 0x00, 0x00, 0x00, 0x00, 0x79], wire.Written);
        Assert.True(sensor.WarmingUp);
        Assert.False(sensor.Read());                            // asked, but it preheats for 3 minutes
        Assert.Equal(0, sensor.Ppm);
        Assert.True(sensor.Read(early: true));
        Assert.Equal(544, sensor.Ppm);
        wire.Now += 180_000_000;
        Assert.True(sensor.Read());
        Assert.False(sensor.WarmingUp);

        wire.Written.Clear();
        Assert.False(sensor.CalibrateZero());                   // 20 minutes in clean air first
        Assert.Empty(wire.Written);
        wire.Now += 1_020_000_000;
        Assert.True(sensor.CalibrateZero());
        Assert.Equal([0xFF, 0x01, 0x87, 0x00, 0x00, 0x00, 0x00, 0x00, 0x78], wire.Written);
        wire.Written.Clear();
        Assert.True(sensor.SelfCalibration(true));
        Assert.True(sensor.SelfCalibration(false));
        Assert.Equal([0xFF, 0x01, 0x79, 0xA0, 0, 0, 0, 0, 0xE6, 0xFF, 0x01, 0x79, 0x00, 0, 0, 0, 0, 0x86], wire.Written);
    }

    [Fact]
    public void An_MH_Z19_takes_no_answer_with_a_wrong_checksum_and_a_flooded_line_ends_in_half_a_second()
    {
        var spoil = false;
        var (wire, sensor) = MhZ19(() => 600);
        Assert.False(new MhZ19Core<FakeLine>(new FakeWire().Line).Open());   // nothing answers
        Assert.True(sensor.Open());

        wire.Device = (line, value) =>
        {
            if (value == 0x79 && spoil)
            {
                line.Send(20_000, MhzAnswer(700, spoil: true));
            }
        };
        spoil = true;
        Assert.False(sensor.Read(early: true));
        Assert.Equal(0, sensor.Ppm);

        // a line that never falls quiet: each byte none of an answer, the wait ends at its 0.5 s
        wire.Device = null;
        wire.Send(0, new byte[2000]);
        var from = wire.Now;
        Assert.False(sensor.Read(early: true));
        Assert.InRange(wire.Now - from, 500_000, 520_000);
        Assert.False(new MhZ19Core<FakeLine>(new FakeWire().Line).SelfCalibration(true));   // not open: nothing
    }

    // ---- PN532 (UM0701-02, 6.2; an NTAG213 by NXP's datasheet)

    /// <summary>A PN532 of the test's with an NTAG213 in its field holding <paramref name="ndef"/>, or no card.</summary>
    private sealed class FakePn532(byte[]? ndef, bool there = true)
    {
        private readonly Queue<byte[]> _frames = new();

        public List<byte[]> Sent { get; } = [];

        public int Wakes { get; private set; }

        public long Milliseconds { get; set; }

        public void Wake() => Wakes++;

        public bool Send(ReadOnlySpan<byte> frame)
        {
            if (!there)
            {
                return false;
            }

            Sent.Add(frame.ToArray());
            if (frame.SequenceEqual(new byte[] { 0, 0, 0xFF, 0, 0xFF, 0 }))
            {
                _frames.Clear();
                return true;
            }

            Assert.Equal([0, 0, 0xFF], frame[..3].ToArray());
            Assert.Equal(0, (byte)(frame[3] + frame[4]));
            var body = frame.Slice(5, frame[3]).ToArray();
            Assert.Equal(0, (byte)(body.Sum(value => value) + frame[5 + frame[3]]));
            Assert.Equal(0xD4, body[0]);
            _frames.Enqueue([0, 0, 0xFF, 0, 0xFF, 0]);
            var answer = Answer(body[1], body[2..]);
            if (answer is not null)
            {
                var data = new byte[] { 0xD5, (byte)(body[1] + 1) }.Concat(answer).ToArray();
                _frames.Enqueue([0, 0, 0xFF, (byte)data.Length, (byte)-data.Length, .. data, (byte)-data.Sum(value => value), 0]);
            }

            return true;
        }

        public bool Receive(Span<byte> frame)
        {
            if (!there || _frames.Count == 0)
            {
                return false;
            }

            var next = _frames.Dequeue();
            frame.Clear();
            next.AsSpan(0, Math.Min(next.Length, frame.Length)).CopyTo(frame);
            return true;
        }

        private byte[]? Answer(int command, byte[] values)
        {
            var memory = new byte[180];
            byte[] head = [0x04, 0xA1, 0xB2, 0x00, 0xC3, 0xD4, 0xE5, 0xF6, 0x00, 0x48, 0, 0, 0xE1, 0x10, 0x12, 0x00];
            head.CopyTo(memory, 0);
            if (ndef is not null)
            {
                byte[] tlv = [0x03, (byte)ndef.Length, .. ndef, 0xFE];
                tlv.CopyTo(memory, 16);
            }

            return command switch
            {
                0x14 => [],                                            // SAMConfiguration
                0x02 => [0x32, 0x01, 0x06, 0x07],                      // GetFirmwareVersion: PN532, 1.6
                0x12 => [],                                            // SetParameters
                0x32 => [],                                            // RFConfiguration
                0x4A => [0x01, 0x01, 0x00, 0x44, 0x00, 0x07, 0x04, 0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6],   // one NTAG213
                0x40 when values[1] == 0x30 => [0x00, .. memory.AsSpan(values[2] * 4 % 180, 16).ToArray()],
                0x52 => [0x00],
                _ => null,
            };
        }
    }

    private readonly struct FakeLink(FakePn532 chip) : IPn532Link
    {
        public void Wake() => chip.Wake();

        public bool Send(ReadOnlySpan<byte> frame) => chip.Send(frame);

        public bool Receive(Span<byte> frame) => chip.Receive(frame);

        public void Wait(int milliseconds) => chip.Milliseconds += milliseconds;
    }

    [Fact]
    public void A_PN532_opens_with_the_manuals_frames_and_reads_a_tags_id_and_NDEF_message()
    {
        byte[] message = [.. Link];
        var chip = new FakePn532(message);
        var reader = new Pn532Core<FakeLink>(new FakeLink(chip));
        Span<byte> uid = stackalloc byte[10];
        Span<byte> page = stackalloc byte[16];

        Assert.False(reader.Read(4, page));                                       // nothing selected yet
        Assert.False(reader.ReadUid(uid, out _));                                 // not open
        Assert.True(reader.Open());
        Assert.Equal(16, reader.Firmware);
        Assert.Equal(1, chip.Wakes);
        Assert.Equal([0, 0, 0xFF, 0x03, 0xFD, 0xD4, 0x14, 0x01, 0x17, 0x00], chip.Sent[1]);   // SAMConfiguration, normal mode
        Assert.Equal([0, 0, 0xFF, 0x02, 0xFE, 0xD4, 0x02, 0x2A, 0x00], chip.Sent[2]);         // GetFirmwareVersion

        Assert.True(reader.ReadUid(uid, out var length));
        Assert.Equal([0x04, 0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6], uid[..length].ToArray());
        Assert.Equal(0, reader.Sak);
        Assert.True(reader.Read(3, page));
        Assert.Equal([0xE1, 0x10, 0x12, 0x00], page[..4].ToArray());              // the capability container
        Span<byte> read = stackalloc byte[64];
        Assert.True(reader.ReadNdef(read, out length));
        Assert.Equal(message, read[..length].ToArray());
        Assert.False(reader.ReadNdef(stackalloc byte[10], out length));           // too small: false, with its length
        Assert.Equal(message.Length, length);
        Assert.True(reader.Release());
        Assert.False(reader.Read(4, page));
    }

    [Fact]
    public void A_PN532_with_no_chip_or_a_blank_tag_says_so()
    {
        var reader = new Pn532Core<FakeLink>(new FakeLink(new FakePn532(null, there: false)));
        Assert.False(reader.Open());
        Assert.Equal(0, reader.Firmware);
        Assert.False(reader.Release());

        var chip = new FakePn532(null);                                           // a new NTAG213: no NDEF block
        reader = new Pn532Core<FakeLink>(new FakeLink(chip));
        Assert.True(reader.Open());
        Assert.True(reader.ReadUid(stackalloc byte[10], out _));
        Assert.False(reader.ReadNdef(stackalloc byte[64], out var length));
        Assert.Equal(0, length);
        Assert.False(reader.ReadUid(stackalloc byte[4], out _));                  // a 7-byte id into 4
    }

    // ---- the check's hints and the parts' shape

    [Fact]
    public void The_check_names_the_pack_D_addresses_that_have_names()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using ChipSharp.Components;

            class Program
            {
                static void Main()
                {
                    var a = new Ens160(0, 0x53);      // Ens160Address.AddrHigh
                    var b = new Mpu9250(0, 0x69);     // Mpu9250Address.Ad0High
                    var c = new Bno055(0, 0x29);      // Bno055Address.Com3High
                    var d = new Ens160(0, 0x52);      // none: the default's value
                    var e = new Mpu9250(0, 0x68);
                    var f = new Bno055(0, 0x28);
                    var g = new Mlx90614(0, 0x5B);    // none: an address written into the part
                    a.Open(); b.Open(); c.Open(); d.Open(); e.Open(); f.Open(); g.Open();
                }
            }
            """));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Equal([
            "0x53 is Ens160Address.AddrHigh: 1 place in Program.Main() (IL_*). Pass Ens160Address.AddrHigh in its place.",
            "0x69 is Mpu9250Address.Ad0High: 1 place in Program.Main() (IL_*). Pass Mpu9250Address.Ad0High in its place.",
            "0x29 is Bno055Address.Com3High: 1 place in Program.Main() (IL_*). Pass Bno055Address.Com3High in its place.",
        ], analysis.HintGroups.Select(group => Regex.Replace(group.Line, @"IL_[0-9a-f]{4}", "IL_*")));
    }

    [Fact]
    public void Each_part_is_a_struct_of_the_size_its_page_gives_whose_Read_before_Open_does_nothing()
    {
        Assert.Equal(76, Unsafe.SizeOf<Pms5003>());
        Assert.Equal(20, Unsafe.SizeOf<MhZ19>());
        Assert.Equal(4, Unsafe.SizeOf<Pn532>());
        Assert.Equal(5, Unsafe.SizeOf<Pn532Spi>());
        Assert.Equal(2, Unsafe.SizeOf<Pn532SpiLink>());
        Assert.Equal(12, Unsafe.SizeOf<Sgp30>());
        Assert.Equal(10, Unsafe.SizeOf<Ens160>());
        Assert.Equal(12, Unsafe.SizeOf<Scd4x>());
        Assert.Equal(8, Unsafe.SizeOf<Mlx90614>());
        Assert.Equal(10, Unsafe.SizeOf<Veml7700>());
        Assert.Equal(12, Unsafe.SizeOf<Ltr390>());
        Assert.Equal(32, Unsafe.SizeOf<Mpu9250>());
        Assert.Equal(38, Unsafe.SizeOf<Bno055>());

        // each would reach I2c, which runs on a chip only, at its first transfer: before Open there is none
        Assert.False(new Sgp30(0).Read());
        Assert.False(new Ens160(0).Read(early: true));
        Assert.False(new Scd4x(0).Read());
        Assert.False(new Mlx90614(0).Read());
        Assert.False(new Veml7700(0).Read());
        Assert.False(new Ltr390(0).ReadLight());
        Assert.False(new Ltr390(0).ReadUv());
        Assert.False(new Mpu9250(0).Read());
        Assert.False(new Bno055(0).Read());
        Assert.Equal([0x58, 0x52, 0x62, 0x5A, 0x10, 0x53, 0x68, 0x28, 0x24], new[] { Sgp30.Address, Ens160.Address, Scd4x.Address,
            Mlx90614.Address, Veml7700.Address, Ltr390.Address, Mpu9250.Address, Bno055.Address, Pn532.Address });
    }

    private static string Text(byte[] message, NdefRecord record) =>
        System.Text.Encoding.UTF8.GetString(message, record.Start, record.Length);

    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "PackD");
        return IlAssembly.Load(bytes, "PackD.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
