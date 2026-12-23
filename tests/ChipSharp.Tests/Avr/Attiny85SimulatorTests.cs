using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The ATtiny85 in tools/avr-sim (run.mjs --chip attiny85, attiny85.mjs), with programs built for the chip on its own and
/// for the Digispark: the console's bits on its pin read as text, their width measured (69 cycles at 8 MHz, 143 at
/// 16.5 MHz) and checked (a clock 12% off is an error, exit code 3); the delays and the clock by Timer0; the timer event
/// on its compare A; the pin event on INT0 and on the pin change interrupt; Timer1's PWM outputs measured; an analog input
/// and the temperature; I2C and SPI over the USI with the simulator's devices (a DS1307, a loopback, a 74HC595); and an
/// instruction the avr25 core lacks, which stops the run. Not yet tried against a real chip.
/// </summary>
public sealed class Attiny85SimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Every printable char, then a line, on each board's console: the text comes back byte for byte, and the bits are
    /// measured as the runtime times them (PB3 at 69 cycles of 8 MHz, P0 at 143 cycles of 16.5 MHz).
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_console_sends_every_byte_on_its_pin_at_the_bit_width_the_runtime_times()
    {
        const string Program = """
            using System;

            Console.WriteLine("ChipSharp: !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~");
            Console.WriteLine(-1234567890);
            """;
        foreach (var (target, measured) in new[]
        {
            ("attiny85", "CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00 cycles, 0.6% fast)"),
            ("digispark", "CONSOLE 115385 baud, 8N1 on PB0 (bit 8.667 us = 143.00 cycles, 0.2% fast)"),
        })
        {
            var hex = Build("Console" + target, target, Program);

            var run = await AvrSimulator.RunAsync(hex, 100, "--chip", "attiny85", "--board", target);

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.EndsWith("the program has finished: the CPU sleeps with interrupts off, so nothing can wake it", run.Stopped);
            Assert.Equal([measured], run.After("CONSOLE ").Where(line => !line.StartsWith("CONSOLE:", StringComparison.Ordinal)));
            Assert.Equal(["ChipSharp: !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~",
                    "-1234567890"],
                run.After("CONSOLE: ").Select(line => line["CONSOLE: ".Length..]));
            Assert.Equal(Encoding.ASCII.GetBytes(
                "ChipSharp: !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\r\n" +
                "-1234567890\r\n"), run.Usart0);
            Assert.Empty(run.After("CONSOLE error"));
            // the console's line is read as text, not printed as a pin
            Assert.DoesNotContain(run.Pins, change => change.Pin == (target == "attiny85" ? "PB3" : "PB0"));
        }
    }

    /// <summary>
    /// The chip's program run with a clock 12.5% fast (9 MHz in place of 8): its bits are 7.67 us, not 8.68, and the
    /// model's check of their width stops the run, exit code 3.
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_console_whose_bits_are_off_the_speed_is_an_error()
    {
        var hex = Build("Fast", "attiny85", """
            using System;

            Console.WriteLine("off");
            """);

        var run = await AvrSimulator.RunAsync(hex, 50, "--chip", "attiny85", "--clock", "9000000");

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("CONSOLE error: the bits of a byte are 11.7% short of 115200 baud", Assert.Single(run.After("CONSOLE error: ")));
        Assert.StartsWith("stopped: the console's timing went wrong", run.After("stopped:")[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The delays by Timer0 and the timer event on its compare A: a toggle every 10 ms by Timing.EveryMilliseconds, and
    /// Main's delay of 25 ms between two other toggles, each at least its time and at most some 50 us more; and
    /// Environment.TickCount64 and Stopwatch, which count with Timer0's rounds (2.048 ms at 8 MHz, 992 32/33 us at 16.5).
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_delays_the_clock_and_the_timer_event_keep_Timer0s_time()
    {
        const string Program = """
            using System;
            using ChipSharp.Hardware;

            Pin.Output(1);
            Pin.Output(2);
            Timing.EveryMilliseconds(10);
            Pin.Toggle(2);
            Timing.DelayMilliseconds(25);
            Pin.Toggle(2);
            Timing.DelayMicroseconds(300);
            Pin.Toggle(2);
            var start = Environment.TickCount64;
            Timing.DelayMilliseconds(100);
            Console.WriteLine(Environment.TickCount64 - start);
            while (true)
            {
            }

            partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(1);
            }
            """;
        foreach (var target in new[] { "attiny85", "digispark" })
        {
            var hex = Build("Timing" + target, target, Program);

            var run = await AvrSimulator.RunAsync(hex, 160, "--chip", "attiny85", "--board", target);

            Assert.True(run.ExitCode == 0, run.ToString());
            var main = Levels(run, "PB2");
            Assert.Equal(["low", "high", "low", "high"], main.Select(p => p.State));
            Assert.InRange(main[2].Milliseconds - main[1].Milliseconds, 25, 25.05);
            // a short delay is the instructions' cycles: the timer event's and the clock's interrupts make it longer
            Assert.InRange(main[3].Milliseconds - main[2].Milliseconds, 0.3, 0.4);
            var ticks = Levels(run, "PB1").Skip(1).ToList(); // Pin.Output's low, then the event's toggles
            Assert.InRange(ticks.Count, 15, 16);
            for (var i = 1; i < ticks.Count; i++)
            {
                // a count of Timer0 late at most, or a byte of the console's (87 us of interrupts off) when one is going out
                Assert.InRange(ticks[i].Milliseconds - ticks[i - 1].Milliseconds, 9.9, 10.1);
            }

            Assert.InRange(int.Parse(run.After("CONSOLE: ")[0]["CONSOLE: ".Length..], CultureInfo.InvariantCulture), 100, 101);
        }
    }

    /// <summary>
    /// The pin event: PB2's falling edges through INT0, PB4's rising edges through the pin change interrupt (whose other
    /// edges the handler leaves out), each toggling a pin of its own at once.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_pin_event_comes_through_INT0_and_the_pin_change_interrupt_for_the_edges_watched()
    {
        var hex = Build("Pins", "attiny85", """
            using ChipSharp.Hardware;

            Pin.Output(0);
            Pin.Output(1);
            Pin.Input(2, Pull.Up);
            Pin.Input(4, Pull.Up);
            Pin.WatchFalling(2);
            Pin.WatchRising(4);
            while (true)
            {
            }

            partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Changed()
                {
                    if (!Pin.Read(2))
                    {
                        Pin.Toggle(0); // INT0's falling edge
                    }
                    else if (Pin.Read(4))
                    {
                        Pin.Toggle(1); // PB4's rising edge
                    }
                }
            }
            """);

        var run = await AvrSimulator.RunAsync(hex, 100, "--chip", "attiny85", "--input", "PB2=low@20ms", "--input",
            "PB2=high@30ms", "--input", "PB4=low@40ms", "--input", "PB4=high@50ms", "--input", "PB4=low@60ms", "--input",
            "PB4=high@70ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        var int0 = Levels(run, "PB0");
        Assert.Equal(["low", "high"], int0.Select(p => p.State));
        Assert.InRange(int0[1].Milliseconds, 20, 20.05);
        var pcint = Levels(run, "PB1");
        Assert.Equal(["low", "high", "low"], pcint.Select(p => p.State));
        Assert.InRange(pcint[1].Milliseconds, 50, 50.05);
        Assert.InRange(pcint[2].Milliseconds, 70, 70.05);
    }

    /// <summary>
    /// Timer1's PWM outputs, measured from their edges: PB1 at 1 kHz with a quarter duty (62.5 of 250 counts of 8 MHz / 32,
    /// rounded to 63),
    /// PB4 at the same frequency with a 300 us pulse, then PB1's duty 0 (low) and 1 (high), the pin's plain level.
    /// </summary>
    [AvrSimulatorFact]
    public async Task Timer1s_PWM_outputs_make_the_frequency_duty_and_pulse_asked_for()
    {
        var hex = Build("Pwm", "attiny85", """
            using ChipSharp.Hardware;

            Pwm.Output(1, 1000);
            Pwm.Duty(1, 0.25);
            Pwm.Output(4, 1000);
            Pwm.PulseMicroseconds(4, 300);
            Timing.DelayMilliseconds(20);
            Pwm.Duty(1, 0);
            Timing.DelayMilliseconds(10);
            Pwm.Duty(1, 1);
            while (true)
            {
            }
            """);

        var run = await AvrSimulator.RunAsync(hex, 40, "--chip", "attiny85");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("PB1 PWM 1000.00 Hz, duty 25.20% (252.00 us high)", run.After("PB1 PWM")); // 63 of 250 counts
        Assert.Contains("PB4 PWM 1000.00 Hz, duty 30.00% (300.00 us high)", run.After("PB4 PWM")); // 75 of 4 us
        var levels = Levels(run, "PB1");
        Assert.Equal(["low", "low", "high"], levels.Select(p => p.State));
        // each at the end of the period that runs: 10 ms apart, and a period at most
        Assert.InRange(levels[2].Milliseconds - levels[1].Milliseconds, 10, 11.1);
    }

    /// <summary>
    /// An analog input and the temperature sensor: 2.5 V on PB4 reads 512 of 1023 against Vcc, 1 V on PB2 204; 30 degrees
    /// reads as 30 through the datasheet's typical line.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_ADC_reads_the_pins_against_Vcc_and_the_temperature_against_1_1_V()
    {
        var hex = Build("Analog", "digispark", """
            using System;
            using ChipSharp.Hardware;

            Adc.Input(4);
            Adc.Input(2);
            Console.WriteLine(Adc.Read(4));
            Console.WriteLine(Adc.Read(2));
            Console.WriteLine((int)Adc.Temperature());
            """);

        var run = await AvrSimulator.RunAsync(hex, 50, "--chip", "attiny85", "--board", "digispark", "--adc", "PB4=2.5V",
            "--adc", "PB2=1V", "--adc", "temp=30C");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["CONSOLE: 512", "CONSOLE: 204", "CONSOLE: 30"], run.After("CONSOLE: "));
    }

    /// <summary>
    /// I2C over the USI's two-wire mode: a DS1307's time read with a write of its register and a repeated start, a probe
    /// of an address nothing answers; and SPI over its three-wire mode: two bytes through a loopback, the same two into a
    /// 74HC595, whose outputs take the last.
    /// </summary>
    [AvrSimulatorFact]
    public async Task I2C_and_SPI_go_over_the_USI_to_the_simulators_devices()
    {
        var i2c = Build("I2c", "attiny85", """
            using System;
            using ChipSharp.Hardware;

            I2c.Open(0, 0, 2, 100000);
            Span<byte> register = stackalloc byte[1];
            Span<byte> time = stackalloc byte[3];
            Console.WriteLine(I2c.WriteRead(0, 0x68, register, time));
            Console.WriteLine(time[2]);
            Console.WriteLine(I2c.Probe(0, 0x50));
            """);

        var run = await AvrSimulator.RunAsync(i2c, 50, "--chip", "attiny85", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["CONSOLE: True", "CONSOLE: 24", "CONSOLE: False"], run.After("CONSOLE: ")); // 18 h: 0x18
        Assert.Contains("I2C0 0x68 write 00, read 00 00 18", run.After("I2C0 0x68"));
        Assert.Contains("I2C0 0x50 read: no answer", run.After("I2C0 0x50"));
        var hertz = int.Parse(run.After("I2C0 ")[0].Split(' ')[1], CultureInfo.InvariantCulture);
        Assert.InRange(hertz, 40000, 100000); // at or below the 100 kHz asked for

        var spi = Build("Spi", "attiny85", """
            using System;
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Write(4, true);
            Spi.Open(0, 2, 1, 0, 250000, 0);
            Span<byte> sent = stackalloc byte[2];
            Span<byte> got = stackalloc byte[2];
            sent[0] = 0xA5;
            sent[1] = 0x3C;
            Pin.Write(4, false);
            Spi.Transfer(0, sent, got);
            Pin.Write(4, true);
            Console.WriteLine(got[0]);
            Console.WriteLine(got[1]);
            """);

        var loopback = await AvrSimulator.RunAsync(spi, 20, "--chip", "attiny85", "--spi", "0=loopback@PB4");
        var shiftRegister = await AvrSimulator.RunAsync(spi, 20, "--chip", "attiny85", "--spi", "0=74hc595@PB4");

        Assert.True(loopback.ExitCode == 0, loopback.ToString());
        Assert.Equal(["CONSOLE: 165", "CONSOLE: 60"], loopback.After("CONSOLE: "));
        Assert.Contains("SPI0 mode 0, 222222 Hz", loopback.After("SPI0 mode"));
        Assert.Equal(["SPI0 74HC595 Q2 high", "SPI0 74HC595 Q3 high", "SPI0 74HC595 Q4 high", "SPI0 74HC595 Q5 high"],
            shiftRegister.After("SPI0 74HC595"));
    }

    /// <summary>
    /// An instruction the avr25 core does not have (MUL r0, r1), which avr8js would run, stops the run as an error; the
    /// same image's first instruction alone, an RJMP back to itself, runs for the whole time.
    /// </summary>
    [AvrSimulatorFact]
    public async Task An_instruction_the_avr25_core_lacks_stops_the_run()
    {
        Directory.CreateDirectory(_scratch);
        var hex = Path.Combine(_scratch, "Mul.hex");
        // word 0: RJMP .+0 (to word 1); word 1: MUL r0, r1 (1001 11rd dddd rrrr: 0x9c01)
        await File.WriteAllTextAsync(hex, Record(0, [0x00, 0xc0, 0x01, 0x9c]) + ":00000001FF\n");
        var spin = Path.Combine(_scratch, "Spin.hex");
        await File.WriteAllTextAsync(spin, Record(0, [0xff, 0xcf]) + ":00000001FF\n"); // RJMP .-2: itself

        var run = await AvrSimulator.RunAsync(hex, 10, "--chip", "attiny85");
        var spinning = await AvrSimulator.RunAsync(spin, 10, "--chip", "attiny85");

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("stopped: the program ran mul at pc 0x0002, an instruction the ATtiny85's avr25 core does not have",
            run.After("stopped:")[0]);
        Assert.True(spinning.ExitCode == 0, spinning.ToString());
        Assert.Equal("stopped: 10 ms of simulated time have passed", spinning.After("stopped:")[0]);
    }

    /// <summary>
    /// Spi.Open with RX -1, as the Uno's takes it: the bus only sends, and PB0 (DI) stays the program's. On the chip on its
    /// own PB0 is a 74HC595's latch, made an output before the bus is opened and left one; on the Digispark P0 is the
    /// console's, which writes while the bus is open, the latch on P4. An RX that is neither 0 nor -1 stops the program
    /// with a message that names both.
    /// </summary>
    [AvrSimulatorFact]
    public async Task Spi_with_no_RX_leaves_PB0_to_the_program()
    {
        var latch = Build("NoRxLatch", "attiny85", """
            using ChipSharp.Hardware;

            Pin.Output(0);
            Spi.Open(0, 2, 1, -1, 250000, 0);
            Spi.WriteByte(0, 60);
            Pin.Write(0, true);
            Pin.Write(0, false);
            """);
        var console = Build("NoRxConsole", "digispark", """
            using System;
            using ChipSharp.Hardware;

            Pin.Output(4);
            Spi.Open(0, 2, 1, -1, 250000, 0);
            Console.WriteLine("before");
            Spi.WriteByte(0, 60);
            Pin.Write(4, true);
            Pin.Write(4, false);
            Console.WriteLine("after");
            """);
        var wrong = Build("WrongRx", "attiny85", """
            using ChipSharp.Hardware;

            Pin.Input(4);
            Spi.Open(0, 2, 1, Pin.Read(4) ? 3 : 4, 250000, 0);
            """);

        var latched = await AvrSimulator.RunAsync(latch, 20, "--chip", "attiny85", "--spi", "0=74hc595@PB0");
        var printed = await AvrSimulator.RunAsync(console, 20, "--chip", "attiny85", "--board", "digispark", "--spi", "0=74hc595@PB4");
        var refused = await AvrSimulator.RunAsync(wrong, 100, "--chip", "attiny85");

        string[] outputs = ["SPI0 74HC595 Q2 high", "SPI0 74HC595 Q3 high", "SPI0 74HC595 Q4 high", "SPI0 74HC595 Q5 high"];
        Assert.True(latched.ExitCode == 0, latched.ToString());
        Assert.Equal(outputs, latched.After("SPI0 74HC595"));
        Assert.True(printed.ExitCode == 0, printed.ToString());
        Assert.Equal(["CONSOLE: before", "CONSOLE: after"], printed.After("CONSOLE: "));
        Assert.Equal(outputs, printed.After("SPI0 74HC595"));
        Assert.True(refused.ExitCode == 3, refused.ToString());
        Assert.Contains("CONSOLE: Unhandled exception. System.ArgumentException: the ATtiny85 has one SPI bus, 0, on the USI: SCK " +
            "on pin 2 (PB2), TX (DO) on pin 1 (PB1), RX (DI) on pin 0 (PB0) or -1 for none, not bus 0 on pins 2, 1 and 4.",
            refused.After("CONSOLE: "));
    }

    /// <summary>An Intel HEX data record of <paramref name="data"/> at <paramref name="address"/>, with its checksum.</summary>
    private static string Record(int address, byte[] data)
    {
        byte[] bytes = [(byte)data.Length, (byte)(address >> 8), (byte)address, 0, .. data];
        var checksum = (byte)(-bytes.Sum(b => b) & 0xff);
        return ":" + Convert.ToHexString([.. bytes, checksum]) + "\n";
    }

    /// <summary>The pin's highs and lows.</summary>
    private static List<AvrPinChange> Levels(AvrSimulatorRun run, string pin) =>
        [.. run.Pins.Where(p => p.Pin == pin && p.State is "high" or "low")];

    /// <summary>The C# program <paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: the .hex.</summary>
    private string Build(string name, string target, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
