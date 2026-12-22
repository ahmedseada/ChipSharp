using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Native Ethernet A: ChipSharp.Hardware.Ethernet on the ESP32 boards with an Ethernet port (the WT32-ETH01, the Olimex
/// ESP32-POE), through ESP-IDF's esp_eth: the ESP32's EMAC and the board's LAN8720A by ESP-IDF's generic IEEE 802.3 PHY
/// driver, on the pins of the board file's <c>"espIdf.ethernet"</c>. What <c>chipsharp check</c> says on those boards and
/// elsewhere, the board files' facts, the runtime's files and sdkconfig lines, the contract's entries, both boards'
/// builds, and the contract run in QEMU's esp32 machine on a test board of the WT32-ETH01 whose network is QEMU's
/// OpenCores MAC (the EMAC itself is not in QEMU): DHCP, Net over it to the PC, Disconnect, a fixed address, DHCP again.
/// The examples are EspIdfEthernetExampleTests'.
/// </summary>
public sealed partial class EspIdfEthernetTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that uses each of Ethernet's members, with Wifi and Ble too, or alone.</summary>
    private static string Uses(bool radio) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile bool on;
            static volatile uint got;

            static void Main()
            {
                on = Ethernet.Connect();
                on = Ethernet.Connect(5000);
                on = Ethernet.Connect(new IpAddress(192, 168, 1, 50), new IpAddress(255, 255, 255, 0), new IpAddress(192, 168, 1, 1));
                on = Ethernet.Connect(new IpAddress(192, 168, 1, 50), new IpAddress(255, 255, 255, 0), new IpAddress(192, 168, 1, 1),
                    new IpAddress(192, 168, 1, 1), 3000);
                on = Ethernet.IsConnected;
                got = Ethernet.Address.Value;
                Ethernet.Disconnect();
                {{(radio ? "on = Wifi.Connect(\"your-network-name\", \"your-password\", 10_000); BleSerial.Open(\"ChipSharp\");" : "")}}
                got = (uint)Net.Connect(new IpAddress(192, 168, 1, 1), 80, 1000);
            }
        }
        """;

    [Theory]
    [InlineData("wt32-eth01")]
    [InlineData("olimex-esp32-poe")]
    public void An_Ethernet_board_lets_a_program_use_every_member_of_Ethernet_built_with_ESP_IDF(string board)
    {
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("ethernet"));                 // the freestanding build has no Ethernet

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses(radio: false)), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        var copy = EspIdfBuild.On(target, [EspIdfBuild.Net, EspIdfBuild.Ethernet]);
        Assert.True(copy.HasCapability("ethernet"));
        Assert.False(copy.HasCapability("wifi"));
        Assert.Equal("espidf-xtensa", copy.Runtime);
        Assert.False(EspIdfBuild.On(target, [EspIdfBuild.Wifi]).HasCapability("ethernet"));
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("pico-w")]
    [InlineData("uno")]
    [InlineData("host")]
    public void Every_other_target_refuses_Ethernet_at_each_place_naming_the_Ethernet_boards_and_the_W5500(string board)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses(radio: false)), Shipped.Load(board));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Ethernet", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.Ethernet needs the board's own Ethernet port, and the target '{board}' has " +
            "none: 7 places in Program.Main", line);
        Assert.EndsWith("Build the program for a board with one (-t wt32-eth01, -t olimex-esp32-poe, -t nucleo-h743zi2, " +
            "-t weact-h743-lan8720): the ESP32's through ESP-IDF, the STM32H743's through lwIP. On this board, a W5500 module " +
            "on an SPI bus has Net's members, with DHCP or a fixed address: ChipSharp.Components.W5500 " +
            "(docs/components/ethernet.md).", line);
    }

    [Fact]
    public void Where_the_ESP32_makes_the_clock_Wi_Fi_and_Bluetooth_LE_beside_Ethernet_are_refused_after_the_errata()
    {
        // the WT32-ETH01's PHY has its own oscillator: everything together passes
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses(radio: true)), Shipped.Load("wt32-eth01")).IsSupported);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses(radio: true)), Shipped.Load("olimex-esp32-poe"));

        Assert.False(analysis.IsSupported);
        var group = Assert.Single(analysis.Groups);
        Assert.Equal(2, group.Problems.Count);                            // Wifi.Connect and BleSerial.Open, not Ethernet's
        Assert.StartsWith("Wi-Fi and Bluetooth LE cannot run beside Ethernet on the target 'olimex-esp32-poe', whose ESP32 " +
            "makes the Ethernet's clock (GPIO 17): 2 places in Program.Main", group.Line);
        Assert.EndsWith("Espressif's errata: with the ESP32's own clock out to the PHY, Ethernet is unstable beside Wi-Fi or " +
            "Bluetooth (ESP-IDF v6.1.1, esp_eth_mac_esp.h, EMAC_CLK_OUT). Use Ethernet alone on this board, or a board whose " +
            "PHY has its own oscillator (-t wt32-eth01).", group.Line);

        // a program of Wi-Fi alone (no Ethernet) is the board's to run as on any ESP32
        var wifi = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main() => on = Wifi.Connect("your-network-name", "your-password");
            }
            """;
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(wifi), Shipped.Load("olimex-esp32-poe")).IsSupported);
    }

    [Fact]
    public void An_interrupt_handler_may_read_the_state_and_not_wait_for_the_port()
    {
        var source = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;
                static volatile uint address;

                static void Main()
                {
                    Timing.EveryMilliseconds(100);
                    on = Ethernet.Connect();
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    on = Ethernet.Connect(1_000);
                    Ethernet.Disconnect();

                    // these do not wait
                    on = Ethernet.IsConnected;
                    address = Ethernet.Address.Value;
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), Shipped.Load("wt32-eth01"));

        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("an interrupt handler cannot wait for the Ethernet port (Ethernet.Connect, Ethernet.Disconnect): " +
            "2 places in Program.Tick", line);
        Assert.EndsWith("Ethernet.IsConnected and Ethernet.Address do not wait, and a handler may read them.", line);
    }

    [Fact]
    public void The_boards_name_their_PHY_and_pins_and_leave_none_of_them_to_a_program()
    {
        var wt32 = EspIdfBuild.EthernetOf(Shipped.Load("wt32-eth01"));
        var poe = EspIdfBuild.EthernetOf(Shipped.Load("olimex-esp32-poe"));

        // the vendors' facts (the board files cite each): the oscillator into GPIO 0 enabled by GPIO 16, address 1; the
        // ESP32's clock out on GPIO 17 and the PHY's reset on GPIO 12 held 300 ms, then 50 ms, address 0
        Assert.Equal(new EspIdfEthernet("LAN8720A", 1, 23, 18, ClockOut: false, ClockPin: 0, ResetPin: 16, 0, 0), wt32);
        Assert.Equal(new EspIdfEthernet("LAN8720A", 0, 23, 18, ClockOut: true, ClockPin: 17, ResetPin: 12, 300, 50), poe);
        Assert.Null(EspIdfBuild.EthernetOf(Shipped.Load("esp32-devkitc")));
        Assert.Equal([19, 21, 22, 25, 26, 27, 23, 18, 0, 16], wt32!.Pins);
        foreach (var (board, ethernet) in new[] { ("wt32-eth01", wt32), ("olimex-esp32-poe", poe!) })
        {
            var target = Shipped.Load(board);
            foreach (var function in (string[])["pin", "pinEvent", "uart1.tx", "uart1.rx", "adc", "dac", "pwm", "bitstream",
                         "pulseCounter"])
            {
                var pins = PinsOf(target, function);
                Assert.True(!pins.Intersect(ethernet.Pins).Any(), $"{board}'s {function} has an Ethernet pin");
            }
        }

        // the WT32-ETH01's GPIO 13 is the PHY's RX_ER and address strap, on no header: not a program's either
        Assert.DoesNotContain(13, PinsOf(Shipped.Load("wt32-eth01"), "pin"));
    }

    /// <summary>The pins the target's "pinFunctions" gives <paramref name="function"/>.</summary>
    private static IReadOnlyList<int> PinsOf(TargetDescription target, string function) =>
        [.. ((System.Text.Json.Nodes.JsonArray)target.Settings["pinFunctions"]![function]!).Select(pin => (int)pin!)];

    public static TheoryData<string, string> WrongBlocks() => new()
    {
        { """{ "mdc": 23, "mdio": 18 }""", "must name the board's PHY chip (\"phy\") and its pins" },
        { """{ "phy": "LAN8720A", "phyAddress": 32, "mdc": 23, "mdio": 18, "clock": { "mode": "in", "pin": 0 } }""",
            "'espIdf.ethernet.phyAddress' must be a whole number from 0 to 31" },
        { """{ "phy": "LAN8720A", "phyAddress": 0, "mdc": 35, "mdio": 18, "clock": { "mode": "in", "pin": 0 } }""",
            "'espIdf.ethernet.mdc' must be a whole number from 0 to 33" },
        { """{ "phy": "LAN8720A", "phyAddress": 0, "mdc": 23, "mdio": 18, "clock": { "mode": "in", "pin": 16 } }""",
            "'espIdf.ethernet.clock' must be { \"mode\": \"in\", \"pin\": 0 }" },
        { """{ "phy": "LAN8720A", "phyAddress": 0, "mdc": 23, "mdio": 18, "clock": { "mode": "out", "pin": 4 } }""",
            "or { \"mode\": \"out\", \"pin\": 0, 16 or 17 } (the ESP32's clock out)" },
        { """{ "phy": "LAN8720A", "phyAddress": 0, "mdc": 23, "mdio": 18, "clock": { "mode": "in", "pin": 0 }, "enable": 16, "reset": { "pin": 12, "lowMs": 1, "afterMs": 0 } }""",
            "has an \"enable\" pin or a \"reset\" pin, not both" },
        { """{ "phy": "LAN8720A", "phyAddress": 0, "mdc": 23, "mdio": 21, "clock": { "mode": "in", "pin": 0 } }""",
            "gives one pin two jobs: the EMAC takes GPIO 19, 21, 22, 25, 26, 27 for its data lines" },
    };

    [Theory]
    [MemberData(nameof(WrongBlocks))]
    public void A_board_whose_Ethernet_block_is_wrong_is_refused_saying_how(string block, string says)
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("wrong-eth", $$"""{ "inherits": "esp32-devkitc", "espIdf": { "ethernet": {{block}} } }"""));

        var error = Assert.Throws<ChipSharpException>(() => EspIdfBuild.EthernetOf(new TargetLoader(folder).Load("wrong-eth")));

        Assert.StartsWith("Target 'wrong-eth': 'espIdf.ethernet", error.Message);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_runtime_adds_the_port_after_the_boards_pins_and_no_Wi_Fi_station_to_a_program_of_Net_and_Ethernet()
    {
        var runtime = new EspIdfXtensaRuntime();
        var wt32 = Shipped.Load("wt32-eth01");
        IReadOnlyList<EspIdfFeature> features = [EspIdfBuild.Net, EspIdfBuild.Ethernet];
        var copy = EspIdfBuild.On(wt32, features);

        var glue = runtime.Glue(copy, features).Files;
        var names = glue.Select(file => file.FileName).ToList();
        Assert.Contains(EspIdfXtensaRuntime.EthernetFileName, names);
        Assert.Contains(EspIdfXtensaRuntime.NetFileName, names);
        Assert.DoesNotContain(EspIdfXtensaRuntime.WifiFileName, names);   // Net's network is the port's: no station
        var file = glue.Single(file => file.FileName == EspIdfXtensaRuntime.EthernetFileName).Content.ReplaceLineEndings("\n");
        Assert.StartsWith("#define CHIPSHARP_ETH_PHY_ADDRESS 1\n#define CHIPSHARP_ETH_MDC 23\n#define CHIPSHARP_ETH_MDIO 18\n" +
            "#define CHIPSHARP_ETH_CLOCK_OUT 0\n#define CHIPSHARP_ETH_CLOCK_PIN 0\n#define CHIPSHARP_ETH_RESET_PIN 16\n" +
            "#define CHIPSHARP_ETH_RESET_LOW_MS 0\n#define CHIPSHARP_ETH_AFTER_RESET_MS 0\n#line 1\n// The hardware contract's " +
            "Ethernet section on ESP-IDF", file);
        var poe = EspIdfXtensaRuntime.EthernetSource(EspIdfBuild.On(Shipped.Load("olimex-esp32-poe"), features)).Content;
        Assert.Contains("#define CHIPSHARP_ETH_CLOCK_OUT 1\n#define CHIPSHARP_ETH_CLOCK_PIN 17\n#define CHIPSHARP_ETH_RESET_PIN 12\n" +
            "#define CHIPSHARP_ETH_RESET_LOW_MS 300\n#define CHIPSHARP_ETH_AFTER_RESET_MS 50\n", poe.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);

        // with Wifi too, the station is there beside the port; without Ethernet, nothing of it
        IReadOnlyList<EspIdfFeature> both = [EspIdfBuild.Wifi, EspIdfBuild.Net, EspIdfBuild.Ethernet];
        Assert.Contains(EspIdfXtensaRuntime.WifiFileName, runtime.Glue(EspIdfBuild.On(wt32, both), both).Files.Select(f => f.FileName));
        IReadOnlyList<EspIdfFeature> wifi = [EspIdfBuild.Wifi, EspIdfBuild.Net];
        Assert.DoesNotContain(EspIdfXtensaRuntime.EthernetFileName,
            runtime.Glue(EspIdfBuild.On(wt32, wifi), wifi).Files.Select(f => f.FileName));

        // the sdkconfig: Net's lwIP lines and the port's, no Wi-Fi's; a program without Ethernet as before
        var lines = runtime.Sdkconfig(copy, features).Where(line => !line.StartsWith('#')).ToList();
        Assert.Equal("CONFIG_ETH_USE_SPI_ETHERNET=n", lines[^1]);
        Assert.DoesNotContain(lines, line => line.StartsWith("CONFIG_ESP_WIFI_", StringComparison.Ordinal));
        var withWifi = runtime.Sdkconfig(EspIdfBuild.On(wt32, wifi), wifi);
        Assert.Contains(withWifi, line => line.StartsWith("CONFIG_ESP_WIFI_", StringComparison.Ordinal));
        Assert.DoesNotContain("CONFIG_ETH_USE_SPI_ETHERNET=n", withWifi);
        Assert.Equal(["esp_eth", "esp_netif", "esp_event", "lwip"], EspIdfBuild.Ethernet.Components);
        Assert.Same(EspIdfBuild.Ethernet, EspIdfBuild.Features[^1]);
    }

    [Fact]
    public void On_a_test_board_of_QEMUs_MAC_Wifi_and_Ethernet_cannot_share_it()
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"), Wt32Openeth);

        var error = Assert.Throws<ChipSharpException>(() => EspIdfBuild.On(new TargetLoader(folder).Load(TestBoard),
            [EspIdfBuild.Wifi, EspIdfBuild.Ethernet]));

        Assert.Equal($"Target '{TestBoard}': Wifi and Ethernet in one program cannot share QEMU's one OpenCores MAC " +
            "(\"espIdf.network\": \"openeth\", a test board's): build such a program for the board itself.", error.Message);
        Assert.True(EspIdfBuild.On(new TargetLoader(folder).Load(TestBoard), [EspIdfBuild.Ethernet]).HasCapability("ethernet"));
    }

    [Fact]
    public void The_contract_has_the_port_for_the_native_code_alone_its_connects_and_disconnect_waiting()
    {
        var ethernet = HardwareContract.Functions.Where(f => f.Guard == "ethernet").ToList();

        Assert.Equal(["ChipSharp_Runtime_EthernetConnect", "ChipSharp_Runtime_EthernetUseAddress",
            "ChipSharp_Runtime_EthernetConnected", "ChipSharp_Runtime_EthernetAddress", "ChipSharp_Runtime_EthernetDisconnect"],
            ethernet.Select(f => f.Name));
        Assert.All(ethernet, f => Assert.Equal(("Ethernet", false), (f.Section, f.Interpreter)));
        Assert.Equal([false, false, true, true, false], ethernet.Select(f => f.Reentrant));
        Assert.All(ethernet, f => Assert.StartsWith(EspIdfBuild.Ethernet.FunctionPrefix, f.ExternalName, StringComparison.Ordinal));
    }

    /// <summary>
    /// A program of Ethernet and Net, and one of everything on the WT32-ETH01 (Wifi, Ble, Net, Ethernet), built for each
    /// board with the board's EMAC: the app's size in the 1.5 MB partition and the RAM, which the report quotes.
    /// </summary>
    [EspIdfTheory]
    [RunsLong]
    [InlineData("wt32-eth01", false)]
    [InlineData("olimex-esp32-poe", false)]
    [InlineData("wt32-eth01", true)]
    public void Each_board_builds_Ethernet_with_its_EMAC(string board, bool radio)
    {
        var source = radio
            ? """
              using System;
              using ChipSharp.Hardware;

              Console.WriteLine("wifi " + Wifi.Connect("your-network-name", "your-password", 10_000));
              Console.WriteLine("ethernet " + Ethernet.Connect());
              BleSerial.Open("ChipSharp");
              Console.WriteLine("socket " + Net.Connect("example.com", 80, 10_000));
              """
            : """
              using System;
              using ChipSharp.Hardware;

              Console.WriteLine("ethernet " + Ethernet.Connect());
              Console.WriteLine("socket " + Net.Connect("example.com", 80, 10_000));
              """;

        var build = Build(source, Path.Combine(_scratch, board), board, radio ? "EthernetAll" : "EthernetNet");
        output.WriteLine(build.Memory.ToString());

        var sizes = Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal(1536UL * 1024, sizes.Partition);
        Assert.InRange(sizes.App, radio ? 900UL * 1024 : 250UL * 1024, radio ? 1200UL * 1024 : 450UL * 1024);
        Assert.True(sizes.Ram < sizes.RamTotal, build.Memory.ToString());
    }

    /// <summary>
    /// The contract in QEMU's esp32 machine: a program for the WT32-ETH01's test board of QEMU's OpenCores MAC gets slirp's
    /// address by DHCP, reaches an echo on the PC by name (the DNS stand-in at the gateway) and by address, stops, starts
    /// again with a fixed address in slirp's network and reaches the echo from it, and gets the DHCP address back. QEMU runs
    /// on the PC's clock, as the Net test does.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public async Task The_port_runs_in_QEMU_with_DHCP_a_fixed_address_and_Net_over_both()
    {
        var dns = DnsStandIn.Shared;
        Assert.True(dns.Error is null, $"the DNS stand-in cannot listen on 127.0.0.1:53: {dns.Error}");
        using var echo = new TcpListener(IPAddress.Loopback, 0);
        echo.Start();
        var port = ((IPEndPoint)echo.LocalEndpoint).Port;
        var source = $$"""
            using System;
            using ChipSharp.Hardware;

            Span<byte> buffer = stackalloc byte[8];
            Console.WriteLine("start");
            Console.WriteLine($"before {Ethernet.IsConnected} {Ethernet.Address}");
            Console.WriteLine($"dhcp {Ethernet.Connect(15_000)} {Ethernet.Address} {Ethernet.IsConnected}");
            Echo(Net.Connect("chipsharp.test", {{port}}, 5000), "abc", buffer);
            Ethernet.Disconnect();
            Console.WriteLine($"stopped {Ethernet.IsConnected} {Ethernet.Address}");
            var connected = Ethernet.Connect(new IpAddress(10, 0, 2, 16), new IpAddress(255, 255, 255, 0), new IpAddress(10, 0, 2, 2),
                new IpAddress(10, 0, 2, 2), 5000);
            Console.WriteLine($"fixed {connected} {Ethernet.Address} {Ethernet.IsConnected}");
            Echo(Net.Connect(new IpAddress(10, 0, 2, 2), {{port}}, 5000), "xyz", buffer);
            Console.WriteLine($"again {Ethernet.Connect(15_000)} {Ethernet.Address} {Ethernet.IsConnected}");
            Console.WriteLine("end");

            static void Echo(int socket, string text, Span<byte> buffer)
            {
                Span<byte> bytes = stackalloc byte[3];
                for (var i = 0; i < 3; i++) bytes[i] = (byte)text[i];
                Console.WriteLine($"connect {socket} {Net.Error} {Net.Write(socket, bytes, 3000)}");
                var read = Net.Read(socket, buffer, 3000);
                Console.WriteLine($"read {read} {(char)buffer[0]}{(char)buffer[1]}{(char)buffer[2]}");
                Net.Close(socket);
            }
            """;
        var folder = Path.Combine(_scratch, "qemu");
        var build = Build(source, folder, TestBoard, "EthernetQemu");
        var options = EspIdfEsp32.Options(build, nic: true, milliseconds: 90_000) with
        {
            IcountShift = null,                         // QEMU's real time: the PC's echo answers within the timeouts
            BootMilliseconds = 30_000,
            Folder = Path.Combine(folder, "run"),
        };

        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var server = Task.Run(async () =>
        {
            for (var connection = 0; connection < 2; connection++)
            {
                using var client = await echo.AcceptTcpClientAsync(stop.Token);
                var stream = client.GetStream();
                var bytes = new byte[3];
                var count = 0;
                while (count < 3)
                {
                    count += await stream.ReadAsync(bytes.AsMemory(count), stop.Token);
                }

                await stream.WriteAsync(bytes, stop.Token);
            }
        });

        var run = await EspQemu.RunAsync(options);
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("start\r\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"'start' is not on UART0:\n{run}");
        var printed = IdfLogLine().Replace(all[start..], "");
        output.WriteLine(all[start..]);                    // ESP-IDF's log lines too, for a failure's reader

        await server.WaitAsync(stop.Token);
        Assert.Equal(
        [
            "start",
            "before False 0.0.0.0",
            "dhcp True 10.0.2.15 True",
            "connect 0 None 3",
            "read 3 abc",
            "stopped False 0.0.0.0",
            "fixed True 10.0.2.16 True",
            "connect 0 None 3",
            "read 3 xyz",
            "again True 10.0.2.15 True",
            "end",
        ], printed.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("chipsharp.test", dns.Asked);
    }

    /// <summary>The WT32-ETH01's test board whose ESP-IDF network is QEMU's OpenCores MAC.</summary>
    private const string TestBoard = "wt32-eth01-openeth";

    private static readonly (string Name, string Json) Wt32Openeth =
        (TestBoard, """{ "inherits": "wt32-eth01", "espIdf": { "network": "openeth" } }""");

    private static readonly Lazy<string> Targets = new(() => TargetFiles.WithShipped(
        Path.Combine(Path.GetTempPath(), "chipsharp-tests", "esp-idf-ethernet-targets-" + Guid.NewGuid().ToString("N")), Wt32Openeth));

    /// <summary>
    /// Compiles <paramref name="source"/> as <paramref name="name"/>.dll in <paramref name="folder"/> and builds it for
    /// <paramref name="board"/> (a shipped board, or the WT32-ETH01's test board) into <paramref name="folder"/>\out, the ELF
    /// kept, in its turn among the builds of that board (EspIdfBuildTurns).
    /// </summary>
    internal static BuildResult Build(string source, string folder, string board, string name)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        EspIdfTestBuild.CopyBeside(folder, null);
        BuildResult Run() => ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Targets.Value,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });

        return EspIdfBuildTurns.Take(board, EspIdfBuildTurns.ShapeOf(dll, new TargetLoader(Targets.Value).Load(board)), Run);
    }

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] (\(\d+\) )?[\w.\-]+: [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();
}
