using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack A's 17 I2C parts (wave 3) on .NET: their decoding and set-up arithmetic, public static methods that never reach
/// ChipSharp.Hardware, against the datasheets' worked examples and values worked out with them (the LM75's and MCP9808's
/// temperatures, the INA226's calibration and power, the VL53L0X's timeouts and its 80 tuning writes, the compasses'
/// heading, the PCF8563's registers, the BMP180's compensation, the APDS-9960's swipe, the heart-beat finder); their shape
/// (structs, Open and Read before Open, which does nothing: no transfer, false or -1); and the check's hints for the
/// numbers their addresses have names for. Runs on the simulated Pico are <see cref="PackAPartsProgramTests"/>.
/// </summary>
public sealed class PackAPartsLogicTests
{
    [Theory]
    [InlineData(0x7E20, 12612)]    // +126.125 C, cut toward 0
    [InlineData(0xC920, -5487)]    // -54.875 C
    [InlineData(0x1900, 2500)]
    [InlineData(0x0000, 0)]
    [InlineData(0xFF80, -50)]      // -0.5 C
    public void Lm75_turns_its_register_into_hundredths_of_a_degree(int register, int hundredths)
    {
        Assert.Equal(hundredths, Lm75.ToCelsiusHundredths(register));
    }

    [Theory]
    [InlineData(0xC194, 404, 2525)]    // the alert bits (15-13) left out: +25.25 C
    [InlineData(0x1FF0, -16, -100)]    // the sign bit (12): -1.0 C
    [InlineData(0x0190, 400, 2500)]
    [InlineData(0x1000, -4096, -25600)]
    public void Mcp9808_takes_13_signed_bits_of_sixteenths_of_a_degree(int register, int sixteenths, int hundredths)
    {
        Assert.Equal(sixteenths, Mcp9808.ToCelsiusSixteenths(register));
        Assert.Equal(hundredths, Mcp9808.ToCelsiusHundredths(sixteenths));
    }

    [Fact]
    public void Ina226_has_the_datasheets_calibration_and_power_and_its_voltages_and_current()
    {
        Assert.Equal(2560, Ina226.Calibration(1000, 2));       // the datasheet's example (6.5)
        Assert.Equal(1024, Ina226.Calibration(50, 100));
        Assert.Equal(0x7FFF, Ina226.Calibration(1, 1));         // at most 32767
        Assert.Equal(119800, Ina226.ToMilliwatts(4792, 1000));  // the datasheet's example
        Assert.Equal(3000, Ina226.ToMilliwatts(2400, 50));
        Assert.Equal(11980, Ina226.ToBusMillivolts(9584));
        Assert.Equal((25000, -25000), (Ina226.ToShuntMicrovolts(10000), Ina226.ToShuntMicrovolts(-10000 & 0xFFFF)));
        Assert.Equal(250, Ina226.ToMilliamps(5000, 50));
        Assert.Equal((0x4127, 0x4527), (Ina226.Configuration(Ina226Averaging.One), Ina226.Configuration(Ina226Averaging.Sixteen)));
        Assert.Equal((50, 500), (Ina226.CurrentLsbMicroamps(800), Ina226.CurrentLsbMicroamps(10000)));
    }

    [Theory]
    [InlineData(578, 0x0290)]
    [InlineData(593, 0x0294)]
    [InlineData(509, 0x01FE)]
    [InlineData(1, 0x0000)]
    [InlineData(0, 0x0000)]
    public void Vl53l0x_encodes_a_timeout_as_ST_does_and_decodes_it_back_within_its_halvings(int periods, int register)
    {
        Assert.Equal(register, Vl53l0x.EncodeTimeout(periods));
        if (periods > 0)
        {
            Assert.InRange(periods - Vl53l0x.DecodeTimeout(register), 0, (1 << (register >> 8)) - 1);
        }
    }

