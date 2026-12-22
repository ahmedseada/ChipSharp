using System.Diagnostics;
using System.Text;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// EspNow on the PC (networking N5a; docs/hardware/esp-now.md, "On the PC"): the stand-in whose peers a script plays, on a
/// clock of its own that each call moves, and whose trace says what was sent and what came. Peers that acknowledge, ignore
/// and go away; the broadcast; the queue of eight; a message cut to the buffer; Stop and Start again; the twenty addresses a
/// chip sends to; the same trace on host, host-c and host-vm; no script and no trace; and what is wrong with a script, a file
/// or an argument, word for word.
/// </summary>
public sealed class EspNowHostTests : IDisposable
{
    private const string Peer = "24:0a:c4:12:34:57";
    private const string Gone = "24:0a:c4:12:34:58";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The documentation's program: it answers each message.</summary>
    private const string Pong = """
        using System;
        using ChipSharp.Hardware;

        EspNow.Start(channel: 6);
        Span<byte> message = stackalloc byte[250];
        while (true)
        {
            var count = EspNow.Receive(message, out var from);
            if (count > 0)
            {
                Console.Write(count);
                Console.Write(" bytes from ");
                Console.WriteLine(from);
                Console.WriteLine(EspNow.Send(from, "pong"u8) ? "acknowledged" : "nobody there");
            }
        }
        """;

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task The_documentations_program_answers_a_peer_that_is_there_and_one_that_has_gone(string target)
    {
        var program = await BuildAsync(Pong, "Pong", target);

        var run = await RunAsync(program, $"""
            # one peer answers, the other has gone
            10 acknowledge {Peer}

            20 message {Peer.ToUpperInvariant()} 70 69 6E 67
            30 message {Gone.Replace(':', '-')} 70 69 6e 67
            200 end
            """);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal([$"4 bytes from {Peer}", "acknowledged", $"4 bytes from {Gone}", "nobody there"], run.Lines);
        Assert.Equal(
        [
            "0 start channel 6",
            $"10 peer acknowledge {Peer}",
            $"20 peer message {Peer} 70 69 6E 67",
            $"21 send {Peer} 70 6F 6E 67",
            $"30 peer message {Gone} 70 69 6E 67",
            $"31 send {Gone} 70 6F 6E 67 not acknowledged",
            "200 end",
        ], run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-vm")]
    public async Task The_queue_the_buffer_the_twenty_addresses_and_Stop_do_as_a_chips_do(string target)
    {
        // each comment is the time of the stand-in's clock at which the line runs: a poll is a millisecond
        var program = await BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> big = stackalloc byte[250];
            Span<byte> two = stackalloc byte[2];
            Console.WriteLine(EspNow.Address);                                  // before Start too
            Console.WriteLine(EspNow.Start());                                  // 0
            Console.WriteLine(EspNow.Send(MacAddress.Broadcast, [1]));          // 1: sent, whoever hears it
            Console.WriteLine(EspNow.Send(new MacAddress(36, 10, 196, 18, 52, 87), [2], 20));   // 2 to 22: nobody yet
            while (EspNow.Available < 8)                                        // ten come at 30: two are lost
            {
            }

            Console.WriteLine(EspNow.Available);
            Console.WriteLine(EspNow.Receive(two, out var from));               // cut to two bytes, the rest dropped
            Console.WriteLine(two[0]);
            Console.WriteLine(EspNow.Receive(default, out from));               // nothing, and the message is gone
            Console.WriteLine(EspNow.Receive(big, out from));
            Console.WriteLine(big[0]);
            Console.WriteLine(from);
            EspNow.Stop();                                                      // the five that wait are gone
            Console.WriteLine(EspNow.Start(3));
            Console.WriteLine(EspNow.Available);
            Console.WriteLine(EspNow.Receive(big, out from) + (from == default ? 100 : 0));
            for (var i = 0; i < 19; i++)
            {
                EspNow.Send(new MacAddress(2, 0, 0, 0, 1, (byte)i), [3], 1);
            }

            Console.WriteLine(EspNow.Send(MacAddress.Broadcast, [4]));          // the twentieth address
            Console.WriteLine(EspNow.Send(MacAddress.Broadcast, [5]));          // no new one
            Console.WriteLine(EspNow.Send(new MacAddress(2, 0, 0, 0, 1, 99), [6], 1));   // the twenty-first
            EspNow.Stop();
            EspNow.Start(3);
            Console.WriteLine(EspNow.Send(MacAddress.Broadcast, [7]));          // the list was cleared
            """, "Queue", target);

        var run = await RunAsync(program, string.Concat(Enumerable.Range(1, 10).Select(i => $"30 message {Peer} {i:X2} 10 20\n")));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["02:00:00:00:00:01", "True", "True", "False", "8", "2", "1", "0", "3", "3", Peer, "True", "0", "100", "True", "True",
            "False", "True"], run.Lines);
        Assert.Equal("0 start channel 0", run.Trace[0]);
        Assert.Equal("1 send ff:ff:ff:ff:ff:ff 01", run.Trace[1]);
        Assert.Equal($"2 send {Peer} 02 not acknowledged", run.Trace[2]);
        Assert.Equal($"30 peer message {Peer} 08 10 20", run.Trace[10]);
        Assert.Equal($"30 peer message {Peer} 09 10 20 dropped (queue full)", run.Trace[11]);
        Assert.Equal($"30 peer message {Peer} 0A 10 20 dropped (queue full)", run.Trace[12]);
        Assert.Contains(run.Trace, line => line.EndsWith(" send 02:00:00:00:01:63 06 refused (20 peers)", StringComparison.Ordinal));
        Assert.Equal(2, run.Trace.Count(line => line.EndsWith(" stop", StringComparison.Ordinal)));
    }

    [HostFact]
    public async Task A_peer_that_is_told_to_ignore_or_comes_while_a_Send_waits_and_messages_before_Start()
    {
        var program = await BuildAsync($$"""
            using System;
            using ChipSharp.Hardware;

            for (var i = 0; i < 9; i++)
            {
                _ = EspNow.Available;                                           // 1 to 9: not started, the message at 5 is lost
            }

            EspNow.Start(1);
            var peer = new MacAddress(36, 10, 196, 18, 52, 87);
            Console.WriteLine(EspNow.Send(peer, [1], 40));                      // 10: acknowledges
            while (EspNow.Available == 0)                                       // to 60: it ignores from 50 on
            {
            }

            Console.WriteLine(EspNow.Send(peer, [2], 40));                      // 61 to 101: the message at 80 comes meanwhile
            Console.WriteLine(EspNow.Available);
            """, "Ignore", "host");

        var run = await RunAsync(program, $"5 message {Peer} 01\n8 acknowledge {Peer}\n50 ignore {Peer}\n60 message {Peer} 02\n80 message {Peer} 03\n");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["True", "False", "2"], run.Lines);
        Assert.Equal($"5 peer message {Peer} 01 dropped (not started)", run.Trace[0]);
        Assert.Equal("9 start channel 1", run.Trace[2]);
        Assert.Contains($"61 send {Peer} 02 not acknowledged", run.Trace);
        Assert.Contains($"80 peer message {Peer} 03", run.Trace);
    }

    [HostFact]
    public async Task Without_a_script_nobody_answers_and_without_a_trace_no_file_is_made()
    {
        var program = await BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(EspNow.Start(1));
            Console.WriteLine(EspNow.Send(MacAddress.Broadcast, [1]));
            Console.WriteLine(EspNow.Send(new MacAddress(2, 0, 0, 0, 0, 9), [1]));
            Console.WriteLine(EspNow.Available);
            """, "Alone", "host");

        var run = await RunAsync(program, script: null, trace: false);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["True", "True", "False", "0"], run.Lines);
        Assert.Empty(Directory.GetFiles(run.Folder));
    }

