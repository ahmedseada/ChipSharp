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
/// The SD bus of the original ESP32 in the check (the ESP32-CAM's slot and the DevKitC): each line has one pin, a constant one
/// that is another is refused with that pin's own use where the board has it; I2S on one of the bus's pins is refused in a
/// program that uses the bus, and on others not; the boards' caveats of those pins, in place of the general ones, for
/// SdBus.Open and for a new SdCardSdio; no SD bus in a program that uses Wifi; and a malformed "sdBus.pinWarnings".
/// </summary>
public sealed class Esp32SdBusCheckTests : IDisposable
{
    private const string Own = "14, 15, 2, 4, 12, 13";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("esp32-devkitc", "6, 15, 2, 4, 12, 13", "GPIO 6 cannot be the SD bus's clock", "The SD bus's clock can be GPIO 14.")]
    [InlineData("esp32-cam", "6, 15, 2, 4, 12, 13", "GPIO 6 cannot be the SD bus's clock",
        "GPIO 6 is the module's SPI flash (its CLK). The SD bus's clock can be GPIO 14.")]
    [InlineData("esp32-devkitc", "14, 11, 2, 4, 12, 13", "GPIO 11 cannot be the SD bus's command line", "The SD bus's command line can be GPIO 15.")]
    [InlineData("esp32-devkitc", "14, 15, 4, 2, 12, 13", "GPIO 4 cannot be the SD bus's data line 0", "The SD bus's data line 0 can be GPIO 2.")]
    public void Each_line_has_its_one_pin(string target, string pins, string heading, string hint)
    {
        var lines = Check(Bus(pins), target).Groups.Select(group => group.Line).ToList();

        var line = lines.First(l => l.StartsWith(heading, StringComparison.Ordinal));
        Assert.StartsWith($"{heading} on the target '{target}': 1 place in the top-level statements (IL_", line);
        Assert.EndsWith(hint, line);
    }

    [Theory]
    [InlineData("esp32-cam", 14, "the SD bus's clock")]
    [InlineData("esp32-devkitc", 13, "the SD bus's data line 3")]
    public void I2S_on_a_pin_of_the_bus_is_refused_where_the_program_uses_the_bus(string target, int pin, string role)
    {
        var i2s = $"I2s.Open(0, {pin}, 25, 26, -1, 16_000, 16, I2sChannels.Stereo);";

        var line = Assert.Single(Check(Bus(Own, i2s), target).Groups,
            group => group.Line.Contains("I2s.Open", StringComparison.Ordinal)).Line;

        Assert.StartsWith($"GPIO {pin} (one of I2s.Open's pins) is {role} on the target '{target}', and this program uses the SD bus: 1 place", line);
        Assert.EndsWith("The SD bus has no other pins on this chip: give I2s.Open another one, or put the card on an SPI bus with SdCard.", line);

        // on pins of its own beside the bus, and on the bus's pin without the bus
        Assert.True(Check(Bus(Own, "I2s.Open(0, 25, 26, 33, -1, 16_000, 16, I2sChannels.Stereo);"), target).IsSupported);
        Assert.True(Check("using ChipSharp.Hardware;\n\n" + i2s, target).IsSupported);
    }

    [Theory]
    [InlineData("esp32-cam", new[] { 2, 4, 12, 15 })]
    [InlineData("esp32-devkitc", new[] { 2, 12, 15 })]
    public void The_boards_say_what_to_mind_of_the_buss_pins_for_the_bus_and_for_a_card(string target, int[] pins)
    {
        const string Card = """
            using ChipSharp.Components;

            var card = new SdCardSdio(clock: 14, command: 15, data0: 2, data1: 4, data2: 12, data3: 13);
            System.Console.WriteLine(card.Open());
            """;
        foreach (var source in new[] { Bus(Own), Card })
        {
            var analysis = Check(source, target);

            Assert.True(analysis.IsSupported, analysis.Summary);
            Assert.Equal(pins.Select(pin => $"GPIO {pin}").Order(), analysis.WarningGroups.Select(group => group.Api).Order());
            var texts = Targets.Load(target).Settings["sdBus"]!["pinWarnings"]!.AsObject();
            foreach (var pin in pins)
            {
                // the file's text of the bus's use, not the general one of the pin
                Assert.Contains(analysis.WarningGroups, group => group.Api == $"GPIO {pin}"
                    && group.Line.TrimEnd('.').EndsWith(texts[$"{pin}"]!.GetValue<string>(), StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData("esp32-cam")]
    [InlineData("esp32-devkitc")]
    public void A_program_that_uses_Wifi_has_no_SD_bus(string target)
    {
        var line = Assert.Single(Check(Bus(Own, "Wifi.Connect(\"home\", \"secret\", 10_000);"), target).Groups,
            group => group.Line.Contains("SdBus", StringComparison.Ordinal)).Line;

        Assert.StartsWith($"ChipSharp.Hardware.SdBus is not in a program that uses Wifi on '{target}' yet: such a program is built with " +
            "ESP-IDF, and ChipSharp's runtime there has no SD bus yet", line);
    }

    [Theory]
    [InlineData("""{ "sdBus": { "pinWarnings": { "2": 5 } } }""")]
    [InlineData("""{ "sdBus": { "pinWarnings": ["2"] } }""")]
    [InlineData("""{ "sdBus": { "pinWarnings": { "two": "a caveat" } } }""")]
    public void A_malformed_table_of_caveats_stops_the_check(string part)
    {
        var json = part.Insert(1, " \"inherits\": \"esp32-devkitc\",");
        var target = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"), ("sd-board", json))).Load("sd-board");

        var error = Assert.Throws<ChipSharpException>(() => WholeProgramPass.Check(InterruptCheckTests.Load(Bus(Own)), target));

        Assert.Contains("'sd-board'", error.Message);
        Assert.Contains("sdBus.pinWarnings", error.Message);
    }

    private static string Bus(string pins, string more = "") => $$"""
        using ChipSharp.Hardware;

        SdBus.Open({{pins}});
        SdBus.Clock(400_000);
        SdBus.Close();
        {{more}}
        """;

    private static AnalysisResult Check(string source, string target) => WholeProgramPass.Check(
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Test"), "Test.dll",
            [IlAssembly.Load(PicoBuild.ComponentsAssembly)]), Targets.Load(target));
}