    [Fact]
    public void Vl53l0xs_tuning_is_80_register_writes_with_both_notices_kept()
    {
        var settings = TuningSettings();
        Assert.Equal(160, settings.Length);   // register, value: 80 pairs
        Assert.Equal([0xFF, 0x01, 0x00, 0x00], settings[..4]);        // ST's first writes and its last (Pololu's VL53L0X.cpp)
        Assert.Equal([0xFF, 0x00, 0x80, 0x00], settings[^4..]);
        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Components", "Vl53l0xTuning.cs"));
        Assert.Contains("Copyright (c) 2017-2022 Pololu Corporation.", source, StringComparison.Ordinal);
        Assert.Contains("Copyright © 2016, STMicroelectronics International N.V.", source, StringComparison.Ordinal);
        var notices = File.ReadAllText(Path.Combine(Repository.Root, "THIRD-PARTY-NOTICES.txt"));
        Assert.Contains("19. STMicroelectronics' VL53L0X API and Pololu's vl53l0x-arduino", notices, StringComparison.Ordinal);
        Assert.Contains("src/ChipSharp.Components/Vl53l0xTuning.cs", notices, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1200, -900, 3233)]   // 323.13 degrees
    [InlineData(100, 0, 0)]
    [InlineData(0, 100, 900)]
    [InlineData(-100, 0, 1800)]
    [InlineData(0, -100, 2700)]
    [InlineData(100, 100, 450)]
    [InlineData(0, 0, 0)]
    [InlineData(-32768, -32768, 2250)]
    public void A_compass_heading_is_atan2_in_tenths_of_a_degree_within_0_3_degrees(int x, int y, int tenths)
    {
        Assert.Equal(tenths, Qmc5883l.Heading(x, y));
        Assert.Equal(tenths, Hmc5883l.Heading(x, y));
    }

    [Fact]
    public void A_compass_heading_is_within_three_tenths_of_atan2_all_round()
    {
        for (var degrees = 0; degrees < 3600; degrees += 7)
        {
            var angle = degrees / 10.0 * Math.PI / 180;
            var (x, y) = ((int)Math.Round(20000 * Math.Cos(angle)), (int)Math.Round(20000 * Math.Sin(angle)));
            var exact = (Math.Atan2(y, x) * 1800 / Math.PI + 3600) % 3600;
            var difference = Math.Abs(Qmc5883l.Heading(x, y) - exact);
            Assert.True(Math.Min(difference, 3600 - difference) <= 3, $"({x}, {y}): {Qmc5883l.Heading(x, y)} for {exact:0.0}");
        }
    }

    [Fact]
    public void Pcf8563_keeps_a_time_in_seven_BCD_registers_with_the_weekday_from_0_and_the_century_bit()
    {
        var registers = new byte[7];

        Pcf8563.ToRegisters(new DateTime(2026, 12, 22, 18, 34, 56), registers);
        Assert.Equal([0x56, 0x34, 0x18, 0x22, 0x02, 0x12, 0x26], registers);   // a Tuesday
        Assert.Equal(new DateTime(2026, 12, 22, 18, 34, 56), Pcf8563.FromRegisters(registers));

        Pcf8563.ToRegisters(new DateTime(2027, 1, 3, 0, 0, 0), registers);   // a Sunday: weekday 0
        Assert.Equal([0x00, 0x00, 0x00, 0x03, 0x00, 0x01, 0x27], registers);
        Pcf8563.ToRegisters(new DateTime(2100, 3, 1, 12, 0, 0), registers);  // the C bit for 2100
        Assert.Equal(0x83, registers[5]);
        Assert.Equal(new DateTime(2100, 3, 1, 12, 0, 0), Pcf8563.FromRegisters(registers));
        // VL (the clock stopped) is not part of the time; registers that are no time read as none
        Assert.Equal(new DateTime(2026, 12, 22, 18, 34, 56), Pcf8563.FromRegisters([0xD6, 0x34, 0x18, 0x22, 0x02, 0x12, 0x26]));
        Assert.Equal(default, Pcf8563.FromRegisters([0x61, 0x34, 0x18, 0x22, 0x02, 0x12, 0x26]));

        var alarm = new byte[4];
        Pcf8563.AlarmRegisters(7, 30, alarm);
        Assert.Equal([0x30, 0x07, 0x80, 0x80], alarm);
    }

    [Fact]
    public void Bmp180_gives_the_datasheets_example_15_0_C_and_69964_Pa()
    {
        // the data sheet's calibration (section 3.5): AC1 408 ... MD 2868, its words big-endian from 0xAA
        short[] words = [408, -72, -14383, unchecked((short)32741), unchecked((short)32757), 23153, 6190, 4, -32768, -8711, 2868];
        var bytes = words.SelectMany(word => new[] { (byte)(word >> 8), (byte)word }).ToArray();
        var calibration = new Bmp180Calibration(bytes);

        Assert.Equal((408, -72, -14383, 32741, 32757, 23153), ((int)calibration.Ac1, (int)calibration.Ac2, (int)calibration.Ac3,
            (int)calibration.Ac4, (int)calibration.Ac5, (int)calibration.Ac6));
        Assert.Equal(150, Bmp180.CompensateTemperature(27898, calibration, out var b5));
        Assert.Equal(2400, b5);
        Assert.Equal(69964, Bmp180.CompensatePressure(23843, b5, 0, calibration));
        Assert.Equal([5, 8, 14, 26], new[] { Bmp180Mode.UltraLowPower, Bmp180Mode.Standard, Bmp180Mode.HighResolution,
            Bmp180Mode.UltraHighResolution }.Select(Bmp180.WaitMilliseconds));
        // no calibration (a part that is not there): no reading
        var none = new Bmp180Calibration(new byte[22]);
        Assert.Equal(int.MinValue, Bmp180.CompensateTemperature(27898, none, out _));
    }

