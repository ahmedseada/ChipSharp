using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Hardware;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Zigbee on the PC (ChipSharp.Hardware.Zigbee, the target "host" with <c>"zigbee": true</c>), on Windows and on Linux: the
/// shared core (src/ChipSharp.Runtime.Shared/chipsharp_zigbee.c, which a chip's radio will use too) over the stand-in with a
/// scripted network (src/ChipSharp.Runtime.Windows/chipsharp_zigbee_windows.c, whose top has the script's and the trace's
/// form). Programs are built for <c>host</c> and <c>host-c</c>, run with a script, and what they print and their trace compared:
/// a network joined open, by an install code and again after a restart, lost, found and left; the roles; the devices' values
/// changed from both sides, the newest counting; what stops a program; install codes good and bad; scripts that are none; no
/// code in any trace; nothing of it in a program that does not use it; no heap needed. And the address's text, on .NET too.
/// </summary>
public sealed class ZigbeeHostTests : IDisposable
{
    private const string ScriptVariable = "CHIPSHARP_ZIGBEE_SCRIPT";

    private const string TraceVariable = "CHIPSHARP_ZIGBEE_TRACE";

    /// <summary>The code Zigbee.CreateCode makes on the PC, the same in every run: "ChipSharp's code" and its checksum.</summary>
    private const string PcCode = "436869705368617270277320636F6465776D";

    /// <summary>The Base Device Behavior specification's examples of an install code, one of each length.</summary>
    private static readonly string[] Codes =
        ["83FED3407A932B70", "83FED3407A939738C552", "83FED3407A939723A5C639FF4C12", "83FED3407A939723A5C639B26916D505C3B5"];

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Directory.CreateTempSubdirectory("chipsharp-zigbee-").FullName;

