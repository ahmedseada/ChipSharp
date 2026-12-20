using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Wifi</c> in the whole-program pass: a target whose file says <c>"wifi": true</c> (the PC's)
/// lets a program call it, and so does an ESP32-S3 board, whose chip file's <c>"espIdf"</c> block builds such a program
/// with ESP-IDF (tests/ChipSharp.Tests/EspIdf/EspIdfCheckTests.cs); <c>chipsharp check</c> refuses it on every other
/// chip, and for a chip with a radio (the ESP32's, the ESP32-C5's, the Pico W's) says that ChipSharp does not drive it
/// yet, what is planned, and the ESP-AT modem meanwhile. Connect and Disconnect wait, so an interrupt handler calls
/// neither. <c>IpAddress</c> alone is a value like any other, on any target, with no heap (a modem's address).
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
        Assert.EndsWith("Build the program for a target that has it: the PC (-t host), whose Wifi is the PC's own " +
            "connection, or an ESP32-S3 or ESP32 board (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses " +
            "Wifi is built with ESP-IDF. On this board, an ESP-AT modem on a serial port has Wifi's four members: ChipSharp.Components.EspAt (or " +
            "EspAtCore, an IWifi).", line);
    }

    [Theory]
    [InlineData("esp32c5-devkitc", "the chip's own Wi-Fi 6 radio, 2.4 and 5 GHz")]
    [InlineData("pico-w", "the board's CYW43439, 802.11n at 2.4 GHz")]
    public void A_chip_with_a_radio_refuses_Wifi_saying_ChipSharp_does_not_drive_it_yet(string target, string radio)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("wifi"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Connects), description);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Wifi", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has a radio ({radio}), which " +
            "ChipSharp does not drive yet: 4 places in Program.Main", line);
        Assert.EndsWith("Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's " +
            "radios next; the Pico W's CYW43439 after them. The ESP32-S3 and the ESP32 have Wifi now: build for one of " +
            "their boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses Wifi is built with ESP-IDF. " +
            "On this board, an ESP-AT modem on a serial port has Wifi's four members: ChipSharp.Components.EspAt (or " +
            "EspAtCore, an IWifi).", line);
        Assert.Contains($"the target '{target}'", analysis.Details);
    }

    [Fact]
    public void An_interrupt_handler_cannot_wait_for_the_network_but_may_read_its_state()
    {
        // Connect and Disconnect wait (HardwareContract's "Wi-Fi": not reentrant), IsConnected and Address do not
        const string source = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;
                static volatile uint address;

                static void Main()
                {
                    Timing.EveryMilliseconds(100);
                    on = Wifi.Connect("MyNetwork", "password");
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    on = Wifi.Connect("MyNetwork", "password", 1_000);
                    Wifi.Disconnect();

                    // these do not wait
                    on = Wifi.IsConnected;
                    address = Wifi.Address.Value;
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("an interrupt handler cannot wait for the Wi-Fi network (Wifi.Connect, Wifi.Disconnect): 2 places " +
            "in Program.Tick", line);
        Assert.EndsWith("Wifi.IsConnected and Wifi.Address do not wait, and a handler may read them.", line);
        Assert.Equal(2, analysis.Problems.Count);
        var reading = source.Replace("on = Wifi.Connect(\"MyNetwork\", \"password\", 1_000);", "", StringComparison.Ordinal)
            .Replace("Wifi.Disconnect();", "", StringComparison.Ordinal);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(reading)).IsSupported);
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
