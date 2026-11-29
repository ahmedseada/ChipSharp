using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Wifi</c> in the whole-program pass: only a target whose file says <c>"wifi": true</c> (the
/// PC's) lets a program call it; <c>chipsharp check</c> refuses it on every chip, and for a chip with a radio (the
/// ESP32's, the ESP32-S3's, the ESP32-C5's, the Pico W's) says that its radio is not supported yet. <c>IpAddress</c>
/// alone is a value like any other, on any target, with no heap (a modem's address, later).
/// </summary>
public sealed class WifiCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of Wifi's members once: four places.</summary>
    private const string Connects = """
        using ChipSharp.Hardware;

        class Program
        {
            static volatile bool connected;
            static volatile uint address;

            static void Main()
            {
                connected = Wifi.Connect("MyNetwork", "password");
                address = Wifi.Address.Value;
                connected = Wifi.IsConnected;
                Wifi.Disconnect();
            }
        }
        """;

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("nano")]
    [InlineData("pfs154-bare")]
    [InlineData("stm8s103-board")]
    [InlineData("ch32v003-evt")]
    public void A_chip_without_a_radio_refuses_Wifi_at_each_place_that_calls_it(string target)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("wifi"));
        Assert.Null(description.Settings["wifi"]);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Connects), description);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Wifi", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has none: 4 places in Program.Main",
            line);
        Assert.EndsWith("Build the program for a target that has it: its target file says \"wifi\": true among its " +
            "capabilities, as the PC's does (-t host).", line);
    }

    [Theory]
    [InlineData("esp32-devkitc", "the chip's own 2.4 GHz radio, 802.11 b/g/n")]
    [InlineData("esp32s3-devkitc", "the chip's own 2.4 GHz radio, 802.11 b/g/n")]
    [InlineData("esp32c5-devkitc", "the chip's own Wi-Fi 6 radio, 2.4 and 5 GHz")]
    [InlineData("pico-w", "the board's CYW43439, 802.11n at 2.4 GHz")]
    public void A_chip_with_a_radio_refuses_Wifi_saying_its_radio_is_not_supported_yet(string target, string radio)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("wifi"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Connects), description);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Wifi", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has a radio ({radio}), but its " +
            "radio is not supported yet: 4 places in Program.Main", line);
        Assert.EndsWith("ChipSharp joins no Wi-Fi network from a chip yet: for now Wifi runs on the PC (-t host), as the " +
            "PC's own network connection.", line);
        Assert.Contains($"the target '{target}'", analysis.Details);
    }

    [Theory]
    [InlineData("host")]
    [InlineData("host-c")]
    public void The_PC_lets_a_program_use_Wifi_and_so_does_a_check_without_a_target(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("wifi"));

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Connects), description).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Connects)).IsSupported);
    }

    [Fact]
    public void Every_chip_says_it_has_no_Wifi_and_the_PC_that_it_has()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "chip"), "*.json"))
        {
            var chip = Targets.Load(Path.GetFileNameWithoutExtension(file));
            Assert.Equal("false", chip.Capabilities["wifi"]);
        }

        Assert.Equal("true", Targets.Load("host").Capabilities["wifi"]);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("pico")]
    [InlineData("esp32-devkitc")]
    public void An_IpAddress_alone_is_a_value_any_target_prints_with_no_heap(string target)
    {
        // a chip without Wi-Fi may keep an address too (a modem's), and print it with no heap
        const string source = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static string kept = "";

                static void Main()
                {
                    var address = new IpAddress(192, 168, 1, 42);
                    Console.WriteLine(address);
                    Console.WriteLine($"[{address,-16}] {address == IpAddress.None} {address.Value}");
                    Span<char> text = stackalloc char[15];
                    Console.WriteLine(address.TryFormat(text, out var length) ? length : -1);
                    Console.WriteLine(kept);
                }
            }
            """;
        var description = Targets.Load(target);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), description.WithoutHeap());

        Assert.True(analysis.IsSupported, analysis.Summary);

        // ToString makes a string, which needs a heap (C# calls it through constrained., as object's ToString)
        var keeping = source.Replace("Console.WriteLine(kept);", "kept = address.ToString();", StringComparison.Ordinal);
        var withoutHeap = WholeProgramPass.Check(InterruptCheckTests.Load(keeping), description.WithoutHeap());
        Assert.False(withoutHeap.IsSupported);
        Assert.All(withoutHeap.Groups, group => Assert.Contains("needs a heap", group.Line, StringComparison.Ordinal));
        Assert.Equal(description.HasHeap, WholeProgramPass.Check(InterruptCheckTests.Load(keeping), description).IsSupported);
    }
}
