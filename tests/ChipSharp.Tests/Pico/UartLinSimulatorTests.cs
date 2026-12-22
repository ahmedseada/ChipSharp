using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// LIN on the Pico's UART (docs/hardware/uart.md, "Breaks"; docs/components/dmx-lin.md) in rp2040js: a commander's header
/// made of Uart's own calls (a break of 13 bits at 19200 baud, 677 µs, a mark of at least 52, the sync byte 85 and the
/// identifier with its parity bits) and a responder's answer read back with its enhanced checksum; and the example
/// pico-lin on two simulated Picos on one wire (tools/rp2040-sim/two-chips.mjs --lin), the commander's LinCommander asking,
/// the responder's LinResponder answering from the timer event, as its README runs it. Never on a real bus.
/// </summary>
public sealed partial class UartLinSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The time a byte of 10 bits takes at 19200 baud, in milliseconds.</summary>
    private const double ByteMilliseconds = 10.0 / 19200 * 1000;

    [SimulatorFact]
    public async Task A_LIN_header_is_a_break_of_13_bits_a_mark_the_sync_byte_and_the_identifier_and_the_answer_reads_back()
    {
        // frame 17: its parity bits P0 (ID0 ^ ID1 ^ ID2 ^ ID4) and P1 (not ID1 ^ ID3 ^ ID4 ^ ID5) are both 0, so the
        // protected identifier is 17 too; the answer's enhanced checksum is the inverted sum, with carries, of the
        // identifier and the data
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            Uart.Open(1, 4, 5, 19_200);
            Timing.DelayMilliseconds(2);
            Uart.SendBreak(1, 677, 52);
            Uart.WriteByte(1, 85);
            Uart.WriteByte(1, 17);
            Uart.WaitSent(1);
            Span<byte> answer = stackalloc byte[4];
            var got = 0;
            while (got < answer.Length)
            {
                var value = Uart.ReadByte(1);
                if (value >= 0)
                {
                    answer[got++] = (byte)value;
                }
            }

            var sum = 17;
            for (var i = 0; i < 3; i++)
            {
                sum += answer[i];
                if (sum > 255)
                {
                    sum -= 255;
                }
            }

            Console.WriteLine($"answer {answer[0]} {answer[1]} {answer[2]}, checksum {answer[3]} {(answer[3] == (byte)~sum ? "right" : "wrong")}");
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "LinHeader", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 20, "--uart-timing", "--send", @"1=\x00\x00\x01\xed@6ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.DoesNotContain("UART1 format", run.Output, StringComparison.Ordinal);   // 8N1, as LIN's bytes are
        var start = Times(run, "UART1 break").Single();
        Assert.InRange(start, 2, 2.1);
        var ended = BreakEnded().Match(run.Output);
        Assert.True(ended.Success, run.Output);
        var low = double.Parse(ended.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.InRange(low, 677, 690);                                                  // 13 bits at 19200 baud, a few us more
        var sent = Sent().Match(run.Output);
        Assert.True(sent.Success, run.Output);
        Assert.Equal("55 11", sent.Groups[1].Value);                                    // the sync byte and the identifier
        var firstStart = double.Parse(sent.Groups[2].Value, CultureInfo.InvariantCulture) - 2 * ByteMilliseconds;
        var mark = firstStart - double.Parse(ended.Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(mark, 0.052, 0.070);                                             // the delimiter: at least 52 us
        Assert.Equal("answer 0 0 1, checksum 237 right\r\n", Encoding.ASCII.GetString(run.Uart0));
    }

    /// <summary>
    /// examples/pico-lin as its README runs it: both Picos on one wire, the second one's GPIO 14 low (the responder), the
    /// commander's button pressed at 60 ms: the commander finds the lamp off, then on; each frame 17 on the line is the
    /// header (a break of at least 13 bits, its mark), 85 17 and the responder's three bytes with their checksum; the
    /// responder's LED lights.
    /// </summary>
    [SimulatorFact]
    public async Task Pico_lin_on_two_Picos_switches_the_responders_lamp_with_LinCommander_and_LinResponder()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("pico-lin"), Path.Combine(_scratch, "pico-lin"));
        var uf2 = await ChipBuilds.CliBuildDllAsync(dll, "PicoLin", "pico", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(uf2, uf2, 130, "--lin", "1=1", "--input", "A14=high", "--input",
            "B14=low", "--input", "A15=high", "--input", "A15=low@60ms", "--show", "B25");

        Assert.True(exitCode == 0, output);
        var lines = output.Split('\n');
        Assert.Contains(lines, line => line.EndsWith("A: LIN commander, 19200 baud", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.EndsWith("B: LIN responder, 19200 baud", StringComparison.Ordinal));
        var off = Time(lines, "A: the responder's lamp is off");
        var on = Time(lines, "A: the responder's lamp is on");
        Assert.True(off < 60, output);
        Assert.InRange(on, 60, 110);
        Assert.InRange(Time(lines, "B: pin 25 high"), on, 120);
        Assert.DoesNotContain(lines, line => line.Contains("no responder answers", StringComparison.Ordinal) ||
            line.Contains("damaged", StringComparison.Ordinal) || line.Contains("something else", StringComparison.Ordinal) ||
            line.Contains("silent", StringComparison.Ordinal));

        // every frame 17 on the wire: the header, then the responder's lamp (0, later 1), its error flag, its count, the
        // checksum
        var frames = lines.Select(line => Frame().Match(line)).Where(m => m.Success && m.Groups[3].Value.StartsWith("85 17 ",
            StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(frames);
        Assert.All(frames, frame =>
        {
            Assert.InRange(double.Parse(frame.Groups[1].Value, CultureInfo.InvariantCulture), 677, 800);
            Assert.InRange(double.Parse(frame.Groups[2].Value, CultureInfo.InvariantCulture), 52, 200);
            var bytes = frame.Groups[3].Value.Split(' ').Select(int.Parse).ToArray();
            Assert.Equal(6, bytes.Length);
            var sum = 17;
            foreach (var value in bytes[2..5])
            {
                sum += value;
                sum -= sum > 255 ? 255 : 0;
            }

            Assert.Equal(~sum & 255, bytes[5]);
        });
        Assert.Contains(frames, frame => frame.Groups[3].Value.StartsWith("85 17 0 0 ", StringComparison.Ordinal));
        Assert.Contains(frames, frame => frame.Groups[3].Value.StartsWith("85 17 1 0 ", StringComparison.Ordinal));
    }

    private static IEnumerable<double> Times(SimulatorRun run, string text) =>
        run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 16 && line[16..] == text)
            .Select(line => double.Parse(line[1..11], CultureInfo.InvariantCulture));

    private static double Time(IEnumerable<string> lines, string text) =>
        double.Parse(lines.First(line => line.EndsWith(text, StringComparison.Ordinal))[1..11], CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\[\s*([0-9.]+) ms\] UART1 break ended, ([0-9.]+) us low")]
    private static partial Regex BreakEnded();

    [GeneratedRegex(@"UART1 sent 2 bytes: ([0-9a-f ]+), the last stop bit at ([0-9.]+) ms")]
    private static partial Regex Sent();

    [GeneratedRegex(@"line: break ([0-9.]+) us, mark ([0-9.]+) us: \d+ bytes, ([0-9 ]+?) \(")]
    private static partial Regex Frame();
}
