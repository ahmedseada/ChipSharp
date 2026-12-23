using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Contract;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// ThreadNetwork on the ESP32-C6 through ESP-IDF's OpenThread, without building: the feature Thread
/// (src/ChipSharp.Abstractions/EspIdfBuild.cs), what of OpenThread a program gets (<see cref="EspIdfThread"/>: a router's or an
/// end device's, joining codes or none) found in the translated program, the runtime's files and sdkconfig lines for each, and
/// that no other program has any of them. The builds and the runs on QEMU's ESP32-C6 are <see cref="EspIdfThreadQemuTests"/>'.
/// </summary>
public sealed class EspIdfThreadTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static TargetDescription Board => Shipped.Load("esp32c6-supermini");

    /// <summary>The board's ESP-IDF copy for a program that uses these of OpenThread.</summary>
    private static TargetDescription On(EspIdfThread parts, params EspIdfFeature[] others)
    {
        var target = EspIdfBuild.On(Board, [.. others, EspIdfBuild.Thread]);
        parts.Mark(target);
        return target;
    }

    private static TargetDescription On(bool router, bool codes, params EspIdfFeature[] others) => On(new EspIdfThread(router, codes), others);

    /// <summary>The program translated, as the build looks at it.</summary>
    private static TirModule Translate(string statements, string members = "") =>
        IlToTir.Lower(WholeProgramPass.Check(InterruptCheckTests.Load($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;
                {{members}}

                static void Main()
                {
                    {{statements}}
                }
            }
            """), Board).ToProgram());

    [Fact]
    public void Thread_is_a_feature_of_its_own_with_the_contracts_Thread_functions_and_OpenThreads_components()
    {
        var thread = EspIdfBuild.Thread;

        Assert.Contains(thread, EspIdfBuild.Features);
        Assert.Equal(("thread", "thread", false), (thread.Name, thread.Capability, thread.UsesWifiRadio));
        Assert.Equal(typeof(ChipSharp.Hardware.ThreadNetwork).FullName, thread.HardwareClass);
        Assert.Contains("openthread", thread.Components);
        Assert.Contains("ieee802154", thread.Components);
        var functions = HardwareContract.Functions.Where(function => function.Section == "Thread").ToList();
        Assert.Equal(18, functions.Count);
        Assert.Equal(functions, HardwareContract.Functions.Where(function =>
            function.ExternalName?.StartsWith(thread.FunctionPrefix, StringComparison.Ordinal) == true));
    }

    [Fact]
    public void The_C6s_ESP_IDF_build_has_Thread_for_a_program_that_uses_it_and_no_other_chips_has()
    {
        Assert.True(EspIdfRules.Lets(Board, EspIdfBuild.Thread));
        Assert.True(EspIdfBuild.On(Board, [EspIdfBuild.Thread]).HasCapability("thread"));
        Assert.False(EspIdfBuild.On(Board, [EspIdfBuild.Thread]).HasCapability("wifi"));
        Assert.False(EspIdfBuild.On(Board, [EspIdfBuild.Wifi]).HasCapability("thread"));
        Assert.False(Board.HasCapability("thread"));                 // the board itself is the freestanding build's

        var boards = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file)).Where(name => EspIdfRules.Lets(Shipped.Load(name), EspIdfBuild.Thread));
        Assert.Equal(["esp32c6-supermini"], boards);
    }

    [Theory]
    // an end device: the library's own default, a role written in the call, the calls that take none
    [InlineData("on = ThreadNetwork.Join();", false, false)]
    [InlineData("on = ThreadNetwork.Join(ThreadRole.EndDevice, 5000);", false, false)]
    [InlineData("on = ThreadNetwork.Join(ThreadRole.SleepyEndDevice) || ThreadNetwork.Join();", false, false)]
    [InlineData("on = ThreadNetwork.HasNetwork; ThreadNetwork.Forget(); on = ThreadNetwork.Open(5683);", false, false)]
    [InlineData("const ThreadRole mine = ThreadRole.EndDevice; on = ThreadNetwork.Join(mine);", false, false)]
    // a board that can carry the network
    [InlineData("on = ThreadNetwork.Join(ThreadRole.Router);", true, false)]
    [InlineData("on = ThreadNetwork.Join(); on = ThreadNetwork.Join(ThreadRole.Router);", true, false)]
    [InlineData("on = ThreadNetwork.Create(\"Workshop\");", true, false)]
    // a role the program works out may be a router's
    [InlineData("on = ThreadNetwork.Join(on ? ThreadRole.EndDevice : ThreadRole.SleepyEndDevice);", true, false)]
    // codes
    [InlineData("on = ThreadNetwork.JoinWithCode(Console.ReadLine());", false, true)]
    [InlineData("on = ThreadNetwork.JoinWithCode(Console.ReadLine(), ThreadRole.SleepyEndDevice);", false, true)]
    [InlineData("on = ThreadNetwork.JoinWithCode(Console.ReadLine(), ThreadRole.Router);", true, true)]
    [InlineData("on = ThreadNetwork.JoinWithCode(Console.ReadLine()); on = ThreadNetwork.Create(\"Workshop\");", true, true)]
    public void The_build_finds_what_of_OpenThread_a_program_can_ask_for(string statements, bool router, bool codes)
    {
        Assert.Equal(new EspIdfThread(router, codes), EspIdfThread.UsedBy(Translate(statements)));
    }

    /// <summary>Only a router's OpenThread has what AddWithCode needs, so an end device that calls it gets that one too.</summary>
    [Theory]
    [InlineData("on = ThreadNetwork.Join(); on = ThreadNetwork.AddWithCode(Console.ReadLine());", false)]
    [InlineData("on = ThreadNetwork.JoinWithCode(Console.ReadLine()); on = ThreadNetwork.AddWithCode(Console.ReadLine(), 5000);", true)]
    public void A_program_that_adds_boards_by_code_has_a_routers_OpenThread_that_can(string statements, bool codes)
    {
        Assert.Equal(new EspIdfThread(true, codes, true), EspIdfThread.UsedBy(Translate(statements)));
    }

    [Fact]
    public void A_role_that_goes_through_the_programs_own_method_a_field_or_a_delegate_may_be_a_routers()
    {
        Assert.True(EspIdfThread.UsedBy(Translate("on = Start(ThreadRole.EndDevice);",
            "static bool Start(ThreadRole role) => ThreadNetwork.Join(role);")).Router);
        Assert.True(EspIdfThread.UsedBy(Translate("on = ThreadNetwork.Join(role);",
            "static ThreadRole role = ThreadRole.EndDevice;")).Router);
        Assert.True(EspIdfThread.UsedBy(Translate("on = ThreadNetwork.Join(); join = ThreadNetwork.Join; on = join(ThreadRole.EndDevice, 100);",
            "static Func<ThreadRole, int, bool> join;")).Router);
    }

    [Fact]
    public void What_a_program_uses_is_written_into_the_targets_copy_and_all_of_it_is_there_without()
    {
        Assert.Equal(EspIdfThread.Whole, EspIdfThread.Of(EspIdfBuild.On(Board, [EspIdfBuild.Thread])));
        foreach (var (router, codes) in ((bool, bool)[])[(false, false), (false, true), (true, false), (true, true)])
        {
            Assert.Equal(new EspIdfThread(router, codes), EspIdfThread.Of(On(router, codes)));
        }

        Assert.Equal(new EspIdfThread(true, false, true), EspIdfThread.Of(On(new EspIdfThread(true, false, true))));

        Assert.Throws<ArgumentException>(() => EspIdfThread.Whole.Mark(Board));
    }

    [Fact]
    public void The_glue_has_the_core_its_port_and_the_chips_file_for_a_program_that_uses_Thread_and_for_no_other()
    {
        var runtime = new EspIdfRiscvRuntime();
        string[] thread = ["chipsharp_thread.c", "chipsharp_thread_openthread.c", "espidf_thread.c"];

        var with = runtime.Glue(On(true, true), [EspIdfBuild.Thread]).Files;
        var without = runtime.Glue(EspIdfBuild.On(Board, [EspIdfBuild.Wifi]), [EspIdfBuild.Wifi]).Files;

        Assert.Equal(thread, with.Select(file => file.FileName).TakeLast(3));
        Assert.DoesNotContain(with, file => file.FileName == EspIdfXtensaRuntime.WifiFileName);
        Assert.DoesNotContain(without, file => file.FileName.Contains("thread", StringComparison.Ordinal));

        // the port as it is, but told so where OpenThread has no joiner and where it has no commissioner
        string Port(bool codes, bool adds) => runtime.Glue(On(new EspIdfThread(true, codes, adds)), [EspIdfBuild.Thread]).Files
            .Single(file => file.FileName == "chipsharp_thread_openthread.c").Content;
        string[] parts = ["#define CHIPSHARP_THREAD_CODES 0 ", "#define CHIPSHARP_THREAD_ADDS 0 "];
        foreach (var (codes, adds) in ((bool, bool)[])[(false, false), (false, true), (true, false), (true, true)])
        {
            var port = Port(codes, adds);
            Assert.EndsWith(Port(true, true), port, StringComparison.Ordinal);
            Assert.Equal([!codes, !adds], parts.Select(part => port.Contains(part, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void One_file_of_the_glue_defines_each_of_the_contracts_functions()
    {
        var target = On(EspIdfThread.Whole, EspIdfBuild.Wifi, EspIdfBuild.Net);
        var runtime = new EspIdfRiscvRuntime();
        var files = runtime.Glue(target, EspIdfBuild.FeaturesOf(target)).Files.Concat(runtime.Startup(target).Files)
            .Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal)).ToList();
        string[] platform = ["chipsharp_openthread_begin", "chipsharp_openthread_lock", "chipsharp_openthread_unlock",
            "chipsharp_openthread_wait"];

        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Net, EspIdfBuild.Thread], EspIdfBuild.FeaturesOf(target));
        Assert.All([.. HardwareContract.For(target).Where(f => f.Guard is "thread" or "wifi" or "net").Select(f => f.Name), .. platform],
            name => Assert.Single(files, file => Regex.IsMatch(file.Content.ReplaceLineEndings("\n"),
                $@"^(?!typedef|extern)[A-Za-z_][\w \*]*\b{name}\([^;]*?\)\s*\{{", RegexOptions.Multiline)));
    }

    [Theory]
    [InlineData(true, true, false, "OPENTHREAD_FTD")]
    [InlineData(true, false, false, "OPENTHREAD_FTD")]
    [InlineData(true, false, true, "OPENTHREAD_FTD")]
    [InlineData(true, true, true, "OPENTHREAD_FTD")]
    [InlineData(false, true, false, "OPENTHREAD_MTD")]
    [InlineData(false, false, false, "OPENTHREAD_MTD")]
    public void The_sdkconfig_lines_pick_the_OpenThread_the_program_needs(bool router, bool codes, bool adds, string kind)
    {
        var lines = Lines(On(new EspIdfThread(router, codes, adds)));

        Assert.Equal([$"CONFIG_{kind}=y"], lines.Where(line => line is "CONFIG_OPENTHREAD_FTD=y" or "CONFIG_OPENTHREAD_MTD=y"));
        Assert.Equal(codes, lines.Contains("CONFIG_OPENTHREAD_JOINER=y"));
        Assert.Equal(adds, lines.Contains("CONFIG_OPENTHREAD_COMMISSIONER=y"));
        Assert.Equal(codes || adds, lines.Contains("CONFIG_MBEDTLS_ECJPAKE_C=y"));

        // above the program's task, whose priority the chip's file gives, on the one core
        var own = int.Parse(On(router, codes).Setting("espIdf.priority")!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"CONFIG_OPENTHREAD_TASK_PRIORITY={own + 1}", lines);

        // no command line on the program's console, and no lwIP over Thread
        Assert.Contains("CONFIG_OPENTHREAD_CLI=n", lines);
        Assert.Contains("CONFIG_OPENTHREAD_CONSOLE_ENABLE=n", lines);
        Assert.Contains("CONFIG_OPENTHREAD_PLATFORM_NETIF=n", lines);
    }

    [Fact]
    public void Thread_says_once_whether_the_radio_is_shared_with_Wifi_or_Bluetooth_LE()
    {
        const string sharing = "CONFIG_ESP_COEX_SW_COEXIST_ENABLE=";
        string[] Sharing(TargetDescription target) => [.. Lines(target).Where(line => line.StartsWith(sharing, StringComparison.Ordinal))];

        Assert.Equal([sharing + "n"], Sharing(On(false, false)));
        Assert.Equal([sharing + "y"], Sharing(On(false, false, EspIdfBuild.Wifi)));
        Assert.Equal([sharing + "y"], Sharing(On(false, false, EspIdfBuild.Wifi, EspIdfBuild.Net)));
        Assert.Equal([sharing + "y"], Sharing(On(false, false, EspIdfBuild.Ble)));
        Assert.Equal([sharing + "y"], Sharing(On(false, false, EspIdfBuild.Wifi, EspIdfBuild.Ble)));

        // and a program without Thread keeps its lines: Bluetooth LE's own say it there
        Assert.Empty(Sharing(EspIdfBuild.On(Board, [EspIdfBuild.Wifi])));
        Assert.Equal([sharing + "n"], Sharing(EspIdfBuild.On(Board, [EspIdfBuild.Ble])));
        Assert.Equal([sharing + "y"], Sharing(EspIdfBuild.On(Board, [EspIdfBuild.Wifi, EspIdfBuild.Ble])));
        Assert.DoesNotContain(Lines(EspIdfBuild.On(Board, [EspIdfBuild.Wifi, EspIdfBuild.Ble])), line =>
            line.Contains("OPENTHREAD", StringComparison.Ordinal));
        Assert.Contains("openthread", EspIdfProject.Requires([EspIdfBuild.Thread], "wifi"));
        Assert.DoesNotContain("openthread", EspIdfProject.Requires([EspIdfBuild.Wifi, EspIdfBuild.Net], "wifi"));
    }

    [Fact]
    public void Only_beside_Wifi_the_chips_file_tells_ESP_IDFs_sharing_that_Thread_is_there()
    {
        string File(TargetDescription target) => new EspIdfRiscvRuntime().Glue(target, EspIdfBuild.FeaturesOf(target)).Files
            .Single(file => file.FileName == "espidf_thread.c").Content;
        const string told = "#define CHIPSHARP_THREAD_WIFI 1 ";
        var alone = File(On(false, false));

        Assert.False(alone.StartsWith(told, StringComparison.Ordinal));
        Assert.Equal(alone, File(On(false, false, EspIdfBuild.Ble)));
        foreach (var with in (EspIdfFeature[][])[[EspIdfBuild.Wifi], [EspIdfBuild.Net], [EspIdfBuild.Wifi, EspIdfBuild.Ble]])
        {
            Assert.StartsWith(told, File(On(false, false, with)), StringComparison.Ordinal);
            Assert.EndsWith(alone, File(On(false, false, with)), StringComparison.Ordinal);
        }
    }

    private static List<string> Lines(TargetDescription target) =>
        [.. new EspIdfRiscvRuntime().Sdkconfig(target, EspIdfBuild.FeaturesOf(target)).Where(line => !line.StartsWith('#'))];
}
