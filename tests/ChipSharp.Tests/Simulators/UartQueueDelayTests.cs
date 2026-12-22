using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Simulators;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// How soon a received byte is there on the ESP32s, whose serial ports have a hardware queue, in chipsim: to a program that
/// polls, within a bit of its stop bit, and by the port's event once the line was quiet for the queue's time-out, 10 bits, 16
/// on the ESP32. And the sign by which the console's own input keeps its code (<see cref="UartConsoleRuntime"/>): for a
/// program that asks for the console's input and does not receive with Uart.
/// </summary>
public sealed partial class UartQueueDelayTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [PicoTheory]
    [InlineData("esp32c3-supermini", "esp32c3", 0, 21, 20)]
    [InlineData("esp32c5-devkitc", "esp32c5", 0, 11, 12)]
    [InlineData("esp32c6-supermini", "esp32c6", 0, 16, 17)]
    [InlineData("esp32-devkitc", "esp32", 1, 27, 26)]
    [InlineData("esp32s3-devkitc", "esp32s3", 1, 17, 18)]
    public async Task A_lone_byte_is_there_with_its_stop_bit_by_polling_and_after_a_quiet_line_by_the_event(string target, string chip, int port,
        int tx, int rx)
    {
        const double Bit = 1_000.0 / 19_200;                                    // in milliseconds
        var polled = await DelaysAsync($$"""
            using ChipSharp.Hardware;

            Uart.Open({{port}}, {{tx}}, {{rx}}, 19_200);
            Pin.Output(4);
            while (true)
            {
                if (Uart.ReadByte({{port}}) >= 0)
                {
                    Pin.Toggle(4);
                }
            }
            """, "Polled", target, chip, port);
        var watched = await DelaysAsync($$"""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Uart.Open({{port}}, {{tx}}, {{rx}}, 19_200);
                    Pin.Output(4);
                    Uart.Watch({{port}});
                    while (true)
                    {
                    }
                }

                [Interrupt(Event.Uart)]
                static void Received()
                {
                    while (Uart.ReadByte({{port}}) >= 0)
                    {
                        Pin.Toggle(4);
                    }
                }
            }
            """, "Watched", target, chip, port);

        // a send's line is its first byte's end on the wire: chipsim hands a byte over whole
        Assert.All(polled, delay => Assert.InRange(delay / Bit, 0, 1));
        var quiet = chip == "esp32" ? 16 : 10;
        Assert.All(watched, delay => Assert.InRange(delay / Bit, quiet - 1, quiet + 2));
    }

    /// <summary>Ten lone bytes: for each, the time from its end on the wire to the change of GPIO 4.</summary>
    private async Task<List<double>> DelaysAsync(string source, string name, string target, string chip, int port)
    {
        var image = await ChipBuilds.CliBuildAsync(source, name, target, _scratch, chip is "esp32" or "esp32s3" ? ".bin" : ".rom.bin");
        var sends = Enumerable.Range(0, 10).SelectMany(i => new[] { "--send", FormattableString.Invariant($"UART{port}=A@{60 + 10.0137 * i:0.0000}ms") });

        var run = Simulation.Run(SimulationOptions.Parse(chip, [image, "--ms", "170", .. sends]));

        var sent = Sent().Matches(run.ToString()).Select(Time).ToList();
        var seen = run.Pins.Where(p => p.Pin == "GPIO4" && p.Milliseconds > 50).Select(p => p.Milliseconds).ToList();
        Assert.True(sent.Count == 10 && seen.Count == 10, run.ToString());
        return [.. sent.Zip(seen, (from, to) => to - from)];
    }

    /// <summary>
    /// DetectBaud, which of these chips the ESP32 has, times the edges of a 'U' at 19200 baud on a port at 9600: what the port
    /// makes of them meanwhile, a byte that is none, does not reach a timer's handler that polls it every 25 us.
    /// </summary>
    [PicoFact]
    public async Task The_character_DetectBaud_times_does_not_reach_a_handler_that_polls()
    {
        var image = await ChipBuilds.CliBuildAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int s_count;

                static void Main()
                {
                    Uart.Open(1, 27, 26, 9_600);
                    Timing.EveryMicroseconds(25);
                    var baud = Uart.DetectBaud(1, 80_000);
                    var during = s_count;
                    Timing.DelayMilliseconds(5);
                    Console.WriteLine($"{baud} baud, {during} while it timed, {s_count} after");
                    while (true)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Poll()
                {
                    while (Uart.ReadByte(1) >= 0)
                    {
                        s_count++;
                    }
                }
            }
            """, "Detect", "esp32-devkitc", _scratch, ".bin");
        // the start bit, eight bits of 85 from the lowest on, the stop bit: ten levels that alternate
        var edges = Enumerable.Range(0, 10).SelectMany(i => new[]
        {
            "--input", FormattableString.Invariant($"GPIO26={(i % 2 == 0 ? "low" : "high")}@{50 + i * 1_000.0 / 19_200:0.0000}ms"),
        });

        var run = Simulation.Run(SimulationOptions.Parse("esp32",
            [image, "--ms", "80", "--input", "GPIO26=high", .. edges, "--send", "UART1=U@50.3ms"]));

        Assert.Contains("19200 baud, 0 while it timed, 0 after", run.ToString());
    }

    [Theory]
    [InlineData("while (!Console.KeyAvailable) { }", true)]
    [InlineData("ConsolePort.Open(); ConsolePort.WriteByte((byte)ConsolePort.ReadByte());", true)]
    [InlineData("Console.WriteLine(Console.Read());", false)]
    [InlineData("Uart.Open(1, 27, 26, 9_600); while (!Console.KeyAvailable) { Uart.WriteByte(1, 1); }", true)]
    [InlineData("Uart.Open(1, 27, 26, 9_600); while (!Console.KeyAvailable) { Console.WriteLine(Uart.ReadByte(1)); }", false)]
    [InlineData("Uart.Open(1, 27, 26, 9_600); while (!Console.KeyAvailable) { Console.WriteLine(Uart.Available(1)); }", false)]
    [InlineData("Uart.Open(1, 27, 26, 9_600); while (!Console.KeyAvailable) { Console.WriteLine(Uart.BreakReceived(1)); }", false)]
    public void The_consoles_own_input_keeps_its_code_in_a_program_that_does_not_receive_with_Uart(string body, bool used)
    {
        var target = new ChipSharp.Targets.TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("esp32-devkitc");
        var module = IlToTir.Lower(WholeProgramPass.Analyze(
            InterruptCheckTests.Load("using System;\nusing ChipSharp.Hardware;\n\n" + body), target));

        Assert.Equal(used, UartConsoleRuntime.UsedBy(module));
    }

    private static double Time(Match match) => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\[ *([\d.]+) ms\] input: UART")]
    private static partial Regex Sent();
}
