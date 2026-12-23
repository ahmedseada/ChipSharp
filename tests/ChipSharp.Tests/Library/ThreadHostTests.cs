using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Thread on the PC (ChipSharp.Hardware.ThreadNetwork, the target "host" with <c>"thread": true</c>), on Windows and on Linux:
/// the shared core (src/ChipSharp.Runtime.Shared/chipsharp_thread.c, which a chip's radio will use too) over the stand-in with
/// a scripted network (src/ChipSharp.Runtime.Windows/chipsharp_thread_windows.c, whose top has the script's and the trace's
/// form). Programs are built for <c>host</c> and <c>host-c</c>, run with a script, and what they print and their trace compared:
/// a network made, joined, joined with a code, given and handed on; one network kept at a time; the waits and their ends; the
/// roles; messages both ways, in their order, cut and dropped; what stops a program; scripts that are none; no credentials and no
/// code in any trace; nothing of it in a program that does not use it; no heap needed.
/// </summary>
public sealed class ThreadHostTests : IDisposable
{
    private const string ScriptVariable = "CHIPSHARP_THREAD_SCRIPT";

    private const string TraceVariable = "CHIPSHARP_THREAD_TRACE";

    /// <summary>This board's address in the stand-in's network, without the board's number at its end.</summary>
    private const string Board = "fd43:5348:4152:5000::";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Directory.CreateTempSubdirectory("chipsharp-thread-").FullName;

