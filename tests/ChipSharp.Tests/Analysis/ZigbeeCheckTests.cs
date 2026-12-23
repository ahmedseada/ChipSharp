using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Contract;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Library;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// <c>chipsharp check</c> on a program that uses ChipSharp.Hardware's Zigbee: the PC lets it use every member, on Windows and
/// on Linux (<c>"zigbee": true</c> in host.json, the stand-in of <see cref="ZigbeeHostTests"/>), and so does the ESP32-C6, whose
/// ESP-IDF build has Espressif's Zigbee stack; every other target refuses it with its reason; a build for the interpreter and an
/// interrupt handler refuse it; the C6 refuses it beside Thread, which wants the same radio; an install code written in the
/// program gets a warning, which does not repeat it; and so does a router on the C6 in a program that uses Wi-Fi.
/// </summary>
public sealed class ZigbeeCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of Zigbee's members once: 13 places.</summary>
    private const string Uses = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;
            static volatile bool on;

            static void Main()
            {
                Span<char> code = stackalloc char[Zigbee.CodeLength];
                got = Zigbee.AddDevice(ZigbeeDevice.DimmableLight);
                got = Zigbee.CreateCode(code);
                on = Zigbee.Address == default;
                on = Zigbee.HasNetwork;
                on = Zigbee.JoinWithCode(code);
                on = Zigbee.Join();
                got = (int)Zigbee.State;
                on = Zigbee.IsConnected;
                on = Zigbee.Report(1, ZigbeeAttribute.Level, 100);
                on = Zigbee.TryReadChange(out var change);
                got = change.Device + (int)change.Attribute + change.Value;
                Zigbee.Leave();
                Zigbee.Forget();
                got = (int)Zigbee.Error;
            }
        }
        """;

    [Theory]
    [InlineData("host")]
    [InlineData("host-c")]
    public void The_PC_lets_a_program_use_every_member(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("zigbee"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);                             // text that comes in at run time gives none
        Assert.Equal(["ZigbeeAddDevice", "ZigbeeHasNetwork", "ZigbeeJoin", "ZigbeeJoinWithCode", "ZigbeeCreateCode",
                "ZigbeeAddress", "ZigbeeForget", "ZigbeeLeave", "ZigbeeState", "ZigbeeReport", "ZigbeeReadChange",
                "ZigbeeChangeValue", "ZigbeeError"],
            HardwareContract.For(description).Where(f => f.Guard == "zigbee").Select(f => f.Name["ChipSharp_Runtime_".Length..]));
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses)).IsSupported); // and a check without a target
    }

    [Fact]
    public void The_header_declares_the_contracts_functions_and_the_shared_core_defines_each()
    {
        var contract = HardwareContract.Functions.Where(f => f.Guard == "zigbee").ToList();
        var declared = HardwareHeader.Functions(HardwareHeader.Text).Where(f => f.Guard == "zigbee").ToList();

        Assert.Equal(13, contract.Count);
        Assert.Equal(contract.Select(f => (f.Name, f.Returns, f.Section, f.Reentrant)),
            declared.Select(f => (f.Name, f.Returns, f.Section, f.Reentrant)));
        Assert.All(contract.Zip(declared), pair => Assert.Equal(pair.First.Parameters, pair.Second.Parameters));
        Assert.All(contract, f => Assert.False(f.Interpreter || f.Reentrant, f.Name));

        // one definition of each in the core, which every radio's port shares
        var core = PcFactAttribute.Runtime(Targets.Load("host")).Startup(Targets.Load("host")).Files
            .Single(file => file.FileName == "chipsharp_zigbee.c").Content.ReplaceLineEndings("\n");
        Assert.All(contract, f => Assert.Single(core.Split('\n'), line => line.Contains($" {f.Name}(", StringComparison.Ordinal)
            && !line.StartsWith(' ') && !line.EndsWith(';')));
    }

    [Theory]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32-devkitc")]
    [InlineData("nrf52840-supermini")]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("ch32v003-evt")]
    public void Every_other_target_says_it_has_no_Zigbee_radio_that_ChipSharp_drives(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main()
                {
                    on = Zigbee.Join();
                    on = Zigbee.IsConnected;
                }
            }
            """), Targets.Load(target));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.Zigbee needs an IEEE 802.15.4 radio that ChipSharp drives, and the target " +
            $"'{target}' has none: 2 places in Program.Main", line);
        Assert.Contains("(-t esp32c6-supermini)", line, StringComparison.Ordinal);
        Assert.Contains("(-t host)", line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ESP32_C6_lets_a_program_use_every_member()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load("esp32c6-supermini"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Warnings);
    }

    [Fact]
    public void Zigbee_and_Thread_in_one_program_are_refused_on_the_ESP32_C6_whose_one_radio_is_in_one_network()
    {
        var program = InterruptCheckTests.Load(Program("", "Zigbee.AddDevice(ZigbeeDevice.Outlet); Zigbee.Join(); ThreadNetwork.Join();"));

        var analysis = WholeProgramPass.Check(program, Targets.Load("esp32c6-supermini"));

        Assert.False(analysis.IsSupported);
        Assert.StartsWith("ChipSharp.Hardware.Zigbee and ThreadNetwork need the same radio, and 'esp32c6-supermini' has one, which " +
            "is in one network: 2 places in Program.Main", Assert.Single(analysis.Groups).Line);

        // the PC's stand-ins share nothing
        Assert.True(WholeProgramPass.Check(program, Targets.Load("host")).IsSupported);
    }

    [Theory]
    [InlineData("Zigbee.Join(ZigbeeRole.Router);", "Wifi.Disconnect();", true)]
    [InlineData("Zigbee.JoinWithCode(Console.ReadLine(), ZigbeeRole.Router);", "Wifi.Disconnect();", true)]
    [InlineData("Zigbee.Join(ZigbeeRole.Router, 1000);", "Wifi.Disconnect(); BleSerial.Open(\"ChipSharp\");", true)]
    // an end device, a router without Wi-Fi, and one beside Bluetooth LE
    [InlineData("Zigbee.Join();", "Wifi.Disconnect();", false)]
    [InlineData("Zigbee.Join(ZigbeeRole.Router);", "", false)]
    [InlineData("Zigbee.Join(ZigbeeRole.Router);", "BleSerial.Open(\"ChipSharp\");", false)]
    public void On_the_ESP32_C6_a_router_in_a_program_that_uses_Wifi_gets_a_warning(string zigbee, string others, bool warned)
    {
        var program = InterruptCheckTests.Load(Program("", $"{zigbee} {others}"));

        var analysis = WholeProgramPass.Check(program, Targets.Load("esp32c6-supermini"));

        Assert.True(analysis.IsSupported, analysis.Summary);         // a warning: the program still builds
        if (warned)
        {
            Assert.StartsWith("this board is a router of its Zigbee network in a program that uses Wi-Fi too, and loses the " +
                "network's messages while Wi-Fi has the one radio they share: 1 place in Program.Main",
                Assert.Single(analysis.WarningGroups).Line);
        }
        else
        {
            Assert.Empty(analysis.Warnings);
        }
    }

    [Fact]
    public void Only_the_PC_says_it_has_Zigbee_and_a_ZigbeeAddress_alone_is_no_problem_on_a_chip()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "targets", "board");
        var with = Directory.EnumerateFiles(folder, "*.json").Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => Targets.Load(name).HasCapability("zigbee")).Order(StringComparer.Ordinal);
        Assert.Equal(["host", "host-bytecode", "host-c", "host-vm"], with);

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main() => on = new ZigbeeAddress(stackalloc byte[8]) == default;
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
        Assert.StartsWith($"ChipSharp.Hardware.Zigbee is the native code's only, and this build of the target '{target}' " +
            "is for the interpreter: 13 places in Program.Main", line);
        Assert.Contains("--engine native", line, StringComparison.Ordinal);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses), Targets.Load("host"), "native").IsSupported);
    }

    [Theory]
    [InlineData("on = Zigbee.IsConnected;", "1 place")]
    [InlineData("on = Zigbee.HasNetwork;", "1 place")]
    [InlineData("on = Zigbee.Address == default;", "1 place")]
    [InlineData("on = Zigbee.Report(1, ZigbeeAttribute.OnOff, 1);", "1 place")]
    [InlineData("on = Zigbee.TryReadChange(out _);", "1 place")]
    [InlineData("on = Zigbee.AddDevice(ZigbeeDevice.Outlet) == 1 && Zigbee.Join(); Zigbee.Leave();", "3 places")]
    [InlineData("on = Zigbee.Error == ZigbeeError.None;", "1 place")]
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
        Assert.StartsWith("an interrupt handler cannot use the Zigbee network (ChipSharp.Hardware.Zigbee): " +
            places + " in Program.Tick", Assert.Single(analysis.Groups).Line);
    }

    [Theory]
    [InlineData("", "Zigbee.JoinWithCode(\"83FED3407A932B70\");")]
    [InlineData("const string Code = \"83FED3407A932B70\";", "Zigbee.JoinWithCode(Code, ZigbeeRole.Router, 10_000);")]
    [InlineData("static readonly string Code = \"83FED3407A932B70\";", "Zigbee.JoinWithCode(Code);")]
    [InlineData("static string Code = \"83FED3407A932B70\";", "Zigbee.JoinWithCode(Code.AsSpan());")]
    [InlineData("", "var code = \"83FED3407A932B70\"; Console.WriteLine(code.Length); Zigbee.JoinWithCode(code);")]
    public void An_install_code_written_in_the_program_gets_a_warning_that_does_not_repeat_it(string field, string statements)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements)), Targets.Load("host"));

        Assert.True(analysis.IsSupported, analysis.Summary);         // a warning: the program still builds
        var line = Assert.Single(analysis.WarningGroups).Line;
        Assert.StartsWith("Zigbee.JoinWithCode gets an install code written in the program: 1 place in Program.Main", line);
        Assert.DoesNotContain("83FED3407A932B70", line, StringComparison.Ordinal);
        Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(Program(field, statements))).Warnings); // without a target too
    }

    [Fact]
    public void A_code_made_on_the_board_or_typed_in_at_run_time_gets_no_warning()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program("", """
            Span<char> code = stackalloc char[Zigbee.CodeLength];
            var length = 0;
            for (int c; length < code.Length && (c = Console.Read()) != '\n' && c != -1;)
            {
                code[length++] = (char)c;
            }

            if (!Zigbee.JoinWithCode(code[..length]))
            {
                Zigbee.JoinWithCode(code[..Zigbee.CreateCode(code)]);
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
