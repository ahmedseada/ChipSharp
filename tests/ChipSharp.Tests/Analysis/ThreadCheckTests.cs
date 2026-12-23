using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Contract;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Library;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c> on a program that uses ChipSharp.Hardware's ThreadNetwork: the PC lets it use every member, on
/// Windows and on Linux (<c>"thread": true</c> in host.json, the stand-in of <see cref="ThreadHostTests"/>), and so does the
/// ESP32-C6, whose ESP-IDF build has OpenThread, and the nRF52840 SuperMini, which ChipSharp builds with OpenThread itself (but
/// not beside Bluetooth LE, nor without the board's crystal); every other target refuses it with its reason; a build for the interpreter and
/// an interrupt handler refuse it; a network's credentials or a joining code written in the program get a warning, which does
/// not repeat them; and so does a router on the C6 in a program that uses Wi-Fi.
/// </summary>
public sealed class ThreadCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of ThreadNetwork's members once: 18 places.</summary>
    private const string Uses = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;

            static void Main()
            {
                Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
                Span<byte> message = stackalloc byte[8];
                on = ThreadNetwork.HasNetwork;
                on = ThreadNetwork.Create("Workshop");
                on = ThreadNetwork.Join();
                on = ThreadNetwork.JoinWithCode(text[..8]);
                on = ThreadNetwork.AddWithCode(text[..8]);
                on = ThreadNetwork.Import(text);
                got = ThreadNetwork.Export(text);
                ThreadNetwork.Forget();
                ThreadNetwork.Leave();
                got = (int)ThreadNetwork.State;
                on = ThreadNetwork.IsConnected;
                on = ThreadNetwork.Address == Ipv6Address.None;
                on = ThreadNetwork.Open(5683);
                on = ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, message);
                got = ThreadNetwork.Receive(message, out var from);
                got = ThreadNetwork.Receive(message, out from, out var port);
                ThreadNetwork.Close();
                got = (int)ThreadNetwork.Error;
            }
        }
        """;

    [Theory]
    [InlineData("host")]
    [InlineData("host-c")]
    public void The_PC_lets_a_program_use_every_member(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("thread"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);                             // text that comes in at run time gives none
        Assert.Equal(["ThreadCreate", "ThreadJoin", "ThreadJoinWithCode", "ThreadAddWithCode", "ThreadHasNetwork", "ThreadImport", "ThreadExport",
                "ThreadForget", "ThreadLeave", "ThreadState", "ThreadAddress", "ThreadOpen", "ThreadClose", "ThreadSend",
                "ThreadReceive", "ThreadSender", "ThreadSenderPort", "ThreadError"],
            HardwareContract.For(description).Where(f => f.Guard == "thread").Select(f => f.Name["ChipSharp_Runtime_".Length..]));
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses)).IsSupported); // and a check without a target
    }

    [Fact]
    public void The_header_declares_the_contracts_functions_and_the_shared_core_defines_each()
    {
        var contract = HardwareContract.Functions.Where(f => f.Guard == "thread").ToList();
        var declared = HardwareHeader.Functions(HardwareHeader.Text).Where(f => f.Guard == "thread").ToList();

        Assert.Equal(18, contract.Count);
        Assert.Equal(contract.Select(f => (f.Name, f.Returns, f.Section, f.Reentrant)),
            declared.Select(f => (f.Name, f.Returns, f.Section, f.Reentrant)));
        Assert.All(contract.Zip(declared), pair => Assert.Equal(pair.First.Parameters, pair.Second.Parameters));
        Assert.All(contract, f => Assert.False(f.Interpreter || f.Reentrant, f.Name));

        // one definition of each in the core, which every radio's port shares
        var core = PcFactAttribute.Runtime(Targets.Load("host")).Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == "chipsharp_thread.c").Content.ReplaceLineEndings("\n");
        Assert.All(contract, f => Assert.Single(core.Split('\n'), line => line.Contains($" {f.Name}(", StringComparison.Ordinal)
            && !line.StartsWith(' ') && !line.EndsWith(';')));
    }

    [Fact]
    public void The_ESP32_C6_lets_a_program_use_every_member_and_a_handler_none()
    {
        var target = Targets.Load("esp32c6-supermini");

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);
        var handler = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main() => Timing.EveryMilliseconds(100);

                [Interrupt(Event.Timer)]
                static void Tick() => ThreadNetwork.Leave();
            }
            """), target);
        Assert.StartsWith("an interrupt handler cannot use the Thread network", Assert.Single(handler.Groups).Line);
    }

    [Theory]
    // what makes the board a router
    [InlineData("ThreadNetwork.Create(\"Workshop\");", "Wifi.Disconnect();", true)]
    [InlineData("ThreadNetwork.Join(ThreadRole.Router);", "Wifi.Disconnect();", true)]
    [InlineData("ThreadNetwork.Join(ThreadRole.Router, 1000);", "Wifi.Connect(\"MyNetwork\", \"password\");", true)]
    // an end device, and a router without Wi-Fi
    [InlineData("ThreadNetwork.Join();", "Wifi.Disconnect();", false)]
    [InlineData("ThreadNetwork.Join(ThreadRole.SleepyEndDevice);", "Wifi.Disconnect();", false)]
    [InlineData("ThreadNetwork.Create(\"Workshop\");", "", false)]
    // beside Bluetooth LE a router is fine: Ble advertises and connects, and never scans
    [InlineData("ThreadNetwork.Create(\"Workshop\");", "BleSerial.Open(\"ChipSharp\");", false)]
    [InlineData("ThreadNetwork.Join(ThreadRole.Router);", "Wifi.Disconnect(); BleSerial.Open(\"ChipSharp\");", true)]
    public void On_the_ESP32_C6_a_router_in_a_program_that_uses_Wifi_gets_a_warning(string thread, string others, bool warned)
    {
        var program = InterruptCheckTests.Load(Program("", $"{thread} {others}"));

        var analysis = WholeProgramPass.Check(program, Targets.Load("esp32c6-supermini"));

        Assert.True(analysis.IsSupported, analysis.Summary);         // a warning: the program still builds
        if (warned)
        {
            Assert.StartsWith("this board is a router of its Thread network in a program that uses Wi-Fi too, and loses the " +
                "network's messages while Wi-Fi has the one radio they share: 1 place in Program.Main",
                Assert.Single(analysis.WarningGroups).Line);
        }
        else
        {
            Assert.Empty(analysis.Warnings);
        }

        // the PC has no radio to share
        Assert.Empty(WholeProgramPass.Check(program, Targets.Load("host")).Warnings);
    }

    [Theory]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32-devkitc")]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("ch32v003-evt")]
    public void Every_other_target_says_it_has_no_Thread_radio_that_ChipSharp_drives(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main()
                {
                    on = ThreadNetwork.Join();
                    on = ThreadNetwork.IsConnected;
                }
            }
            """), Targets.Load(target));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.ThreadNetwork needs an IEEE 802.15.4 radio that ChipSharp drives, and the target " +
            $"'{target}' has none: 2 places in Program.Main", line);
        Assert.Contains("(-t esp32c6-supermini)", line, StringComparison.Ordinal);
        Assert.Contains("(-t nrf52840-supermini)", line, StringComparison.Ordinal);
        Assert.Contains("(-t host)", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nrf52840-supermini")]
    [InlineData("nrf52840-supermini-usb")]
    public void The_nRF52840_SuperMini_lets_a_program_use_every_member_and_a_handler_none(string board)
    {
        var target = Targets.Load(board);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);
        var handler = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main() => Timing.EveryMilliseconds(100);

                [Interrupt(Event.Timer)]
                static void Tick() => ThreadNetwork.Leave();
            }
            """), target);
        Assert.StartsWith("an interrupt handler cannot use the Thread network", Assert.Single(handler.Groups).Line);
    }

    [Fact]
    public void A_board_of_the_nRF52840_that_does_not_name_its_crystal_says_how_to()
    {
        // the chip's own target: its file knows the port, and nothing of a board
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program("", "ThreadNetwork.Join();")), Targets.Load("nrf52840"));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.ThreadNetwork needs a 32.768 kHz crystal on the board, and the target 'nrf52840' does " +
            "not say it has one: 1 place in Program.Main", line);
        Assert.Contains("\"thread\": { \"clock\": \"crystal\" }", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ble.Stop();", false)]
    [InlineData("BleSerial.Open(\"ChipSharp\");", false)]
    [InlineData("Console.WriteLine();", true)]
    public void On_the_nRF52840_Thread_and_Bluetooth_LE_do_not_go_into_one_program(string other, bool builds)
    {
        var program = InterruptCheckTests.Load(Program("", $"ThreadNetwork.Join(); {other}"));

        var analysis = WholeProgramPass.Check(program, Targets.Load("nrf52840-supermini"));

        Assert.Equal(builds, analysis.IsSupported);
        if (!builds)
        {
            Assert.StartsWith("ChipSharp.Hardware.ThreadNetwork and Bluetooth LE (Ble, BleSerial) cannot be in one program on the " +
                "target 'nrf52840-supermini': 1 place in Program.Main", Assert.Single(analysis.Groups).Line);
        }

        // the ESP32-C6's one radio is shared between the two
        Assert.True(WholeProgramPass.Check(program, Targets.Load("esp32c6-supermini")).IsSupported);
    }

    [Fact]
    public void Only_the_PC_has_Thread_without_ESP_IDF_and_an_Ipv6Address_alone_is_no_problem_on_a_chip()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "targets", "board");
        var with = Directory.EnumerateFiles(folder, "*.json").Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => Targets.Load(name).HasCapability("thread")).Order(StringComparer.Ordinal);
        Assert.Equal(["host", "host-bytecode", "host-c", "host-vm"], with);

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main() => on = Ipv6Address.TryParse("::1", out var address) && address != Ipv6Address.None;
            }
            """), Targets.Load("pico")).IsSupported);
    }

    [Theory]
    [InlineData("host-vm", null)]
    [InlineData("host-bytecode", null)]
    [InlineData("host", "interpreter")]
    public void A_build_for_the_interpreter_refuses_it_as_the_native_codes_only(string target, string? engine)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load(target), engine);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"ChipSharp.Hardware.ThreadNetwork is the native code's only, and this build of the target '{target}' " +
            "is for the interpreter: 18 places in Program.Main", line);
        Assert.Contains("--engine native", line, StringComparison.Ordinal);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load("host"), "native").IsSupported);
    }

    [Theory]
    [InlineData("on = ThreadNetwork.IsConnected;", "1 place")]
    [InlineData("on = ThreadNetwork.HasNetwork;", "1 place")]
    [InlineData("on = ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, 1);", "1 place")]
    [InlineData("on = ThreadNetwork.Address == Ipv6Address.None;", "1 place")]
    [InlineData("on = ThreadNetwork.Join(); ThreadNetwork.Leave(); ThreadNetwork.Close();", "3 places")]
    [InlineData("on = ThreadNetwork.Error == ThreadError.None;", "1 place")]
    public void An_interrupt_handler_cannot_use_it(string statements, string places)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load($$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main() => Timing.EveryMilliseconds(100);

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    {{statements}}
                }
            }
            """));

        Assert.False(analysis.IsSupported);
        Assert.StartsWith("an interrupt handler cannot use the Thread network (ChipSharp.Hardware.ThreadNetwork): " +
            places + " in Program.Tick", Assert.Single(analysis.Groups).Line);
    }

    [Theory]
    [InlineData("", "ThreadNetwork.Import(\"0E08AB\");")]
    [InlineData("const string Key = \"0E08AB\";", "ThreadNetwork.Import(Key);")]
    [InlineData("static readonly string Key = \"0E08AB\";", "ThreadNetwork.Import(Key);")]
    [InlineData("static string Key = \"0E08AB\";", "ThreadNetwork.Import(Key.AsSpan());")]
    [InlineData("", "var key = \"0E08AB\"; Console.WriteLine(key.Length); ThreadNetwork.Import(key);")]
    [InlineData("", "ReadOnlySpan<char> key = \"0E08AB\"; Console.WriteLine(key.Length); ThreadNetwork.Import(key);")]
    public void Credentials_written_in_the_program_get_a_warning_that_does_not_repeat_them(string field, string statements)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements)), Targets.Load("host"));

        Assert.True(analysis.IsSupported, analysis.Summary);         // a warning: the program still builds
        var line = Assert.Single(analysis.WarningGroups).Line;
        Assert.StartsWith("ThreadNetwork.Import gets a network's credentials written in the program: 1 place in Program.Main", line);
        Assert.DoesNotContain("0E08AB", line, StringComparison.Ordinal);
        Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements))).Warnings); // without a target too
    }

    [Theory]
    [InlineData("", "ThreadNetwork.JoinWithCode(\"J01NME\");")]
    [InlineData("const string Code = \"J01NME\";", "ThreadNetwork.JoinWithCode(Code, ThreadRole.Router, 10_000);")]
    public void A_joining_code_written_in_the_program_gets_a_warning_that_does_not_repeat_it(string field, string statements)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements)), Targets.Load("host"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        var line = Assert.Single(analysis.WarningGroups).Line;
        Assert.StartsWith("ThreadNetwork.JoinWithCode gets a joining code written in the program: 1 place in Program.Main", line);
        Assert.DoesNotContain("J01NME", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "ThreadNetwork.AddWithCode(\"J01NME\");")]
    [InlineData("const string Code = \"J01NME\";", "ThreadNetwork.AddWithCode(Code, 10_000);")]
    public void Another_boards_joining_code_written_in_the_program_gets_a_warning_of_its_own(string field, string statements)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements)), Targets.Load("host"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        var line = Assert.Single(analysis.WarningGroups).Line;
        Assert.StartsWith("ThreadNetwork.AddWithCode gets a joining code written in the program: 1 place in Program.Main", line);
        Assert.Contains("Type in the new board's own code at the console instead", line, StringComparison.Ordinal);
        Assert.DoesNotContain("J01NME", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_typed_in_at_run_time_and_a_networks_name_get_no_warning()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program("", """
            Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
            var length = 0;
            for (int c; length < text.Length && (c = Console.Read()) != '\n' && c != -1;)
            {
                text[length++] = (char)c;
            }

            if (!ThreadNetwork.Import(text[..length]) && !ThreadNetwork.JoinWithCode(text[..length]) && !ThreadNetwork.AddWithCode(text[..length]))
            {
                ThreadNetwork.Create("Workshop");
            }
            """)));                                                  // no target: the PC's console does not read

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);
    }

    private static string Program(string field, string statements) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            {{field}}

            static void Main()
            {
                {{statements}}
            }
        }
        """;
}