    [Theory]
    [InlineData(-400, 10, 1000, Apds9960Gesture.Up)]
    [InlineData(400, 10, 1000, Apds9960Gesture.Down)]
    [InlineData(10, -400, 1000, Apds9960Gesture.Left)]
    [InlineData(10, 400, 1000, Apds9960Gesture.Right)]
    [InlineData(200, 200, 1000, Apds9960Gesture.Down)]    // a tie goes to up-down
    [InlineData(124, 0, 1000, Apds9960Gesture.None)]      // below an eighth of the light
    [InlineData(125, 0, 1000, Apds9960Gesture.Down)]
    [InlineData(0, 0, 0, Apds9960Gesture.None)]
    public void Apds9960_takes_the_larger_swipe_when_it_is_an_eighth_of_the_light(int upDown, int leftRight, int total,
        Apds9960Gesture gesture)
    {
        Assert.Equal(gesture, Apds9960.Direction(upDown, leftRight, total));
    }

    [Fact]
    public void A_new_HeartBeat_counts_100_samples_a_second_and_finds_a_72_a_minute_pulse()
    {
        var made = new HeartBeat();
        var hundred = new HeartBeat(100);
        var fifty = new HeartBeat(50);
        var beats = 0;
        for (var sample = 0; sample < 1000; sample++)
        {
            // 72 a minute at 100 samples a second: a beat each 83.3 samples, on a finger's level
            var value = 100000 + (int)(400 * Math.Sin(2 * Math.PI * sample * 72 / 6000.0));
            beats += made.Add(value) ? 1 : 0;
            hundred.Add(value);
            fifty.Add(value);
        }

        Assert.True(made.Finger);
        Assert.InRange(beats, 11, 13);
        Assert.InRange(made.BeatsPerMinute, 70, 74);
        Assert.Equal(hundred.BeatsPerMinute, made.BeatsPerMinute);
        Assert.InRange(fifty.BeatsPerMinute, 35, 37);    // told 50 a second: half
        Assert.False(made.Add(10000));                   // no finger: started over
        Assert.Equal((false, 0), (made.Finger, made.BeatsPerMinute));
        Assert.Equal(20, Unsafe.SizeOf<HeartBeat>());
    }

    [Fact]
    public void Max30102_takes_a_samples_18_bits_from_its_three_bytes()
    {
        Assert.Equal(0x3FFFF, Max30102.ToSample(0xFF, 0xFF, 0xFF));
        Assert.Equal(0x12345, Max30102.ToSample(0x01, 0x23, 0x45));
        Assert.Equal(0x23456, Max30102.ToSample(0xC2, 0x34, 0x56));
    }

