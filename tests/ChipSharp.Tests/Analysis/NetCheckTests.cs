using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// Net in the whole-program pass and the build (networking N1, Net on the PC): host, host-c and host-vm ("net": true)
/// let a program use every member; each other target refuses it with its own words: no network (the Uno), a radio
/// ChipSharp does not drive yet (the ESP32-C3, the Pico W), Wifi but no Net yet (the ESP32-S3 and ESP32 boards), the PC's
/// Linux build; a handler cannot use it; and only a program that uses Net gets the Winsock port's files and imports
/// ws2_32.
/// </summary>
public sealed class NetCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Support.Scratch.Delete(_scratch);
    }

    /// <summary>A program that uses Net's members: names, TCP both ways, UDP, the error and the socket count.</summary>
    private const string Every = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> buffer = stackalloc byte[64];
                var address = Net.Resolve("localhost", 1000);
                var socket = Net.Connect(address, 7, 1000);
                Net.Write(socket, buffer[..4], 1000);
                var read = Net.Read(socket, buffer, 100);
                Console.WriteLine(read + Net.Available(socket));
                Console.WriteLine(Net.IsConnected(socket));
                Net.Close(socket);
                var listener = Net.Listen(8080);
                var client = Net.Accept(listener, 0);
                Net.Close(client);
                var udp = Net.OpenUdp(0);
                Net.Send(udp, new IpEndPoint(IpAddress.Loopback, 9), buffer[..1]);
                Console.WriteLine(Net.Receive(udp, buffer, out var from, 0));
                Console.WriteLine(from.Port);
                Console.WriteLine((int)Net.Error + Net.MaxSockets);
            }
        }
        """;

    private static AnalysisResult Check(string source, TargetDescription target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), target);

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Theory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public void The_PC_targets_let_a_program_use_every_member(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("net"));

        var analysis = Check(Every, description);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("pico")]
    [InlineData("weact-h743")]
    public void A_target_without_a_network_says_where_Net_runs(string target)
    {
        var line = Line(Check(Every, Targets.Load(target)), "Net needs a network");

        Assert.StartsWith($"ChipSharp.Hardware.Net needs a network, and the target '{target}' has none: ", line);
        Assert.EndsWith("Build the program for a target that has one: the PC (-t host), whose Net is the PC's own sockets, or an " +
            "ESP32 board (-t esp32s3-devkitc, -t esp32-devkitc, -t esp32c3-supermini, -t esp32c6-supermini, -t esp32c5-devkitc), " +
            "where a program that uses Net is built with ESP-IDF. An ESP-AT modem on a serial port, with AT firmware 1.7 or later, has Net's members: " +
            "ChipSharp.Components.EspAtNet (an INetwork) (docs/hardware/net.md).", line);
    }

    [Theory]
    [InlineData("pico-w")]
    public void A_target_with_a_radio_ChipSharp_does_not_drive_yet_says_so(string target)
    {
        var line = Line(Check(Every, Targets.Load(target)), "Net needs a network");

        Assert.StartsWith($"ChipSharp.Hardware.Net needs a network, and the target '{target}' has a radio (", line);
        Assert.Contains("), which ChipSharp does not drive yet: ", line);
        // the ESP32-C3's, C6's and C5's radios run Net since Wi-Fi wave 2's D2: the Pico W's is the one planned
        Assert.Contains("Planned: the Pico W's CYW43439, after the ESP32 chips.", line);
    }

    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c5-mini")]
    public void The_ESP32_S3_and_ESP32_boards_let_a_program_use_every_member_built_with_ESP_IDF(string target)
    {
        // since N2: Net through ESP-IDF's lwIP, in the ESP-IDF build a program that uses it is built with; on the ESP32-C3,
        // C6 and C5 since Wi-Fi wave 2's D2
        var analysis = Check(Every, Targets.Load(target));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.DoesNotContain(analysis.Groups, group => group.Line.Contains("ChipSharp.Hardware.Net", StringComparison.Ordinal));
    }

    [Fact]
    public void The_PCs_Linux_build_refuses_it_until_its_own_sockets_come()
    {
        // host.json's "linux" part, as a target of its own here: the linux-x64 runtime, no "net"
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("host-linux", """{ "inherits": "host", "runtime": "linux-x64", "capabilities": { "net": false } }""")));

        var line = Line(Check(Every, targets.Load("host-linux")), "Net runs on the PC");

        Assert.StartsWith("ChipSharp.Hardware.Net runs on the PC under Windows so far, and this build of the target 'host-linux' " +
            "is a Linux program: ", line);
        Assert.EndsWith("Build the program on Windows, where -t host's Net is Windows' own sockets; Net in a Linux build, over the " +
            "kernel's own sockets, comes later (docs/hardware/net.md).", line);
    }

    [Fact]
    public void A_handler_cannot_use_the_network()
    {
        const string InHandler = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int sockets;

                static void Main() { }

                [Interrupt(Event.Timer)]
                static void Tick() => sockets = Net.Available(0);
            }
            """;

        var analysis = Check(InHandler, Targets.Load("pico"));

        Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
            "an interrupt handler cannot use the network (ChipSharp.Hardware.Net)", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_a_program_that_uses_Net_gets_the_Winsock_port()
    {
        var host = Targets.Load("host");
        var files = new WindowsX64Runtime().Startup(host).Files.Select(file => file.FileName).ToList();

        // the PC's runtime has the shared core and the Winsock port always; only a program that calls Net calls into
        // them, so the linker keeps them, and ws2_32, for it alone
        Assert.Contains("chipsharp_net.c", files);
        Assert.Contains("chipsharp_net_windows.c", files);
        var net = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Every), host));
        Assert.Contains(net.Functions, function => function.Name == "ChipSharp.Runtime.NetConnect");
        var plain = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("System.Console.WriteLine(1);"), host));
        Assert.DoesNotContain(plain.Functions, function => function.Name.StartsWith("ChipSharp.Runtime.Net", StringComparison.Ordinal));
    }
}
