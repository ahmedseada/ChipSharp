using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Which programs are built as ESP-IDF apps (src/ChipSharp.Abstractions/EspIdfBuild.cs): the features (wave 1: Wifi), a
/// program's use of them in its TIR, the targets whose file has an "espIdf" block (the ESP32-S3's boards), the target
/// the switch makes of a board (its parts, clock, capabilities, heap, network), and the switch in the build.
/// </summary>
public sealed class EspIdfBuildTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private static readonly TargetLoader Shipped = new(ShippedTargets);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_features_are_Wifi_Ble_Net_AccessPoint_and_EspNow_and_Wifis_names_are_the_contracts_and_the_hardware_class()
    {
        // Wifi (wave 1), Ble (Bluetooth LE step 7, NimBLE), Net (networking, over lwIP), and the access point and ESP-NOW
        // (networking's N5b, merge 9a1d20f), Thread, Zigbee, and Ethernet (native Ethernet A), in the build's order
        Assert.Equal([EspIdfBuild.Wifi, EspIdfBuild.Ble, EspIdfBuild.Net, EspIdfBuild.AccessPoint, EspIdfBuild.EspNow,
            EspIdfBuild.Thread, EspIdfBuild.Zigbee, EspIdfBuild.Ethernet], EspIdfBuild.Features);
        var wifi = EspIdfBuild.Wifi;

        Assert.Equal(("wifi", "ChipSharp.Runtime.Wifi", "ChipSharp.Hardware.Wifi"), (wifi.Name, wifi.FunctionPrefix, wifi.HardwareClass));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash"], wifi.Components);
        Assert.Equal(typeof(ChipSharp.Hardware.Wifi).FullName, wifi.HardwareClass);
        var functions = HardwareContract.Functions.Where(function => function.Section == "Wi-Fi").ToList();
        Assert.Equal(4, functions.Count);
        Assert.All(functions, function => Assert.StartsWith(wifi.FunctionPrefix, function.ExternalName, StringComparison.Ordinal));
        Assert.DoesNotContain(HardwareContract.Functions.Where(function => function.Section != "Wi-Fi"),
            function => function.ExternalName?.StartsWith(wifi.FunctionPrefix, StringComparison.Ordinal) == true);
    }

    [Fact]
    public void A_program_uses_a_feature_when_it_calls_one_of_its_runtime_functions()
    {
        var wifi = new TirModule("Connects");
        wifi.AddExternalFunction("ChipSharp.Runtime.PinOutput", TirType.Void, ("pin", TirType.I32));
        wifi.AddExternalFunction("ChipSharp.Runtime.WifiConnected", TirType.I32);
        var pins = new TirModule("Blinks");
        pins.AddExternalFunction("ChipSharp.Runtime.PinOutput", TirType.Void, ("pin", TirType.I32));
        // a function of the program's own with such a name is no call of the runtime's
        pins.AddFunction("ChipSharp.Runtime.WifiLike", TirType.Void);

        Assert.Equal([EspIdfBuild.Wifi], EspIdfBuild.UsedBy(wifi));
        Assert.Empty(EspIdfBuild.UsedBy(pins));
    }

    [Theory]
    [InlineData("esp32s3-devkitc", true)]
    [InlineData("esp32s3-n16r8", true)]
    [InlineData("esp32s3", true)]
    [InlineData("esp32-devkitc", true)]
    [InlineData("esp32-cam", true)]
    [InlineData("esp32", true)]
    [InlineData("esp32c3-supermini", true)]
    [InlineData("esp32c5-devkitc", true)]
    [InlineData("esp32c5-mini", true)]
    [InlineData("esp32c6-supermini", true)]
    [InlineData("esp32c3", true)]
    [InlineData("pico-w", false)]
    [InlineData("host", false)]
    public void Only_a_target_whose_file_has_the_block_builds_ESP_IDF_apps(string name, bool available)
    {
        var target = Shipped.Load(name);

        Assert.Equal(available, EspIdfBuild.Available(target));
        Assert.False(EspIdfBuild.IsOn(target));
        Assert.Empty(EspIdfBuild.FeaturesOf(target));
    }

    [Fact]
    public void The_ESP_IDF_target_of_the_DevKitC_1_has_the_blocks_parts_clock_capabilities_and_heap()
    {
        var board = Shipped.Load("esp32s3-devkitc");

        var idf = EspIdfBuild.On(board, [EspIdfBuild.Wifi]);

        Assert.True(EspIdfBuild.IsOn(idf));
        // flashed by ChipSharp's own ROM loader client, esp-rom (esptool is its fallback)
        Assert.Equal(("esp32s3-devkitc", "llvm", "esp-idf", "espidf-xtensa", "esp-idf", "esp-rom"),
            (idf.Name, idf.Backend, idf.Toolchain, idf.Runtime, idf.Image, idf.Flasher));
        Assert.Equal(("xtensa-esp-unknown-elf", "esp32s3"), (idf.Triple, idf.Cpu));
        Assert.Equal("160000000", idf.Setting("clockHz"));
        Assert.Equal(64UL * 1024, idf.HeapSize);
        Assert.Equal("64K", idf.Capabilities["heap"]);
        Assert.Equal("64K", idf.Setting("capabilities.heap"));
        Assert.Empty(idf.HeapRegions);
        Assert.Null(idf.Settings["link"]?["flash"]);
        Assert.False(CodeInFlashRuntime.Available(idf));
        Assert.True(idf.HasCapability("wifi"));
        Assert.Equal("3", idf.Capabilities["uart"]); // the chip's three UARTs (Wi-Fi wave 2 E1)
        Assert.True(idf.HasCapability("storage"));            // Wi-Fi wave 2 E3: the partition "storage"
        Assert.Equal([EspIdfBuild.Wifi], EspIdfBuild.FeaturesOf(idf));
        Assert.Equal("wifi", EspIdfBuild.Network(idf));
        Assert.Equal(("esp32s3", "6.1.1", "0x0", "0x8000", "0x10000"), (idf.Setting("espIdf.target"),
            idf.Setting("espIdf.version"), idf.Setting("espIdf.bootloader"), idf.Setting("espIdf.partitionTable"),
            idf.Setting("espIdf.app")));

        // what the runtime must define: Wi-Fi now, the serial ports, I2C and SPI (wave 2 E1), the analog inputs and PWM
        // (E2a; the S3 has no DAC), the bit streams and pulse counters (E2b), Storage and the console's port (E3); external
        // flash, which the board has not, not
        var sections = HardwareContract.For(idf).Select(function => function.Section).Distinct().ToList();
        Assert.Equal(
            [
                "Start-up and the program", "Pins", "Open drain", "Pulses", "Delays", "Registers", "Interrupts off",
                "The timer event", "The pin event", "The clock", "Time zones", "The console", "The console's input",
                "The console's port", "Serial ports", "The I2C buses", "The SPI buses", "Analog inputs", "PWM outputs",
                "Bit streams", "Pulse counters", "Wi-Fi", "Storage", "Failure output and the stops",
            ],
            sections);

        // the board itself is as it was: the freestanding build's, without Wi-Fi
        Assert.Equal(("clang", "esp32s3", "esp", "40000000"), (board.Toolchain, board.Runtime, board.Image, board.Setting("clockHz")));
        Assert.False(board.HasCapability("wifi"));
        Assert.Equal(["dram", "romstack", "sram2", "psram"], board.HeapRegions);
        Assert.DoesNotContain("Wi-Fi", HardwareContract.For(board).Select(function => function.Section));
        Assert.Null(board.Settings["espIdf"]!["features"]);
    }

    [Fact]
    public void A_program_that_makes_no_object_keeps_no_heap_and_an_ESP_IDF_target_is_its_own()
    {
        var board = Shipped.Load("esp32s3-devkitc");

        var idf = EspIdfBuild.On(board.WithoutHeap(), [EspIdfBuild.Wifi]);

        Assert.False(idf.HasHeap);
        Assert.Equal("false", idf.Capabilities["heap"]);
        Assert.Same(idf, EspIdfBuild.On(idf, [EspIdfBuild.Wifi]));
    }

    [Fact]
    public void A_target_without_the_block_has_no_ESP_IDF_target()
    {
        var error = Assert.Throws<ChipSharpException>(() => EspIdfBuild.On(Shipped.Load("pico-w"), [EspIdfBuild.Wifi]));

        Assert.Equal("Target 'pico-w' cannot build an ESP-IDF app: it has no 'espIdf' block.", error.Message);
    }

    [Fact]
    public void The_network_is_wifi_unless_a_board_says_openeth_or_none()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-openeth", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }"""),
            ("esp32s3-nonet", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "NONE" } }"""),
            ("esp32s3-ethernet", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "ethernet" } }""")));

        Assert.Equal("openeth", EspIdfBuild.Network(EspIdfBuild.On(targets.Load("esp32s3-openeth"), [EspIdfBuild.Wifi])));
        Assert.Equal("none", EspIdfBuild.Network(EspIdfBuild.On(targets.Load("esp32s3-nonet"), [EspIdfBuild.Wifi])));
        // the board's block is merged over the chip's: the rest of it stays
        Assert.Equal("espidf-xtensa", EspIdfBuild.On(targets.Load("esp32s3-openeth"), [EspIdfBuild.Wifi]).Runtime);
        var error = Assert.Throws<ChipSharpException>(() => EspIdfBuild.On(targets.Load("esp32s3-ethernet"), [EspIdfBuild.Wifi]));
        Assert.Equal("Target 'esp32s3-ethernet': 'espIdf.network' is \"ethernet\"; it is one of wifi, openeth, none.", error.Message);
    }

    [Fact]
    public void The_runtimes_glue_and_sdkconfig_lines_follow_the_features_and_the_network()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-openeth", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }""")));
        var openeth = EspIdfBuild.On(targets.Load("esp32s3-openeth"), [EspIdfBuild.Wifi]);
        var wifi = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), wifi, "Test", _scratch));
        var runtime = Assert.IsAssignableFrom<IEspIdfRuntime>(registry.Get<IArchRuntime>(wifi.Runtime!));

        Assert.Contains("CONFIG_ETH_USE_OPENETH=y", runtime.Sdkconfig(openeth, [EspIdfBuild.Wifi]));
        Assert.DoesNotContain("CONFIG_ETH_USE_OPENETH=y", runtime.Sdkconfig(wifi, [EspIdfBuild.Wifi]));
        Assert.All(runtime.Glue(wifi, [EspIdfBuild.Wifi]).Files, file => Assert.Matches(@"^[\w.]+\.(c|h)$", file.FileName));
        Assert.Contains(runtime.Glue(wifi, [EspIdfBuild.Wifi]).Files, file => file.Content.Contains(
            "ChipSharp_Runtime_WifiConnect(", StringComparison.Ordinal));
    }

    [Fact]
    public void The_registry_has_the_toolchain_the_image_and_the_runtime_an_ESP_IDF_target_names()
    {
        var idf = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), idf, "Test", _scratch));

        Assert.Equal("esp-idf", registry.Get<IToolchain>(idf.Toolchain!).Name);
        Assert.Equal(("esp-idf", "bin"), (registry.Get<IImageFormat>(idf.Image!).Name, registry.Get<IImageFormat>(idf.Image!).Extension));
        Assert.IsAssignableFrom<IEspIdfRuntime>(registry.Get<IArchRuntime>(idf.Runtime!));
        Assert.Equal("bin", DefaultComponents.ImageExtension(EspIdfBuild.Image));
    }

    /// <summary>
    /// The switch in the build: a program that calls Wifi, on a board whose chip has the block, goes to the ESP-IDF
    /// toolchain with the target the switch made, the program's code and the ESP-IDF runtime's portable files (none of the
    /// freestanding runtime's); the same program without Wifi goes to the clang toolchain with the board itself. The
    /// toolchains here are stand-ins that keep what they were given (EspIdfToolchainTests builds with ESP-IDF itself).
    /// </summary>
    [Fact]
    public void A_program_that_uses_Wifi_on_a_board_with_the_block_goes_to_the_ESP_IDF_toolchain_and_one_without_to_clang()
    {
        var targets = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-wifitest", """{ "inherits": "esp32s3-devkitc", "capabilities": { "wifi": true } }"""));
        string Compile(string name, string body) => Write(name, $$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool connected;

                static void Main()
                {
                    {{body}}
                }
            }
            """);
        var wifi = Compile("Connects", """connected = Wifi.Connect("MyNetwork", "password");""");
        var pins = Compile("Blinks", "Pin.Output(2);");
        var espIdf = new Recording(EspIdfBuild.Toolchain);
        var clang = new Recording("clang");
        ComponentRegistry Registry(BuildContext build) => new ComponentRegistry()
            .Register(new ChipSharp.Backend.Llvm.LlvmCodeGenerator())
            .Register(new ChipSharp.Runtime.Esp32s3.Esp32s3Runtime())
            .Register(new ChipSharp.Runtime.EspIdf.EspIdfXtensaRuntime())
            .Register(new ChipSharp.Image.Esp.EspImageFormat())
            .Register(new ChipSharp.Toolchain.EspIdf.EspIdfImageFormat())
            .Register(clang).Register(espIdf);
        BuildOptions Options() => new() { Target = "esp32s3-wifitest", TargetsFolder = targets, OutputFolder = Path.Combine(_scratch, "out") };

        Assert.Same(espIdf.Stop, Assert.Throws<ChipSharpException>(() => ChipSharpBuilder.Build(wifi, Options(), Registry)));
        Assert.Same(clang.Stop, Assert.Throws<ChipSharpException>(() => ChipSharpBuilder.Build(pins, Options(), Registry)));

        var (code, target) = espIdf.Given!.Value;
        Assert.Equal(("esp32s3-wifitest", "espidf-xtensa", "esp-idf"), (target.Name, target.Runtime, target.Image));
        Assert.Equal([EspIdfBuild.Wifi], EspIdfBuild.FeaturesOf(target));
        var files = code.Files.Select(file => file.FileName).ToList();
        Assert.Contains("Connects.ll", files);
        Assert.Contains("chipsharp_string.c", files);
        Assert.Contains("espressif_failures.c", files);
        Assert.DoesNotContain(files, file => file.StartsWith("xtensa_", StringComparison.Ordinal) || file.StartsWith("esp32s3_", StringComparison.Ordinal));
        var (_, board) = clang.Given!.Value;
        Assert.Equal(("esp32s3-wifitest", "esp32s3", "esp"), (board.Name, board.Runtime, board.Image));
    }

    private string Write(string name, string source)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return dll;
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
}
