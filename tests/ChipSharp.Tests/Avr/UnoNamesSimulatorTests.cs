using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The no-hex wave's helpers and names on the simulated Uno (avr8js, with the devices tools/avr-sim shares with
/// rp2040js), each transfer seen in the bus's log: I2c's register helpers (ReadByte and WriteByte, the 16- and 32-bit
/// values in either byte order, ReadRegisters) on the simulated MPU-6050, at an address that does not answer, and with an
/// empty span; Spi's WriteByte, ReadByte and TransferByte on a 23LC1024; the I2C parts' addresses by name (their
/// enums, their address pins high, Lcd.Open's defaults); the named flags (Segments, I2cMuxChannels); Bits and the
/// colours on an 8-bit chip with no heap.
/// </summary>
public sealed class UnoNamesSimulatorTests : IDisposable
{
    private const string Finished = "the program has finished";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [AvrSimulatorFact]
    public async Task I2cs_register_helpers_read_and_write_the_MPU_6050s_registers_in_either_byte_order()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "I2cHelpers", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            const int Bus = 0;
            I2c.Open(Bus, sda: 18, scl: 19, frequency: 100_000);
            var mpu = (int)Mpu6050Address.Ad0Low;
            Console.WriteLine(I2c.ReadByte(Bus, mpu, register: 117));
            Console.WriteLine(I2c.ReadByte(Bus, (int)Mpu6050Address.Ad0High, 117));
            Console.WriteLine(I2c.WriteByte(Bus, mpu, register: 107, value: 0));
            Console.WriteLine(I2c.TryReadInt16BigEndian(Bus, mpu, 59, out var x) ? x : 99999);
            Console.WriteLine(I2c.TryReadInt16BigEndian(Bus, mpu, 61, out var y) ? y : 99999);
            Console.WriteLine(I2c.ReadUInt16BigEndian(Bus, mpu, 61));
            Console.WriteLine(I2c.ReadUInt16LittleEndian(Bus, mpu, 59));
            Console.WriteLine(I2c.TryReadInt16LittleEndian(Bus, mpu, 61, out var z) ? z : 99999);
            Console.WriteLine(I2c.WriteUInt16BigEndian(Bus, mpu, 19, 4660));
            Console.WriteLine(I2c.ReadUInt16BigEndian(Bus, mpu, 19));
            Console.WriteLine(I2c.WriteUInt16LittleEndian(Bus, mpu, 19, 4660));
            Console.WriteLine(I2c.ReadUInt16BigEndian(Bus, mpu, 19));
            Console.WriteLine(I2c.WriteUInt32LittleEndian(Bus, mpu, 19, 16909060u));
            Console.WriteLine(I2c.TryReadUInt32LittleEndian(Bus, mpu, 19, out var l) ? l : 0u);
            Console.WriteLine(I2c.TryReadUInt32BigEndian(Bus, mpu, 19, out var b) ? b : 0u);
            Console.WriteLine(I2c.WriteUInt32BigEndian(Bus, mpu, 19, 16909060u));
            Console.WriteLine(I2c.TryReadUInt32BigEndian(Bus, mpu, 19, out var b2) ? b2 : 0u);
            Span<byte> m = stackalloc byte[6];
            Console.WriteLine(I2c.ReadRegisters(Bus, mpu, 59, m));
            for (var i = 0; i < m.Length; i++)
            {
                Console.Write(m[i]);
                Console.Write(i < m.Length - 1 ? ' ' : '\n');
            }