    public void Dispose() => Scratch.Delete(_scratch);

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_board_joins_an_open_network_keeps_it_and_comes_back_to_it(string target)
    {
        var run = await RunAsync("""
            Zigbee.AddDevice(ZigbeeDevice.OnOffLight);
            Show("start");
            Console.WriteLine($"join {Zigbee.Join(timeoutMilliseconds: 50)}");
            Show("nobody lets it in");
            Console.WriteLine($"join {Zigbee.Join()}");
            Show("in");
            while (Zigbee.IsConnected) { }
            Show("gone");
            Console.WriteLine($"join {Zigbee.Join(ZigbeeRole.EndDevice, 10)}");
            Show("still gone");
            while (!Zigbee.IsConnected) { }
            Show("back by itself");
            Zigbee.Leave();
            Show("left");
            Console.WriteLine($"join {Zigbee.Join(ZigbeeRole.SleepyEndDevice)}");
            Show("in again");
            Zigbee.Forget();
            Show("forgotten");
            Console.WriteLine($"join {Zigbee.Join(ZigbeeRole.EndDevice, 10)}");
            Show("end");
            """, "Open", target, """
            0 up
            100 open
            150 close
            200 down
            300 up
            """);

        Assert.Equal("""
            start: 0 False False None
            join False
            nobody lets it in: 0 False False Timeout
            join True
            in: 2 True True None
            gone: 1 True False None
            join False
            still gone: 1 True False Timeout
            back by itself: 2 True True Timeout
            left: 0 True False Timeout
            join True
            in again: 2 True True None
            forgotten: 0 False False None
            join False
            end: 0 False False Timeout

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["network up", "device 1 on/off light", "join as an end device", "state searching", "leave", "state off",
            "join as an end device", "state searching", "network open", "state connected", "network close", "network down",
            "state searching", "network up", "state connected", "leave", "state off", "join as a sleepy end device",
            "state searching", "state connected", "forget", "leave", "state off", "join as an end device", "state searching",
            "leave", "state off"], run.Events);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_router_is_in_the_network_it_keeps_whoever_is_in_reach_and_another_role_joins_again(string target)
    {
        var run = await RunAsync("""
            Zigbee.AddDevice(ZigbeeDevice.Outlet);
            Console.WriteLine($"{Zigbee.HasNetwork} {Zigbee.Join(ZigbeeRole.EndDevice, 5)} {Zigbee.Join(ZigbeeRole.Router, 5)}");
            Console.WriteLine($"{Zigbee.Join(ZigbeeRole.Router)} {Zigbee.Join(ZigbeeRole.EndDevice, 5)}");
            Show("alone");
            Console.WriteLine($"{Zigbee.Join()} {Zigbee.Join(ZigbeeRole.Router)}");
            while (Zigbee.State != ZigbeeState.Off) { }
            Show("removed");
            Console.WriteLine($"{Zigbee.Join(ZigbeeRole.Router, 5)}");
            Show("end");
            """, "Router", target, """
            # a board that restarts
            0 keep
            30 up
            40 down
            50 remove
            60 up
            70 remove
            """);

        Assert.Equal("""
            True False True
            True False
            alone: 1 True False Timeout
            True True
            removed: 0 False False None
            False
            end: 0 False False Timeout

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["network keep", "device 1 outlet", "join as an end device", "state searching", "leave", "state off",
            "join as a router", "state searching", "state connected", "leave", "state off", "join as an end device",
            "state searching", "network up", "state connected", "leave", "state off", "join as a router", "state searching",
            "state connected", "network down", "network remove dropped (not connected)", "network up", "network remove",
            "state off", "join as a router", "state searching", "leave", "state off"], run.Events);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task An_install_code_brings_the_network_or_its_reason_and_never_shows(string target)
    {
        var run = await RunAsync("""
            Zigbee.AddDevice(ZigbeeDevice.TemperatureSensor);
            Span<char> code = stackalloc char[Zigbee.CodeLength + 1];
            code[Zigbee.CodeLength] = '!';
            Console.Write($"{Zigbee.CreateCode(code)} ");
            foreach (var digit in code)
            {
                Console.Write(digit);
            }

            Console.WriteLine();
            var made = code[..Zigbee.CodeLength];
            Console.WriteLine($"join {Zigbee.JoinWithCode(made, ZigbeeRole.Router, 50)}");
            Show("not in reach");
            made[0] = '5';
            Console.WriteLine($"join {Zigbee.JoinWithCode(made)}");
            Show("mistyped");
            Console.WriteLine($"join {Zigbee.JoinWithCode("83FE d340 7a93-2B70")}");
            Show("another board's");
            made[0] = '4';
            Console.WriteLine($"join {Zigbee.JoinWithCode(made)}");
            Show("in");
            Console.WriteLine($"join {Zigbee.JoinWithCode(made)}");
            Show("in already");
            Zigbee.Leave();
            Console.WriteLine($"join {Zigbee.JoinWithCode("no code")}");
            Show("kept already");
            Console.WriteLine($"join {Zigbee.Join()}");
            Zigbee.Forget();
            Console.WriteLine($"join {Zigbee.JoinWithCode(made)}");
            Show("in once more");
            """, "Code", target, $"""
            100 up
            100 accept {PcCode.ToLowerInvariant()}
            """);

        Assert.Equal($"""
            36 {PcCode}!
            join False
            not in reach: 0 False False Timeout
            join False
            mistyped: 0 False False BadCode
            join False
            another board's: 0 False False CodeRefused
            join True
            in: 2 True True None
            join False
            in already: 2 True True AlreadyHasNetwork
            join False
            kept already: 0 True False AlreadyHasNetwork
            join True
            join True
            in once more: 2 True True None

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["device 1 temperature sensor", "join as a router with a code of 36 digits", "state searching", "leave", "state off",
            "join as an end device with a code of 16 digits", "state searching", "network up", "network accept a code of 36 digits",
            "network refused the code", "leave", "state off", "join as an end device with a code of 36 digits", "state searching",
            "network took the code", "state connected", "leave", "state off", "join as an end device", "state searching",
            "state connected", "forget", "leave", "state off", "join as an end device with a code of 36 digits", "state searching",
            "network took the code", "state connected"], run.Events);
        Assert.DoesNotContain(PcCode[..8], run.TraceText, StringComparison.OrdinalIgnoreCase);
    }

    [PcFact]
    public async Task An_install_code_is_one_of_four_lengths_with_its_checksum_and_one_wrong_digit_is_found()
    {
        // every code, right and with each of its digits wrong in turn, and texts that are none; the error of each
        var program = PcProgram.Build(Source("""
            Zigbee.AddDevice(ZigbeeDevice.OnOffLight);
            Span<char> text = stackalloc char[Zigbee.CodeLength];
            foreach (var code in new[] { "83FED3407A932B70", "83FED3407A939738C552", "83FED3407A939723A5C639FF4C12", "83FED3407A939723A5C639B26916D505C3B5" })
            {
                code.AsSpan().CopyTo(text);
                Try(text[..code.Length]);
                var found = 0;
                for (var i = 0; i < code.Length; i++)
                {
                    text[i] = code[i] == '0' ? '1' : '0';
                    found += !Zigbee.JoinWithCode(text[..code.Length], ZigbeeRole.EndDevice, 1) && Zigbee.Error == ZigbeeError.BadCode ? 1 : 0;
                    text[i] = code[i];
                }

                Console.WriteLine($"{code.Length} {found}");
            }

            foreach (var none in new[] { "", " ", "FFFF", "83FED3407A932B7", "83FED3407A932B700", "83FED3407A932B7G", "0x83FED3407A932B70",
                "83FED3407A939723A5C639B26916D505C3B5C3B5", "83:fe:d3:40:7a:93:2b:70 ", "83FE_D340_7A93_2B70" })
            {
                Try(none);
            }
            """, """
            static void Try(ReadOnlySpan<char> code) =>
                Console.WriteLine($"{Zigbee.JoinWithCode(code, ZigbeeRole.EndDevice, 1)} {Zigbee.Error}");
            """), "Lengths", Targets.Load("host"), _scratch);

        var run = await RunAsync(program, script: null);

        Assert.Equal("False Timeout\n16 16\nFalse Timeout\n20 20\nFalse Timeout\n28 28\nFalse Timeout\n36 36\n" +
            string.Concat(Enumerable.Repeat("False BadCode\n", 8)) + "False Timeout\nFalse BadCode\n", run.Output);
        Assert.Equal(5, run.Events.Count(line => line.StartsWith("join", StringComparison.Ordinal))); // a bad one never turns the radio on

        // and the network takes each in its script
        await Task.WhenAll(Codes.Select(async code =>
            Assert.Equal(run.Output, (await RunAsync(program, $"0 accept {code}\n")).Output)));
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task The_newest_value_counts_whoever_changed_it(string target)
    {
        var run = await RunAsync("""
            var lamp = Zigbee.AddDevice(ZigbeeDevice.DimmableLight);
            var outlet = Zigbee.AddDevice(ZigbeeDevice.Outlet);
            var sensor = Zigbee.AddDevice(ZigbeeDevice.TemperatureSensor);
            Console.WriteLine($"{lamp} {outlet} {sensor} {Zigbee.TryReadChange(out var change)} {change.Device} {change.Value}");
            Console.WriteLine($"{Zigbee.Report(outlet, ZigbeeAttribute.OnOff, 1)} {Zigbee.Error}");
            Zigbee.Join();
            Console.WriteLine($"{Zigbee.Report(sensor, ZigbeeAttribute.Temperature, -1250)} {Zigbee.Error}");
            Wait(20);
            Changes("first");
            Wait(30);
            Zigbee.Report(lamp, ZigbeeAttribute.OnOff, 0);
            Changes("the lamp's switch is newer");
            Wait(40);
            Changes("the same value is no change");
            Zigbee.Leave();
            Zigbee.Report(lamp, ZigbeeAttribute.Level, 3);
            Changes("left");
            Zigbee.Join();
            Wait(70);
            Changes("end");
            """, "Values", target, """
            0 keep
            0 up
            5 read 1 onoff
            5 read 1 level
            5 read 2 onoff
            5 read 3 temperature
            10 set 1 onoff 1
            10 set 1 level 40
            10 set 2 onoff 0
            11 set 1 level 41
            12 set 2 level 5
            12 set 3 onoff 1
            12 set 4 onoff 1
            30 set 1 onoff 0
            30 set 1 onoff 1
            30 set 1 level 9
            35 set 1 level 9
            35 set 1 onoff 0
            60 read 1 level
            61 set 1 level 4
            61 set 1 level 3
            """, """
            static void Wait(int until)
            {
                while (polls < until)
                {
                    polls++;
                    _ = Zigbee.State;
                }
            }

            static void Changes(string when)
            {
                Console.Write(when);
                while (Zigbee.TryReadChange(out var change))
                {
                    Console.Write($" {change.Device}:{change.Attribute}={change.Value}");
                }

                Console.WriteLine();
            }
            """);

        Assert.Equal("""
            1 2 3 False 0 0
            False NotConnected
            True None
            first 1:OnOff=1 1:Level=41 2:OnOff=0
            the lamp's switch is newer 1:Level=9
            the same value is no change
            left
            end 1:Level=3

            """.ReplaceLineEndings("\n"), run.Output);
        Assert.Equal(["network keep", "network up", "report 2 onoff 1 kept (not connected)", "device 1 dimmable light", "device 2 outlet",
            "device 3 temperature sensor", "join as an end device", "state searching", "state connected", "report 3 temperature -1250",
            "network read 1 onoff is 0", "network read 1 level is 254", "network read 2 onoff is 1", "network read 3 temperature is -1250",
            "network set 1 onoff 1", "network set 1 level 40", "network set 2 onoff 0", "network set 1 level 41",
            "network set 2 level 5 refused (the device has no such value)", "network set 3 onoff 1 refused (the device has no such value)",
            "network set 4 onoff 1 refused (the device has no such value)", "network set 1 onoff 0", "network set 1 onoff 1",
            "network set 1 level 9", "network set 1 level 9", "network set 1 onoff 0", "report 1 onoff 0", "leave", "state off",
            "report 1 level 3 kept (not connected)", "join as an end device", "state searching", "state connected",
            "network read 1 level is 3", "network set 1 level 4", "network set 1 level 3"], run.Events);
    }

    public static TheoryData<string, string> Stops => new()
    {
        { "Zigbee.Join();", "System.InvalidOperationException: A board joins a Zigbee network as a device, and this one has none: call Zigbee.AddDevice first." },
        { "Zigbee.JoinWithCode(\"83FED3407A932B70\");", "System.InvalidOperationException: A board joins a Zigbee network as a device, and this one has none: call Zigbee.AddDevice first." },
        { "Zigbee.AddDevice((ZigbeeDevice)(one + 3));", "System.ArgumentOutOfRangeException: A Zigbee device is an OnOffLight, a DimmableLight, an Outlet or a TemperatureSensor. (Parameter 'kind')" },
        { "Zigbee.AddDevice((ZigbeeDevice)(-one));", "System.ArgumentOutOfRangeException: A Zigbee device is an OnOffLight" },
        { "for (var i = 0; i <= Zigbee.MaxDevices; i++) { got = Zigbee.AddDevice(ZigbeeDevice.OnOffLight); } ", "System.InvalidOperationException: A board has at most 8 Zigbee devices (Zigbee.MaxDevices)." },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Join(ZigbeeRole.EndDevice, 1); Zigbee.AddDevice(ZigbeeDevice.Outlet);", "System.InvalidOperationException: Zigbee.AddDevice adds a device before the first Join: a network asks a board only once what it is." },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Join((ZigbeeRole)(one + 2));", "System.ArgumentOutOfRangeException: A Zigbee role is SleepyEndDevice, EndDevice or Router. (Parameter 'role')" },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Join(ZigbeeRole.Router, one - 1);", "System.ArgumentOutOfRangeException: The time Zigbee waits for the network must be above 0 milliseconds. (Parameter 'timeoutMilliseconds')" },
        { "Zigbee.JoinWithCode(\"\", ZigbeeRole.Router, -one);", "System.ArgumentOutOfRangeException: The time Zigbee waits for the network must be above 0 milliseconds. (Parameter 'timeoutMilliseconds')" },
        { "Zigbee.CreateCode(new char[35]);", "System.ArgumentException: A Zigbee install code needs room for 36 characters (Zigbee.CodeLength). (Parameter 'code')" },
        { "Zigbee.Report(one, ZigbeeAttribute.OnOff, 1);", "System.ArgumentException: The board has no Zigbee device with this number: Zigbee.AddDevice gives a device's. (Parameter 'device')" },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Report(one - 1, ZigbeeAttribute.OnOff, 1);", "System.ArgumentException: The board has no Zigbee device with this number" },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Report(one, ZigbeeAttribute.Level, 1);", "System.ArgumentException: This Zigbee device does not have this value: a light and an outlet have OnOff, a dimmable light Level too, a temperature sensor Temperature. (Parameter 'attribute')" },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Report(one, (ZigbeeAttribute)(one + 2), 1);", "System.ArgumentOutOfRangeException: A Zigbee device's value is its OnOff, its Level or its Temperature. (Parameter 'attribute')" },
        { "Zigbee.AddDevice(ZigbeeDevice.OnOffLight); Zigbee.Report(one, ZigbeeAttribute.OnOff, one + 1);", "System.ArgumentOutOfRangeException: A Zigbee device's OnOff is 0 or 1. (Parameter 'value')" },
        { "Zigbee.AddDevice(ZigbeeDevice.DimmableLight); Zigbee.Report(one, ZigbeeAttribute.Level, one + 254);", "System.ArgumentOutOfRangeException: A Zigbee device's Level is 0 to 254. (Parameter 'value')" },
        { "Zigbee.AddDevice(ZigbeeDevice.TemperatureSensor); Zigbee.Report(one, ZigbeeAttribute.Temperature, one - 27317);", "System.ArgumentOutOfRangeException: A Zigbee device's Temperature is -27315 to 32767, in hundredths of a degree Celsius. (Parameter 'value')" },
    };

    [PcFact]
    public async Task A_mistake_of_the_programs_stops_it_with_NETs_words()
    {
        // a program for each: what devices a board has is part of most of them
        var mistakes = Stops.Select(row => (Statement: (string)row[0], Message: (string)row[1])).ToList();
        await Parallel.ForEachAsync(mistakes.Select((mistake, i) => (mistake, i)), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (one, _) =>
        {
            var program = PcProgram.Build(Source($$"""
                var one = Zigbee.HasNetwork ? 1 : 0;
                var got = 0;
                {{one.mistake.Statement}}
                Console.WriteLine($"went on {got}");
                """), $"Stop{one.i}", Targets.Load("host"), _scratch);
            var run = await RunAsync(program, "0 keep\n");
            Assert.True(run.Error.StartsWith("Unhandled exception. " + one.mistake.Message, StringComparison.Ordinal),
                $"{one.mistake.Statement}: {run.Error}");
            Assert.Equal("", run.Output);
            Assert.NotEqual(0, run.ExitCode);
        });
    }

    public static IEnumerable<(string Script, int Line, string Why)> NoScripts =>
    [
        ("up", 1, "it does not start with a time"),
        ("-1 up", 1, "it does not start with a time"),
        ("\n# a comment\n5", 3, "it has a time and no step"),
        ("1234567890123456789 up", 1, "its time is not a whole number"),
        ("5 connect", 1, "there is no step \"connect\" (the steps are keep, up, down, open, close, accept, set, read, remove and end)"),
        ("5 up\r\n4 down\r\n", 2, "its time is before the step above's: the steps go in order"),
        ("1 keep", 1, "keep says what the board kept before this run, so its time is 0"),
        ("5 open now", 1, "open takes nothing after it"),
        ("5 remove 1", 1, "remove takes nothing after it"),
        ("5 accept", 1, "accept takes an install code: 16, 20, 28 or 36 hex digits in one word, the last four the right checksum"),
        ("5 accept 83FED3407A932B71", 1, "accept takes an install code"),
        ("5 accept 83FED3407A932B7", 1, "accept takes an install code"),
        ("5 accept 83FED3407A932B7G", 1, "accept takes an install code"),
        ("5 accept 83FED3407A93 2B70", 1, "accept takes an install code"),
        ("5 accept 83FED3407A939723A5C639B26916D505C3B5C3B5", 1, "accept takes an install code"),
        ("5 accept 83FED3407A932B70 1", 1, "accept takes nothing after that"),
        ("5 set", 1, "set takes a device's number, 1 to 8, and onoff with 0 or 1, or level with 0 to 254"),
        ("5 set 0 onoff 1", 1, "set takes a device's number"),
        ("5 set 9 onoff 1", 1, "set takes a device's number"),
        ("5 set 1 onoff 2", 1, "set takes a device's number"),
        ("5 set 1 onoff", 1, "set takes a device's number"),
        ("5 set 1 level 255", 1, "set takes a device's number"),
        ("5 set 1 level -1", 1, "set takes a device's number"),
        ("5 set 1 temperature 20", 1, "set takes a device's number"),
        ("5 set 1 onoff 1 1", 1, "set takes nothing after that"),
        ("5 read 1", 1, "read takes a device's number, 1 to 8, and onoff, level or temperature"),
        ("5 read x onoff", 1, "read takes a device's number"),
        ("5 read 1 onoff 1", 1, "read takes nothing after that"),
    ];

    [PcFact]
    public async Task A_script_that_is_none_a_missing_one_and_a_trace_over_it_stop_the_program_before_it_starts()
    {
        var program = PcProgram.Build(Source("""Console.WriteLine($"went on {Zigbee.HasNetwork}");"""), "Scripts", Targets.Load("host"), _scratch);

        await Task.WhenAll(NoScripts.Select(async one =>
        {
            var run = await RunAsync(program, one.Script);
            Assert.StartsWith($"Unhandled exception. System.FormatException: Line {one.Line} of the Zigbee network's script " +
                "(CHIPSHARP_ZIGBEE_SCRIPT), \"", run.Error);
            Assert.Contains("is not a step: " + one.Why, run.Error);
            Assert.Equal((1, "", null), (run.ExitCode, run.Output, run.TraceText)); // and no trace is made
        }));

        // a byte order mark, spaces, tabs, empty lines and no line end at the end are fine; so is an empty script
        var good = await RunAsync(program, "\uFEFF\n  0\tkeep  \r\n\r\n#\n7   set 1  level\t254  ");
        Assert.Equal((0, "went on True\n"), (good.ExitCode, good.Output));
        Assert.Equal("went on False\n", (await RunAsync(program, "")).Output);

        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "files")).FullName;
        var missing = await PcProgram.RunAsync(program, folder, (ScriptVariable, Path.Combine(folder, "none.txt")), (TraceVariable, null));
        Assert.Contains("System.IO.IOException: The Zigbee network's script (CHIPSHARP_ZIGBEE_SCRIPT), '", missing.Error);
        Assert.Contains("none.txt', cannot be read.", missing.Error);

        var script = Path.Combine(folder, "script.txt");
        await File.WriteAllTextAsync(script, "0 up\n");
        var over = await PcProgram.RunAsync(program, folder, (ScriptVariable, script), (TraceVariable, script));
        Assert.Contains("System.IO.IOException: The Zigbee trace (CHIPSHARP_ZIGBEE_TRACE), '", over.Error);
        Assert.Equal(("", 1), (over.Output, over.ExitCode));
        Assert.Equal("0 up\n", await File.ReadAllTextAsync(script));
    }

    [PcFact]
    public async Task A_program_without_a_heap_can_use_it_and_one_that_does_not_use_it_has_nothing_of_it()
    {
        var host = Targets.Load("host");
        var run = await RunAsync(PcProgram.Build(Source("""
            Span<char> code = stackalloc char[Zigbee.CodeLength];
            Span<char> text = stackalloc char[23];
            Console.WriteLine(Zigbee.AddDevice(ZigbeeDevice.OnOffLight));
            Console.WriteLine($"{Zigbee.Address}|{Zigbee.Address,25}|{Zigbee.Address,-24}|");
            Console.WriteLine($"{Zigbee.Address.TryFormat(text, out var length)} {length} {Zigbee.Address.TryFormat(text[1..], out length)} {length}");
            Console.WriteLine(Zigbee.JoinWithCode(code[..Zigbee.CreateCode(code)]));
            while (true)
            {
                if (Zigbee.TryReadChange(out var change))
                {
                    Console.WriteLine($"{change.Device} {change.Attribute} {change.Value}");
                }
            }
            """), "NoHeap", host.WithoutHeap(), _scratch), $"0 up\n0 accept {PcCode}\n5 set 1 onoff 1\n9 end\n");
        Assert.Equal("1\n02:43:53:48:41:52:50:01|  02:43:53:48:41:52:50:01|02:43:53:48:41:52:50:01 |\nTrue 23 False 0\nTrue\n1 OnOff 1\n", run.Output);
        Assert.Equal((0, "9 end"), (run.ExitCode, run.Trace[^1]));

        var plain = await File.ReadAllBytesAsync(PcProgram.Build("System.Console.WriteLine(\"plain\");", "Plain", host, _scratch));
        foreach (var name in (string[])[ScriptVariable, TraceVariable])
        {
            Assert.True(plain.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) < 0 && plain.AsSpan().IndexOf(Encoding.ASCII.GetBytes(name)) < 0);
        }
    }

    [Fact]
    public void An_address_is_its_eight_bytes_in_order()
    {
        var address = new ZigbeeAddress([0x00, 0x12, 0x4B, 0x00, 0x1C, 0xA1, 0xB2, 0xFF]);

        Assert.Equal("00:12:4b:00:1c:a1:b2:ff", address.ToString());
        Span<char> text = stackalloc char[24];
        Assert.True(address.TryFormat(text, out var length));
        Assert.Equal((23, "00:12:4b:00:1c:a1:b2:ff"), (length, new string(text[..length])));
        Assert.False(address.TryFormat(text[..22], out length));
        Assert.Equal(0, length);
        Assert.True(address == new ZigbeeAddress([0x00, 0x12, 0x4B, 0x00, 0x1C, 0xA1, 0xB2, 0xFF]) && address != default);
        Assert.False(address == new ZigbeeAddress([0x00, 0x12, 0x4B, 0x00, 0x1C, 0xA1, 0xB2, 0xFE]));
        Assert.False(address == new ZigbeeAddress([0x01, 0x12, 0x4B, 0x00, 0x1C, 0xA1, 0xB2, 0xFF]));
        Assert.Equal("00:00:00:00:00:00:00:00", default(ZigbeeAddress).ToString());
        Assert.Equal("bytes", Assert.Throws<ArgumentException>(() => new ZigbeeAddress(new byte[7])).ParamName);
        Assert.Throws<PlatformNotSupportedException>(() => Zigbee.Join());
    }

    /// <summary>A run with a script: what it printed, and its trace whole, by line, and by line without the times.</summary>
    private sealed record ZigbeeRun(int ExitCode, string Output, string Error, string? TraceText)
    {
        public string[] Trace => TraceText!.Split('\n')[..^1];

        public string[] Events => [.. Trace.Select(line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..])];
    }

    private Task<ZigbeeRun> RunAsync(string statements, string name, string target, string? script, string members = "") =>
        RunAsync(PcProgram.Build(Source(statements, members), name, Targets.Load(target), _scratch), script);

    private async Task<ZigbeeRun> RunAsync(string program, string? script)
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
        return new ZigbeeRun(run.ExitCode, run.Output, run.Error, trace);
    }

    private static string Source(string statements, string members = "") => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static int polls;

            static void Main()
            {
                {{statements}}
            }

            static void Show(string what) =>
                Console.WriteLine($"{what}: {(int)Zigbee.State} {Zigbee.HasNetwork} {Zigbee.IsConnected} {Zigbee.Error}");

            {{members}}
        }
        """;
}