    [HostFact]
    public async Task A_line_that_is_no_step_stops_the_program_at_its_first_call_with_the_line_and_why()
    {
        var program = await BuildAsync(Pong, "Script", "host");
        foreach (var (line, why) in new[]
        {
            ("acknowledge " + Peer, "it does not start with a time, a whole number of milliseconds from 1"),
            ("0 end", "its time is not a whole number of milliseconds from 1"),
            ("7", "it has a time and no step"),
            ("7 stop", "there is no step \"stop\" (the steps are acknowledge, ignore, message and end)"),
            ("7 end now", "end takes nothing after it"),
            ("7 ignore", "ignore takes a MAC address, e.g. 24:0a:c4:12:34:56"),
            ("7 acknowledge 24:0a", "acknowledge takes a MAC address, e.g. 24:0a:c4:12:34:56"),
            ($"7 acknowledge {Peer} 01", "acknowledge takes nothing after its MAC address"),
            ("7 acknowledge ff:ff:ff:ff:ff:ff", "a peer's address is a single device's, not a group's or the broadcast address"),
            ($"7 message {Peer} 1", "\"1\" is not a byte: a byte is two hex digits"),
            ($"7 message {Peer} 0G", "\"0G\" is not a byte: a byte is two hex digits"),
            ($"7 message {Peer}", "a message has 1 to 250 bytes, and this one has none"),
            ("3 end", "its time is before the step above's: the steps go in order"),
        })
        {
            var run = await RunAsync(program, $"# a comment\n5 ignore {Peer}\n{line}\n");

            Assert.NotEqual(0, run.ExitCode);
            Assert.Contains($"System.FormatException: Line 3 of the ESP-NOW peers' script (CHIPSHARP_ESPNOW_SCRIPT), \"{line}\", is not a " +
                $"step: {why}.", run.Errors + string.Join('\n', run.Lines));
            Assert.Empty(run.Trace);                                            // the script is read before the trace is made
        }

        var tooLong = await RunAsync(program, $"7 message {Peer}{string.Concat(Enumerable.Repeat(" 01", 251))}\n");
        Assert.Contains("a message has at most 250 bytes.", tooLong.Errors + string.Join('\n', tooLong.Lines));
        var tooMany = await RunAsync(program, string.Concat(Enumerable.Range(0, 65).Select(i => $"7 acknowledge 02:00:00:00:00:{i:x2}\n")));
        Assert.Contains("at most 64 peers acknowledge at a time.", tooMany.Errors + string.Join('\n', tooMany.Lines));
    }