    public void Dispose() => Scratch.Delete(_scratch);

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Without_a_script_a_board_makes_a_network_and_leads_it_alone(string target)
    {
        var run = await RunAsync("""
            Show("start");
            Console.WriteLine($"join {ThreadNetwork.Join()}");
            Show("no network");
            Console.WriteLine($"create {ThreadNetwork.Create("Büro 2")}");
            Show("made");
            ThreadNetwork.Leave();
            Show("left");
            Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.EndDevice, 100)}");
            Show("an end device alone");
            Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.Router)}");
            Show("a router alone");
            ThreadNetwork.Forget();
            Show("forgotten");
            Console.WriteLine($"join {ThreadNetwork.Join()}");
            Show("end");
            """, "Alone", target, script: null);

        Assert.Equal($"""
            start: 0 False False None ::
            join False
            no network: 0 False False NoNetwork ::
            create True
            made: 4 True True None {Board}1
            left: 0 True False None ::
            join False
            an end device alone: 1 True False Timeout ::
            join True
            a router alone: 4 True True None {Board}1
            forgotten: 0 False False None ::
            join False
            end: 0 False False NoNetwork ::

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["create \"Büro 2\"", "join as a router", "state searching", "state leader", "leave", "state off",
            "join as an end device", "state searching", "join as a router", "state leader", "leave", "state off", "forget"], run.Events);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_board_that_kept_its_network_joins_it_when_it_comes_in_reach(string target)
    {
        var run = await RunAsync("""
            Show("start");
            Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.SleepyEndDevice, 50)}");
            Show("not in reach");
            while (!ThreadNetwork.IsConnected) { }
            Show("in reach");
            while (ThreadNetwork.IsConnected) { }
            Show("gone");
            Console.WriteLine($"join {ThreadNetwork.Join(ThreadRole.SleepyEndDevice)}");
            Show("back");
            """, "Kept", target, """
            # a board that restarts
            0 keep
            100 up
            200 down
            300 up
            """);

        Assert.Equal($"""
            start: 0 True False None ::
            join False
            not in reach: 1 True False Timeout ::
            in reach: 2 True True Timeout {Board}1
            gone: 1 True False Timeout ::
            join True
            back: 2 True True None {Board}1

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["0 network keep", "2 join as a sleepy end device", "2 state searching", "100 network up", "100 state child",
            "200 network down", "200 state searching", "300 network up", "300 state child"], run.Trace);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_router_leads_alone_and_the_network_makes_it_router_leader_or_child(string target)
    {
        var run = await RunAsync("""
            Console.WriteLine(ThreadNetwork.Join(ThreadRole.Router));
            var last = -1;
            for (var i = 0; i < 100; i++)
            {
                var state = (int)ThreadNetwork.State;
                if (state != last)
                {
                    last = state;
                    Console.WriteLine(state);
                }
            }

            Console.WriteLine($"{ThreadNetwork.Join(ThreadRole.EndDevice)} {(int)ThreadNetwork.State}");
            """, "Roles", target, """
            0 keep
            0 up
            5 become router
            10 become leader
            15 become child
            20 become router
            25 down
            30 up
            110 become router
            """, extra: "while (ThreadNetwork.State != ThreadNetworkState.Off) { if (++polls == 20) ThreadNetwork.Leave(); }");

        Assert.Equal("True\n2\n3\n4\n2\n3\n4\nTrue 2\n", run.Output);
        Assert.Equal(["0 network keep", "0 network up", "0 join as a router", "0 state searching", "1 state child",
            "5 network become router", "5 state router", "10 network become leader", "10 state leader", "15 network become child",
            "15 state child", "20 network become router", "20 state router", "25 network down", "25 state leader", "30 network up",
            "101 join as an end device", "101 state child", "110 network become router refused (an end device)",
            "122 leave", "122 state off"], run.Trace);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_joining_code_brings_the_credentials_or_its_reason(string target)
    {
        var run = await RunAsync("""
            ReadOnlySpan<string> wrong = ["", "ABCDE", "ABCDEFGHJKLMNPRSTUVWXY0123456789A", "ABCDEI", "ABCDEO", "ABCDEQ", "ABCDEZ", "ABC-DEF", "ABCDÉF"];
            foreach (var code in wrong)
            {
                Console.WriteLine($"{ThreadNetwork.JoinWithCode(code)} {(int)ThreadNetwork.Error}");
            }

            Console.WriteLine($"{ThreadNetwork.JoinWithCode("WRKSHP01", ThreadRole.EndDevice, 50)} {(int)ThreadNetwork.Error}");
            Show("nobody");
            Console.WriteLine($"{ThreadNetwork.JoinWithCode("WRKSHP02")} {(int)ThreadNetwork.Error}");
            Show("refused");
            Console.WriteLine($"{ThreadNetwork.JoinWithCode("  wrkshp01\r\n", ThreadRole.Router)} {(int)ThreadNetwork.Error}");
            Show("taken");
            Console.WriteLine($"{ThreadNetwork.JoinWithCode("WRKSHP01")} {(int)ThreadNetwork.Error}");
            Show("one network");
            """, "Code", target, """
            100 up
            200 accept wrkshp01
            """);

        Assert.Equal($"""
            {string.Concat(Enumerable.Repeat("False 5\n", 9))}False 1
            nobody: 0 False False Timeout ::
            False 6
            refused: 0 False False CodeRefused ::
            True 0
            taken: 2 True True None {Board}1
            False 3
            one network: 2 True True AlreadyHasNetwork {Board}1

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["code of 8 characters", "state searching", "state off", "code of 8 characters", "state searching", "network up",
            "network accept a code of 8 characters", "network refused the code", "state off", "code of 8 characters", "state searching",
            "network took the code", "state off", "join as a router", "state searching", "state child"], run.Events);
        Assert.DoesNotContain("wrkshp", run.TraceText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The other side of a joining code: one board a call, whichever comes with the code, and why none did. That another board
    /// adds one at the moment (Busy) is the simulated radio's to show (ThreadSimulationTests).
    /// </summary>
    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_board_is_added_by_its_code_or_the_reason_said(string target)
    {
        var run = await RunAsync("""
            Console.WriteLine($"{ThreadNetwork.AddWithCode("WRKSHP01")} {(int)ThreadNetwork.Error}");
            ThreadNetwork.Create("Workshop");
            ThreadNetwork.Leave();
            Console.WriteLine($"{ThreadNetwork.AddWithCode("WRKSHP01")} {(int)ThreadNetwork.Error}");
            ThreadNetwork.Join(ThreadRole.Router);
            ReadOnlySpan<string> wrong = ["", "ABCDE", "ABCDEFGHJKLMNPRSTUVWXY0123456789A", "ABCDEI", "ABC-DEF"];
            foreach (var code in wrong)
            {
                Console.WriteLine($"{ThreadNetwork.AddWithCode(code)} {(int)ThreadNetwork.Error}");
            }

            Console.WriteLine($"{ThreadNetwork.AddWithCode("WRKSHP01", 50)} {(int)ThreadNetwork.Error}");
            Show("nobody");
            Console.WriteLine($"{ThreadNetwork.AddWithCode("  wrkshp01\r\n", 100)} {(int)ThreadNetwork.Error}");
            Show("another");
            Console.WriteLine($"{ThreadNetwork.AddWithCode("WRKSHP01")} {(int)ThreadNetwork.Error}");
            Show("added");
            """, "Add", target, """
            100 joiner WRKSHP02
            200 joiner WRKSHP02
            210 joiner wrkshp01
            """);

        Assert.Equal($"""
            False 2
            False 7
            {string.Concat(Enumerable.Repeat("False 5\n", 5))}False 1
            nobody: 4 True True Timeout {Board}1
            False 6
            another: 4 True True CodeRefused {Board}1
            True 0
            added: 4 True True None {Board}1

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["add a code of 8 characters", "no board added", "add a code of 8 characters", "network joiner with a code of 8 characters",
            "board refused (another code)", "no board added", "add a code of 8 characters", "network joiner with a code of 8 characters",
            "board refused (another code)", "network joiner with a code of 8 characters", "board added"],
            run.Events.SkipWhile(line => !line.StartsWith("add", StringComparison.Ordinal)));
        Assert.DoesNotContain("wrkshp", run.TraceText, StringComparison.OrdinalIgnoreCase);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_program_that_stops_being_connected_while_it_adds_a_board_is_told(string target)
    {
        var run = await RunAsync("""
            ThreadNetwork.Join();
            Console.WriteLine($"{ThreadNetwork.AddWithCode("WRKSHP01", 5000)} {(int)ThreadNetwork.Error}");
            """, "AddLost", target, "0 keep\n0 up\n50 down\n");

        Assert.Equal("False 7\n", run.Output);
        Assert.Equal(["add a code of 8 characters", "network down", "state searching", "no board added"], run.Events.TakeLast(4));
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Credentials_go_from_board_to_board_as_text_and_a_kept_network_is_never_replaced(string target)
    {
        // a dataset with a key, as a real network's (a key of the test's own): a timestamp, channel 15, a PAN ID, an extended
        // one, the name "Net", a key of 16 bytes
        const string Real = "0E080000000000010000" + "000300000F" + "01021234" + "02081122334455667788" + "03034E6574" +
            "0510000102030405060708090A0B0C0D0E0F";
        var run = await RunAsync($$"""
            Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
            Console.WriteLine($"{ThreadNetwork.Export(text)} {(int)ThreadNetwork.Error}");
            ThreadNetwork.Create("Workshop");
            var length = ThreadNetwork.Export(text);
            Console.WriteLine($"{length} {(int)ThreadNetwork.Error}");
            for (var i = 0; i < length; i++)
            {
                Console.Write(text[i]);
            }

            Console.WriteLine();
            Console.WriteLine($"{ThreadNetwork.Create("Other")} {(int)ThreadNetwork.Error}");
            Console.WriteLine($"{ThreadNetwork.Import(text[..length])} {(int)ThreadNetwork.Error}");
            Span<char> again = stackalloc char[ThreadNetwork.MaxCredentials];
            Console.WriteLine(ThreadNetwork.Export(again) == length && again[..length].SequenceEqual(text[..length]));
            ThreadNetwork.Forget();
            Console.WriteLine($"{ThreadNetwork.Import(text[..length])} {ThreadNetwork.Join()}");

            ThreadNetwork.Forget();
            const string Real = "{{Real}}";
            ReadOnlySpan<string> wrong =
            [
                "", "0", "0E", "hello, world", Real[..^2], Real[..^1], Real + "0", Real + "01021234", Real[..^36], "FF" + Real,
                Real[..^36] + "0500", Real[..30],
            ];
            foreach (var one in wrong)
            {
                Console.WriteLine($"{ThreadNetwork.Import(one)} {(int)ThreadNetwork.Error} {ThreadNetwork.HasNetwork}");
            }

            Console.WriteLine($"{ThreadNetwork.Import(" " + Real.ToLowerInvariant() + "\r\n")} {(int)ThreadNetwork.Error} {ThreadNetwork.HasNetwork}");
            length = ThreadNetwork.Export(text);
            Console.WriteLine(text[..length].SequenceEqual(Real.ToLowerInvariant()));
            """, "Credentials", target, "0 up\n");

        // the stand-in's own networks have an empty key record ("0500"), so that a real board refuses them
        var made = "0E080000000000010000" + "000300000F" + "01024353" + "0208" + Convert.ToHexString("ChipShPC"u8) + "0308" +
            Convert.ToHexString("Workshop"u8) + "0500" + "0708FD43534841525000";
        Assert.Equal($"0 2\n{made.Length} 0\n{made.ToLowerInvariant()}\nFalse 3\nFalse 3\nTrue\nTrue True\n" +
            string.Concat(Enumerable.Repeat("False 4 False\n", 12)) + "True 0 True\nTrue\n", run.Output);
        Assert.Contains("import " + made.Length / 2 + " bytes", run.Events);
        Assert.Contains("import " + Real.Length / 2 + " bytes", run.Events);
        Assert.DoesNotContain(made[..40], run.TraceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0001020304", run.TraceText, StringComparison.OrdinalIgnoreCase);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Messages_go_both_ways_in_their_order_from_who_sent_them(string target)
    {
        var run = await RunAsync("""
            Span<byte> message = stackalloc byte[8];
            Console.WriteLine($"{ThreadNetwork.Receive(message, out var from, out var port)} {from} {port}");
            Console.WriteLine($"{ThreadNetwork.Open(19788)} {(int)ThreadNetwork.Error} {ThreadNetwork.Open(61631)} {(int)ThreadNetwork.Error}");
            Console.WriteLine($"{ThreadNetwork.Open(5683)} {(int)ThreadNetwork.Error}");
            Console.WriteLine($"{ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, 1)} {(int)ThreadNetwork.Error}");
            while (!ThreadNetwork.IsConnected) ThreadNetwork.Join();
            Console.WriteLine($"{ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, 1, 2, 255)} {(int)ThreadNetwork.Error}");
            Console.WriteLine(ThreadNetwork.Send(Ipv6Address.AllRouters, 65535, "Hi"u8));
            Console.WriteLine(ThreadNetwork.Send(Ipv6Address.AllNodes, 1));
            Ipv6Address.TryParse("2001:db8:0:0:1::a0", out var other);
            Console.WriteLine(ThreadNetwork.Send(other, 5683, 7));
            Console.WriteLine(ThreadNetwork.Send(ThreadNetwork.Address, 5684, 8));
            Console.WriteLine(ThreadNetwork.Send(ThreadNetwork.Address, 5683, 9, 10));
            while (true)
            {
                var count = ThreadNetwork.Receive(message, out from, out port);
                if (count < 0) continue;
                Console.Write($"{count} {from} {port}:");
                foreach (var one in message[..count]) Console.Write($" {one}");
                Console.WriteLine();
                if (port == 7) ThreadNetwork.Close();
                if (port == 8) { ThreadNetwork.Send(from, port, message[..count]); ThreadNetwork.Open(6000); }
                if (port == 7) ThreadNetwork.Open(5683);
            }
            """, "Messages", target, """
            0 keep
            3 message 9 5683 5683 01
            10 up
            20 message 2 40000 5683 0A ff
            20 message 254 1 5683
            20 message 3 5683 5684 01
            21 message 4 2 5683 "twelve bytes"
            22 message 5 7 5683 01
            22 message 5 9 5683 02
            30 message 6 8 5683 "ü"
            31 message 7 1 5683 01
            32 message 7 1 6000 03
            40 end
            """);

        Assert.Equal($"""
            -1 :: 0
            False 8 False 8
            True 0
            False 7
            True 0
            True
            True
            True
            True
            True
            2 {Board}1 5683: 9 10
            2 {Board}2 40000: 10 255
            0 {Board}fe 1:
            8 {Board}4 2: 116 119 101 108 118 101 32 98
            1 {Board}5 7: 1
            2 {Board}6 8: 195 188
            1 {Board}7 1: 3

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["0 network keep", "1 open 5683", "2 join as an end device", "2 state searching",
            "3 network message board 9 5683 5683 01 dropped (not connected)", "10 network up", "10 state child",
            "11 send all nodes 5683 01 02 FF", "11 send all routers 65535 48 69", "11 send all nodes 1",
            "11 send 2001:db8:0:0:1:0:0:a0 5683 07", "11 send board 1 5684 08", "11 send board 1 5683 09 0A",
            "20 network message board 2 40000 5683 0A FF", "20 network message board 254 1 5683",
            "20 network message board 3 5683 5684 01 dropped (port not open)",
            "21 network message board 4 2 5683 74 77 65 6C 76 65 20 62 79 74 65 73", "22 network message board 5 7 5683 01",
            "22 network message board 5 9 5683 02", "23 close", "23 open 5683", "30 network message board 6 8 5683 C3 BC",
            "30 send board 6 8 C3 BC", "30 close", "30 open 6000", "31 network message board 7 1 5683 01 dropped (port not open)",
            "32 network message board 7 1 6000 03", "40 end"], run.Trace);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Messages_that_wait_too_long_make_room_oldest_first_and_the_longest_fits(string target)
    {
        // 2048 bytes wait, each message with 20 of its own: of 10 of 300 bytes the last 6; then one of 1224 alone after a small one
        var run = await RunAsync("""
            Span<byte> message = stackalloc byte[ThreadNetwork.MaxMessage];
            Console.WriteLine($"{ThreadNetwork.Join()} {ThreadNetwork.Open(5683)}");
            while (ThreadNetwork.State != ThreadNetworkState.Searching) { }
            for (int count; (count = ThreadNetwork.Receive(message, out _)) >= 0;)
            {
                Console.Write($"{count}:{message[0]},{message[count - 1]} ");
            }

            for (var i = 0; i < message.Length; i++) message[i] = (byte)(i % 251);
            while (!ThreadNetwork.IsConnected) { }
            Console.WriteLine($"{ThreadNetwork.Send(ThreadNetwork.Address, 5683, 5)} {ThreadNetwork.Send(ThreadNetwork.Address, 5683, message)}");
            message.Clear();
            Console.WriteLine(ThreadNetwork.Receive(message, out _));
            var length = ThreadNetwork.Receive(message, out _);
            var good = length == ThreadNetwork.MaxMessage;
            for (var i = 0; i < length; i++) good &= message[i] == i % 251;
            Console.WriteLine($"{length} {good}");
            """, "Queue", target, "0 keep\n0 up\n" + string.Concat(Enumerable.Range(1, 10).Select(i =>
                $"5 message 2 1 5683 {i:X2}{string.Concat(Enumerable.Repeat(" 00", 298))} {i + 100:X2}\n")) + "6 down\n30 up\n");

        Assert.Equal("True True\n300:5,105 300:6,106 300:7,107 300:8,108 300:9,109 300:10,110 True True\n1\n1224 True\n", run.Output);
    }

    public static TheoryData<string, string> Stops => new()
    {
        { "ThreadNetwork.Create(null!);", "System.ArgumentNullException: Value cannot be null. (Parameter 'name')" },
        { "ThreadNetwork.Create(\"\");", "System.ArgumentException: A Thread network's name has 1 to 16 bytes of UTF-8. (Parameter 'name')" },
        { "ThreadNetwork.Create(\"Workshop, floor 2\");", "System.ArgumentException: A Thread network's name has 1 to 16 bytes of UTF-8. (Parameter 'name')" },
        { "ThreadNetwork.Create(\"Workshop\", zero);", "System.ArgumentOutOfRangeException: The time ThreadNetwork waits for the network must be above 0 milliseconds. (Parameter 'timeoutMilliseconds')" },
        { "ThreadNetwork.Join((ThreadRole)(zero + 3));", "System.ArgumentOutOfRangeException: A Thread role is SleepyEndDevice, EndDevice or Router. (Parameter 'role')" },
        { "ThreadNetwork.Export(new char[507]);", "System.ArgumentException: A Thread network's credentials need room for 508 characters (ThreadNetwork.MaxCredentials). (Parameter 'credentials')" },
        { "ThreadNetwork.Open(zero);", "System.ArgumentOutOfRangeException" },
        { "ThreadNetwork.Open(zero + 65536);", "System.ArgumentOutOfRangeException" },
        { "ThreadNetwork.Open(1); ThreadNetwork.Send(Ipv6Address.None, 1, 1);", "System.ArgumentException: A Thread message needs an address to go to: Ipv6Address.None is none. (Parameter 'to')" },
        { "ThreadNetwork.Open(1); ThreadNetwork.Send(Ipv6Address.AllNodes, 1, new byte[1225]);", "System.ArgumentException: A Thread message has at most 1224 bytes (ThreadNetwork.MaxMessage). (Parameter 'data')" },
        { "ThreadNetwork.Create(\"Workshop\"); ThreadNetwork.Send(Ipv6Address.AllNodes, 1, 1);", "System.InvalidOperationException: ThreadNetwork.Send sends from the open port, and none is open: call ThreadNetwork.Open first." },
    };

    [PcFact]
    public async Task A_mistake_of_the_programs_stops_it_with_NETs_words()
    {
        // one program, the mistake chosen by its argument: the number the script's board sends
        var mistakes = Stops.Select(row => (Statement: (string)row[0], Message: (string)row[1])).ToList();
        var program = PcProgram.Build(Source($$"""
            Span<byte> one = stackalloc byte[1];
            ThreadNetwork.Open(5683);
            ThreadNetwork.Join();
            while (ThreadNetwork.Receive(one, out _) < 0) { }
            ThreadNetwork.Close();
            ThreadNetwork.Forget();
            var zero = (int)ThreadNetwork.State;
            switch (one[0])
            {
                {{string.Join("\n", mistakes.Select((mistake, i) => $"case {i}: {{ {mistake.Statement} }} break;"))}}
            }

            Console.WriteLine("went on");
            """), "Stops", Targets.Load("host"), _scratch);

        await Task.WhenAll(mistakes.Select(async (mistake, i) =>
        {
            var run = await RunAsync(program, $"0 keep\n0 up\n5 message 2 1 5683 {i:X2}\n");
            Assert.True(run.Error.StartsWith("Unhandled exception. " + mistake.Message, StringComparison.Ordinal), $"{mistake.Statement}: {run.Error}");
            Assert.Equal("", run.Output);
            Assert.NotEqual(0, run.ExitCode);
        }));
    }

    public static IEnumerable<(string Script, int Line, string Why)> NoScripts =>
    [
        ("up", 1, "it does not start with a time"),
        ("-1 up", 1, "it does not start with a time"),
        ("\n# a comment\n5", 3, "it has a time and no step"),
        ("1234567890123456789 up", 1, "its time is not a whole number"),
        ("5 connect", 1, "there is no step \"connect\" (the steps are keep, up, down, accept, joiner, become, message and end)"),
        ("5 up\r\n4 down\r\n", 2, "its time is before the step above's: the steps go in order"),
        ("1 keep", 1, "keep says what the board kept before this run, so its time is 0"),
        ("5 up now", 1, "up takes nothing after it"),
        ("5 accept", 1, "accept takes a joining code: 6 to 32 letters and digits, without I, O, Q and Z"),
        ("5 accept ABCDEO", 1, "accept takes a joining code"),
        ("5 accept ABCDEF GH", 1, "accept takes nothing after that"),
        ("5 joiner ABCDEO", 1, "joiner takes a joining code: 6 to 32 letters and digits, without I, O, Q and Z"),
        ("5 joiner ABCDEF GH", 1, "joiner takes nothing after that"),
        ("5 become searching", 1, "become takes child, router or leader"),
        ("5 become router 2", 1, "become takes nothing after that"),
        ("5 message", 1, "message takes a board's number, 2 to 254"),
        ("5 message 1 1 1", 1, "message takes a board's number, 2 to 254"),
        ("5 message 255 1 1", 1, "message takes a board's number, 2 to 254"),
        ("5 message 2 0 1", 1, "each 1 to 65535"),
        ("5 message 2 1 65536", 1, "each 1 to 65535"),
        ("5 message 2 1 1 0", 1, "\"0\" is not a byte"),
        ("5 message 2 1 1 0G", 1, "\"0G\" is not a byte"),
        ("5 message 2 1 1 \"text", 1, "a message's text ends with a double quote"),
        ("5 message 2 1 1 \"", 1, "a message's text ends with a double quote"),
        ("5 message 2 1 1" + string.Concat(Enumerable.Repeat(" 00", 1225)), 1, "a message has at most 1224 bytes"),
        ("5 message 2 1 1 \"" + new string('a', 1225) + "\"", 1, "a message has at most 1224 bytes"),
    ];

    [PcFact]
    public async Task A_script_that_is_none_a_missing_one_and_a_trace_over_it_stop_the_program_before_it_starts()
    {
        var program = PcProgram.Build(Source("""Console.WriteLine($"went on {ThreadNetwork.HasNetwork}");"""), "Scripts",
            Targets.Load("host"), _scratch);

        await Task.WhenAll(NoScripts.Select(async one =>
        {
            var run = await RunAsync(program, one.Script);
            Assert.StartsWith($"Unhandled exception. System.FormatException: Line {one.Line} of the Thread network's script " +
                "(CHIPSHARP_THREAD_SCRIPT), \"", run.Error);
            Assert.Contains("is not a step: " + (one.Why[0] == '"' || one.Why.StartsWith("each", StringComparison.Ordinal) ? "" : one.Why),
                run.Error);
            Assert.Contains(one.Why, run.Error);
            Assert.Equal((1, "", null), (run.ExitCode, run.Output, run.TraceText)); // and no trace is made
        }));

        // a byte order mark, spaces, tabs, empty lines and no line end at the end are fine; so is an empty script
        var good = await RunAsync(program, "\uFEFF\n  0\tkeep  \r\n\r\n#\n7   message 2 1 1  \"a b\"  ");
        Assert.Equal((0, "went on True\n"), (good.ExitCode, good.Output));
        Assert.Equal("went on False\n", (await RunAsync(program, "")).Output);

        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "files")).FullName;
        var missing = await PcProgram.RunAsync(program, folder, (ScriptVariable, Path.Combine(folder, "none.txt")), (TraceVariable, null));
        Assert.Contains("System.IO.IOException: The Thread network's script (CHIPSHARP_THREAD_SCRIPT), '", missing.Error);
        Assert.Contains("none.txt', cannot be read.", missing.Error);

        var script = Path.Combine(folder, "script.txt");
        await File.WriteAllTextAsync(script, "0 up\n");
        var over = await PcProgram.RunAsync(program, folder, (ScriptVariable, script), (TraceVariable, script));
        Assert.Contains("System.IO.IOException: The Thread trace (CHIPSHARP_THREAD_TRACE), '", over.Error);
        Assert.Equal(("", 1), (over.Output, over.ExitCode));
        Assert.Equal("0 up\n", await File.ReadAllTextAsync(script));
    }

    [PcFact]
    public async Task A_program_without_a_heap_can_use_it_and_one_that_does_not_use_it_has_nothing_of_it()
    {
        var host = Targets.Load("host");
        var run = await RunAsync(PcProgram.Build(Source("""
            Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
            Span<byte> message = stackalloc byte[4];
            Console.WriteLine(ThreadNetwork.Create("Workshop"));
            Console.WriteLine(ThreadNetwork.Export(text));
            Console.WriteLine(ThreadNetwork.Open(5683) && ThreadNetwork.Send(ThreadNetwork.Address, 5683, 4, 5));
            Console.WriteLine(ThreadNetwork.Receive(message, out var from));
            Console.WriteLine(from);
            """), "NoHeap", host.WithoutHeap(), _scratch), script: null);
        Assert.Equal($"True\n102\nTrue\n2\n{Board}1\n", run.Output);

        var plain = await File.ReadAllBytesAsync(PcProgram.Build("System.Console.WriteLine(\"plain\");", "Plain", host, _scratch));
        foreach (var name in (string[])[ScriptVariable, TraceVariable])
        {
            Assert.True(plain.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) < 0 && plain.AsSpan().IndexOf(Encoding.ASCII.GetBytes(name)) < 0);
        }
    }

    /// <summary>A run with a script: what it printed, and its trace whole, by line, and by line without the times.</summary>
    private sealed record ThreadRun(int ExitCode, string Output, string Error, string? TraceText)
    {
        public string[] Trace => TraceText!.Split('\n')[..^1];

        public string[] Events => [.. Trace.Select(line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..])];
    }

    private Task<ThreadRun> RunAsync(string statements, string name, string target, string? script, string extra = "") =>
        RunAsync(PcProgram.Build(Source(statements, extra), name, Targets.Load(target), _scratch), script);

    private async Task<ThreadRun> RunAsync(string program, string? script)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, $"run-{Guid.NewGuid():N}")).FullName;
        var scriptPath = Path.Combine(folder, "network.txt");
        var tracePath = Path.Combine(folder, "trace.txt");
        if (script is not null)
        {
            await File.WriteAllTextAsync(scriptPath, script);
        }

        var run = await PcProgram.RunAsync(program, folder, (ScriptVariable, script is null ? null : scriptPath), (TraceVariable, tracePath));
        var trace = File.Exists(tracePath) ? await File.ReadAllTextAsync(tracePath) : null;
        Assert.DoesNotContain('\r', trace ?? "");
        return new ThreadRun(run.ExitCode, run.Output, run.Error, trace);
    }

    private static string Source(string statements, string extra = "") => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static int polls;

            static void Main()
            {
                {{statements}}
                {{extra}}
            }

            static void Show(string what)
            {
                Console.Write($"{what}: {(int)ThreadNetwork.State} {ThreadNetwork.HasNetwork} {ThreadNetwork.IsConnected} ");
                Console.WriteLine($"{ThreadNetwork.Error} {ThreadNetwork.Address}");
            }
        }
        """;
}
