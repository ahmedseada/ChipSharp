using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' timing-protocol parts on .NET, the proof of their logic so far: the HC-SR04's conversions, the
/// DHT's bit decision and bytes, the 1-Wire CRC and search, the DS18B20's decoding and exchanges, the HX711's 24 bits and
/// arithmetic, the NEC decoder and the keypad's decoding and debounce, each a public static method (or a pure struct)
/// that never reaches ChipSharp.Hardware, checked against the datasheets' own values (the DS18B20's Table 1, the AM2302's
/// examples, Maxim's Application Note 27 CRC), against the formulas they give, and over a bus of simulated 1-Wire
/// devices (FakeOneWire.cs). And their shape: structs of the sizes their docs give, the hardware path reaching
/// ChipSharp.Hardware, and nothing touched by a part made with default. (Builds for each chip, runs in the simulators
/// and on boards come later.)
/// </summary>
public sealed class TimingLogicTests
{
    // ---- HC-SR04 ----

    [Fact]
    public void Ultrasonic_turns_an_echo_into_centimetres_as_the_datasheet_and_millimetres_by_the_speed_of_sound()
    {
        // the datasheet's microseconds / 58: 5800 us is 100 cm; cut off
        Assert.Equal(100, Ultrasonic.Centimeters(5800));
        Assert.Equal(99, Ultrasonic.Centimeters(5799));
        Assert.Equal(0, Ultrasonic.Centimeters(57));
        Assert.Equal(0, Ultrasonic.Centimeters(0));
        Assert.Equal(0, Ultrasonic.Centimeters(-5));

        // (331.3 + 0.606 T) m/s, halved: 5800 us at 20 °C is 995.9 mm, cut off to 995
        Assert.Equal(995, Ultrasonic.Millimeters(5800, 20));
        Assert.Equal(5151, Ultrasonic.Millimeters(30_000, 20));       // 30,000 × 343,420 does not fit an int
        Assert.Equal(0, Ultrasonic.Millimeters(0, 20));
        Assert.Equal(0, Ultrasonic.Millimeters(-1, 20));
        Assert.Equal(Ultrasonic.Millimeters(1_000_000, 20), Ultrasonic.Millimeters(5_000_000, 20));

        // the same as the formula in 64 bits, over the sensor's widths and the temperatures it meets
        for (var celsius = -40; celsius <= 60; celsius += 5)
        {
            for (var us = 0; us <= 40_000; us += 137)
            {
                Assert.Equal((int)((long)us * (331_300 + 606 * celsius) / 2_000_000), Ultrasonic.Millimeters(us, celsius));
            }
        }
    }

    // ---- DHT11 / DHT22 ----

    [Fact]
    public void Dht_decodes_the_AM2302_datasheets_examples_and_refuses_a_wrong_checksum()
    {
        // AM2302 datasheet, section 7, example 1: 0x0292 is 65.8 %RH, 0x010D 26.9 °C, and 0xA2 their checksum
        Assert.True(Dht.Decode([0x02, 0x92, 0x01, 0x0D, 0xA2], dht11: false, out var celsius, out var humidity));
        Assert.Equal((269, 658), (celsius, humidity));

        // its example 2: the same bytes with 0xB2, which is not their sum
        Assert.False(Dht.Decode([0x02, 0x92, 0x01, 0x0D, 0xB2], dht11: false, out _, out _));

        // its negative example: 1000 0000 0110 0101 is -10.1 °C
        Assert.True(Dht.Decode([0x02, 0x92, 0x80, 0x65, 0x79], dht11: false, out celsius, out _));
        Assert.Equal(-101, celsius);

        // 23.5 °C and 45.0 %: 01 C2 00 EB, checksum AE
        Assert.True(Dht.Decode([0x01, 0xC2, 0x00, 0xEB, 0xAE], dht11: false, out celsius, out humidity));
        Assert.Equal((235, 450), (celsius, humidity));

        // the sum's low byte only: 0xFF + 0xFF + 0x7F + 0xFF = 0x37C
        Assert.True(Dht.Decode([0xFF, 0xFF, 0x7F, 0xFF, 0x7C], dht11: false, out celsius, out humidity));
        Assert.Equal((32767, 65535), (celsius, humidity));

        // fewer than five bytes
        Assert.False(Dht.Decode([0x02, 0x92, 0x01, 0x0D], dht11: false, out celsius, out humidity));
        Assert.Equal((0, 0), (celsius, humidity));
    }

