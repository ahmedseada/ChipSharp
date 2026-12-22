using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Contract;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Zigbee on the ESP32-C6 through Espressif's Zigbee stack, without building: the feature Zigbee
/// (src/ChipSharp.Abstractions/EspIdfBuild.cs), which of the stack's two sizes a program gets (<see cref="EspIdfZigbee"/>)
/// found in the translated program, the runtime's files and sdkconfig lines, the component that links the stack, where the
/// stack is looked for and what setup fetches, and that no other program has any of them. The builds and the runs on QEMU's
/// ESP32-C6 are <see cref="EspIdfZigbeeQemuTests"/>'.
/// </summary>
public sealed class EspIdfZigbeeTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static TargetDescription Board => Shipped.Load("esp32c6-supermini");

    /// <summary>The board's ESP-IDF copy for a program that uses Zigbee and <paramref name="others"/>.</summary>
    private static TargetDescription On(bool router, params EspIdfFeature[] others)
    {
        var target = EspIdfBuild.On(Board, [.. others, EspIdfBuild.Zigbee]);
        new EspIdfZigbee(router).Mark(target);
        return target;
    }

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
    public void Zigbee_is_a_feature_of_its_own_with_the_contracts_Zigbee_functions_and_Espressifs_stack()
    {
        var zigbee = EspIdfBuild.Zigbee;

        Assert.Contains(zigbee, EspIdfBuild.Features);
        Assert.Equal(("zigbee", "zigbee", false), (zigbee.Name, zigbee.Capability, zigbee.UsesWifiRadio));
        Assert.Equal(typeof(ChipSharp.Hardware.Zigbee).FullName, zigbee.HardwareClass);
        Assert.Contains(EspIdfBuild.ZigbeeComponent, zigbee.Components);
        var functions = HardwareContract.Functions.Where(function => function.Section == "Zigbee").ToList();
        Assert.Equal(13, functions.Count);
        Assert.Equal(functions, HardwareContract.Functions.Where(function =>
            function.ExternalName?.StartsWith(zigbee.FunctionPrefix, StringComparison.Ordinal) == true));
    }

    [Fact]
    public void The_C6s_ESP_IDF_build_has_Zigbee_for_a_program_that_uses_it_and_no_other_chips_has()
    {
        Assert.True(EspIdfBuild.On(Board, [EspIdfBuild.Zigbee]).HasCapability("zigbee"));
        Assert.False(EspIdfBuild.On(Board, [EspIdfBuild.Zigbee]).HasCapability("thread"));
        Assert.False(EspIdfBuild.On(Board, [EspIdfBuild.Thread]).HasCapability("zigbee"));
        Assert.False(Board.HasCapability("zigbee"));                 // the board itself is the freestanding build's

        var boards = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file)).Where(name => EspIdfRules.Lets(Shipped.Load(name), EspIdfBuild.Zigbee));
        Assert.Equal(["esp32c6-supermini"], boards);
    }

    [Theory]
    // an end device: the library's own default, a role written in the call, the calls that take none
    [InlineData("on = Zigbee.Join();", false)]
    [InlineData("on = Zigbee.Join(ZigbeeRole.EndDevice, 5000);", false)]
    [InlineData("on = Zigbee.Join(ZigbeeRole.SleepyEndDevice) || Zigbee.JoinWithCode(Console.ReadLine());", false)]
    [InlineData("on = Zigbee.HasNetwork; Zigbee.Forget();", false)]
    // a board that passes messages on, and a role the program works out, which may be a router's
    [InlineData("on = Zigbee.Join(ZigbeeRole.Router);", true)]
    [InlineData("on = Zigbee.Join(); on = Zigbee.JoinWithCode(Console.ReadLine(), ZigbeeRole.Router);", true)]
    [InlineData("on = Zigbee.Join(on ? ZigbeeRole.EndDevice : ZigbeeRole.SleepyEndDevice);", true)]
    public void The_build_finds_which_of_the_two_stacks_a_program_needs(string statements, bool router)
    {
        Assert.Equal(new EspIdfZigbee(router), EspIdfZigbee.UsedBy(Translate(statements)));
    }

    [Fact]
    public void A_role_that_goes_through_the_programs_own_method_or_a_field_may_be_a_routers()
    {
        Assert.True(EspIdfZigbee.UsedBy(Translate("on = Start(ZigbeeRole.EndDevice);",
            "static bool Start(ZigbeeRole role) => Zigbee.Join(role);")).Router);
        Assert.True(EspIdfZigbee.UsedBy(Translate("on = Zigbee.Join(role);",
            "static ZigbeeRole role = ZigbeeRole.EndDevice;")).Router);
    }

    [Fact]
    public void Which_stack_is_written_into_the_targets_copy_and_the_bigger_one_is_there_without()
    {
        Assert.True(EspIdfZigbee.Of(EspIdfBuild.On(Board, [EspIdfBuild.Zigbee])).Router);
        Assert.True(EspIdfZigbee.Of(On(router: true)).Router);
        Assert.False(EspIdfZigbee.Of(On(router: false)).Router);
        Assert.Throws<ArgumentException>(() => new EspIdfZigbee(true).Mark(Board));
    }

    [Fact]
    public void The_glue_has_the_core_and_its_port_for_a_program_that_uses_Zigbee_and_for_no_other()
    {
        var runtime = new EspIdfRiscvRuntime();

        var with = runtime.Glue(On(true), [EspIdfBuild.Zigbee]).Files;
        var without = runtime.Glue(EspIdfBuild.On(Board, [EspIdfBuild.Wifi]), [EspIdfBuild.Wifi]).Files;

        Assert.Equal(["chipsharp_zigbee.c", "espidf_zigbee.c"], with.Select(file => file.FileName).TakeLast(2));
        Assert.DoesNotContain(with, file => file.FileName == EspIdfXtensaRuntime.WifiFileName);
        Assert.DoesNotContain(without, file => file.FileName.Contains("zigbee", StringComparison.Ordinal));
    }

    [Fact]
    public void One_file_of_the_glue_defines_each_of_the_contracts_functions()
    {
        var target = On(true, EspIdfBuild.Wifi);
        var runtime = new EspIdfRiscvRuntime();
        var files = runtime.Glue(target, EspIdfBuild.FeaturesOf(target)).Files.Concat(runtime.Startup(target).Files)
            .Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal)).ToList();

        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Zigbee], EspIdfBuild.FeaturesOf(target));
        Assert.All(HardwareContract.For(target).Where(f => f.Guard is "zigbee" or "wifi").Select(f => f.Name),
            name => Assert.Single(files, file => Regex.IsMatch(file.Content.ReplaceLineEndings("\n"),
                $@"^(?!typedef|extern)[A-Za-z_][\w \*]*\b{name}\([^;]*?\)\s*\{{", RegexOptions.Multiline)));
    }

    [Fact]
    public void The_sdkconfig_lines_turn_the_radio_on_and_say_once_whether_it_is_shared()
    {
        const string sharing = "CONFIG_ESP_COEX_SW_COEXIST_ENABLE=";
        string[] Sharing(params EspIdfFeature[] others) =>
            [.. Lines(On(false, others)).Where(line => line.StartsWith(sharing, StringComparison.Ordinal))];

        Assert.Contains("CONFIG_IEEE802154_ENABLED=y", Lines(On(false)));
        Assert.Equal([sharing + "n"], Sharing());
        Assert.Equal([sharing + "y"], Sharing(EspIdfBuild.Wifi));
        Assert.Equal([sharing + "y"], Sharing(EspIdfBuild.Ble));
        Assert.Equal([sharing + "y"], Sharing(EspIdfBuild.Wifi, EspIdfBuild.Ble));

        // no OpenThread in the program, and nothing of Zigbee's in one without it
        Assert.DoesNotContain(Lines(On(false)), line => line.StartsWith("CONFIG_OPENTHREAD", StringComparison.Ordinal));
        Assert.DoesNotContain(Lines(EspIdfBuild.On(Board, [EspIdfBuild.Wifi, EspIdfBuild.Ble])), line =>
            line.Contains("IEEE802154", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_beside_Wifi_the_port_tells_ESP_IDFs_sharing_that_Zigbee_is_there()
    {
        string Port(params EspIdfFeature[] others) => new EspIdfRiscvRuntime().Glue(On(false, others),
            EspIdfBuild.FeaturesOf(On(false, others))).Files.Single(file => file.FileName == "espidf_zigbee.c").Content;
        const string told = "#define CHIPSHARP_ZIGBEE_WIFI 1 ";
        var alone = Port();

        Assert.False(alone.StartsWith(told, StringComparison.Ordinal));
        Assert.Equal(alone, Port(EspIdfBuild.Ble));
        Assert.StartsWith(told, Port(EspIdfBuild.Wifi), StringComparison.Ordinal);
        Assert.EndsWith(alone, Port(EspIdfBuild.Net), StringComparison.Ordinal);
    }

    [Fact]
    public void The_ports_task_runs_above_the_programs()
    {
        // the program's priority is the chip's file's; Zigbee's software runs whenever it has work, or a loop would hold it up
        var own = int.Parse(On(false).Setting("espIdf.priority")!, CultureInfo.InvariantCulture);
        var port = new EspIdfRiscvRuntime().Glue(On(false), [EspIdfBuild.Zigbee]).Files.Single(file => file.FileName == "espidf_zigbee.c").Content;

        Assert.True(int.Parse(Regex.Match(port, @"#define TASK_PRIORITY (\d+)").Groups[1].Value, CultureInfo.InvariantCulture) > own);
    }

    [Theory]
    [InlineData(true, "libesp-zigbee-core.zczr.release.a", "libesp-zigbee-core.zed.release.a")]
    [InlineData(false, "libesp-zigbee-core.zed.release.a", "libesp-zigbee-core.zczr.release.a")]
    public void The_projects_component_links_the_stack_the_program_needs_from_where_it_is(bool router, string linked, string other)
    {
        var text = EspIdfProject.ZigbeeCMakeLists(@"D:\Tools\esp-zigbee-lib-2.1.1", "esp32c6", router);

        Assert.Contains("\"D:/Tools/esp-zigbee-lib-2.1.1\"", text, StringComparison.Ordinal);
        Assert.Contains("/lib/esp32c6/" + linked, text, StringComparison.Ordinal);
        Assert.DoesNotContain(other, text, StringComparison.Ordinal);
        Assert.Contains(EspIdfBuild.ZigbeeComponent, EspIdfProject.Requires([EspIdfBuild.Zigbee], "wifi"));
        Assert.DoesNotContain(EspIdfBuild.ZigbeeComponent, EspIdfProject.Requires([EspIdfBuild.Wifi, EspIdfBuild.Thread], "wifi"));
    }

    [Fact]
    public void The_stack_is_found_where_the_variable_says_or_the_message_says_how_to_get_it()
    {
        var target = On(false);
        Directory.CreateDirectory(Path.Combine(_scratch, "include"));
        File.WriteAllText(Path.Combine(_scratch, "include", "esp_zigbee.h"), "");
        string? Environment(string name) => name switch
        {
            EspIdfTools.ZigbeeVariable => _scratch, "CHIPSHARP_TOOLS" => Path.Combine(_scratch, "no-tools"), _ => null,
        };

        // a folder that is the stack's, but without this chip's archives
        var wrong = Assert.Throws<ChipSharpException>(() => EspIdfTools.FindZigbee(target, Environment));
        Assert.Contains(EspIdfTools.ZigbeeVariable, wrong.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("lib", "esp32c6"), wrong.Message, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(_scratch, "lib", "esp32c6"));
        Assert.Equal(_scratch, EspIdfTools.FindZigbee(target, Environment));

        var missing = Assert.Throws<ChipSharpException>(() => EspIdfTools.FindZigbee(target,
            name => name == EspIdfTools.ZigbeeVariable ? null : Environment(name)));
        Assert.StartsWith("Espressif's Zigbee stack (esp-zigbee-lib) was not found", missing.Message, StringComparison.Ordinal);
        Assert.Contains("chipsharp setup -t esp32c6-supermini --with-wifi", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Setup_fetches_the_stack_pinned_for_the_C6_alone_and_leaves_the_other_chips_archives_out()
    {
        Assert.Contains(EspIdfTools.ZigbeeTool, EspIdfTools.SetupTools);
        foreach (var platform in (string[])["windows-x64", "linux-x64"])
        {
            var stack = ToolManifest.Load(Path.Combine(Repository.Root, "setup", "tools.json"), platform)[EspIdfTools.ZigbeeTool];
            Assert.Equal("2.1.1", stack.Version);
            Assert.Equal("489d56c935a7da13dd9950e01180729b7c737df61561ed322b4d96f23530207f", stack.Download!.Sha256);
            Assert.StartsWith("https://components-file.espressif.com/", stack.Download.Url.ToString(), StringComparison.Ordinal);
        }

        var boards = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => TargetTools.Read(Shipped.Load(name)).Wifi.Contains(EspIdfTools.ZigbeeTool));
        Assert.Equal(["esp32c6-supermini"], boards);
    }

    private static List<string> Lines(TargetDescription target) =>
        [.. new EspIdfRiscvRuntime().Sdkconfig(target, EspIdfBuild.FeaturesOf(target)).Where(line => !line.StartsWith('#'))];
}
