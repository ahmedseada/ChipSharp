using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Components;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// What a program that polls a serial port gets when its port has a hardware queue (the RP2040's and the RP2350's PL011): each
/// byte with its stop bit, not once 32 bits of quiet have passed. Two simulated boards on one line (chipsim two-chips,
/// tools/rp2040-sim/two-chips.mjs in C#, whose port model has the queue's levels and time-out): a LIN responder that polls, from
/// Main and from the timer's event, answers with 1 to 8 bytes inside the time LIN gives it, and one that waits for the port's
/// event does not, as the documentation says; and every byte of a burst comes in its order. The Modbus master's quiet of 3.5
/// characters before each request, counted from the end of the last stop bit, at the lowest speeds and at the two sides of
/// 19200 baud.
/// </summary>
public sealed partial class UartPollingSimulatorTests : IDisposable
{
    private const double Bit = 1e6 / 19_200;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // --- a LIN responder

    /// <summary>Asks for the identifier 17 eight times, for 1 to 8 bytes, and says how each went.</summary>
    private const string Commander = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
        var commander = new LinCommander(1);
        Bytes8 data = default;
        Timing.DelayMilliseconds(3);
        for (var count = 1; count <= 8; count++)
        {
            var status = commander.Request(17, data[..count]);
            var right = 0;
            for (var i = 0; i < count; i++)
            {
                right += data[i] == 16 * count + i ? 1 : 0;
            }

            Console.WriteLine($"{count}: {(int)status} {right}");
            Timing.DelayMilliseconds(5);
        }

        while (true)
        {
        }
        """;

    /// <summary>Answers 17 with one byte more each time, taking the port as <paramref name="how"/> says.</summary>
    private static string Responder(string how)
    {
        var (before, loop, handler) = how switch
        {
            "main" => ("", "Take(false);", ""),
            "timer" => ("Timing.EveryMicroseconds(200);", "", "[Interrupt(Event.Timer)]\n    static void Tick() => Take(true);"),
            _ => ("Uart.Watch(1);", "", "[Interrupt(Event.Uart)]\n    static void Received() => Take(true);"),
        };
        return $$"""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static LinResponder s_node = new LinResponder(1);
                static int s_count = 1;
                static Bytes8 s_data;

                static void Main()
                {
                    Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
                    {{before}}
                    while (true)
                    {
                        {{loop}}
                    }
                }

                static void Take(bool inHandler)
                {
                    while (s_node.Update(inHandler) is var what && what != LinEvent.None)
                    {
                        if (what == LinEvent.Header && s_node.Id == 17)
                        {
                            for (var i = 0; i < s_count; i++)
                            {
                                s_data[i] = (byte)(16 * s_count + i);
                            }

                            s_node.Respond(s_data[..s_count]);
                            s_count++;
                        }
                    }
                }

