using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// WifiAccessPoint in the whole-program pass (networking N5a and N5b): the PC's stand-in and the ESP32-S3 and ESP32 boards
/// let a program use every member; each other target refuses it with its own words: no radio, a radio ChipSharp does not
/// drive yet, one it has no plan to drive (the ESP8266), the PC's Linux build; and a handler may read the state, but
/// neither start nor stop it.
/// </summary>
public sealed class AccessPointCheckTests : IDisposable
{
    private const string Plan = "The access point runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32s3-n16r8, " +
        "-t esp32-devkitc, -t esp32-cam), where a program that uses WifiAccessPoint is built with ESP-IDF, beside Wifi's " +
        "station. The PC (-t host) has a stand-in of it, which checks the arguments, with the program's servers on the PC " +
        "itself (docs/hardware/wifi-access-point.md).";

    private const string Every = """
        using System;
        using ChipSharp.Hardware;

        Console.WriteLine(WifiAccessPoint.Start("lab", "password", 6, 4));
        Console.WriteLine(WifiAccessPoint.IsStarted);
        Console.WriteLine(WifiAccessPoint.Address);
        Console.WriteLine(WifiAccessPoint.Stations);
        WifiAccessPoint.Stop();
        """;

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Support.Scratch.Delete(_scratch);

    [Theory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    public void The_PC_and_the_ESP32_S3_and_ESP32_boards_let_a_program_use_every_member(string target)
    {
        var analysis = Check(Every, Targets.Load(target));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("pico")]
    [InlineData("nrf52840-supermini")]
    public void A_target_with_no_Wi_Fi_says_it_has_none_and_where_the_access_point_runs(string target)
    {
        AssertRefused(target, $"needs Wi-Fi, and the target '{target}' has none", Plan);
    }

    [Theory]
    [InlineData("esp32c3-supermini", "the chip's own 2.4 GHz radio, 802.11 b/g/n")]
    [InlineData("pico-w", null)]
    public void A_radio_that_is_not_driven_yet_is_named_with_what_is_planned(string target, string? radio)
    {
        var line = Refusal(target);

        Assert.StartsWith($"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has a radio ({radio}", line);
        Assert.Contains("), which ChipSharp does not drive yet: ", line);
        Assert.EndsWith("Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios; the " +
            "Pico W's CYW43439 later. " + Plan, line);
    }

    [Fact]
    public void The_D1_Minis_radio_is_named_with_no_yet_and_no_plan_as_nothing_is_decided()
    {
        AssertRefused("d1-mini",
            "needs Wi-Fi, and the target 'd1-mini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive",
            Plan);
        Assert.DoesNotContain("yet", Refusal("d1-mini"));
        Assert.DoesNotContain("Planned", Refusal("d1-mini"));
    }

    [Fact]
    public void The_PCs_Linux_build_refuses_it_until_its_own_stand_in_comes()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("host-linux", """{ "inherits": "host", "runtime": "linux-x64", "capabilities": { "wifiAccessPoint": false } }""")));

        var line = Line(Check(Every, targets.Load("host-linux")), "WifiAccessPoint");

        Assert.StartsWith("ChipSharp.Hardware.WifiAccessPoint runs on the PC under Windows so far, and this build of the target " +
            "'host-linux' is a Linux program: ", line);
        Assert.EndsWith("Build the program on Windows, where -t host has a stand-in of it; the stand-in in a Linux build comes " +
            "later (docs/hardware/wifi-access-point.md).", line);
    }

    [Fact]
    public void A_handler_may_read_its_state_and_cannot_start_or_stop_it()
    {
        static string Handler(string body) => $$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool s_on;

                static void Main()
                {
                    while (s_on)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    {{body}}
                }
            }
            """;

        var reads = Check(Handler("s_on = WifiAccessPoint.IsStarted && WifiAccessPoint.Stations > 0 && WifiAccessPoint.Address != IpAddress.None;"),
            Targets.Load("esp32s3-devkitc"));
        Assert.True(reads.IsSupported, reads.Summary);

        var waits = Line(Check(Handler("s_on = WifiAccessPoint.Start(\"lab\", \"\"); WifiAccessPoint.Stop();"),
            Targets.Load("esp32s3-devkitc")), "an interrupt handler");
        Assert.StartsWith("an interrupt handler cannot wait for the Wi-Fi access point (WifiAccessPoint.Start, WifiAccessPoint.Stop): " +
            "2 places in Program.Tick()", waits);
        Assert.EndsWith("Start waits for the radio to come up as an access point and Stop until it is down, and the radio's events " +
            "cannot come while a handler runs: set a static volatile field in the handler and call them in Main. " +
            "WifiAccessPoint.IsStarted, Address and Stations do not wait, and a handler may read them.", waits);
    }

    private static void AssertRefused(string target, string needs, string hint)
    {
        var line = Refusal(target);
        Assert.StartsWith($"ChipSharp.Hardware.WifiAccessPoint {needs}: 5 places in the top-level statements (", line);
        Assert.EndsWith("). " + hint, line);
    }

    private static string Refusal(string target) => Line(Check(Every, Targets.Load(target)), "WifiAccessPoint");

    private static AnalysisResult Check(string source, TargetDescription target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), target);

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;
}
