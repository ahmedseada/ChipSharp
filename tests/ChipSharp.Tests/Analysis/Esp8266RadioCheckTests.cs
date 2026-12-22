using ChipSharp.Abstractions;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// What the check says of Wifi and Net on the D1 Mini, whose ESP8266 has a radio ChipSharp does not drive and has no plan
/// for (<c>"wifi": { "radio": ..., "planned": false }</c>): the radio by its name, no "yet" and nothing planned, and the
/// modem with what its one port, the console's too, means. The setting itself: which targets' radio is planned, which is
/// not, and what is no setting. And the modem's drivers compile there.
/// </summary>
public sealed class Esp8266RadioCheckTests : IDisposable
{
    private const string Port = "That port, the only one here that also receives, is the console's too: the modem takes each line " +
        "the program prints for a command, so print little, and never text that came from the network (docs/components/radio-parts.md).";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void Wifi_on_the_D1_Mini_names_the_radio_that_is_not_driven_and_the_modem_on_the_consoles_port()
    {
        Assert.Equal("ChipSharp.Hardware.Wifi needs Wi-Fi, and the target 'd1-mini' has a radio (the chip's own 2.4 GHz radio, " +
            "802.11 b/g/n), which ChipSharp does not drive: 1 place in the top-level statements (IL_000f). Wifi runs on the " +
            "ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses it is built with " +
            "ESP-IDF, and on the PC (-t host, the PC's own connection). On this board, an ESP-01S or another ESP-AT modem on " +
            "the serial port has Wifi's four members: ChipSharp.Components.EspAt (or EspAtCore, an IWifi). " + Port,
            Refusal("ChipSharp.Hardware.Wifi.Connect(\"lab\", \"secret\", 30_000);"));
    }

    [Fact]
    public void Net_on_the_D1_Mini_names_the_radio_that_is_not_driven_and_the_firmware_a_modem_needs()
    {
        Assert.Equal("ChipSharp.Hardware.Net needs a network, and the target 'd1-mini' has a radio (the chip's own 2.4 GHz radio, " +
            "802.11 b/g/n), which ChipSharp does not drive: 1 place in the top-level statements (IL_0001). Net runs on the " +
            "ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses it is built with " +
            "ESP-IDF, and on the PC (-t host, the PC's own sockets). On this board, an ESP-01S or another ESP-AT modem on the " +
            "serial port, with AT firmware 1.7 or later, has Net's members: ChipSharp.Components.EspAtNet (an INetwork). " + Port,
            Refusal("ChipSharp.Hardware.Net.OpenUdp(0);"));
    }

    [Theory]
    [InlineData("d1-mini", false, true)]
    [InlineData("esp8266", false, true)]
    [InlineData("esp32c3-supermini", true, false)]
    [InlineData("pico-w", true, false)]
    [InlineData("uno", false, false)]
    public void A_radio_is_one_that_is_planned_or_one_that_is_not_never_both(string name, bool planned, bool unplanned)
    {
        var target = Targets.Load(name);

        Assert.Equal((planned, unplanned), (WifiRules.Radio(target) is not null, WifiRules.UnplannedRadio(target) is not null));
    }

    [Theory]
    [InlineData("""{ "radio": "a radio", "planned": true }""", true)]
    [InlineData("""{ "radio": "a radio", "planned": "no" }""", null)]
    [InlineData("""{ "radio": "a radio", "plan": false }""", null)]
    [InlineData("""{ "radio": "" }""", null)]
    [InlineData("\"a radio\"", null)]
    public void The_setting_takes_a_radio_and_whether_it_is_planned_and_nothing_else(string setting, bool? planned)
    {
        var target = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("radio-board", $$"""{ "inherits": "uno", "wifi": {{setting}} }"""))).Load("radio-board");

        if (planned is null)
        {
            var error = Assert.Throws<ChipSharpException>(() => WifiRules.Radio(target));
            Assert.Equal("Target 'radio-board': 'wifi' must name the radio the target has, e.g. { \"radio\": \"the chip's own 2.4 GHz " +
                "radio, 802.11 b/g/n\" }, with \"planned\": false beside it when ChipSharp has no plan to drive it.", error.Message);
            return;
        }

        Assert.Equal("a radio", WifiRules.Radio(target));
        Assert.Null(WifiRules.UnplannedRadio(target));
    }

    [Fact]
    public void The_modem_on_port_0_that_the_hint_names_passes_the_check_there()
    {
        var program = CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 1, rx: 3, baud: 115200);
            if (EspAt.Open(0) && EspAt.Connect("lab", "secret"))
            {
                var net = new EspAtNet();
                var socket = net.Connect("192.168.1.10", 80);
                net.Write(socket, "x"u8);
                net.Close(socket);
            }
            """], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Modem");
        var analysis = WholeProgramPass.Check(IlAssembly.Load(program, "Modem.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]),
            Targets.Load("d1-mini"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    private static string Refusal(string source) =>
        Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load("d1-mini")).Groups,
            group => group.Line.Contains("d1-mini", StringComparison.Ordinal)).Line;
}
