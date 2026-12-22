using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// EspNow in the whole-program pass (networking N5a and N5b): the PC's stand-in and the ESP32-S3 and ESP32 boards let a
/// program use every member; the other ESP32s say that their radio is not driven yet, and every other target, the Pico W
/// and the D1 Mini with their own radios too, that it has no ESP32 radio; a handler may receive, but not start, stop or send;
/// and a MacAddress alone runs anywhere.
/// </summary>
public sealed class EspNowCheckTests : IDisposable
{
    private const string Plan = "ESP-NOW runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32s3-n16r8, " +
        "-t esp32-devkitc, -t esp32-cam), where a program that uses EspNow is built with ESP-IDF. The PC (-t host) has a " +
        "stand-in of it, whose peers a script plays (docs/hardware/esp-now.md).";

    private const string Every = """
        using System;
        using ChipSharp.Hardware;

        Span<byte> message = stackalloc byte[250];
        Console.WriteLine(EspNow.Start(6));
        Console.WriteLine(EspNow.Address);
        Console.WriteLine(EspNow.Available);
        Console.WriteLine(EspNow.Receive(message, out var from));
        Console.WriteLine(EspNow.Send(from, message[..4], 50));
        EspNow.Stop();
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
    [InlineData("pico-w")]                    // another maker's radio
    [InlineData("d1-mini")]                   // Espressif's, but no ESP32's
    [InlineData("nrf52840-supermini")]
    public void A_target_without_an_ESP32s_radio_says_so_and_that_a_modem_does_not_offer_it(string target)
    {
        var line = Refusal(target);

        Assert.StartsWith($"ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target '{target}' has none: " +
            "6 places in the top-level statements (", line);
        Assert.EndsWith("). ESP-NOW is Espressif's own protocol, for its own chips' radios, and an ESP-AT modem does not offer it. " +
            Plan, line);
    }

    [Theory]
    [InlineData("esp32c3-supermini", "802.11 b/g/n")]
    [InlineData("esp32c5-devkitc", "")]
    [InlineData("esp32c6-supermini", "")]
    public void The_other_ESP32s_radio_is_not_driven_yet_and_planned(string target, string standard)
    {
        var line = Refusal(target);

        Assert.StartsWith($"ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target '{target}' has one (", line);
        Assert.Contains($"{standard}), which ChipSharp does not drive yet: ", line);
        Assert.EndsWith("Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios. " + Plan, line);
    }

    [Fact]
    public void The_PCs_Linux_build_refuses_it_until_its_own_stand_in_comes()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("host-linux", """{ "inherits": "host", "runtime": "linux-x64", "capabilities": { "espNow": false } }""")));

        var line = Line(Check(Every, targets.Load("host-linux")), "EspNow");

        Assert.StartsWith("ChipSharp.Hardware.EspNow runs on the PC under Windows so far, and this build of the target 'host-linux' " +
            "is a Linux program: ", line);
        Assert.EndsWith("Build the program on Windows, where -t host has a stand-in of it; the stand-in in a Linux build comes " +
            "later (docs/hardware/esp-now.md).", line);
    }

    [Fact]
    public void A_handler_may_receive_and_cannot_start_stop_or_send()
    {
        static string Handler(string body) => $$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int s_count;

                static void Main()
                {
                    while (s_count == 0)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Span<byte> message = stackalloc byte[8];
                    {{body}}
                }
            }
            """;

        var receives = Check(Handler("s_count = EspNow.Receive(message, out var from) + EspNow.Available + (EspNow.Address == from ? 1 : 0);"),
            Targets.Load("esp32s3-devkitc"));
        Assert.True(receives.IsSupported, receives.Summary);

        var waits = Line(Check(Handler("EspNow.Start(1); EspNow.Send(MacAddress.Broadcast, message); EspNow.Stop();"),
            Targets.Load("esp32s3-devkitc")), "an interrupt handler");
        Assert.StartsWith("an interrupt handler cannot wait for ESP-NOW (EspNow.Start, EspNow.Stop, EspNow.Send): 3 places in Program.Tick()",
            waits);
        Assert.EndsWith("Start and Stop wait for the radio, and Send for the peer's acknowledgement, up to its timeout, and the " +
            "radio's events cannot come while a handler runs: set a static volatile field in the handler and call them in Main. " +
            "EspNow.Receive, Available and Address do not wait, and a handler may call them.", waits);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("pico")]
    public void A_MacAddress_alone_runs_on_any_target(string target)
    {
        var analysis = Check("""
            using System;
            using ChipSharp.Hardware;

            var mac = new MacAddress(36, 10, 196, 18, 52, 86);
            Console.WriteLine(mac);
            Console.WriteLine(mac == MacAddress.Broadcast);
            """, Targets.Load(target));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    private static string Refusal(string target) => Line(Check(Every, Targets.Load(target)), "ChipSharp.Hardware.EspNow");

    private static AnalysisResult Check(string source, TargetDescription target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), target);

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;
}