            Console.WriteLine(I2c.WriteByte(Bus, mpu, (byte)117));
            Console.WriteLine(I2c.ReadByte(Bus, mpu));
            Console.WriteLine(I2c.TryReadInt16BigEndian(Bus, (int)Mpu6050Address.Ad0High, 59, out var none) ? 1 : none);
            Console.WriteLine(I2c.ReadRegisters(Bus, (int)Mpu6050Address.Ad0High, 59, m));
            Console.WriteLine(I2c.ReadRegisters(Bus, mpu, 59, default));
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000, "--i2c", "0:0x68=mpu6050");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(Finished, run.Stopped);
        Assert.Equal(string.Join("\r\n",
            "104", "-1", "True", "8192", "-4096", "61440", "32", "240", "True", "4660", "True", "13330", "True", "16909060",
            "67305985", "True", "16909060", "True") + "\r\n32 0 240 0 64 0\n" + string.Join("\r\n", "True", "104", "0",
            "False", "False") + "\r\n", Encoding.ASCII.GetString(run.Usart0));

        // each helper's transfer: the register, then its bytes in the order asked for; nothing at 0x69; an empty span
        // sends nothing
        var transfers = run.After("I2C0 0x6").Where(line => line.StartsWith("I2C0 0x6", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            [
                "I2C0 0x68 write 75, read 68",
                "I2C0 0x69 write: no answer",
                "I2C0 0x68 write 6b 00",
                "I2C0 0x68 write 3b, read 20 00",
                "I2C0 0x68 write 3d, read f0 00",
                "I2C0 0x68 write 3d, read f0 00",
                "I2C0 0x68 write 3b, read 20 00",
                "I2C0 0x68 write 3d, read f0 00",
                "I2C0 0x68 write 13 12 34",
                "I2C0 0x68 write 13, read 12 34",
                "I2C0 0x68 write 13 34 12",
                "I2C0 0x68 write 13, read 34 12",
                "I2C0 0x68 write 13 04 03 02 01",
                "I2C0 0x68 write 13, read 04 03 02 01",
                "I2C0 0x68 write 13, read 04 03 02 01",
                "I2C0 0x68 write 13 01 02 03 04",
                "I2C0 0x68 write 13, read 01 02 03 04",
                "I2C0 0x68 write 3b, read 20 00 f0 00 40 00",
                "I2C0 0x68 write 75",
                "I2C0 0x68 read 68",
                "I2C0 0x69 write: no answer",
                "I2C0 0x69 write: no answer",
            ],
            transfers);
    }

    [AvrSimulatorFact]
    public async Task Spis_byte_helpers_write_and_read_a_23LC1024_one_byte_at_a_time()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "SpiHelpers", """
            using System;
            using ChipSharp.Hardware;

            const int Bus = 0;
            const int Cs = 10;
            Pin.Write(Cs, true);
            Pin.Output(Cs);
            Spi.Open(Bus, sck: 13, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
            Pin.Write(Cs, false);
            Spi.WriteByte(Bus, 2);
            Spi.WriteByte(Bus, 0);
            Spi.WriteByte(Bus, 0);
            Spi.WriteByte(Bus, 5);
            Spi.WriteByte(Bus, 42);
            Spi.WriteByte(Bus, 43);
            Pin.Write(Cs, true);
            Pin.Write(Cs, false);
            Spi.WriteByte(Bus, 3);
            Spi.WriteByte(Bus, 0);
            Spi.WriteByte(Bus, 0);
            Spi.WriteByte(Bus, 5);
            Console.WriteLine(Spi.ReadByte(Bus));
            Console.WriteLine(Spi.TransferByte(Bus, 0));
            Pin.Write(Cs, true);
            """);

        var run = await AvrSimulator.RunAsync(program.Hex, 500, "--spi", "0=23lc1024@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("42\r\n43\r\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Contains("SPI0 23LC1024 write 0x000005, 2 bytes", run.After("SPI0"));
    }

    [AvrSimulatorFact]
    public async Task The_I2C_parts_take_the_addresses_their_names_and_address_pins_say()
    {
        // nothing on the bus but an LCD at 0x27 and an FRAM at 0x70 that takes the multiplexer's byte: each part's first
        // transfer shows the address it was made with
        var program = UnoProgram.BuildCSharp(_scratch, "Addresses", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
            new Pcf8574(0, AddressPins.A0).Open();                                                   // 0x21
            new Pcf8574(0, AddressPins.None, Pcf8574Chip.Pcf8574A).Open();                           // 0x38
            new Pcf8574(0, AddressPins.A0 | AddressPins.A1 | AddressPins.A2, Pcf8574Chip.Pcf8574A).Open();   // 0x3f
            new Mcp23017(0, AddressPins.A0 | AddressPins.A1).Open();                                 // 0x23
            new Pca9685(0, AddressPins.A5).Open();                                                   // 0x60
            new At24c(0, AddressPins.A0 | AddressPins.A1 | AddressPins.A2).Open();                   // 0x57
            new Ina219(0, Ina219Pin.Vs, Ina219Pin.Vs).Open();                                        // 0x45
            new Ina219(0, Ina219Pin.Scl, Ina219Pin.Scl).Open();                                      // 0x4f
            new Ina219(0, Ina219Pin.Gnd, Ina219Pin.Gnd).Open();                                      // 0x40
            new Ads1115(0, Ads1115Address.Vdd).Open();                                               // 0x49
            new Bme280(0, Bme280Address.SdoHigh).Open();                                             // 0x77
            new Mpu6050(0, Mpu6050Address.Ad0High).Open();                                           // 0x69
            new Sht31(0, Sht31Address.AddrHigh).Open();                                              // 0x45
            new Bh1750(0, Bh1750Address.AddrHigh).Open();                                            // 0x5c
            new Ssd1306(0, Ssd1306Address.Sa0High, height: 32).Open();                               // 0x3d
            Console.WriteLine(new I2cMux(0, AddressPins.A2).Address);                                 // 0x74
            Console.WriteLine(new I2cMux(0, AddressPins.A0 | AddressPins.A1, I2cMuxChip.Pca9545a).Address);   // 0x73
            Console.WriteLine(new I2cMux(0, AddressPins.A2, I2cMuxChip.Pca9545a).Address);           // none: the PCA9545A has A0 and A1
            var mux = new I2cMux(0);
            Console.WriteLine(mux.Connect(I2cMuxChannels.Channel0 | I2cMuxChannels.Channel3));
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000, "--i2c", "0:0x70=mb85rc04");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("116\r\n115\r\n0\r\nTrue\r\n", Encoding.ASCII.GetString(run.Usart0));
        var addresses = run.After("I2C0 0x").Where(line => line.StartsWith("I2C0 0x", StringComparison.Ordinal))
            .Select(line => line[5..9]).Distinct().ToList();
        Assert.Equal(["0x21", "0x38", "0x3f", "0x23", "0x60", "0x57", "0x45", "0x4f", "0x40", "0x49", "0x77", "0x69", "0x5c",
            "0x3d", "0x70"], addresses);
        Assert.Contains("I2C0 0x70 write 09", run.After("I2C0 0x70"));
    }

    [AvrSimulatorFact]
    public async Task Lcd_Open_with_its_defaults_sends_what_it_sends_given_0x27_16_and_2_and_the_PCF8574A_is_0x3F()
    {
        var named = await LcdTransfersAsync("Named", "Lcd.Open(0)", "0:0x27=lcd1602");
        var numbers = await LcdTransfersAsync("Numbers", "Lcd.Open(0, 0x27, 16, 2)", "0:0x27=lcd1602");
        var other = await LcdTransfersAsync("Pcf8574A", "Lcd.Open(0, LcdAddress.Pcf8574A, 20, 4)", "0:0x3f=lcd2004");

        Assert.NotEmpty(named);
        Assert.Equal(numbers, named);
        Assert.All(named, line => Assert.StartsWith("I2C0 0x27 ", line, StringComparison.Ordinal));
        Assert.NotEmpty(other);
        Assert.All(other, line => Assert.StartsWith("I2C0 0x3f ", line, StringComparison.Ordinal));
    }

    [AvrSimulatorFact]
    public async Task A_seven_segment_display_given_its_segments_by_name_lights_what_their_number_lights()
    {
        // a 1 (segments B and C) on a display on D2-D8 (A to G, no DP): the same pins high either way, the others low
        var named = await SegmentPinsAsync("Named", "display.Write(Segments.B | Segments.C);");
        var number = await SegmentPinsAsync("Number", "display.Write(6);");

        Assert.Equal(number, named);
        Assert.Equal(["D2 low", "D3 high", "D4 high", "D5 low", "D6 low", "D7 low", "D8 low", "D9 none"], named);
    }

    [AvrSimulatorFact]
    public async Task Bits_and_the_colours_print_on_the_Uno_what_dotnet_prints()
    {
        // NamesProgramTests' values without the text they build (the Uno has no heap): each on a line of its own
        var program = UnoProgram.BuildCSharp(_scratch, "UnoNames", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Console.WriteLine(Bits.IsSet(128, 7));
            Console.WriteLine(Bits.With(0, 2, true));
            Console.WriteLine(Bits.With(255, 0, false));
            Console.WriteLine(Bits.Mask(8));
            Console.WriteLine(Bits.Mask(0));
            Console.WriteLine(Bits.Mask(32));
            Console.WriteLine(Bits.Field(96, 5, 2));
            Console.WriteLine(Bits.WithField(0, 5, 2, 3));
            Console.WriteLine(Bits.LowByte(1500));
            Console.WriteLine(Bits.HighByte(1500));
            Console.WriteLine(Bits.ByteAt(3232235818u, 3));
            Console.WriteLine(Bits.Word(5, 220));
            Rgb magenta = new Hsv(300);
            Console.WriteLine(magenta.Red * 65536 + magenta.Green * 256 + magenta.Blue);
            Console.WriteLine(((Rgb)Color.Coral).ToHsv().Hue);
            Console.WriteLine(new Rgb(255, 0, 0).ToRgb565());
            Console.WriteLine(new Rgb(300, -5, 128).Scale(127).Red);
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\n4\r\n254\r\n255\r\n0\r\n-1\r\n3\r\n96\r\n220\r\n5\r\n192\r\n1500\r\n16711935\r\n16\r\n63488\r\n127\r\n",
            Encoding.ASCII.GetString(run.Usart0));
    }

    /// <summary>The last state of D2 to D9 after a seven-segment display on them runs <paramref name="write"/>.</summary>
    private async Task<List<string>> SegmentPinsAsync(string name, string write)
    {
        var program = UnoProgram.BuildCSharp(Path.Combine(_scratch, name), name, $$"""
            using ChipSharp.Components;

            var display = new SevenSegment(firstPin: 2);
            {{write}}
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 100);

        Assert.True(run.ExitCode == 0, run.ToString());
        return
        [
            .. ((string[])["D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9"])
                .Select(pin => $"{pin} {run.Pins.LastOrDefault(change => change.Pin == pin)?.State ?? "none"}"),
        ];
    }

    /// <summary>The I2C transfers of a program that opens the I2C bus and runs <paramref name="open"/>, with <paramref name="device"/>.</summary>
    private async Task<List<string>> LcdTransfersAsync(string name, string open, string device)
    {
        var program = UnoProgram.BuildCSharp(Path.Combine(_scratch, name), name, $$"""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
            Console.WriteLine({{open}});
            """, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 1000, "--i2c", device);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\n", Encoding.ASCII.GetString(run.Usart0));
        return [.. run.After("I2C0 0x").Where(line => line.StartsWith("I2C0 0x", StringComparison.Ordinal))];
    }
}