    [Fact]
    public void Dht_decodes_a_DHT11s_whole_units_and_tenths_and_its_sign_bit()
    {
        // 53 % and 24 °C, no tenths (the older DHT11s send 0 there)
        Assert.True(Dht.Decode([0x35, 0x00, 0x18, 0x00, 0x4D], dht11: true, out var celsius, out var humidity));
        Assert.Equal((240, 530), (celsius, humidity));

        // the newer ones' tenths: 55.5 % and 23.3 °C
        Assert.True(Dht.Decode([0x37, 0x05, 0x17, 0x03, 0x56], dht11: true, out celsius, out humidity));
        Assert.Equal((233, 555), (celsius, humidity));

        // and below 0 °C, bit 7 of the temperature's tenths (ASAIR's DHT11): 2 and 0x83 are -2.3 °C
        Assert.True(Dht.Decode([0x37, 0x00, 0x02, 0x83, 0xBC], dht11: true, out celsius, out _));
        Assert.Equal(-23, celsius);

        Assert.False(Dht.Decode([0x35, 0x00, 0x18, 0x00, 0x4E], dht11: true, out _, out _));
    }

    [Fact]
    public void Dht_decides_each_bit_by_its_high_against_its_own_low_with_the_turns_each_chip_counts()
    {
        Assert.Equal(1, Dht.Bit(lowTurns: 7, highTurns: 10));
        Assert.Equal(0, Dht.Bit(lowTurns: 7, highTurns: 4));
        Assert.Equal(0, Dht.Bit(lowTurns: 7, highTurns: 7));

        // the AM2302's example 1, sent as 50 us lows and 27 or 70 us highs, counted in the turns of each chip's Pin.Read
        // loop (the measured microseconds a turn: the Pico 0.178, the CH32V003 0.947, the ESP32 1.04, the Uno 7.27, the
        // STM8S103 8.17), with what the loop misses between phases (a turn) taken off each
        byte[] sent = [0x02, 0x92, 0x01, 0x0D, 0xA2];
        foreach (var turn in new[] { 0.178, 0.947, 1.04, 7.27, 8.17 })
        {
            var five = Received(sent, turn, spoiled: -1);
            Assert.Equal(sent, five);
            Assert.True(Dht.Decode(five, dht11: false, out var celsius, out var humidity));
            Assert.Equal((269, 658), (celsius, humidity));
        }

        // an interrupt of 30 us inside the low of bit 17 (a 0): it looks a 1, and the checksum says so
        foreach (var turn in new[] { 0.178, 7.27 })
        {
            var five = Received(sent, turn, spoiled: 17);
            Assert.NotEqual(sent, five);
            Assert.False(Dht.Decode(five, dht11: false, out _, out _));
        }
    }

    // ---- 1-Wire and the DS18B20 ----

    [Fact]
    public void Crc8_Maxim_is_the_1_Wire_CRC_of_Application_Note_27_and_a_bit_by_bit_reference()
    {
        // Application Note 27's example ROM, family 0x02, serial 00 00 00 01 B8 1C, least significant byte first: CRC A2
        Assert.Equal(0xA2, Crc8.Maxim([0x02, 0x1C, 0xB8, 0x01, 0x00, 0x00, 0x00]));
        Assert.Equal(0x00, Crc8.Maxim([0x02, 0x1C, 0xB8, 0x01, 0x00, 0x00, 0x00, 0xA2]));

        // CRC-8/MAXIM-DOW's check value, of "123456789"
        Assert.Equal(0xA1, Crc8.Maxim("123456789"u8));
        Assert.Equal(0x00, Crc8.Maxim([]));

        // a DS18B20's ROM and scratchpad (worked out while preparing the batch)
        Assert.Equal(0xB4, Crc8.Maxim([0x28, 0xFF, 0x4C, 0x60, 0x91, 0x16, 0x04]));
        Assert.Equal(0xC2, Crc8.Maxim([0x58, 0x01, 0x4B, 0x46, 0x7F, 0xFF, 0x0C, 0x10]));

        var random = new Random(18_20);
        for (var sample = 0; sample < 2000; sample++)
        {
            var bytes = new byte[random.Next(0, 10)];
            random.NextBytes(bytes);
            Assert.Equal(ReferenceMaxim(bytes), Crc8.Maxim(bytes));
        }

        // the SHT3x's CRC is still its own
        Assert.Equal(0x92, Crc8.Sensirion([0xBE, 0xEF]));
    }

    [Fact]
    public void OneWire_checks_a_ROMs_CRC_and_family()
    {
        var rom = Rom(0x28, 0xFF, 0x4C, 0x60, 0x91, 0x16, 0x04);
        Assert.Equal(0xB4UL << 56 | 0x04_16_91_60_4C_FF_28UL, rom);
        Assert.True(OneWire.Valid(rom));
        Assert.Equal(0x28, OneWire.Family(rom));
        Assert.True(OneWire.Valid(Rom(0x02, 0x1C, 0xB8, 0x01, 0x00, 0x00, 0x00)));

        Assert.False(OneWire.Valid(rom ^ 1UL << 20));                  // a bit turned over
        Assert.False(OneWire.Valid(rom ^ 1UL << 63));                  // the CRC's
        Assert.False(OneWire.Valid(0));                                // all 0: its CRC is 0 too, but no family
        Assert.False(OneWire.Valid(ulong.MaxValue));
    }