    [Fact]
    public void Each_part_is_a_struct_whose_Read_before_Open_does_nothing_and_says_so()
    {
        // each would reach I2c, which runs on a chip only, at its first transfer: before Open there is none
        Assert.False(new Qmc5883l(0).Read());
        Assert.False(new Hmc5883l(0).Read());
        Assert.False(new Adxl345(0).Read());
        Assert.False(new Ina226(0).Read());
        Assert.False(new Max17048(0).Read());
        Assert.False(new Mcp9808(0).Read());
        Assert.False(new Lm75(0).Read());
        Assert.False(new Lm75(0).Sleep());
        Assert.False(new Sht4x(0).Read());
        Assert.False(new Bmp180(0).Read());
        Assert.False(new Vl53l0x(0).Read());
        Assert.False(new Max30102(0).Read());
        Assert.Equal(-1, new Max30102(0).Available());
        Assert.Equal(-1, new Max30102(0).Read(new int[4], new int[4]));
        Assert.False(new Apds9960(0).Read());
        Assert.Equal(Apds9960Gesture.None, new Apds9960(0).ReadGesture());
        Assert.False(new Tcs34725(0).Read());
        Assert.Equal(-1, new Mpr121(0).Read());
        Assert.False(new Mcp4725(0).Write(2048));
        Assert.Equal(-1, new Mcp4725(0).Read());
        // the PCF8575 has no Open of its own to wait for: as the PCF8574, a Read reads the chip (-1 with nothing there)
        // structs, and their addresses as the datasheets have them
        foreach (var type in new[] { typeof(Qmc5883l), typeof(Hmc5883l), typeof(Adxl345), typeof(Ina226), typeof(Max17048),
            typeof(Mcp9808), typeof(Lm75), typeof(Sht4x), typeof(Bmp180), typeof(Vl53l0x), typeof(Max30102), typeof(Apds9960),
            typeof(Tcs34725), typeof(Mpr121), typeof(Mcp4725), typeof(Pcf8575) })
        {
            Assert.True(type.IsValueType, type.Name);
        }

        Assert.True(typeof(Pcf8563).IsAbstract && typeof(Pcf8563).IsSealed);   // static, as the DS3231
        Assert.Equal([0x0D, 0x1E, 0x53, 0x40, 0x36, 0x18, 0x48, 0x44, 0x77, 0x29, 0x57, 0x39, 0x29, 0x5A, 0x51, 0x60, 0x20],
            new[] { Qmc5883l.Address, Hmc5883l.Address, Adxl345.Address, Ina226.Address, Max17048.Address, Mcp9808.Address,
                Lm75.Address, Sht4x.Address, Bmp180.Address, Vl53l0x.Address, Max30102.Address, Apds9960.Address,
                Tcs34725.Address, Mpr121.Address, Pcf8563.Address, Mcp4725.Address, Pcf8575.Address });
    }

    [Fact]
    public void The_check_names_the_pack_A_addresses_that_have_names()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using ChipSharp.Components;

            class Program
            {
                static void Main()
                {
                    var a = new Adxl345(0, 0x1D);     // Adxl345Address.AltHigh
                    var b = new Mpr121(0, 0x5B);      // Mpr121Address.Vdd
                    var c = new Sht4x(0, 0x45);       // Sht4xAddress.Bd1b
                    var d = new Lm75(0, 0x4F);        // A0, A1 and A2 high
                    var e = new Mcp9808(0, 0x19);     // A0 high
                    var f = new Pcf8575(0, 0x22);     // A1 high
                    var g = new Mcp4725(0, 0x63);     // the MCP4725A1's, A0 high
                    var h = new Ina226(0, 0x41);      // A0 to VS
                    var i = new Adxl345(0, 0x53);     // none: the default's value
                    a.Open(); b.Open(); c.Open(); d.Open(); e.Open(); f.Open(); g.Open(); h.Open(); i.Open();
                }
            }
            """));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Equal([
            "0x1D is Adxl345Address.AltHigh: 1 place in Program.Main() (IL_*). Pass Adxl345Address.AltHigh in its place.",
            "0x5B is Mpr121Address.Vdd: 1 place in Program.Main() (IL_*). Pass Mpr121Address.Vdd in its place.",
            "0x45 is Sht4xAddress.Bd1b: 1 place in Program.Main() (IL_*). Pass Sht4xAddress.Bd1b in its place.",
            "0x4F is the LM75's address with A0, A1 and A2 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A0 | " +
                "AddressPins.A1 | AddressPins.A2 in its place.",
            "0x19 is the MCP9808's address with A0 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A0 in its place.",
            "0x22 is the PCF8575's address with A1 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A1 in its place.",
            "0x63 is the MCP4725A1's address with A0 high: 1 place in Program.Main() (IL_*). Pass AddressPins.A0, " +
                "Mcp4725Chip.Mcp4725A1 in its place.",
            "0x41 is the INA226's address with A0 to VS and A1 to GND: 1 place in Program.Main() (IL_*). Pass a0: Ina219Pin.Vs, " +
                "a1: Ina219Pin.Gnd in its place.",   // the INA226's pin is VS: it has no VS+
        ], analysis.HintGroups.Select(group => System.Text.RegularExpressions.Regex.Replace(group.Line, @"IL_[0-9a-f]{4}", "IL_*")));
    }

    // the tuning's bytes as Vl53l0xTuning.Settings lists them (an internal class of ChipSharp.Components: read from its file)
    private static byte[] TuningSettings()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Components", "Vl53l0xTuning.cs"));
        var list = source[source.IndexOf("Settings =>", StringComparison.Ordinal)..];
        list = list[..list.IndexOf("];", StringComparison.Ordinal)];
        return [.. System.Text.RegularExpressions.Regex.Matches(list, "0x([0-9A-F]{2})")
            .Select(match => Convert.ToByte(match.Groups[1].Value, 16))];
    }

    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "PackA");
        return IlAssembly.Load(bytes, "PackA.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