    [HostFact]
    public async Task A_script_or_a_trace_that_cannot_be_opened_is_named_and_the_script_is_never_overwritten()
    {
        var program = await BuildAsync(Pong, "Files", "host");
        Directory.CreateDirectory(_scratch);
        var missing = Path.Combine(_scratch, "missing.txt");
        var run = await RunAsync(program, script: null, trace: false, scriptPath: missing);
        Assert.Contains($"System.IO.IOException: The ESP-NOW peers' script (CHIPSHARP_ESPNOW_SCRIPT), '{missing}', cannot be read.",
            run.Errors + string.Join('\n', run.Lines));

        var long1 = Path.Combine(_scratch, "long.txt");
        await File.WriteAllTextAsync(long1, new string('#', (1 << 20) + 1));
        run = await RunAsync(program, script: null, trace: false, scriptPath: long1);
        Assert.Contains("has more than a megabyte (1048576 bytes).", run.Errors + string.Join('\n', run.Lines));

        var same = Path.Combine(_scratch, "same.txt");
        await File.WriteAllTextAsync(same, "5 end\n");
        run = await RunAsync(program, script: null, trace: false, scriptPath: same, tracePath: same);
        Assert.Contains($"System.IO.IOException: The ESP-NOW trace (CHIPSHARP_ESPNOW_TRACE), '{same}', cannot be written (its folder must " +
            "be there, and it cannot be the script).", run.Errors + string.Join('\n', run.Lines));
        Assert.Equal("5 end\n", await File.ReadAllTextAsync(same));
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task What_it_does_not_take_stops_the_program_with_what_it_takes(string target)
    {
        const string Data = "System.ArgumentException: An ESP-NOW message has 1 to 250 bytes. (Parameter 'data')";
        const string Channel = "System.ArgumentOutOfRangeException: An ESP-NOW channel is 1 to 13, or 0 for the station's. (Parameter 'channel')";
        const string Timeout = "System.ArgumentOutOfRangeException: The time EspNow.Send waits for the peer's acknowledgement must be above 0 " +
            "milliseconds. (Parameter 'timeoutMilliseconds')";
        var program = await BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> data = stackalloc byte[251];
            Try(0, data[..1], 0, 10);                                            // before Start
            Try(-1, default, 0, 0);
            Try(14, default, 0, 0);
            EspNow.Start(13);
            Try(0, default, 0, 10);
            Try(0, data, 0, 10);
            Try(0, data[..1], 0, 0);
            Try(0, data[..1], 0, -5);
            Try(0, data[..250], 0, 10);

            static void Try(int channel, Span<byte> data, int unused, int timeout)
            {
                try
                {
                    Console.WriteLine(channel != 0 ? EspNow.Start(channel) : EspNow.Send(MacAddress.Broadcast, data, timeout));
                }
                catch (Exception e)
                {
                    Console.WriteLine($"{e.GetType()}: {e.Message}");
                }
            }
            """, "Arguments", target);

        var run = await RunAsync(program, "");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["System.InvalidOperationException: EspNow.Send needs ESP-NOW started: call EspNow.Start first.",
            Channel, "Actual value was -1.", Channel, "Actual value was 14.", Data, Data, Timeout, "Actual value was 0.", Timeout,
            "Actual value was -5.", "True"], run.Lines);
    }

    // --- helpers

    private sealed record Run(int ExitCode, string[] Lines, string Errors, string[] Trace, string Folder)
    {
        public override string ToString() => $"exit code {ExitCode}\n{string.Join('\n', Lines)}\n{Errors}\n--- trace ---\n{string.Join('\n', Trace)}";
    }

    private Task<string> BuildAsync(string source, string name, string target) =>
        ChipBuilds.CliBuildAsync(source, name + target.Replace("-", ""), target, _scratch, ".exe");

    /// <summary>
    /// Runs the program in a folder of its own with the two variables of the stand-in, and none of the test run's own: the
    /// script in a file beside it (<paramref name="scriptPath"/> when given), and the trace read back.
    /// </summary>
    private async Task<Run> RunAsync(string program, string? script, bool trace = true, string? scriptPath = null, string? tracePath = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, Guid.NewGuid().ToString("N"))).FullName;
        var files = Directory.CreateDirectory(folder + "-files").FullName;
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment.Remove("CHIPSHARP_ESPNOW_SCRIPT");
        start.Environment.Remove("CHIPSHARP_ESPNOW_TRACE");
        if (script is not null)
        {
            scriptPath = Path.Combine(files, "peers.txt");
            await File.WriteAllTextAsync(scriptPath, script);
        }

        if (scriptPath is not null)
        {
            start.Environment["CHIPSHARP_ESPNOW_SCRIPT"] = scriptPath;
        }

        tracePath ??= trace ? Path.Combine(files, "trace.txt") : null;
        if (tracePath is not null)
        {
            start.Environment["CHIPSHARP_ESPNOW_TRACE"] = tracePath;
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{program}' did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{program}' ran for more than a minute.");
        }

        var traced = trace && File.Exists(tracePath) ? await File.ReadAllTextAsync(tracePath) : "";
        Assert.DoesNotContain("\r", traced);
        return new Run(process.ExitCode, (await output).Split("\r\n", StringSplitOptions.RemoveEmptyEntries), await errors,
            traced.Split('\n', StringSplitOptions.RemoveEmptyEntries), folder);
    }
}