    [Fact]
    public void OneWire_search_finds_each_device_once_and_then_says_false_and_starts_again()
    {
        // three DS18B20s; the last two differ only in their serial's last bit (bit 55), so their CRCs differ too
        var a = Rom(0x28, 0xFF, 0x4C, 0x60, 0x91, 0x16, 0x04);
        var b = Rom(0x28, 0x61, 0x64, 0x12, 0x3C, 0x7A, 0x02);
        var c = Rom(0x28, 0x61, 0x64, 0x12, 0x3C, 0x7A, 0x82);
        var bus = new FakeOneWire(new FakeDs18b20(a), new FakeDs18b20(b), new FakeDs18b20(c));

        var found = Search(ref bus);
        Assert.Equal(new[] { a, b, c }.Order(), found.Order());

        // the search takes 0 first at each bit where devices differ: the ROMs come in the order of their bits, bit 0 first
        Assert.Equal(new[] { a, b, c }.OrderBy(Reversed), found);

        // after the last, false once (the state starts again), then the same devices again
        var state = default(OneWireSearch);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(OneWire.Next(ref bus, ref state, out _));
        }

        Assert.True(state.Finished);
        Assert.False(OneWire.Next(ref bus, ref state, out var none));
        Assert.Equal(0UL, none);
        Assert.False(state.Finished);
        Assert.True(OneWire.Next(ref bus, ref state, out var first));
        Assert.Equal(found[0], first);
    }

    [Fact]
    public void OneWire_search_of_one_device_an_empty_bus_and_one_that_comes_loose()
    {
        // one device: found, and done
        var one = Rom(0x10, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06);
        var single = new FakeOneWire(new FakeOneWireDevice(one));
        Assert.Equal([one], Search(ref single));

        // ROMs that differ at their first bit, and at many
        var many = Enumerable.Range(0, 12).Select(i => Rom(0x28, (byte)(i * 37), (byte)(i << 4), 0x55, (byte)i, 0, 0)).ToArray();
        var full = new FakeOneWire([.. many.Select(rom => new FakeOneWireDevice(rom))]);
        Assert.Equal(many.Order(), Search(ref full).Order());

        // nothing on the bus: no presence
        var empty = new FakeOneWire();
        var state = default(OneWireSearch);
        Assert.False(OneWire.Next(ref empty, ref state, out _));

        // a device that leaves the bus after 10 bits of the search: the 11th reads 1 and 1, no device; false, from the start
        var loose = new FakeOneWire(new FakeOneWireDevice(one) { LeaveAfterSearchBits = 10 });
        Assert.False(OneWire.Next(ref loose, ref state, out var rom));
        Assert.Equal(0UL, rom);
        Assert.False(state.Finished);

        // a device whose ROM's CRC is wrong: the search says false (and starts again)
        var wrong = new FakeOneWire(new FakeOneWireDevice(one ^ 1UL << 60));
        Assert.False(OneWire.Next(ref wrong, ref state, out _));
    }

    [Fact]
    public void Ds18b20_decodes_the_datasheets_Table_1()
    {
        // DS18B20 datasheet, Table 1 (temperature/data relationship), at 12 bits; -25.0625 °C is 1111 1110 0110 1111,
        // FE6F (the old Dallas edition's hex column misprints it FF6Fh)
        (double Celsius, int Output, int Hundredths)[] table =
        [
            (125, 0x07D0, 12500), (85, 0x0550, 8500), (25.0625, 0x0191, 2506), (10.125, 0x00A2, 1012), (0.5, 0x0008, 50),
            (0, 0x0000, 0), (-0.5, 0xFFF8, -50), (-10.125, 0xFF5E, -1012), (-25.0625, 0xFE6F, -2506), (-55, 0xFC90, -5500),
        ];

        foreach (var (celsius, output, hundredths) in table)
        {
            var pad = FakeDs18b20.Pad(output, 0x4B, 0x46, 0x7F);
            Assert.True(Ds18b20.Valid(pad));
            var sixteenths = Ds18b20.Sixteenths(pad);
            Assert.Equal(celsius, sixteenths / 16.0);
            Assert.Equal(hundredths, Ds18b20.Hundredths(sixteenths));
        }

        // fewer than 5 bytes
        Assert.Equal(0, Ds18b20.Sixteenths([0x91, 0x01]));
    }

    [Fact]
    public void Ds18b20_clears_the_bits_its_resolution_leaves_undefined()
    {
        // the configuration's R1 R0: 0x1F 9 bits, 0x3F 10, 0x5F 11, 0x7F 12; and back
        Assert.Equal([9, 10, 11, 12], new byte[] { 0x1F, 0x3F, 0x5F, 0x7F }.Select(Ds18b20.BitsOf));
        Assert.Equal([0x1F, 0x1F, 0x3F, 0x5F, 0x7F, 0x7F], new[] { 0, 9, 10, 11, 12, 16 }.Select(Ds18b20.Configuration));

        // +25.0625 °C with every undefined bit set: 25.5 at 9 bits (0.5 steps), 25.75 at 10, 25.875 at 11, 25.9375 at 12
        Assert.Equal(25 * 16 + 8, Ds18b20.Sixteenths(FakeDs18b20.Pad(0x019F, 0, 0, 0x1F)));
        Assert.Equal(25 * 16 + 12, Ds18b20.Sixteenths(FakeDs18b20.Pad(0x019F, 0, 0, 0x3F)));
        Assert.Equal(25 * 16 + 14, Ds18b20.Sixteenths(FakeDs18b20.Pad(0x019F, 0, 0, 0x5F)));
        Assert.Equal(25 * 16 + 15, Ds18b20.Sixteenths(FakeDs18b20.Pad(0x019F, 0, 0, 0x7F)));

        // negative: -10.125 (FF5E) at 9 bits is FF58, -10.5
        Assert.Equal(-168, Ds18b20.Sixteenths(FakeDs18b20.Pad(0xFF5E, 0, 0, 0x1F)));

        // the conversions' longest times: 93.75, 187.5, 375 and 750 ms, rounded up
        Assert.Equal([94, 94, 188, 375, 750, 750], new[] { 1, 9, 10, 11, 12, 20 }.Select(Ds18b20.Milliseconds));
    }

    [Fact]
    public void Ds18b20_checks_the_scratchpads_CRC_only()
    {
        var pad = FakeDs18b20.Pad(0x0191, 0x4B, 0x46, 0x7F);
        Assert.True(Ds18b20.Valid(pad));

        // a bit of any byte turned over
        for (var bit = 0; bit < 72; bit++)
        {
            var spoiled = pad.ToArray();
            spoiled[bit / 8] ^= (byte)(1 << (bit % 8));
            Assert.False(Ds18b20.Valid(spoiled));
        }

        // a clone's other reserved bytes, with their own CRC: valid
        byte[] clone = [0x91, 0x01, 0x4B, 0x46, 0x7F, 0xA5, 0x5A, 0x00, 0];
        clone[8] = Crc8.Maxim(clone.AsSpan(0, 8));
        Assert.True(Ds18b20.Valid(clone));

        // all 0 (a line held low: its CRC is 0 too), all 1 (nothing driving it), too short
        Assert.False(Ds18b20.Valid(new byte[9]));
        Assert.False(Ds18b20.Valid([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]));
        Assert.False(Ds18b20.Valid(pad.AsSpan(0, 8)));
    }

    [Fact]
    public void Ds18b20_measures_waits_and_reads_over_a_bus_of_simulated_sensors()
    {
        var sensor = new FakeDs18b20(Rom(0x28, 1, 2, 3, 4, 5, 6)) { Sixteenths = 401, ConversionSlots = 40 };
        var bus = new FakeOneWire(sensor);

        // before a conversion: the power-up value, +85 °C
        Assert.True(Ds18b20.Temperature(ref bus, 0, out var sixteenths, out var bits));
        Assert.Equal((0x0550, 12), (sixteenths, bits));

        // SKIP ROM, CONVERT T; 40 read slots of 0, then a 1
        Assert.True(Ds18b20.Start(ref bus, 0));
        Assert.True(Ds18b20.Wait(ref bus, 750));
        Assert.True(Ds18b20.Temperature(ref bus, 0, out sixteenths, out bits));
        Assert.Equal((401, 12), (sixteenths, bits));
        Assert.Equal([Ds18b20.ReadScratchpad, Ds18b20.ConvertT, Ds18b20.ReadScratchpad], sensor.Commands);

        // a conversion that does not finish within 2 ms: 32 slots, then false
        sensor.ConversionSlots = 33;
        Assert.True(Ds18b20.Start(ref bus, 0));
        Assert.False(Ds18b20.Wait(ref bus, 2));

        // no sensor: no presence
        var empty = new FakeOneWire();
        Assert.False(Ds18b20.Start(ref empty, 0));
        Assert.False(Ds18b20.Temperature(ref empty, 0, out sixteenths, out bits));
        Assert.Equal((0, 0), (sixteenths, bits));
    }

    [Fact]
    public void Ds18b20_reads_once_more_after_a_spoiled_CRC_and_gives_up_after_two()
    {
        var sensor = new FakeDs18b20(Rom(0x28, 1, 2, 3, 4, 5, 6)) { Sixteenths = -162 };
        var bus = new FakeOneWire(sensor);
        Assert.True(Ds18b20.Start(ref bus, 0));
        Assert.True(Ds18b20.Wait(ref bus, 750));

        sensor.SpoiledReads = 1;
        Assert.True(Ds18b20.Temperature(ref bus, 0, out var sixteenths, out _));
        Assert.Equal(-162, sixteenths);
        Assert.Equal(-1012, Ds18b20.Hundredths(sixteenths));

        sensor.SpoiledReads = 2;
        Assert.False(Ds18b20.Temperature(ref bus, 0, out sixteenths, out _));
        Assert.Equal(0, sixteenths);
        Assert.Equal(0, sensor.SpoiledReads);
    }

    [Fact]
    public void Ds18b20_talks_to_one_of_several_by_its_ROM_and_sets_its_resolution()
    {
        var a = new FakeDs18b20(Rom(0x28, 0xFF, 0x4C, 0x60, 0x91, 0x16, 0x04)) { Sixteenths = 401 };
        var b = new FakeDs18b20(Rom(0x28, 0x61, 0x64, 0x12, 0x3C, 0x7A, 0x02)) { Sixteenths = -880 };
        var bus = new FakeOneWire(a, b);

        // SKIP ROM starts both; MATCH ROM reads each
        Assert.True(Ds18b20.Start(ref bus, 0));
        Assert.True(Ds18b20.Wait(ref bus, 750));
        Assert.True(Ds18b20.Temperature(ref bus, a.Rom, out var first, out _));
        Assert.True(Ds18b20.Temperature(ref bus, b.Rom, out var second, out _));
        Assert.Equal((401, -880), (first, second));

        // b at 9 bits, TH and TL kept; a still at 12
        Assert.True(Ds18b20.Configure(ref bus, b.Rom, 9));
        Assert.Equal([0x4B, 0x46, 0x1F], b.Scratchpad[2..5]);
        Assert.Equal(0x7F, a.Scratchpad[4]);

        // b's next conversion at 9 bits: its undefined bits come set, and are cleared
        a.Sixteenths = 405;
        b.Sixteenths = 401;
        Assert.True(Ds18b20.Start(ref bus, b.Rom));
        Assert.True(Ds18b20.Wait(ref bus, Ds18b20.Milliseconds(9)));
        Assert.True(Ds18b20.Temperature(ref bus, b.Rom, out second, out var bits));
        Assert.Equal((400, 9), (second, bits));
        Assert.True(Ds18b20.Temperature(ref bus, a.Rom, out first, out _));
        Assert.Equal(401, first);                                       // a did not convert again

        // a ROM on no device: no answer to MATCH ROM, the line reads 1s, the CRC refuses them
        Assert.False(Ds18b20.Temperature(ref bus, Rom(0x28, 9, 9, 9, 9, 9, 9), out _, out _));
        Assert.False(Ds18b20.Configure(ref bus, Rom(0x28, 9, 9, 9, 9, 9, 9), 10));
    }

    // ---- HX711 ----

    [Fact]
    public void Hx711_sign_extends_its_24_bits_and_chooses_the_next_gain_by_its_pulses()
    {
        // the datasheet's range: 0x800000 is the least, 0x7FFFFF the most
        Assert.Equal(-8_388_608, Hx711.SignExtend(0x800000));
        Assert.Equal(8_388_607, Hx711.SignExtend(0x7FFFFF));
        Assert.Equal(-1, Hx711.SignExtend(0xFFFFFF));
        Assert.Equal(0, Hx711.SignExtend(0));
        Assert.Equal(1, Hx711.SignExtend(1));
        Assert.Equal(-8_388_608, Hx711.SignExtend(0x1800000));          // bits above the 24 ignored

        // datasheet Table 3: 25 pulses channel A gain 128, 26 channel B gain 32, 27 channel A gain 64
        Assert.Equal([25, 26, 27, 25, 25], new[] { 128, 32, 64, 0, 100 }.Select(Hx711.Pulses));
    }

    [Fact]
    public void Hx711_works_out_units_from_the_offset_and_the_counts_a_unit()
    {
        // 100 g at 420 counts a gram, over an offset of 8000
        Assert.Equal(100, Hx711.ToUnits(50_000, 8_000, 420));
        Assert.Equal(-100, Hx711.ToUnits(-34_000, 8_000, 420));
        Assert.Equal(99, Hx711.ToUnits(49_999, 8_000, 420));           // cut off toward 0
        Assert.Equal(-99, Hx711.ToUnits(-33_999, 8_000, 420));
        Assert.Equal(42_000, Hx711.ToUnits(50_000, 8_000, 0));         // 0 counts as 1

        // the ends of the range, less the other end
        Assert.Equal(16_777_215, Hx711.ToUnits(8_388_607, -8_388_608, 1));

        // the setters keep what they are given
        var scale = default(Hx711);
        scale.Offset = 8_000;
        scale.CountsPerUnit = 420;
        Assert.Equal((8_000, 420), (scale.Offset, scale.CountsPerUnit));
    }

    // ---- IR NEC ----

    [Fact]
    public void NecDecoder_decodes_frames_of_Wokwis_remote()
    {
        // Wokwi's remote sends address 0: Power 162, Menu 226, Play 168, and the digits 0 to 9
        int[] commands = [162, 226, 168, 104, 48, 24, 122, 16, 56, 90, 66, 74, 82];
        var decoder = new NecDecoder();
        foreach (var command in commands)
        {
            Assert.Equal([NecResult.Frame], Feed(ref decoder, Frame(0x00, 0xFF, command)));
            Assert.Equal((0, command, false), (decoder.Address, decoder.Command, decoder.Extended));
            Assert.False(decoder.Receiving);
        }

        // an address of its own; and extended NEC, 16 bits of address with no inverse: 0x1234
        Assert.Equal([NecResult.Frame], Feed(ref decoder, Frame(0x5A, 0xA5, 7)));
        Assert.Equal((0x5A, 7, false), (decoder.Address, decoder.Command, decoder.Extended));
        Assert.Equal([NecResult.Frame], Feed(ref decoder, Frame(0x34, 0x12, 7)));
        Assert.Equal((0x1234, 7, true), (decoder.Address, decoder.Command, decoder.Extended));
    }

    [Fact]
    public void NecDecoder_repeats_the_last_frame_while_the_key_is_held_and_not_after_a_silence()
    {
        var decoder = new NecDecoder();

        // a repeat code with no frame before it
        Assert.Empty(Feed(ref decoder, Repeat()));

        // a frame, then repeat codes every 108 ms: 40.5 ms of silence after the frame, 96 ms after a repeat
        Assert.Equal([NecResult.Frame], Feed(ref decoder, Frame(0, 0xFF, 162)));
        Assert.Equal([NecResult.Repeat], Feed(ref decoder, [(false, 40_500), .. Repeat()]));
        Assert.Equal([NecResult.Repeat], Feed(ref decoder, [(false, 96_000), .. Repeat()]));
        Assert.Equal((0, 162), (decoder.Address, decoder.Command));

        // let go: a repeat after 200 ms of silence is not the key's
        Assert.Empty(Feed(ref decoder, [(false, 200_000), .. Repeat()]));

        // a restart keeps the last frame
        Assert.Equal([NecResult.Frame], Feed(ref decoder, Frame(0, 0xFF, 34)));
        decoder.Restart();
        Assert.Equal([NecResult.Repeat], Feed(ref decoder, [(false, 40_500), .. Repeat()]));
        Assert.Equal(34, decoder.Command);
    }

    [Fact]
    public void NecDecoder_takes_times_off_by_a_fifth_and_refuses_them_off_by_two_fifths()
    {
        foreach (var scale in new[] { 0.8, 0.9, 1.1, 1.2 })
        {
            var decoder = new NecDecoder();
            Assert.Equal([NecResult.Frame], Feed(ref decoder, Scaled(Frame(0, 0xFF, 162), scale)));
            Assert.Equal(162, decoder.Command);
            Assert.Equal([NecResult.Repeat], Feed(ref decoder, Scaled([(false, 40_500), .. Repeat()], scale)));
        }

        foreach (var scale in new[] { 0.6, 0.7, 1.3, 1.4 })
        {
            var decoder = new NecDecoder();
            Assert.Empty(Feed(ref decoder, Scaled(Frame(0, 0xFF, 162), scale)));
        }

        // a receiver's own error: bursts 100 us longer, spaces 100 us shorter
        var stretched = new NecDecoder();
        var frame = Frame(0, 0xFF, 162).Select(p => (p.Burst, p.Burst ? p.Microseconds + 100 : p.Microseconds - 100)).ToArray();
        Assert.Equal([NecResult.Frame], Feed(ref stretched, frame));
    }

    [Fact]
    public void NecDecoder_refuses_a_wrong_inverse_and_noise_and_finds_the_next_frame()
    {
        var decoder = new NecDecoder();

        // the command's inverse wrong: no frame
        var frame = Frame(0, 0xFF, 162);
        frame[^2] = (false, frame[^2].Microseconds == 562 ? 1687 : 562);   // the last bit, of the inverse
        Assert.Empty(Feed(ref decoder, frame));

        // noise: short bursts and spaces of no NEC length, then a frame
        (bool, int)[] noise = [(true, 120), (false, 3_000), (true, 4_000), (false, 900), (true, 300), (false, 12_000)];
        Assert.Equal([NecResult.Frame], Feed(ref decoder, [.. noise, .. Frame(0, 0xFF, 24)]));
        Assert.Equal(24, decoder.Command);

        // a burst of noise halfway through a frame spoils it; the frame after it decodes
        var spoiled = Frame(0, 0xFF, 16);
        spoiled[20] = (false, 3_000);
        Assert.Empty(Feed(ref decoder, spoiled));
        Assert.Equal([NecResult.Frame], Feed(ref decoder, [(false, 40_000), .. Frame(0, 0xFF, 56)]));
        Assert.Equal(56, decoder.Command);

        // a new leader in the middle of a frame starts again from it
        Assert.Equal([NecResult.Frame], Feed(ref decoder, [.. Frame(0, 0xFF, 90)[..30], (false, 30_000), .. Frame(0, 0xFF, 66)]));
        Assert.Equal(66, decoder.Command);
    }

    [Fact]
    public void IrNec_takes_nothing_from_the_pin_event_before_Watch_and_Watch_reaches_the_pin()
    {
        IrNec.OnPinChanged();                                          // no pin watched: nothing
        Assert.False(IrNec.TryRead(out var address, out var command, out var repeat));
        Assert.Equal((0, 0, false), (address, command, repeat));

        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => IrNec.Watch(15)).Message);
        IrNec.OnPinChanged();                                          // still none: Watch stopped at its first Pin call
        Assert.False(IrNec.TryRead(out _, out _, out _));
    }

    // ---- 4x4 keypad ----

    [Fact]
    public void Keypad_has_the_common_layout_and_decodes_one_key_or_several()
    {
        Assert.Equal("123A456B789C*0#D", string.Concat(Enumerable.Range(0, 16).Select(i => Keypad.Key(i / 4, i % 4))));
        Assert.Equal('\0', Keypad.Key(4, 0));
        Assert.Equal('\0', Keypad.Key(0, -1));

        Assert.Equal(0, Keypad.Decode(0, out var row, out var column));
        Assert.Equal((-1, -1), (row, column));
        for (var bit = 0; bit < 16; bit++)
        {
            Assert.Equal(1, Keypad.Decode(1u << bit, out row, out column));
            Assert.Equal((bit / 4, bit % 4), (row, column));
        }

        // two keys; and three corners of a rectangle (1, 2 and 4), whose fourth (5) then looks pressed too
        Assert.Equal(2, Keypad.Decode(0b1000_0000_0000_0001, out row, out column));
        Assert.Equal((-1, -1), (row, column));
        Assert.Equal(2, Keypad.Decode(Keys(0, 0) | Keys(0, 1) | Keys(1, 0) | Keys(1, 1), out _, out _));

        // the bits above 16 are no keys
        Assert.Equal(1, Keypad.Decode(0x1_0000 | Keys(3, 2), out row, out column));
        Assert.Equal((3, 2), (row, column));
        Assert.Equal(0, Keypad.Decode(0xFFFF_0000, out _, out _));
    }

    [Fact]
    public void Keypad_takes_a_key_after_10_ms_of_the_same_scans_and_not_its_bounces()
    {
        var pad = default(Keypad);
        var five = Keys(1, 1);

        // the contact bounces: 5, none, 5 within a few ms; nothing taken
        Assert.False(pad.Update(five, 1000));
        Assert.False(pad.Update(0, 1002));
        Assert.False(pad.Update(five, 1004));
        Assert.False(pad.Update(five, 1013));
        Assert.Equal('\0', pad.Pressed);

        // 10 ms of 5: taken, once
        Assert.True(pad.Update(five, 1014));
        Assert.Equal('5', pad.Pressed);
        Assert.False(pad.Update(five, 1050));
        Assert.Equal('5', pad.Pressed);

        // a second key with it: several, taken as no key once it lasts
        Assert.False(pad.Update(five | Keys(3, 3), 1060));
        Assert.True(pad.Update(five | Keys(3, 3), 1070));
        Assert.Equal('\0', pad.Pressed);

        // 'D' alone again; let go
        Assert.False(pad.Update(Keys(3, 3), 1080));
        Assert.True(pad.Update(Keys(3, 3), 1095));
        Assert.Equal('D', pad.Pressed);
        Assert.False(pad.Update(0, 1100));
        Assert.True(pad.Update(0, 1110));
        Assert.Equal('\0', pad.Pressed);

        // the clock going round (Environment.TickCount after 24.9 days)
        var round = default(Keypad);
        Assert.False(round.Update(Keys(0, 0), int.MaxValue - 4));
        Assert.True(round.Update(Keys(0, 0), int.MinValue + 6));
        Assert.Equal('1', round.Pressed);
    }

    // ---- the parts' shape ----

    [Fact]
    public void Each_part_is_a_struct_of_its_documented_size_that_reaches_the_pins_only_when_it_has_some()
    {
        Assert.Equal(
            [("Ultrasonic", 2), ("Dht", 12), ("OneWire", 3), ("OneWireSearch", 16), ("Ds18b20", 16), ("Hx711", 12),
                ("NecDecoder", 12), ("IrNec", 16), ("Keypad", 16)],
            new[] { typeof(Ultrasonic), typeof(Dht), typeof(OneWire), typeof(OneWireSearch), typeof(Ds18b20), typeof(Hx711),
                typeof(NecDecoder), typeof(IrNec), typeof(Keypad) }
                .Select(type => (type.Name, SizeOf(type))));

        // made with default: no pins, so nothing reaches ChipSharp.Hardware (which throws on .NET)
        Assert.Equal(0, default(Ultrasonic).Microseconds());
        Assert.Equal(0, default(Ultrasonic).Centimeters());
        Assert.False(default(Dht).Read());
        Assert.False(default(OneWire).Reset());
        var search = default(OneWireSearch);
        Assert.False(default(OneWire).Search(ref search, out _));
        Assert.False(default(Ds18b20).Read());
        Assert.False(default(Ds18b20).ConvertAndWait());
        var scale = default(Hx711);
        Assert.False(scale.Read(out var raw));
        Assert.Equal(0, raw);
        scale.Offset = 5;
        Assert.False(scale.Tare());
        Assert.Equal(5, scale.Offset);
        Assert.False(scale.Units(out _));
        Assert.False(default(IrNec).Receive(out _, out _, out _));
        var keys = default(Keypad);
        Assert.Equal(0u, keys.Scan());
        Assert.Equal('\0', keys.Read());

        // made with pins: the first call is the chip's
        foreach (var make in new Action[]
            { () => new Ultrasonic(14, 15), () => new Hx711(14, 15), () => new Keypad(2, 6) })
        {
            Assert.StartsWith("ChipSharp.Hardware.Pin.", Assert.Throws<PlatformNotSupportedException>(make).Message);
        }

        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Dht(15)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new OneWire(15)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new IrNec(15)).Message);
    }

    // ---- helpers ----

    /// <summary>The 1-Wire CRC bit by bit, as the DS18B20 datasheet's shift register (Figure 6) computes it.</summary>
    private static byte ReferenceMaxim(ReadOnlySpan<byte> bytes)
    {
        var crc = 0;
        foreach (var value in bytes)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                var mix = (crc ^ (value >> bit)) & 1;
                crc >>= 1;
                if (mix != 0)
                {
                    crc ^= 0x8C;
                }
            }
        }

        return (byte)crc;
    }

    /// <summary>A ROM of its family and 6 serial bytes, as they come on the bus, with its CRC as byte 7.</summary>
    private static ulong Rom(params byte[] seven)
    {
        byte[] id = [.. seven, Crc8.Maxim(seven)];
        return BinaryPrimitives.ReadUInt64LittleEndian(id);
    }

    /// <summary>A ROM with its bits the other way round: the order in which the search finds them.</summary>
    private static ulong Reversed(ulong rom)
    {
        var reversed = 0UL;
        for (var bit = 0; bit < 64; bit++)
        {
            reversed = reversed << 1 | (rom >> bit & 1);
        }

        return reversed;
    }

    /// <summary>Every ROM a search of <paramref name="bus"/> finds, until it says false.</summary>
    private static List<ulong> Search(ref FakeOneWire bus)
    {
        var found = new List<ulong>();
        var state = default(OneWireSearch);
        while (OneWire.Next(ref bus, ref state, out var rom))
        {
            Assert.True(found.Count < 100);
            found.Add(rom);
        }

        return found;
    }

    /// <summary>
    /// The five bytes a chip whose Pin.Read loop takes <paramref name="turn"/> us gets from a DHT that sends
    /// <paramref name="sent"/>: each bit a 50 us low and a 27 or 70 us high, counted in whole turns less the one the loop
    /// misses between phases, and decided with <see cref="Dht.Bit"/>, most significant first. Bit
    /// <paramref name="spoiled"/> (0 to 39; -1 none) loses 30 us of its low to an interrupt.
    /// </summary>
    private static byte[] Received(byte[] sent, double turn, int spoiled)
    {
        var five = new byte[5];
        var value = 0;
        for (var bit = 0; bit < 40; bit++)
        {
            var one = (sent[bit >> 3] >> (7 - (bit & 7)) & 1) != 0;
            var low = Math.Max(0, (int)((bit == spoiled ? 20 : 50) / turn) - 1);
            var high = Math.Max(0, (int)((one ? 70 : 27) / turn) - 1);
            value = value << 1 | Dht.Bit(low, high);
            if ((bit & 7) == 7)
            {
                five[bit >> 3] = (byte)value;
            }
        }

        return five;
    }

    /// <summary>An NEC frame as a receiver's output: the leader's burst and space, 32 bits least significant first, the last burst.</summary>
    private static (bool Burst, int Microseconds)[] Frame(int address, int second, int command)
    {
        var bits = (uint)(address | second << 8 | command << 16 | (~command & 0xFF) << 24);
        var frame = new List<(bool, int)> { (true, 9_000), (false, 4_500) };
        for (var bit = 0; bit < 32; bit++)
        {
            frame.Add((true, 562));
            frame.Add((false, (bits >> bit & 1) != 0 ? 1_687 : 562));
        }

        frame.Add((true, 562));
        return [.. frame];
    }

    /// <summary>An NEC repeat code: a 9 ms burst, a 2.25 ms space, a 562.5 us burst.</summary>
    private static (bool Burst, int Microseconds)[] Repeat() => [(true, 9_000), (false, 2_250), (true, 562)];

    private static (bool Burst, int Microseconds)[] Scaled((bool Burst, int Microseconds)[] phases, double scale) =>
        [.. phases.Select(p => (p.Burst, (int)(p.Microseconds * scale)))];

    /// <summary>What the decoder said of each phase, the Nones left out.</summary>
    private static List<NecResult> Feed(ref NecDecoder decoder, (bool Burst, int Microseconds)[] phases)
    {
        var results = new List<NecResult>();
        foreach (var (burst, microseconds) in phases)
        {
            var result = decoder.Feed(burst, microseconds);
            if (result != NecResult.None)
            {
                results.Add(result);
            }
        }

        return results;
    }

    /// <summary>A key's bit in a scan: 4 × row + column.</summary>
    private static uint Keys(int row, int column) => 1u << (row * 4 + column);

    private static int SizeOf(Type type) =>
        (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;
}
