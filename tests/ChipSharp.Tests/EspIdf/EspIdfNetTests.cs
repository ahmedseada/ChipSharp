using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Ir;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Net on the ESP32-S3 and ESP32 through ESP-IDF (networking's N2, merge 925c64c): the feature Net beside Wifi
/// (src/ChipSharp.Abstractions/EspIdfBuild.cs: "net", ChipSharp.Runtime.Net..., ChipSharp.Hardware.Net, Wifi's four
/// components and lwip); "net": true in the chips' "espIdf" blocks, so EspIdfRules.Lets and NetRules let a program that
/// uses it through on every ESP32-S3 and ESP32 board and the check's words name them; the runtime's glue (the Wi-Fi file,
/// which starts the network, then the shared core chipsharp_net.c, the PC's own, and lwIP's port espidf_net.c) and
/// sdkconfig.net (CONFIG_LWIP_SO_RCVBUF=y) for a program that uses Net and for no other, so a Wi-Fi program keeps its glue
/// and sdkconfig; the component's requires (lwip); the build's switch; and the example esp32s3-web-get built through the
/// CLI as its README says and for each board within the docs' sizes (docs/targets/esp-idf.md, "The network's sockets:
/// Net"). Its runs in QEMU are EspIdfNetQemuTests'.
/// </summary>
public sealed partial class EspIdfNetTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The boards Net runs on through ESP-IDF (the CHANGELOG's and docs/hardware/net.md's list).</summary>
    public static TheoryData<string> Boards => ["esp32s3-devkitc", "esp32s3-n16r8", "esp32-devkitc", "esp32-cam"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A program that uses every member of Net (NetCheckTests' Every).</summary>
    private const string Every = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> buffer = stackalloc byte[64];
                var address = Net.Resolve("example.com", 1000);
                var socket = Net.Connect(address, 80, 1000);
                Net.Write(socket, buffer[..4], 1000);
                Console.WriteLine(Net.Read(socket, buffer, 100) + Net.Available(socket));
                Console.WriteLine(Net.IsConnected(socket));
                Console.WriteLine(Net.Remote(socket).Port);
                Net.Close(socket);
                var listener = Net.Listen(8080);
                Net.Close(Net.Accept(listener, 0));
                var udp = Net.OpenUdp(0);
                Net.Send(udp, new IpEndPoint(IpAddress.Loopback, 9), buffer[..1]);
                Console.WriteLine(Net.Receive(udp, buffer, out var from, 0));
                Console.WriteLine(from.Port);
                Console.WriteLine((int)Net.Error + Net.MaxSockets);
            }
        }
        """;

    [Fact]
    public void The_feature_Net_has_Wifis_components_and_lwip_and_the_contracts_Networking_functions()
    {
        var net = EspIdfBuild.Net;

        Assert.Equal(("net", "ChipSharp.Runtime.Net", "ChipSharp.Hardware.Net"), (net.Name, net.FunctionPrefix, net.HardwareClass));
        Assert.Equal(typeof(ChipSharp.Hardware.Net).FullName, net.HardwareClass);
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "lwip"], net.Components);
        Assert.Equal([.. EspIdfBuild.Wifi.Components, "lwip"], net.Components);
        Assert.False(net.UsesWifiRadio);   // a program with Net alone never starts the radio: Wifi.Connect does
        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Ble, EspIdfBuild.Net], EspIdfBuild.Features.Take(3));

        // every function of the contract's Networking section has the prefix, and no other function has it
        var functions = HardwareContract.Functions.Where(function => function.Section == "Networking").ToList();
        Assert.Equal(16, functions.Count);
        Assert.All(functions, function => Assert.StartsWith(net.FunctionPrefix, function.ExternalName, StringComparison.Ordinal));
        Assert.All(functions, function => Assert.Equal("net", function.Guard));
        Assert.DoesNotContain(HardwareContract.Functions.Where(function => function.Section != "Networking"),
            function => function.ExternalName?.StartsWith(net.FunctionPrefix, StringComparison.Ordinal) == true);
    }

    [Fact]
    public void A_program_uses_Net_when_it_calls_one_of_its_runtime_functions_and_both_features_in_their_order()
    {
        var net = new TirModule("Sockets");
        net.AddExternalFunction("ChipSharp.Runtime.NetConnect", TirType.I32, ("address", TirType.I32), ("port", TirType.I32),
            ("timeout", TirType.I32));
        var both = new TirModule("Fetches");
        both.AddExternalFunction("ChipSharp.Runtime.NetResolve", TirType.I32);
        both.AddExternalFunction("ChipSharp.Runtime.WifiConnected", TirType.I32);
        var own = new TirModule("Own");
        own.AddFunction("ChipSharp.Runtime.NetLike", TirType.Void);   // a function of the program's own is no call

        Assert.Equal([EspIdfBuild.Net], EspIdfBuild.UsedBy(net));
        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Net], EspIdfBuild.UsedBy(both));
        Assert.Empty(EspIdfBuild.UsedBy(own));
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void Each_ESP32_S3_and_ESP32_boards_ESP_IDF_build_has_Net_and_the_check_lets_every_member_through(string board)
    {
        var target = Shipped.Load(board);

        // the board as loaded has no "net" (its freestanding build has no IP stack); the copy for Net has it, from the block
        Assert.False(target.HasCapability("net"));
        Assert.True(EspIdfRules.Lets(target, EspIdfBuild.Net));
        var variant = EspIdfBuild.On(target, [EspIdfBuild.Net]);
        Assert.True(variant.HasCapability("net"));
        Assert.Equal([EspIdfBuild.Net], EspIdfBuild.FeaturesOf(variant));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Every), target);
        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    /// <summary>
    /// ChipSharp.Components' NetStack, the target's own stack as an INetwork (the HTTP, MQTT and SNTP clients take one):
    /// <c>chipsharp check</c> lets it through where it lets Net through, the ESP32-S3 and ESP32 boards among them since N2
    /// (INetwork.cs: "the PC and the ESP32-S3 and ESP32 boards run it"), and refuses it on the Uno with Net's words.
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc", true)]
    [InlineData("esp32-cam", true)]
    [InlineData("uno", false)]
    public void NetStack_passes_the_check_where_Net_does(string board, bool passes)
    {
        const string OverStack = """
            using ChipSharp.Components;

            class Program
            {
                static void Main() => System.Console.WriteLine(Fetch(new NetStack()));

                static int Fetch<T>(T network) where T : struct, INetwork
                {
                    var socket = network.Connect("example.com", 80, 1000);
                    network.Close(socket);
                    return socket;
                }
            }
            """;
        var assembly = ChipSharp.Frontend.Il.IlAssembly.Load(CSharpCompiler.Compile([OverStack], [PicoBuild.HardwareAssembly,
            PicoBuild.ComponentsAssembly], "OverStack"), "OverStack.dll", [ChipSharp.Frontend.Il.IlAssembly.Load(PicoBuild.ComponentsAssembly)]);

        var analysis = WholeProgramPass.Check(assembly, Shipped.Load(board));

        Assert.True(analysis.IsSupported == passes, analysis.Summary);
        if (!passes)
        {
            Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
                "ChipSharp.Hardware.Net needs a network, and the target 'uno' has none: ", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("pico-w")]
    [InlineData("uno")]
    public void A_target_without_an_ESP_IDF_block_has_no_Net_through_ESP_IDF(string name)
    {
        Assert.False(EspIdfRules.Lets(Shipped.Load(name), EspIdfBuild.Net));
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("pico-w")]
    public void A_radio_ChipSharp_does_not_drive_yet_names_the_ESP32_S3_and_ESP32_boards_where_Net_runs_now(string target)
    {
        var line = Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(Every), Shipped.Load(target)).Groups,
            group => group.Line.Contains("Net needs a network", StringComparison.Ordinal)).Line;

        Assert.EndsWith("Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios after them; " +
            "the Pico W's CYW43439 later. Net runs now on the PC (-t host, the PC's own sockets) and on the ESP32-S3 and ESP32 " +
            "boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses Net is built with ESP-IDF. An ESP-AT " +
            "modem on a serial port, with AT firmware 1.7 or later, has Net's members: ChipSharp.Components.EspAtNet (an " +
            "INetwork) (docs/hardware/net.md).", line);
    }

    [Fact]
    public void A_board_whose_ESP_IDF_block_turns_Net_off_says_Wifi_runs_there_but_not_Net()
    {
        // Unsupported.NetNotYet: no board ships so ("None so far"), so a board of the test's own whose block says "net": false
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-nonet", """{ "inherits": "esp32s3-devkitc", "espIdf": { "capabilities": { "net": false } } }""")));
        var target = targets.Load("esp32s3-nonet");

        Assert.False(EspIdfRules.Lets(target, EspIdfBuild.Net));
        Assert.True(EspIdfRules.Lets(target, EspIdfBuild.Wifi));
        var line = Assert.Single(WholeProgramPass.Check(InterruptCheckTests.Load(Every), target).Groups,
            group => group.Line.Contains("ChipSharp.Hardware.Net", StringComparison.Ordinal)).Line;
        Assert.StartsWith("ChipSharp.Hardware.Net needs the network's sockets, and ChipSharp has Wifi on the target " +
            "'esp32s3-nonet' but not Net yet: ", line);
        Assert.EndsWith("Net runs on the PC (-t host, the PC's own sockets) and on the ESP32-S3 and ESP32 boards " +
            "(-t esp32s3-devkitc, -t esp32-devkitc) so far (docs/hardware/net.md).", line);
    }

    [Fact]
    public void Only_a_program_that_uses_Net_gets_the_shared_core_lwIPs_port_and_sdkconfig_net()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-openeth", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }""")));
        var board = Shipped.Load("esp32s3-devkitc");
        var runtime = new EspIdfXtensaRuntime();
        List<string> Glue(params EspIdfFeature[] features) =>
            [.. runtime.Glue(EspIdfBuild.On(board, features), features).Files.Select(file => file.FileName)];
        IReadOnlyList<string> Sdkconfig(TargetDescription target, params EspIdfFeature[] features) =>
            runtime.Sdkconfig(EspIdfBuild.On(target, features), features);

        // the glue: the Wi-Fi file, which starts the network, then the core and lwIP's port, for Net alone or with Wifi
        string[] net = [EspIdfXtensaRuntime.WifiFileName, EspIdfXtensaRuntime.NetCoreFileName, EspIdfXtensaRuntime.NetFileName];
        Assert.Equal(net, Glue(EspIdfBuild.Net).Where(net.Contains));
        Assert.Equal(Glue(EspIdfBuild.Net), Glue(EspIdfBuild.Wifi, EspIdfBuild.Net));
        Assert.Equal([EspIdfXtensaRuntime.GlueFileName, EspIdfXtensaRuntime.WifiFileName, EspIdfXtensaRuntime.NetCoreFileName],
            Glue(EspIdfBuild.Net).Skip(1).Take(3));
        Assert.Equal(Glue(EspIdfBuild.Wifi), Glue(EspIdfBuild.Net).Where(file =>
            file is not EspIdfXtensaRuntime.NetCoreFileName and not EspIdfXtensaRuntime.NetFileName));
        Assert.DoesNotContain(EspIdfXtensaRuntime.NetFileName, Glue(EspIdfBuild.Wifi));
        Assert.DoesNotContain(EspIdfXtensaRuntime.NetCoreFileName, Glue(EspIdfBuild.Wifi));
        Assert.DoesNotContain(EspIdfXtensaRuntime.NetFileName, Glue(EspIdfBuild.Ble));
        Assert.DoesNotContain(EspIdfXtensaRuntime.WifiFileName, Glue(EspIdfBuild.Ble));

        // the core is the PC's own file, byte for byte ("Every port runs this same file")
        var core = runtime.Glue(EspIdfBuild.On(board, [EspIdfBuild.Net]), [EspIdfBuild.Net]).Files
            .Single(file => file.FileName == EspIdfXtensaRuntime.NetCoreFileName);
        var pc = new WindowsX64Runtime().Startup(Shipped.Load("host")).Files.Single(file => file.FileName == "chipsharp_net.c");
        Assert.Equal(pc.Content, core.Content);

        // sdkconfig: Wi-Fi's lines, then lwIP's receive accounting, for Net alone or with Wifi; a Wi-Fi program's are as
        // they were (Net's line taken away, the same lines in the same order)
        const string RcvBuf = "CONFIG_LWIP_SO_RCVBUF=y";
        Assert.Contains(RcvBuf, Sdkconfig(board, EspIdfBuild.Net));
        Assert.Equal(Sdkconfig(board, EspIdfBuild.Net), Sdkconfig(board, EspIdfBuild.Wifi, EspIdfBuild.Net));
        Assert.DoesNotContain(RcvBuf, Sdkconfig(board, EspIdfBuild.Wifi));
        Assert.DoesNotContain(RcvBuf, Sdkconfig(board, EspIdfBuild.Ble));
        var wifi = Sdkconfig(board, EspIdfBuild.Wifi);
        var withNet = Sdkconfig(board, EspIdfBuild.Net);
        Assert.Equal(wifi, withNet.Take(wifi.Count));
        Assert.Equal([RcvBuf], withNet.Skip(wifi.Count).Where(line => line.Length > 0 && !line.StartsWith('#')));
        Assert.Contains("CONFIG_ESP_WIFI_NVS_ENABLED=n", Sdkconfig(board, EspIdfBuild.Net));
        var openeth = Sdkconfig(targets.Load("esp32s3-openeth"), EspIdfBuild.Net).ToList();
        Assert.True(openeth.IndexOf(RcvBuf) < openeth.IndexOf("CONFIG_ETH_USE_OPENETH=y"), string.Join("\n", openeth));
    }

    [Fact]
    public void The_component_of_a_program_that_uses_Net_requires_lwip_after_Wifis_four()
    {
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "lwip"], EspIdfProject.Requires([EspIdfBuild.Net], "wifi"));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "lwip"],
            EspIdfProject.Requires([EspIdfBuild.Wifi, EspIdfBuild.Net], "wifi"));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "lwip", "esp_eth"],
            EspIdfProject.Requires([EspIdfBuild.Net], "openeth"));
        Assert.DoesNotContain("lwip", EspIdfProject.Requires([EspIdfBuild.Wifi], "wifi"));
    }

    [Fact]
    public void The_sdkconfig_lines_of_Net_are_ESP_IDFs_names()
    {
        // ESP-IDF ignores a name its Kconfig files do not have; checked where ESP-IDF v6.1.1 is on this PC
        var board = Shipped.Load("esp32s3-devkitc");
        var lines = new EspIdfXtensaRuntime().Sdkconfig(EspIdfBuild.On(board, [EspIdfBuild.Net]), [EspIdfBuild.Net])
            .Where(line => line.StartsWith("CONFIG_LWIP_", StringComparison.Ordinal)).ToList();
        Assert.Equal(["CONFIG_LWIP_SO_RCVBUF=y"], lines);
        var idf = EspIdfBuild.On(board, [EspIdfBuild.Net]).Setting("espIdf.idf.folder")!;
        if (!Directory.Exists(Path.Combine(idf, "components", "lwip")))
        {
            return; // no ESP-IDF here: the name was checked where it is (D:\Tools\esp-idf\esp-idf-v6.1.1)
        }

        var kconfig = File.ReadAllText(Path.Combine(idf, "components", "lwip", "Kconfig"));
        Assert.Matches(new Regex(@"(?m)^\s*config LWIP_SO_RCVBUF\s*$"), kconfig);
    }

    /// <summary>
    /// The switch in the build: a program that calls Net alone on the DevKitC-1 goes to the ESP-IDF toolchain with the
    /// feature Net (the target the switch made, ESP-IDF's runtime, the program's code), one that calls Wifi and Net with
    /// both in the build's order. The toolchains are stand-ins that keep what they were given.
    /// </summary>
    [Fact]
    public void A_program_that_uses_Net_on_an_ESP32_S3_board_goes_to_the_ESP_IDF_toolchain_with_its_features()
    {
        var alone = Write("Sockets", """
            using ChipSharp.Hardware;

            System.Console.WriteLine(Net.Resolve("example.com"));
            """);
        var both = Write("Fetches", """
            using ChipSharp.Hardware;

            if (Wifi.Connect("MyNetwork", "password"))
            {
                System.Console.WriteLine(Net.Connect("example.com", 80));
            }
            """);

        Assert.Equal([EspIdfBuild.Net], FeaturesGiven(alone));
        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Net], FeaturesGiven(both));
    }

    /// <summary>
    /// <c>dotnet build</c>, then <c>chipsharp build bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-devkitc</c>, as the
    /// README's step 3 says: the four images, the line that says it is an ESP-IDF app of wifi and net at 160 MHz (the
    /// README quotes it), ESP-IDF's sizes within the Wi-Fi budget (850 KB at ESP-IDF's defaults), and the README's figure
    /// that of this build, within 5%.
    /// </summary>
    [EspIdfFact]
    public async Task The_web_get_example_builds_through_the_CLI_as_an_ESP_IDF_app_of_wifi_and_net_as_its_README_says()
    {
        const string Example = "esp32s3-web-get";
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(Example), _scratch);
        var folder = Path.Combine(_scratch, "esp32s3-devkitc");

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "esp32s3-devkitc", "-o", folder);

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        foreach (var image in new[] { ".bin", ".bootloader.bin", ".partitions.bin", ".merged.bin" })
        {
            Assert.Contains(lines, line => line.EndsWith("Esp32s3WebGet" + image, StringComparison.Ordinal) && File.Exists(line));
        }

        const string Line = "esp32s3-devkitc: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)";
        Assert.Contains(Line, lines);
        var readme = XtensaExamples.Readme(Example);
        Assert.Contains(Line, readme, StringComparison.Ordinal);
        var size = Assert.Single(lines, line => line.StartsWith("ESP-IDF app ", StringComparison.Ordinal));
        output.WriteLine(size);
        var match = SizeLine().Match(size);
        Assert.True(match.Success, size);
        var app = new FileInfo(Path.Combine(folder, "Esp32s3WebGet.bin")).Length;
        Assert.True(app <= 850 * 1024, $"the app image is {app:N0} bytes, over 850 KB");
        var quoted = SizeLine().Match(readme);
        Assert.True(quoted.Success, "the README quotes no 'ESP-IDF app ... KB of its 1536 KB partition' line");
        var built = double.Parse(match.Groups["app"].Value, CultureInfo.InvariantCulture);
        var said = double.Parse(quoted.Groups["app"].Value, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(said - built) <= built * 0.05, $"the README says {said} KB, the build {built} KB:\n{size}");
    }

    /// <summary>
    /// The example built for each board Net runs on (ESP-IDF's radio network, the boards as shipped), each app within 5% of
    /// docs/targets/esp-idf.md's table of 2026-12-22 ("The network's sockets: Net"), the table's row checked to say so.
    /// </summary>
    [EspIdfTheory]
    [InlineData("esp32s3-devkitc", 784.8)]
    [InlineData("esp32s3-n16r8", 793.6)]
    [InlineData("esp32-devkitc", 782.0)]
    [InlineData("esp32-cam", 835.4)]
    public async Task The_web_get_example_builds_for_each_board_within_the_docs_sizes(string board, double documented)
    {
        var docs = File.ReadAllText(Path.Combine(Repository.Root, "docs", "targets", "esp-idf.md"));
        Assert.Matches(new Regex($@"\| (`esp32s3-web-get` on )?(the same on )?`{Regex.Escape(board)}`[^|]*\| " +
            $@"{Regex.Escape(documented.ToString("0.0", CultureInfo.InvariantCulture))} KB"), docs);
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("esp32s3-web-get"), _scratch);
        var target = Shipped.Load(board);

        var build = EspIdfBuildTurns.Take(board, EspIdfBuildTurns.ShapeOf(dll, target), () => ChipSharpBuilder.Build(dll,
            new BuildOptions { Target = board, OutputFolder = Path.Combine(_scratch, board) }));

        Assert.IsType<EspIdfSizes>(build.Memory.EspIdf);
        // the result's target is the board as loaded, whose name stays; its line says which build it made
        Assert.Equal($"{board}: an ESP-IDF 6.1.1 app, as the program uses wifi and net (the CPU at 160 MHz)", build.BuildLine);
        var kilobytes = new FileInfo(build.OutputPath).Length / 1024.0;
        output.WriteLine($"{board}: {kilobytes:0.0} KB (the docs: {documented} KB)");
        Assert.True(Math.Abs(kilobytes - documented) <= documented * 0.05, $"the app is {kilobytes:0.0} KB, the docs say {documented} KB");
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private string Write(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return dll;
    }

    /// <summary>The features of the target the ESP-IDF toolchain is given for <paramref name="dll"/> on the DevKitC-1.</summary>
    private IReadOnlyList<EspIdfFeature> FeaturesGiven(string dll)
    {
        var espIdf = new Recording(EspIdfBuild.Toolchain);
        ComponentRegistry Registry(BuildContext build) => new ComponentRegistry()
            .Register(new ChipSharp.Backend.Llvm.LlvmCodeGenerator())
            .Register(new ChipSharp.Runtime.Esp32s3.Esp32s3Runtime())
            .Register(new EspIdfXtensaRuntime())
            .Register(new ChipSharp.Image.Esp.EspImageFormat())
            .Register(new EspIdfImageFormat())
            .Register(new Recording("clang")).Register(espIdf);
        var options = new BuildOptions { Target = "esp32s3-devkitc", OutputFolder = Path.Combine(_scratch, "out-" + Path.GetFileName(dll)) };

        Assert.Same(espIdf.Stop, Assert.Throws<ChipSharpException>(() => ChipSharpBuilder.Build(dll, options, Registry)));
        var (code, target) = espIdf.Given!.Value;
        Assert.Equal(("esp32s3-devkitc", "espidf-xtensa", "esp-idf"), (target.Name, target.Runtime, target.Image));
        Assert.Contains(code.Files, file => file.FileName == Path.GetFileNameWithoutExtension(dll) + ".ll");
        return EspIdfBuild.FeaturesOf(target);
    }

    /// <summary>A toolchain that keeps what it is given, then stops the build with <see cref="Stop"/>.</summary>
    private sealed class Recording(string name) : IToolchain
    {
        public string Name => name;

        public ChipSharpException Stop { get; } = new($"the stand-in toolchain {name} stops here");

        public (GeneratedCode Code, TargetDescription Target)? Given { get; private set; }

        public LinkedBinary Build(GeneratedCode code, TargetDescription target)
        {
            Given = (code, target);
            throw Stop;
        }
    }

    // "ESP-IDF app 784.8 KB of its 1536 KB partition (51.1%): code 580.0 KB and constants 105.9 KB in flash, internal RAM
    // 133.2 KB of 349.8 KB (38.1%)" (Esp32s3ExampleTests.Wifi.cs' SizeLine)
    [GeneratedRegex(@"ESP-IDF app (?<app>\d+(\.\d)?) KB of its 1536 KB partition \(\d+\.\d%\): code \d+(\.\d)? KB and constants \d+(\.\d)? KB in flash, internal RAM \d+(\.\d)? KB of 349\.8 KB \(\d+\.\d%\)")]
    private static partial Regex SizeLine();
}
