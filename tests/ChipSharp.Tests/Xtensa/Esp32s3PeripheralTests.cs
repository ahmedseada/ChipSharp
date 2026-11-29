using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-S3's peripherals (src/ChipSharp.Runtime.Esp32s3 and the Espressif layer's I2C, SPI and LEDC files, wave 2)
/// where they go past the conformance suite's cases, in chipsim's esp32s3 (Espressif's QEMU models none of the S3's I2C,
/// SPI, LEDC, ADC or GPIO): UART1 and UART2 through the GPIO matrix both ways and the uart event of bytes that waited;
/// UART0 shared by Uart and the console at the program's speed; the LEDC's 8 channels on 4 frequencies, a servo's pulse,
/// the ninth output and the fifth frequency refused; SPI3 at the crystal over 2 and a transfer longer than the 64-byte
/// buffer; an I2C device that holds the clock, after which the bus recovers, and I2C1 with transfers longer than the FIFO;
/// ADC1 and ADC2 at 12 dB and the temperature sensor; a PWM output that runs while the program busy-loops (chipsim's step
/// stops at the LEDC's events); what chipsharp check refuses; and what a program links.
/// </summary>
public sealed class Esp32s3PeripheralTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void Uart1_and_Uart2_send_and_receive_through_the_GPIO_matrix_and_bytes_that_waited_run_the_uart_event_at_Watch()
    {
        var image = Build("Uarts", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 17, rx: 18, baud: 115_200);
            Uart.Open(2, tx: 39, rx: 40, baud: 9600);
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
            Chip = "esp32s3",
            Image = image,
            Milliseconds = 200,
            Sends = [new SerialSend("abc"u8.ToArray(), 5, "UART1"), new SerialSend("xyz"u8.ToArray(), 5, "UART2")],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Equal("one\nbcd", Encoding.ASCII.GetString(run.SerialOf("UART1")));
        Assert.Equal("two\nwxy", Encoding.ASCII.GetString(run.SerialOf("UART2")));
        // from the 40 MHz crystal: 115200 baud is 347 and 3/16 (115212 baud), 9600 the crystal over 2 and 2083 5/16
        Assert.Contains("UART1 baud 115212", run.After("UART1 baud"));
        Assert.Contains("UART2 baud 9600", run.After("UART2 baud"));
        // the TX pins driven (idle high) through the matrix
        Assert.Equal("high", run.Pins.Last(p => p.Pin == "GPIO17").State);
        Assert.Equal("high", run.Pins.Last(p => p.Pin == "GPIO39").State);
    }

    [XtensaFact]
    public void Uart_port_0_is_the_consoles_UART0_too_at_the_programs_speed_and_Console_Read_reads_its_buffer()
    {
        var image = Build("Uart0", """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 43, rx: 44, baud: 9600);
            Console.WriteLine("hi");
            Uart.Write(0, "ok"u8);
            var c = Console.Read();
            Console.WriteLine((char)c);
            Console.WriteLine(Uart.Available(0));
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp32s3",
            Image = image,
            Milliseconds = 300,
            Sends = [new SerialSend("xy"u8.ToArray(), 20, "UART0")],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        // the console writes on UART0 at the program's 9600 baud (and on the USB port), Console.Read takes the port's
        // first byte, and Uart.Available counts the one left
        Assert.Equal("hi\r\nokx\r\n1\r\n", Encoding.ASCII.GetString(run.SerialOf("UART0")));
        Assert.Equal("hi\r\nx\r\n1\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Equal("UART0 baud 9600", run.After("UART0 baud").Last());
    }

    [XtensaFact]
    public void Eight_outputs_share_four_frequencies_a_servo_pulse_comes_out_as_asked_and_a_ninth_output_is_refused()
    {
        var image = Build("PwmEight", """
            using ChipSharp.Hardware;

            int[] pins = { 1, 2, 4, 5, 6, 7, 8, 9 };
            int[] hertz = { 1000, 2000, 4000, 50 };
            for (var i = 0; i < pins.Length; i++)
            {
                Pwm.Output(pins[i], hertz[i % 4]);
            }

            // GPIO1 and 6 at 1000 Hz, 2 and 7 at 2000 Hz, 4 and 8 at 4000 Hz, 5 and 9 at 50 Hz
            Pwm.Duty(1, 0.5);
            Pwm.Duty(5, 1.0);
            Pwm.PulseMicroseconds(9, 1500);
            Timing.DelayMilliseconds(100);
            Pwm.Output(3, 1000);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 300 });

        // eight channels at once, on four timers; then the ninth output stops the program, saying why
        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains(run.After("GPIO1 PWM"), line => line.Contains("1000.00 Hz, duty 50.00%", StringComparison.Ordinal));
        Assert.Contains(run.After("GPIO5 PWM"), line => line.Contains("steady high", StringComparison.Ordinal));
        // 50 Hz at 13 bits (the most: 100% duty is broken at the counter's 14 on the S3): a count is 2.4414 us, and 1500 us
        // is 614 of them, 1499.02 us
        var servo = run.After("GPIO9 PWM").First(line => line.Contains("50.00 Hz", StringComparison.Ordinal));
        var high = double.Parse(servo[(servo.IndexOf('(') + 1)..servo.IndexOf(" us high", StringComparison.Ordinal)],
            CultureInfo.InvariantCulture);
        Assert.InRange(high, 1498.5, 1499.5);
        Assert.StartsWith("Unhandled exception. System.InvalidOperationException: The ESP32-S3 has 8 PWM outputs (LEDC " +
            "channels), and all are in use: stop one with Pwm.Stop before starting GPIO 3.", Encoding.ASCII.GetString(run.SerialOf("USB")));
    }

    /// <summary>
    /// A duty of 100% (2^DUTY_RES) is broken on the S3's LEDC at the counter's widest resolution, 14 bits (ESP-IDF's
    /// ledc.c, ledc_set_duty_and_update: "due to a hardware bug, 100% duty cycle (i.e. 2**duty_res) is not reachable when
    /// the binded timer selects the maximum duty resolution"), so no timer takes more than 13: the lowest frequency, a
    /// servo's 50 Hz and 1 kHz, each at 100%, as the program reads the timers' DUTY_RES and the channels' duty back.
    /// </summary>
    [XtensaFact]
    public void A_full_duty_never_runs_at_the_LEDCs_widest_resolution_whose_100_percent_is_broken()
    {
        var image = Build("PwmFull", """
            using System;
            using ChipSharp.Hardware;

            int[] hertz = [5, 50, 1000];
            for (var output = 0; output < hertz.Length; output++)
            {
                Pwm.Output(output + 1, hertz[output]);
                Pwm.Duty(output + 1, 1.0);
            }

            for (var output = 0; output < hertz.Length; output++)
            {
                // LEDC_TIMERx_CONF (0x600190a0 + 8x): DUTY_RES, bits 0-3; LEDC_CHn_DUTY (0x60019008 + 0x14n): the duty << 4
                var bits = Registers.Read(0x600190a0u + 8u * (uint)output) & 0xfu;
                var duty = Registers.Read(0x60019008u + 0x14u * (uint)output) >> 4;
                Console.WriteLine($"{hertz[output]} Hz: {bits} bits, duty {duty}");
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 50 });

        Assert.Equal("5 Hz: 13 bits, duty 8192\r\n50 Hz: 13 bits, duty 8192\r\n1000 Hz: 13 bits, duty 8192\r\n",
            Encoding.ASCII.GetString(run.SerialOf("USB")));
    }

    [XtensaFact]
    public void A_fifth_frequency_is_refused_and_5_Hz_is_the_lowest()
    {
        var image = Build("PwmFive", """
            using ChipSharp.Hardware;

            Pwm.Output(1, 5);
            Pwm.PulseMicroseconds(1, 100000);
            Timing.DelayMilliseconds(700);
            Pwm.Output(2, 1000);
            Pwm.Output(4, 2000);
            Pwm.Output(5, 4000);
            Pwm.Output(6, 8000);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 1000 });

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains(run.After("GPIO1 PWM"), line => line.Contains("5.00 Hz", StringComparison.Ordinal));
        Assert.StartsWith("Unhandled exception. System.InvalidOperationException: The ESP32-S3 has 4 PWM timers, one for each " +
            "frequency, and all are in use at other frequencies than 8000 Hz", Encoding.ASCII.GetString(run.SerialOf("USB")));
    }

    [XtensaFact]
    public void A_PWM_output_runs_on_time_while_the_program_busy_loops_on_a_pin()
    {
        var image = Build("PwmBusy", """
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pwm.Output(17, 1000);
            Pwm.PulseMicroseconds(17, 250);
            var end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 100;
            while (Stopwatch.GetTimestamp() < end)
            {
                Pin.Toggle(4);
            }

            Pwm.Stop(17);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 100 });

        // the LEDC's periods are events its register writes queued: they come while the loop runs (chipsim's step stops
        // at them), the first measured within two periods of the start, not when the loop ends 10 ms later
        Assert.True(run.ExitCode == 0, run.ToString());
        var start = run.Pins.First(p => p.Pin == "GPIO4").Milliseconds;
        var first = run.Lines.First(line => line.Contains("GPIO17 PWM 1000.00 Hz", StringComparison.Ordinal));
        var at = double.Parse(first[1..first.IndexOf(" ms]", StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        Assert.InRange(at - start, 0, 3);
    }

    [XtensaFact]
    public void Spi3_runs_at_the_crystal_over_2_Spi2_in_mode_1_and_a_long_transfer_goes_64_bytes_at_a_time()
    {
        var image = Build("SpiBuses", """
            using System;
            using ChipSharp.Hardware;

            Span<byte> sent = stackalloc byte[100];
            Span<byte> got = stackalloc byte[100];
            for (var i = 0; i < sent.Length; i++)
            {
                sent[i] = (byte)(i * 7 + 3);
            }

            Spi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 20_000_000, mode: 3);
            Spi.Transfer(1, sent, got);
            Console.WriteLine(got.SequenceEqual(sent));
            Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 1);
            Spi.Transfer(0, sent.Slice(0, 3), got.Slice(0, 3));
            Console.WriteLine(got[0] == 3 && got[1] == 10 && got[2] == 17);
            Spi.Read(0, got.Slice(0, 2));
            Console.WriteLine(got[0] == 0 && got[1] == 0);
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3", [image, "--ms", "100", "--spi", "1=loopback", "--spi", "0=loopback"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\nTrue\r\nTrue\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Contains("SPI1 mode 3, 20000000 Hz", run.After("SPI1 mode"));
        Assert.Contains("SPI0 mode 1, 1000000 Hz", run.After("SPI0 mode"));
    }

    [XtensaFact]
    public void An_I2C_device_that_holds_the_clock_times_out_the_bus_recovers_and_I2C1_moves_more_than_a_FIFO()
    {
        var image = Build("I2cLong", """
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 8, scl: 9, frequency: 400_000);
            I2c.Open(1, sda: 1, scl: 2, frequency: 100_000);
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
            Console.WriteLine(I2c.Write(1, 0x68, write) && I2c.WriteRead(1, 0x68, register, read)
                && read.SequenceEqual(write.Slice(1)));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3",
            [image, "--ms", "200", "--i2c", "0:0x50=stuck", "--i2c", "0:0x69=mpu6050", "--i2c", "1:0x68=ds1307@halted"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\nTrue\r\nFalse\r\nTrue\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Contains("I2C0 0x50 write: the stuck device holds the clock low", run.After("I2C0 0x50"));
        Assert.Contains("I2C0 0x40 read: no answer", run.After("I2C0 0x40"));
        Assert.Contains("I2C0 400000 Hz", run.After("I2C0 400000"));
        Assert.Contains("I2C1 100000 Hz", run.After("I2C1 100000"));
    }

    [XtensaFact]
    public void ADC1_and_ADC2_read_at_12_dB_where_4095_is_3_1_V_and_the_temperature_sensor_reads_the_chip()
    {
        var image = Build("Adcs", """
            using System;
            using ChipSharp.Hardware;

            Adc.Input(1);
            Adc.Input(12);
            Console.WriteLine(Adc.Read(1));
            Console.WriteLine(Adc.Read(12));
            Console.WriteLine((int)(Adc.Volts(12) * 1000));
            Console.WriteLine((int)(Adc.Temperature() * 10));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3",
            [image, "--ms", "100", "--adc", "GPIO1=0.5V", "--adc", "GPIO12=1.55V"]));

        // 0.5 V and 1.55 V of 3.1 V, 4095 counts (ESP-IDF's Vmax at 12 dB); the sensor's 104 counts, 25.09 degrees
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("660\r\n2047\r\n1549\r\n250\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
    }

    [Fact]
    public void Check_refuses_the_pins_buses_clocks_and_speeds_the_DevKitC_1_does_not_have()
    {
        static string Problems(string source)
        {
            var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
            var check = XtensaBuild.Check(assembly, "Refused", XtensaBuild.Board("esp32s3-devkitc"));
            return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
        }

        var refused = Problems("""
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 19, scl: 9, frequency: 100_000);     // the USB port's D-
            I2c.Open(2, sda: 8, scl: 9, frequency: 100_000);      // no I2C2
            Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 40_000_000, mode: 0);
            Spi.Open(2, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 0);
            Uart.Open(1, tx: 30, rx: 18, baud: 9600);              // the module's flash
            Uart.Open(0, tx: 17, rx: 18, baud: 9600);              // UART0 is GPIO43 and 44
            Uart.Open(3, tx: 17, rx: 18, baud: 9600);
            Uart.Open(2, tx: 17, rx: 18, baud: 5_000_000);
            Adc.Input(21);                                         // no ADC channel
            Adc.Input(20);                                         // the USB port's D+
            Pwm.Output(4, 4);
            Pwm.Output(35, 1000);                                  // the module's PSRAM
            """);
        foreach (var expected in (string[])["GPIO 19 is not an SDA pin of I2C bus 0", "I2C bus 2", "an SPI clock of 40000000 Hz",
            "SPI bus 2", "UART1's TX", "UART0's TX", "UART3", "5000000 baud", "21 cannot be an analog input",
            "20 cannot be an analog input", "4 Hz", "35"])
        {
            Assert.True(refused.Contains(expected, StringComparison.Ordinal), $"no \"{expected}\" in:\n{refused}");
        }

        var taken = Problems("""
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 8, scl: 9, frequency: 400_000);
            I2c.Open(1, sda: 1, scl: 2, frequency: 1_000_000);
            Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 20_000_000, mode: 0);
            Spi.Open(1, sck: 39, tx: 40, rx: -1, frequency: 39_063, mode: 3);
            Uart.Open(0, tx: 43, rx: 44, baud: 115_200);
            Uart.Open(1, tx: 17, rx: 18, baud: 100);
            Uart.Open(2, tx: 45, rx: 46, baud: 2_500_000);
            Adc.Input(1);
            Adc.Input(18);
            Pwm.Output(48, 5);
            Pwm.Output(38, 1_000_000);
            var celsius = Adc.Temperature();
            """);
        Assert.Equal("", taken);
    }

    /// <summary>A program for each part of the hardware, and a blink that uses none: the functions each links.</summary>
    public static TheoryData<string, string> Uses => new()
    {
        { "None", "Pin.Output(4);\nPin.Toggle(4);\nTiming.DelayMilliseconds(1);" },
        { "Uart", "Uart.Open(1, 17, 18, 9600);\nUart.WriteByte(1, 65);" },
        { "I2c", "I2c.Open(0, 8, 9, 100_000);\nI2c.Probe(0, 0x27);" },
        { "Spi", "Spi.Open(1, 39, 40, 41, 1_000_000, 0);\nSpan<byte> b = stackalloc byte[1];\nSpi.Write(1, b);" },
        { "Adc", "Adc.Input(1);\nPin.Write(4, Adc.Read(1) > 100);" },
        { "Pwm", "Pwm.Output(17, 1000);\nPwm.Duty(17, 0.5);" },
    };

    [XtensaTheory]
    [MemberData(nameof(Uses))]
    public void A_program_links_the_peripherals_it_uses_and_no_other(string part, string statements)
    {
        var elf = Build("Uses" + part, "using System;\nusing ChipSharp.Hardware;\n\n" + statements, elf: true);
        var symbols = ElfFile.Read(elf).Symbols.Keys.ToHashSet(StringComparer.Ordinal);

        // each part's own functions (and static helpers and buffers) are only in the program that uses it
        string[][] parts =
        [
            ["Uart", "ChipSharp_Runtime_UartOpen", "received", "take0", "ports"],
            ["I2c", "ChipSharp_Runtime_I2cOpen", "start_controller", "timed_out"],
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

        // every program: the stub the dispatch names for the core's interrupt 12, which calls through a pointer the first
        // Uart.Open sets, and nothing else of the serial ports
        Assert.Contains("chipsharp_isr_irq12", symbols);
        Assert.Contains("chipsharp_s3_uart_handler", symbols);
        Assert.DoesNotContain("chipsharp_hardware_failure", part == "None" ? symbols : []);
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32s3-devkitc as <c>chipsharp build</c> does: the ROM-direct image's path, or the .elf's.</summary>
    private string Build(string name, string source, bool elf = false)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32s3-devkitc"),
            KeepIntermediates = true,
            UseCache = false,
        });
        return elf ? Path.ChangeExtension(result.OutputPath, ".elf") : result.FlashPath;
    }
}
