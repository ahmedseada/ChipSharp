using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Renode;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Ethernet;

/// <summary>
/// Native Ethernet B: the STM32H743 boards with an Ethernet port, the NUCLEO-H743ZI2 (its chip the STM32H743ZI) and the
/// WeAct MiniSTM32H743 with a LAN8720 module. What the board files say and what the runtime writes of them (the board's
/// header for a board that differs from the WeAct's: its HSE, its console, its package's ports; the Ethernet port's pins
/// and DMA memory), that the WeAct boards' builds have no board header (so their images are as before), and the Nucleo's
/// console on USART3 at 400 MHz from its 8 MHz bypass clock in Renode's STM32H743.
/// </summary>
public sealed partial class Stm32h743EthernetTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The Ethernet port's pins on each board, port * 16 + bit (UM2407 Table 13; the LAN8720 module's wiring).</summary>
    public static TheoryData<string, int[]> Boards() => new()
    {
        { "nucleo-h743zi2", [1, 2, 7, 33, 36, 37, 107, 109, 29] },
        { "weact-h743-lan8720", [1, 2, 7, 33, 36, 37, 27, 28, 29] },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void An_Ethernet_board_names_its_port_and_leaves_none_of_its_pins_to_a_program(string board, int[] port)
    {
        var target = Shipped.Load(board);

        Assert.True(target.HasCapability("ethernet"));
        Assert.True(target.HasCapability("net"));
        Assert.Equal("832K", target.Capabilities["heap"]);
        Assert.Equal(new MemoryRegion(0x30040000, 32 * 1024), target.Memory["sram3"]);
        foreach (var function in (string[])["pin", "pinEvent", "adc", "pwm"])
        {
            var pins = ((JsonArray)target.Settings["pinFunctions"]![function]!).Select(pin => (int)pin!).ToList();
            Assert.True(!pins.Intersect(port).Any(), $"{board}'s {function} has an Ethernet pin");
        }

        var header = Stm32h743Runtime.EthernetBoardHeader(target).Content;
        Assert.Contains($"#define STM32H743_ETH_TX_EN {port[6]}\n#define STM32H743_ETH_TXD0 {port[7]}\n#define STM32H743_ETH_TXD1 {port[8]}\n",
            header, StringComparison.Ordinal);
        Assert.Contains("#define STM32H743_ETH_PHY_ADDRESS -1\n#define STM32H743_ETH_RAM 0x30040000u\n", header, StringComparison.Ordinal);
        // chipsharp setup -t <board> installs lwIP's sources with the compiler
        Assert.Equal(["llvm", "lwip"], TargetTools.Read(target).Build);
    }

    [Fact]
    public void lwIPs_includes_name_the_flat_files_a_header_beside_its_includer_first()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "lwip/def.h", "lwip/opt.h", "lwip/priv/tcp_priv.h", "netif/ppp/ppp_opts.h" };

        // lwip/ip6_addr.h's own: "def.h" beside it is lwip/def.h; a path from src/include as it is; cc.h and the C library's
        Assert.Equal("#include \"lwip_lwip_def.h\"\n#include \"lwip_lwip_opt.h\"\n#include \"chipsharp_lwip_arch.h\"\n" +
            "#include \"chipsharp_lwip_libc.h\"\n#include <stddef.h>\n",
            LwipSources.Rewrite("#include \"def.h\"\n#include \"lwip/opt.h\"\n#include \"arch/cc.h\"\n#include <string.h>\n" +
                "#include <stddef.h>\n", known, "lwip"));
        Assert.Equal("#include \"lwip_lwip_def.h\"\n#include \"lwip_netif_ppp_ppp_opts.h\"\n",
            LwipSources.Rewrite("#include \"../def.h\"\n#include \"netif/ppp/ppp_opts.h\"\n", known, "lwip/priv"));
        Assert.Equal("lwip_lwip_priv_tcp_priv.h", LwipSources.FlatName("lwip/priv/tcp_priv.h"));
    }

    [Fact]
    public void The_Nucleos_header_says_its_8_MHz_clock_from_outside_its_console_on_USART3_and_its_ports_F_and_G()
    {
        var header = Stm32h743Runtime.BoardHeader(Shipped.Load("nucleo-h743zi2"));

        Assert.NotNull(header);
        Assert.Equal("stm32h743_board.h", header.FileName);
        // 8 MHz / 2 = 4 MHz into PLL1, * 200 = the 800 MHz VCO the crystal's 25 MHz / 5 * 160 gives on the WeAct
        Assert.EndsWith("#define STM32H743_PIN_LAST 111\n#define STM32H743_GPIO_FG 1\n#define STM32H743_BOARD_PLL_M 2u\n" +
            "#define STM32H743_BOARD_PLL_N 200u\n#define STM32H743_HSE_BYPASS 1\n#define STM32H743_UART0_USART3 1\n", header.Content);
        Assert.Equal([56], ((JsonArray)Shipped.Load("nucleo-h743zi2").Settings["pinFunctions"]!["uart0.tx"]!).Select(p => (int)p!));
    }

    [Theory]
    [InlineData("weact-h743")]
    [InlineData("weact-h743-usb")]
    [InlineData("weact-h743-lan8720")]
    [InlineData("stm32h743vi")]
    public void A_WeAct_board_has_no_board_header_so_its_build_is_as_before(string board)
    {
        Assert.Null(Stm32h743Runtime.BoardHeader(Shipped.Load(board)));
        Assert.DoesNotContain(new Stm32h743Runtime().Startup(Shipped.Load(board)).Files,
            file => file.FileName == Stm32h743Runtime.BoardHeaderFileName);
    }

    [Fact]
    public void A_board_header_refuses_what_the_runtime_cannot_do()
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("hse-9", """{ "inherits": "nucleo-h743zi2", "hse": { "hz": 9000000, "bypass": true } }"""),
            ("usart2", """{ "inherits": "nucleo-h743zi2", "uart0": { "usart": 2 } }"""));
        var loader = new TargetLoader(folder);

        Assert.Equal("Target 'hse-9': an HSE of 9000000 Hz cannot bring PLL1's VCO to 800 MHz from 4 to 8 MHz in.",
            Assert.Throws<ChipSharpException>(() => Stm32h743Runtime.BoardHeader(loader.Load("hse-9"))).Message);
        Assert.Equal("Target 'usart2': 'uart0.usart' is 2; serial port 0 is USART1 or USART3.",
            Assert.Throws<ChipSharpException>(() => Stm32h743Runtime.BoardHeader(loader.Load("usart2"))).Message);
    }

    /// <summary>
    /// The NUCLEO-H743ZI2 on Renode's STM32H743 as the WeAct's machine is (RenodeMachine.H743), but for the board's HSE (the
    /// ST-LINK's 8 MHz, which the RCC's model takes as a bypass clock the same) and its console, USART3 at 0x40004800 clocked
    /// by its kernel clock, rcc_pclk1's 100 MHz (USART234578SEL's reset value).
    /// </summary>
    internal static RenodeMachine Nucleo { get; } = RenodeMachine.H743 with
    {
        Target = "nucleo-h743zi2",
        Overlay = RenodeMachine.H743.Overlay.Replace("hseFrequency: 25000000", "hseFrequency: 8000000", StringComparison.Ordinal)
            + "\n\nusart3:\n    frequency: 100000000\n" + Phy,
        Uarts = [new(0, "usart3", 0x4000480C, 100_000_000)],
    };

    /// <summary>
    /// The board's PHY on the MAC's MDIO (Renode's EthernetPhysicalLayer at address 0, as its own test of this MAC
    /// attaches one): the LAN8742A's ID (PHYID1 0x0007, PHYID2 0xC130: SMSC's), its BMSR with the link up and the
    /// autonegotiation done (bits 2 and 5) and its abilities (100 and 10 Mbit/s, full and half duplex: bits 11-14), and both
    /// ends offering 100 Mbit/s full duplex (ANAR and ANLPAR 0x01E1): the driver sets the MAC to it.
    /// </summary>
    private const string Phy = """

        phy: Network.EthernetPhysicalLayer @ ethernet 0
            Id1: 0x0007
            Id2: 0xC130
            BasicStatus: 0x782D
            AutoNegotiationAdvertisement: 0x01E1
            AutoNegotiationLinkPartnerBasePageAbility: 0x01E1
        """;

    [RenodeFact]
    public async Task The_Nucleo_writes_its_console_on_USART3_and_keeps_time_at_400_MHz_from_its_bypass_clock()
    {
        var folder = Path.Combine(_scratch, "console");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Console.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("hello from the Nucleo");
            var start = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(250);
            var took = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Console.WriteLine(took >= 249 && took <= 252 ? "the delay took 250 ms" : "the delay took " + took + " ms");
            Pin.Output(16);
            Pin.Write(16, true);
            Console.WriteLine("LD1 on");
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Console"));
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nucleo-h743zi2",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        var run = await RenodeRun.RunAsync(new RenodeOptions(Nucleo, build.OutputPath, 2000), Path.Combine(folder, "renode"));
        output.WriteLine(run.ToString());

        Assert.Equal("hello from the Nucleo\r\nthe delay took 250 ms\r\nLD1 on\r\n", run.Text());
        Assert.Contains(run.Events, e => e.Kind == "baud" && e.Number == 0 && e.Value == "115207");
    }

    /// <summary>
    /// Two Nucleos on Renode's switch (<c>emulation CreateSwitch</c>, each MAC <c>connector Connect</c>ed to it), each with
    /// a fixed address (no DHCP server on the switch): the server's program listens and echoes, and answers a datagram;
    /// the client's connects, writes, reads the echo back, sends a datagram and reads the answer, then closes. Every frame
    /// goes through the boards' ETH, its DMA's descriptors and the PHY's link, lwIP's ARP, IP, TCP and UDP, and ChipSharp's
    /// Net over the port.
    /// </summary>
    [LwipRenodeFact]
    public async Task Two_Nucleos_on_a_switch_talk_TCP_and_UDP_over_their_Ethernet_ports()
    {
        var folder = Path.Combine(_scratch, "switch");
        var server = BuildFor("nucleo-h743zi2", Path.Combine(folder, "server"), "Server", """
            using System;
            using ChipSharp.Hardware;

            Span<byte> buffer = stackalloc byte[16];
            Console.WriteLine("server " + Ethernet.Connect(new IpAddress(10, 0, 0, 1), new IpAddress(255, 255, 255, 0),
                new IpAddress(10, 0, 0, 254), IpAddress.None, 5000) + " " + Ethernet.Address);
            var listener = Net.Listen(7000);
            var udp = Net.OpenUdp(7001);
            var client = Net.Accept(listener, 20_000);
            Console.WriteLine("accepted " + client + " from " + Net.Remote(client).Address);
            var got = Net.Read(client, buffer, 5000);
            Net.Write(client, buffer[..got], 5000);
            var datagram = Net.Receive(udp, buffer, out var from, 10_000);
            Net.Send(udp, from, buffer[..datagram]);
            Console.WriteLine("echoed " + got + " and " + datagram);
            while (Net.IsConnected(client) && Net.Read(client, buffer, 5000) > 0) { }
            Console.WriteLine("client closed " + Net.Error);
            """);
        var client = BuildFor("nucleo-h743zi2", Path.Combine(folder, "client"), "Client", """
            using System;
            using ChipSharp.Hardware;

            Span<byte> buffer = stackalloc byte[16];
            Console.WriteLine("client " + Ethernet.Connect(new IpAddress(10, 0, 0, 2), new IpAddress(255, 255, 255, 0),
                new IpAddress(10, 0, 0, 254), IpAddress.None, 5000) + " " + Ethernet.Address);
            Timing.DelayMilliseconds(200);
            var socket = Net.Connect(new IpAddress(10, 0, 0, 1), 7000, 10_000);
            Console.WriteLine("connect " + socket + " " + Net.Error + " " + Net.Write(socket, "hello"u8, 5000));
            var read = Net.Read(socket, buffer, 5000);
            Console.WriteLine("read " + read + " " + (char)buffer[0] + (char)buffer[4]);
            var udp = Net.OpenUdp(0);
            Net.Send(udp, new IpEndPoint(new IpAddress(10, 0, 0, 1), 7001), "ping"u8);
            var answer = Net.Receive(udp, buffer, out var from, 5000);
            Console.WriteLine("udp " + answer + " from " + from);
            Net.Close(socket);
            Console.WriteLine("closed");
            """);

        var terminal = FreePort();
        using var clientConsole = new System.Net.Sockets.TcpClient();
        var options = new RenodeOptions(Nucleo, server, 8000)
        {
            Commands =
            [
                "emulation CreateSwitch \"switch\"",
                "connector Connect sysbus.ethernet switch",
                "mach create \"client\"",
                $"machine LoadPlatformDescription @{Path.Combine(folder, "renode", "nucleo-h743zi2.repl").Replace('\\', '/')}",
                $"sysbus LoadELF @{client.Replace('\\', '/')}",
                "cpu VectorTableOffset 0x08000000",
                "connector Connect sysbus.ethernet switch",
                $"emulation CreateServerSocketTerminal {terminal} \"clientterm\" false",
                "connector Connect sysbus.usart3 clientterm",
                "mach set \"nucleo-h743zi2\"",
            ],
        };
        var reading = Task.Run(async () =>
        {
            for (var i = 0; i < 100 && !clientConsole.Connected; i++)
            {
                try
                {
                    await clientConsole.ConnectAsync(System.Net.IPAddress.Loopback, terminal);
                }
                catch (System.Net.Sockets.SocketException)
                {
                    await Task.Delay(200);
                }
            }

            using var bytes = new MemoryStream();
            await clientConsole.GetStream().CopyToAsync(bytes);
            return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
        });

        var run = await RenodeRun.RunAsync(options, Path.Combine(folder, "renode"));
        var clientText = await reading.WaitAsync(TimeSpan.FromSeconds(30));
        output.WriteLine(run.Text());
        output.WriteLine(clientText);

        Assert.Equal("server True 10.0.0.1\r\naccepted 2 from 10.0.0.2\r\nechoed 5 and 4\r\nclient closed Closed\r\n", run.Text());
        Assert.Equal("client True 10.0.0.2\r\nconnect 0 None 5\r\nread 5 ho\r\nudp 4 from 10.0.0.1:7001\r\nclosed\r\n", clientText);
    }

    /// <summary>The STM32H743 Ethernet boards' examples: a web page with DHCP and with a fixed address, on each board.</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        "nucleo-h743zi2-fixed-address", "nucleo-h743zi2-web-get", "weact-h743-lan8720-fixed-address", "weact-h743-lan8720-web-get",
    ];

    public static TheoryData<string> ExampleNames => [.. Examples];

    private static string BoardOf(string example) =>
        example.StartsWith("nucleo-h743zi2-", StringComparison.Ordinal) ? "nucleo-h743zi2" : "weact-h743-lan8720";

    [Fact]
    public void Each_examples_README_is_the_checklist_with_lwIPs_notice_and_its_program_names_no_pin_of_the_port()
    {
        // every example of the two boards but the Nucleo's blink, which uses no Ethernet (H743ExampleTests, H743RenodeTests)
        Assert.Equal(Examples, ((string[])["nucleo-h743zi2-*", "weact-h743-lan8720-*"])
            .SelectMany(pattern => Directory.GetDirectories(Repository.Examples, pattern)).Select(Path.GetFileName)
            .Where(name => name != "nucleo-h743zi2-blink").Order(StringComparer.Ordinal));
        foreach (var example in Examples)
        {
            var folder = Path.Combine(Repository.Examples, example);
            var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
            var words = Whitespace().Replace(readme, " ");
            var board = BoardOf(example);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            foreach (var text in new[]
            {
                $"chipsharp setup -t {board}", $@"chipsharp build bin\Release\net10.0\{project}.dll -t {board}",
                $@"chipsharp flash bin\Release\net10.0\{project}.dll -t {board}", "not yet tried on a real board",
                "## The checklist", "## When it does not work", "The cable is out", "The cable is back: address",
                "THIRD-PARTY-NOTICES.txt, entry 28", "calls `Ethernet.IsConnected` every 250 ms",
            })
            {
                Assert.Contains(text, words, StringComparison.Ordinal);
            }

            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.Contains($"-t {board}", program, StringComparison.Ordinal);
            var code = string.Join('\n', program.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotContain("0x", code, StringComparison.Ordinal);
            Assert.Contains("Ethernet.IsConnected", code, StringComparison.Ordinal);
            Assert.Equal(example.EndsWith("-fixed-address", StringComparison.Ordinal),
                code.Contains("Ethernet.Connect(address, subnetMask, gateway, nameServer)", StringComparison.Ordinal));
        }

        // the wiring guide's 50 MHz caution, on the board that has wires
        var lan = Whitespace().Replace(File.ReadAllText(Path.Combine(Repository.Examples, "weact-h743-lan8720-web-get", "README.md")), " ");
        Assert.Contains("**Keep the wires short: 10 cm at most.**", lan, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Name.dll -t board</c>, as each README says: the ELF,
    /// and the README's flash and DTCM those of this build within 5%.
    /// </summary>
    [LwipTheory]
    [MemberData(nameof(ExampleNames))]
    public async Task Each_example_builds_through_the_CLI_with_lwIP_as_its_README_says(string example)
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), _scratch);
        var board = BoardOf(example);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(_scratch, board));

        Assert.True(exitCode == 0, error);
        var size = Assert.Single(printed.Split(Environment.NewLine), line => line.StartsWith("flash ", StringComparison.Ordinal));
        output.WriteLine(size);
        var built = BuildSize().Match(size);
        var quoted = ReadmeSize().Match(Whitespace().Replace(File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md")), " "));
        Assert.True(built.Success && quoted.Success, size);
        foreach (var part in (string[])["flash", "dtcm"])
        {
            var said = double.Parse(quoted.Groups[part].Value, CultureInfo.InvariantCulture);
            var made = double.Parse(built.Groups[part].Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(said - made) <= made * 0.05, $"the README says {said} KB of {part}, the build {made} KB:\n{size}");
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^flash (?<flash>\d+(\.\d)?) KB of 2048 KB \([^)]*\), dtcm (?<dtcm>\d+(\.\d)?) KB of 128 KB")]
    private static partial Regex BuildSize();

    [GeneratedRegex(@"\*\*(?<flash>\d+(\.\d)?) KB\*\* of the 2 MB of flash, \*\*(?<dtcm>\d+(\.\d)?) KB\*\* of the DTCM's 128 KB")]
    private static partial Regex ReadmeSize();

    /// <summary>Compiles <paramref name="source"/> and builds it for <paramref name="board"/>: the ELF's path.</summary>
    private static string BuildFor(string board, string folder, string name, string source)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}

/// <summary>Why a test that builds a program of Ethernet or Net for an STM32H743 board cannot run here: lwIP or clang missing.</summary>
internal static class LwipBuild
{
    public static string? Missing => Lwip.Folder is null
        ? $"lwIP 2.1.3 was not found: set {Lwip.Variable} to its folder, or install it with chipsharp setup -t nucleo-h743zi2."
        : PicoTools.MissingLlvm.Value;
}

/// <summary>A test that builds such a program, once per case; skipped, saying why, where lwIP or clang is missing.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class LwipTheoryAttribute : TheoryAttribute
{
    public LwipTheoryAttribute()
    {
        if (LwipBuild.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A test that builds such programs and runs them in Renode; skipped, saying why, where lwIP, clang or Renode is missing.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class LwipRenodeFactAttribute : FactAttribute
{
    public LwipRenodeFactAttribute()
    {
        if ((LwipBuild.Missing ?? RenodeTools.Missing) is { } reason)
        {
            Skip = reason;
        }
    }
}