                {{handler}}
            }
            """;
    }

    [SimulatorTheory]
    [InlineData("pico", "main")]
    [InlineData("pico", "timer")]
    [Rp2350InlineData("rp2350-zero", "main")]
    [RunsLong]
    public async Task A_LIN_responder_that_polls_answers_in_time_with_one_to_eight_bytes(string target, string how)
    {
        var (output, late) = await AnswersAsync(target, how);

        Assert.Equal(Enumerable.Range(1, 8).Select(count => $"A: {count}: 0 {count}"), Lines(output, "A: "));
        Assert.Equal(Enumerable.Range(1, 8), late.Keys.Order());
        // a response of n bytes may take 1.4 times its nominal 10 (n + 1) bits (LIN 2.2A, 2.3.2): 4 (n + 1) are for its beginning
        Assert.All(late, answer => Assert.InRange(answer.Value, 0, 4 * (answer.Key + 1)));
        Assert.InRange(late.Values.Max(), 0, how == "main" ? 1.5 : 5);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task By_the_ports_event_the_header_comes_after_32_bits_of_quiet_in_time_for_eight_bytes_only()
    {
        var (_, late) = await AnswersAsync("pico", "event");

        Assert.All(late, answer => Assert.InRange(answer.Value, 31, 35));
        Assert.InRange(late[8], 0, 36);
    }

    /// <summary>Runs the commander with a responder: what they wrote, and by the answer's length how many bits after the header it began.</summary>
    private async Task<(string Output, Dictionary<int, double> Late)> AnswersAsync(string target, string how)
    {
        var commander = await BuildAsync(Commander, "Commander", "pico");
        var responder = await BuildAsync(Responder(how), "Responder", target);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(commander, responder, 130, "--lin", "1=1");

        Assert.True(exitCode == 0, output);
        // a frame's bytes: the sync byte, the identifier, the data and the checksum; the longest wait between the starts of two of
        // them is that before the answer, beyond a byte's own ten bits
        var late = new Dictionary<int, double>();
        foreach (var frame in LinFrame().Matches(output).Cast<Match>())
        {
            var count = int.Parse(frame.Groups[1].Value, CultureInfo.InvariantCulture) - 3;
            Assert.InRange(count, 1, 8);
            late[count] = double.Parse(frame.Groups[2].Value, CultureInfo.InvariantCulture) / Bit - 10;
        }

        return (output, late);
    }

    // --- the bytes and their order

    [SimulatorFact]
    public async Task What_Available_says_can_be_read_at_once_and_a_burst_comes_in_its_order()
    {
        var sender = await BuildAsync("""
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 4, rx: 5, 115_200);
            Timing.DelayMilliseconds(2);
            for (var i = 0; i < 200; i++)
            {
                Uart.WriteByte(1, (byte)i);
                if (i % 23 == 0)
                {
                    Timing.DelayMicroseconds(1 + 13 * i);                       // bursts that fill the queue and lone bytes
                }
            }

            while (true)
            {
            }
            """, "Sender", "pico");
        var receiver = await BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 4, rx: 5, 115_200);
            var (count, wrong, none) = (0, 0, 0);
            while (count < 200)
            {
                for (var waiting = Uart.Available(1); waiting > 0; waiting--)
                {
                    var value = Uart.ReadByte(1);
                    none += value < 0 ? 1 : 0;
                    wrong += value != count++ ? 1 : 0;
                }

                Timing.DelayMicroseconds(300);
            }

            Console.WriteLine($"{count} bytes, {wrong} wrong, {none} missing");
            while (true)
            {
            }
            """, "Receiver", "pico");

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(sender, receiver, 60, "--uart", "1=1");

        Assert.True(exitCode == 0, output);
        Assert.Contains("B: 200 bytes, 0 wrong, 0 missing", output);
    }

    // --- the Modbus master's quiet

    [SimulatorTheory]
    [InlineData(300)]
    [InlineData(600)]
    [InlineData(19_200)]
    [InlineData(115_200)]
    [RunsLong]
    public async Task The_Modbus_master_keeps_the_line_quiet_for_3_5_characters_before_each_request(int baud)
    {
        var program = await BuildAsync($$"""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var bus = new ModbusMaster(port: 1, tx: 4, rx: 5, baud: {{baud}});
            Span<ushort> register = stackalloc ushort[1];
            for (var i = 0; i < 3; i++)
            {
                Console.WriteLine(bus.ReadRegisters(17, 107, register) ? register[0] : -(int)bus.Error);
            }
            """, "Modbus", "pico");

        var run = await Rp2040Simulator.RunAsync(program, baud < 1_000 ? 2_600 : 120, "--uart-timing", "--serial", "1=modbus");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["555", "555", "555"], Encoding.ASCII.GetString(run.Uart0).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        // the unit answers 2 ms after it took the request, 7 bytes of 11 bits (8E1); the next request's 8 bytes end when the port
        // says; between the two the line is quiet
        var bit = 1_000.0 / baud;
        var answers = Answer().Matches(run.Output).Select(m => Number(m) + 2 + 77 * bit).ToList();
        var requests = Request().Matches(run.Output).Select(m => Number(m) - 88 * bit).ToList();
        Assert.Equal((3, 3), (answers.Count, requests.Count));
        foreach (var (ended, begins) in answers.Zip(requests.Skip(1)))
        {
            // 3.5 characters of 11 bits, and 1.75 ms above 19200 baud (Modbus over Serial Line V1.02, 2.5.1.1); the program printed a line between
            var least = baud > 19_200 ? 1.75 : 38.5 * bit;
            Assert.InRange(begins - ended, least - 0.002, least + 2 * bit + 0.6);
        }
    }

    /// <summary>
    /// The same quiet between two boards whose ports sample a line of levels: the master has the answer's last byte in the middle
    /// of its stop bit, half a bit before it is over, and counts from its end all the same. Each board's driver-enable pin rises
    /// with its first start bit: the unit's, the second board's, with the answer's, whose 7 bytes of 11 bits follow.
    /// </summary>
    [SimulatorTheory]
    [InlineData("pico", 9_600)]
    [InlineData("pico", 19_200)]
    [Rp2350InlineData("rp2350-zero", 19_200)]
    [RunsLong]
    public async Task The_Modbus_masters_quiet_begins_at_the_end_of_the_answers_last_stop_bit(string target, int baud)
    {
        var master = await BuildAsync($$"""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Timing.DelayMilliseconds(2);
            var bus = new ModbusMaster(port: 1, tx: 4, rx: 5, baud: {{baud}}, driverEnable: 6);
            Span<ushort> register = stackalloc ushort[1];
            var first = bus.ReadRegisters(17, 107, register);
            var second = bus.ReadRegisters(17, 107, register);
            Console.WriteLine($"{first} {second} {register[0]}");
            while (true)
            {
            }
            """, "Master", target);
        var unit = await BuildAsync($$"""
            using ChipSharp.Hardware;

            Uart.Open(1, tx: 4, rx: 5, {{baud}}, UartParity.Even, 8, UartStopBits.One);
            Uart.DriverEnable(1, 6);
            while (true)
            {
                for (var count = 0; count < 8;)
                {
                    count += Uart.ReadByte(1) >= 0 ? 1 : 0;
                }

                Timing.DelayMicroseconds(36 * 1_000_000 / {{baud}});
                Uart.Write(1, 17, 3, 2, 2, 43, 56, 248);
            }
            """, "Unit", "pico");

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(master, unit, 80, "--uart", "1=1", "--show", "A6", "--show", "B6");

        Assert.True(exitCode == 0, output);
        Assert.Contains("A: True True 555", output);
        var bit = 1_000.0 / baud;
        var sending = Enabled().Matches(output).Select(m => (At: Number(m), Board: m.Groups[2].Value)).ToList();
        Assert.Equal("ABAB", string.Concat(sending.Select(s => s.Board)));       // request, answer, request, answer
        Assert.InRange((sending[2].At - sending[1].At - 77 * bit) / bit, 38.5, 40);
    }

    private static double Number(Match match) => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

    private static IEnumerable<string> Lines(string output, string prefix) => output.Split('\n')
        .Select(line => line.IndexOf(prefix, StringComparison.Ordinal) is var at and >= 0 ? line[at..].TrimEnd() : "").Where(line => line.Length > 0);

    private async Task<string> BuildAsync(string source, string name, string target)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, name + target)).FullName;
        var dll = Path.Combine(folder, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, "ChipSharp.Components.dll"));
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, "ChipSharp.Hardware.dll"));
        return await ChipBuilds.CliBuildDllAsync(dll, name, target, folder);
    }

    [GeneratedRegex(@"line: break [\d.]+ us, mark [\d.]+ us: (\d+) bytes, 85 17 .*\(at most ([\d.]+) us apart\)")]
    private static partial Regex LinFrame();

    [GeneratedRegex(@"\[ *([\d.]+) ms\] ([AB]): pin 6 high")]
    private static partial Regex Enabled();

    [GeneratedRegex(@"\[ *([\d.]+) ms\] UART1 Modbus answers")]
    private static partial Regex Answer();

    [GeneratedRegex(@"UART1 sent 8 bytes: .*, the last stop bit at ([\d.]+) ms")]
    private static partial Regex Request();
}
