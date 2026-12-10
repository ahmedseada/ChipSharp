using System.Text;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32's peripherals (src/ChipSharp.Runtime.Esp32, wave 2) where they go past the conformance suite's cases, in
/// chipsim's esp32, whose models (EspUart for UART1 and UART2, EspLedc, EspI2c, EspSpi, EspSarAdc) follow the TRM v5 and
/// reach the pins through its GPIO matrix model: UART1 and UART2 through the matrix both ways and the uart event of bytes
/// that waited; the LEDC's low-speed group (its update bits) once the four high-speed timers are taken, a servo's pulse,
/// the ninth frequency refused; SPI3 on its own IO MUX pins at 40 MHz and SPI2 through the matrix held to 20 MHz, and a
/// transfer longer than the 64-byte buffer; an I2C device that holds the clock, after which the bus recovers, and a write
/// and a read longer than the 32-byte FIFO; ADC1 and ADC2 at 12 dB; what chipsharp check refuses; and what a program links.
/// </summary>
public sealed class Esp32PeripheralTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void Uart1_and_Uart2_send_and_receive_through_the_GPIO_matrix_and_bytes_that_waited_run_the_uart_event_at_Watch()
    {
        var elf = Build("Uarts", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 27, rx: 26, baud: 115_200);
            Uart.Open(2, tx: 25, rx: 4, baud: 9600);
            Uart.Write(1, "one\n"u8);
            Uart.Write(2, "two\n"u8);
            while (Uart.Available(1) < 3 || Uart.Available(2) < 3)
            {
            }

            Span<byte> bytes = stackalloc byte[3];
            Uart.Read(1, bytes);
            for (var i = 0; i < 3; i++)
            {
                Uart.WriteByte(1, (byte)(bytes[i] + 1));
            }

            Uart.Watch(2);
            while (Echo.Count < 3)
            {
            }

            Console.WriteLine("done");

            static class Echo
            {
                public static volatile int Count;

                [Interrupt(Event.Uart)]
                static void Arrived()
                {
                    var next = Uart.ReadByte(2);
                    while (next >= 0)
                    {
                        Uart.WriteByte(2, (byte)(next - 1));
                        Count++;
                        next = Uart.ReadByte(2);
                    }
                }
            }
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp32",
            Image = elf,
            Milliseconds = 200,
            Sends = [new SerialSend("abc"u8.ToArray(), 5, "UART1"), new SerialSend("xyz"u8.ToArray(), 5, "UART2")],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.SerialOf("UART0")));
        Assert.Equal("one\nbcd", Encoding.ASCII.GetString(run.SerialOf("UART1")));
        Assert.Equal("two\nwxy", Encoding.ASCII.GetString(run.SerialOf("UART2")));
        // 115200 baud's divider at 40 MHz, 347 and 3/16 (the ROM's), is 115212 baud
        Assert.Contains("UART1 baud 115212", run.After("UART1 baud"));
        Assert.Contains("UART2 baud 9600", run.After("UART2 baud"));
        // the TX pins driven (idle high) through the matrix, the RX pins inputs
        Assert.Equal("high", run.Pins.Last(p => p.Pin == "GPIO27").State);
        Assert.Equal("high", run.Pins.Last(p => p.Pin == "GPIO25").State);
    }

    [XtensaFact]
    public void A_fifth_frequency_takes_a_low_speed_timer_with_its_update_bits_and_a_servo_pulse_and_a_duty_come_out_as_asked()
    {
        var elf = Build("PwmGroups", """
            using ChipSharp.Hardware;

            // the four high-speed timers, one frequency each
            Pwm.Output(12, 1000);
            Pwm.Output(13, 2000);
            Pwm.Output(14, 4000);
            Pwm.Output(15, 5000);
            Pwm.Duty(12, 0.5);
            Pwm.Duty(15, 0.25);
            // a fifth frequency: a low-speed timer and channel, which take their settings with PARA_UP
            Pwm.Output(16, 50);
            Pwm.PulseMicroseconds(16, 1500);
            // the same frequency as GPIO13's: its timer, another high-speed channel
            Pwm.Output(17, 2000);
            Pwm.Duty(17, 1.0);
            Timing.DelayMilliseconds(100);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 300 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(run.After("GPIO12 PWM"), line => line.Contains("1000.00 Hz, duty 50.00%", StringComparison.Ordinal));
        Assert.Contains(run.After("GPIO15 PWM"), line => line.Contains("5000.00 Hz, duty 25.00%", StringComparison.Ordinal));
        // 50 Hz at 16 bits, a divider of 3125/256: a count is 0.305 us, and 1500 us is 4915 of them
        Assert.Contains(run.After("GPIO16 PWM"), line => line.Contains("50.00 Hz, duty 7.50% (1499.94 us high)", StringComparison.Ordinal));
        // a duty of 1 is high all the time (19 bits at most, not the counter's 20: 100% is reachable)
        Assert.Contains(run.After("GPIO17 PWM"), line => line.Contains("steady high", StringComparison.Ordinal));
    }

    [XtensaFact]
    public void A_ninth_PWM_frequency_stops_the_program_saying_why()
    {
        var elf = Build("PwmNine", """
            using ChipSharp.Hardware;

            int[] pins = { 12, 13, 14, 15, 16, 17, 18, 19, 21 };
            for (var i = 0; i < pins.Length; i++)
            {
                Pwm.Output(pins[i], 1000 + 100 * i);
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 200 });

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("Unhandled exception. System.InvalidOperationException: The ESP32 has 8 PWM timers, 4 for the 8 " +
            "high-speed outputs and 4 for the 8 low-speed ones", Encoding.ASCII.GetString(run.SerialOf("UART0")));
    }

    /// <summary>
    /// SPI3 at the APB's 40 MHz on its own IO MUX pins; SPI2 through the GPIO matrix, which delays an input two APB cycles
    /// (TRM v5.9, 20.4.2), at 13.3 MHz with an rx pin (the APB over 3: a full-duplex read at APB / 2 would need dummy
    /// cycles) and MISO_DELAY_MODE 0 there (the TRM's rule 2, to APB / 4), the mode's from APB / 8 (rule 3), and at 20 MHz
    /// with no rx pin (outputs are not delayed); USER's CK_I_EDGE set, as the reset and ESP-IDF's master leave it, which
    /// MISO_DELAY_MODE's meaning depends on; a long transfer 64 bytes at a time.
    /// </summary>
    [XtensaFact]
    public void Spi3_runs_at_40_MHz_on_its_own_pins_Spi2_through_the_matrix_at_13_MHz_and_a_long_transfer_goes_64_bytes_at_a_time()
    {
        var elf = Build("SpiBuses", """
            using System;
            using ChipSharp.Hardware;

            Span<byte> sent = stackalloc byte[100];
            Span<byte> got = stackalloc byte[100];
            for (var i = 0; i < sent.Length; i++)
            {
                sent[i] = (byte)(i * 7 + 3);
            }

            Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 3);
            Spi.Transfer(1, sent, got);
            Console.WriteLine(got.SequenceEqual(sent));
            Spi.Open(0, sck: 26, tx: 27, rx: 33, frequency: 40_000_000, mode: 1);
            Spi.Transfer(0, sent.Slice(0, 3), got.Slice(0, 3));
            Console.WriteLine(got[0] == 3 && got[1] == 10 && got[2] == 17);
            Spi.Read(0, got.Slice(0, 2));
            Console.WriteLine(got[0] == 0 && got[1] == 0);

            // SPI2's CTRL2 (0x3ff64014): MISO_DELAY_MODE, bits 16-17; its USER (0x3ff6401c): CK_I_EDGE, bit 6
            Console.WriteLine($"{(Registers.Read(0x3ff64014) >> 16) & 3} {(Registers.Read(0x3ff6401c) >> 6) & 1}");
            Spi.Open(0, sck: 26, tx: 27, rx: 33, frequency: 10_000_000, mode: 0);
            Console.WriteLine((Registers.Read(0x3ff64014) >> 16) & 3);
            Spi.Open(0, sck: 26, tx: 27, rx: 33, frequency: 5_000_000, mode: 0);
            Console.WriteLine((Registers.Read(0x3ff64014) >> 16) & 3);
            Spi.Open(0, sck: 26, tx: 27, rx: -1, frequency: 40_000_000, mode: 2);
            Spi.Write(0, sent.Slice(0, 1));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32", [elf, "--ms", "100", "--spi", "1=loopback", "--spi", "0=loopback"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\nTrue\r\nTrue\r\n0 1\r\n0\r\n2\r\n", Encoding.ASCII.GetString(run.SerialOf("UART0")));
        Assert.Contains("SPI1 mode 3, 40000000 Hz", run.After("SPI1 mode"));
        Assert.Contains("SPI0 mode 1, 13333333 Hz", run.After("SPI0 mode"));
        Assert.Contains("SPI0 mode 2, 20000000 Hz", run.After("SPI0 mode"));
    }

    /// <summary>
    /// The I2C controller's SDA hold and sample points and its start and stop setups and start hold have 10 bits (the SVD;
    /// ESP-IDF's i2c_struct.h for the ESP32, time:10), SCL_STOP_HOLD and the SCL periods 14: below 19551 Hz half a clock
    /// is more than 1023 APB cycles, which the 10-bit fields take at most (and would wrap to a few), as the program reads
    /// them back at 100 kHz, 10 kHz and 4883 Hz; a device still answers at 10 kHz.
    /// </summary>
    [XtensaFact]
    public void A_slow_I2C_clock_keeps_its_setup_hold_and_sample_times_within_their_10_bits()
    {
        var elf = Build("I2cSlow", """
            using System;
            using ChipSharp.Hardware;

            int[] hertz = [100_000, 10_000, 4883];
            foreach (var frequency in hertz)
            {
                I2c.Open(0, sda: 21, scl: 22, frequency: frequency);
                // I2C0 (0x3ff53000): SCL_LOW_PERIOD +0x00, SDA_SAMPLE +0x34, SCL_START_HOLD +0x40, SCL_STOP_HOLD +0x48
                Console.WriteLine($"{frequency}: {Registers.Read(0x3ff53000)} {Registers.Read(0x3ff53034)} " +
                    $"{Registers.Read(0x3ff53040)} {Registers.Read(0x3ff53048)} {I2c.Probe(0, 0x68)}");
            }
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32", [elf, "--ms", "100", "--i2c", "0:0x68=ds1307"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("100000: 199 100 200 200 True\r\n10000: 1999 1000 1023 2000 True\r\n4883: 4095 1023 1023 4096 True\r\n",
            Encoding.ASCII.GetString(run.SerialOf("UART0")));
    }

    [XtensaFact]
    public void An_I2C_device_that_holds_the_clock_times_out_the_bus_recovers_and_long_transfers_go_a_FIFO_at_a_time()
    {
        var program = Build("I2cLong", """
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 21, scl: 22, frequency: 400_000);
            Span<byte> register = stackalloc byte[1];
            register[0] = 0x75;
            Span<byte> value = stackalloc byte[1];
            Console.WriteLine(I2c.Write(0, 0x50, register));
            Console.WriteLine(I2c.WriteRead(0, 0x69, register, value) && value[0] == 0x68);
            Console.WriteLine(I2c.Probe(0, 0x40));

            Span<byte> write = stackalloc byte[41];
            write[0] = 0x08;
            for (var i = 1; i < write.Length; i++)
            {
                write[i] = (byte)(i * 3);
            }

            Span<byte> read = stackalloc byte[40];
            register[0] = 0x08;
            Console.WriteLine(I2c.Write(0, 0x68, write) && I2c.WriteRead(0, 0x68, register, read)
                && read.SequenceEqual(write.Slice(1)));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32",
            [program, "--ms", "200", "--i2c", "0:0x50=stuck", "--i2c", "0:0x69=mpu6050", "--i2c", "0:0x68=ds1307@halted"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\nTrue\r\nFalse\r\nTrue\r\n", Encoding.ASCII.GetString(run.SerialOf("UART0")));
        Assert.Contains("I2C0 0x50 write: the stuck device holds the clock low", run.After("I2C0 0x50"));
        Assert.Contains("I2C0 0x40 read: no answer", run.After("I2C0 0x40"));
    }

    [XtensaFact]
    public void ADC1_and_ADC2_read_at_12_dB_where_4096_is_three_times_the_1_1_V_Vref()
    {
        var elf = Build("Adcs", """
            using System;
            using ChipSharp.Hardware;

            Adc.Input(36);
            Adc.Input(25);
            Console.WriteLine(Adc.Read(36));
            Console.WriteLine(Adc.Read(25));
            Console.WriteLine((int)(Adc.Volts(25) * 1000));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32",
            [elf, "--ms", "100", "--adc", "GPIO36=0.5V", "--adc", "GPIO25=1.65V"]));

        // 0.5 V and 1.65 V of 3.2999 V (1100 mV * 196602 / 65536: ESP-IDF's line at 12 dB), 4096 counts
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("620\r\n2048\r\n1649\r\n", Encoding.ASCII.GetString(run.SerialOf("UART0")));
        // ADC1's conversions with SAR1_DAC_XPD_FSM cleared (its reset value, 3, lets them power the DACs: ESP-IDF), and
        // no DAC on: a program without Dac leaves GPIO25 and GPIO26 to the program
        Assert.DoesNotContain("SAR1_DAC_XPD_FSM", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(" DAC ", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_refuses_the_pins_buses_clocks_and_the_temperature_sensor_the_DevKitC_does_not_have()
    {
        static string Problems(string source)
        {
            var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
            var check = XtensaBuild.Check(assembly, "Refused", XtensaBuild.Board("esp32-devkitc"));
            return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
        }

        var refused = Problems("""
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 6, scl: 22, frequency: 100_000);     // the module's flash
            I2c.Open(2, sda: 21, scl: 22, frequency: 100_000);    // no I2C2
            Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 50_000_000, mode: 0);
            Uart.Open(1, tx: 34, rx: 26, baud: 9600);              // an input only
            Uart.Open(0, tx: 17, rx: 16, baud: 9600);              // UART0 is GPIO1 and 3
            Uart.Open(3, tx: 27, rx: 26, baud: 9600);
            Adc.Input(37);                                         // not on the DevKitC
            Adc.Input(5);                                          // no ADC channel
            Pwm.Output(4, 2_000_000);
            var celsius = Adc.Temperature();
            """);
        foreach (var expected in (string[])["GPIO 6 is not an SDA pin of I2C bus 0", "I2C bus 2", "an SPI clock of 50000000 Hz",
            "UART1's TX", "UART0's TX", "UART3", "37 cannot be an analog input", "5 cannot be an analog input",
            "2000000 Hz", "\"adcTemperature\": false"])
        {
            Assert.True(refused.Contains(expected, StringComparison.Ordinal), $"no \"{expected}\" in:\n{refused}");
        }

        var taken = Problems("""
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 21, scl: 22, frequency: 400_000);
            I2c.Open(1, sda: 16, scl: 17, frequency: 100_000);
            Spi.Open(0, sck: 14, tx: 13, rx: 12, frequency: 40_000_000, mode: 0);
            Spi.Open(1, sck: 18, tx: 23, rx: 39, frequency: 77, mode: 3);
            Uart.Open(0, tx: 1, rx: 3, baud: 115_200);
            Uart.Open(1, tx: 27, rx: 26, baud: 39);
            Uart.Open(2, tx: 25, rx: 4, baud: 5_000_000);
            Adc.Input(36);
            Adc.Input(26);
            Pwm.Output(33, 1);
            Pwm.Output(32, 1_000_000);
            """);
        Assert.Equal("", taken);
    }

    /// <summary>A program for each part of the hardware, and a blink that uses none: the functions each links.</summary>
    public static TheoryData<string, string> Uses => new()
    {
        { "None", "Pin.Output(25);\nPin.Toggle(25);\nTiming.DelayMilliseconds(1);" },
        { "Uart", "Uart.Open(1, 27, 26, 9600);\nUart.WriteByte(1, 65);" },
        { "I2c", "I2c.Open(0, 21, 22, 100_000);\nI2c.Probe(0, 0x27);" },
        { "Spi", "Spi.Open(1, 18, 23, 19, 1_000_000, 0);\nSpan<byte> b = stackalloc byte[1];\nSpi.Write(1, b);" },
        { "Adc", "Adc.Input(36);\nPin.Write(25, Adc.Read(36) > 100);" },
        { "Pwm", "Pwm.Output(4, 1000);\nPwm.Duty(4, 0.5);" },
    };

    [XtensaTheory]
    [MemberData(nameof(Uses))]
    public void A_program_links_the_peripherals_it_uses_and_no_other(string part, string statements)
    {
        var elf = Build("Uses" + part, "using System;\nusing ChipSharp.Hardware;\n\n" + statements);
        var symbols = ElfFile.Read(elf).Symbols.Keys.ToHashSet(StringComparer.Ordinal);

        // each part's own functions (and static helpers) are only in the program that uses it
        string[][] parts =
        [
            ["Uart", "ChipSharp_Runtime_UartOpen", "received", "console_take", "ports", "watch_raised"],
            ["I2c", "ChipSharp_Runtime_I2cOpen", "start_controller", "recover"],
            ["Spi", "ChipSharp_Runtime_SpiOpen", "transact", "find_clock"],
            ["Adc", "ChipSharp_Runtime_AdcRead", "power_up", "convert1"],
            ["Pwm", "ChipSharp_Runtime_PwmOutput", "start_ledc", "find_divider"],
        ];
        foreach (var names in parts)
        {
            Assert.Equal(names[0] == part, symbols.Contains(names[1]));
            foreach (var helper in names.Skip(2))
            {
                Assert.True(names[0] == part || !symbols.Contains(helper), $"{part} links {helper}, {names[0]}'s");
            }
        }

        // every program: the stub the dispatch names for CPU interrupt 13, which calls through a pointer the first
        // Uart.Open sets (the GPIO's interrupt 9 is the same), and nothing else of the serial ports: not their buffers
        Assert.Contains("chipsharp_isr_irq13", symbols);
        Assert.Contains("chipsharp_esp32_uart_handler", symbols);
        Assert.DoesNotContain("chipsharp_hardware_failure", part == "None" ? symbols : []);
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32-devkitc as <c>chipsharp build</c> does: the .elf's path.</summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32-devkitc"),
            KeepIntermediates = true,
            UseCache = false,
        });
        return Path.ChangeExtension(result.OutputPath, ".elf");
    }
}
