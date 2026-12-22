using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Esp;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Flash;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The classic ESP32's ESP-IDF build (Wi-Fi wave 2, piece D1: the handoff of 2026-12-20, section 10, "D1. The classic
/// ESP32"): an <c>"espIdf"</c> block in targets/chip/esp32.json with the ESP32's own values (ESP-IDF's target "esp32", the
/// second-stage bootloader at 0x1000 where the ROM looks, esptool's BOOTLOADER_FLASH_OFFSET and the chip file's
/// "esptool.offset"; ADC2's pins, GPIO 4, 0, 2, 15, 13, 12, 14, 27, 25 and 26, ADC2's channels 0-9: esp32.json's
/// "pinFunctions.adc" after ADC1's eight), the same espidf-xtensa runtime built for <c>-mcpu=esp32</c> (the chip file's
/// "cpu", which the variant keeps), the program's task on core 1, the APP CPU (ESP-IDF's Wi-Fi task is on core 0), and
/// TIMG0 left to ESP-IDF (esp_timer's LAC timer on the ESP32, ESP-IDF v6.1.1's esp_timer/Kconfig lines 115-118,
/// CONFIG_ESP_TIMER_IMPL_TG0_LAC; the task watchdog's MWDT0, esp_system/task_wdt/task_wdt_impl_timergroup.c lines 27-31),
/// so that the glue takes its timer event from ESP-IDF and never programs TIMG0's timer 1 itself as the freestanding
/// esp32 runtime does. The boards: esp32-devkitc and esp32-cam, which inherits the chip and so shares the block.
/// <para>
/// What is proved where. Without tools: the block, the variant (EspIdfBuild.On), the project's files (sdkconfig,
/// partitions), setup's tool list, the flasher's three files (esptool a stand-in), and chipsharp check (C's refusal "has a
/// radio ... not driven yet" gone for the ESP32 boards; what the block turns off refused; ADC2's pins). In Espressif's QEMU,
/// the esp32 machine (ESP-IDF's own QEMU table lists it, "-M esp32 -m 4M", and always adds -nic user,model=open_eth:
/// tools/idf_py_actions/qemu_ext.py lines 55-67 and 309-310; the binary's memory tree has open_eth on it,
/// esp_develop_9.2.2_20261109): a Wifi program joins over open_eth and gets 10.0.2.15; the console, the delays, the clock,
/// the timer and pin events on the APP CPU, failures and the collector behave as piece B's shells say for the S3
/// (EspIdfRuntimeQemuTests: the same programs, the same expected text); the sizes are in the S3's budgets (the handoff,
/// 9). On a real board only (the owner's wave-3 checklist): the radio's join, PHY calibration, RAM after a join, the
/// DevKitC's three-file flash and UART0 console through its CP2102, the ESP32-CAM's (whose PSRAM ESP-IDF owns).
/// </para>
/// <para>
/// Written before D1 (skipped then), and made to pass by it: the QEMU and build tests are [EspIdfFact] and [EspIdfTheory]
/// (skipped, with the reason, without QEMU, esp-clang, ESP-IDF or its tools), the build without Wifi [XtensaFact]
/// (esp-clang), the checks without tools plain. The ESP32's test boards and its QEMU options are <see cref="EspIdfEsp32"/>
/// below, which the E1 and F tests use too.
/// </para>
/// <para>
/// D1 changed these existing assertions with it: EspIdfBuildTests' Only_a_target_whose_file_has_the_block_builds_ESP_IDF_apps
/// (esp32-devkitc, esp32-cam and the chip esp32 have the block) and A_target_without_the_block_has_no_ESP_IDF_target (on
/// esp32c3-supermini); EspIdfCheckTests' A_chip_whose_radio_comes_later_refuses_Wifi_... (no ESP32 row); WifiCheckTests'
/// A_chip_with_a_radio_refuses_Wifi_... (no ESP32 row) and the words of C's two messages, which name the ESP32's boards
/// where Wifi runs now; EspIdfSetupTests (the ESP32 boards list the five Wi-Fi tools); EsptoolEspIdfFlasherTests (the board
/// without the block is esp32c3-supermini).
/// </para>
/// </summary>
public sealed class EspIdfEsp32D1Tests : IDisposable
{
    /// <summary>The address slirp's DHCP server gives QEMU's guest (QEMU's user networking; the Wi-Fi study, 2.8).</summary>
    private const string SlirpAddress = "10.0.2.15";

    /// <summary>What setup installs for a program that uses Wifi on an Xtensa ESP32 (the S3's "tools.wifi": esp32s3.json).</summary>
    // (esptool too: the ESP-IDF build runs it, elf2image, so --with-wifi installs it though the boards flash with esp-rom)
    private static readonly string[] WifiTools = ["esp-idf", "xtensa-esp-elf", "cmake", "ninja", "esp-idf-python", "esptool"];

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string> Boards => new() { EspIdfEsp32.DevKitC, EspIdfEsp32.Cam };

    // ---- the block, the variant, the project's files, setup, the flasher ------------------------------------------

    [Fact]
    public void The_ESP32s_chip_file_has_an_espIdf_block_with_the_bootloader_at_0x1000_ADC2s_pins_and_the_task_on_core_1()
    {
        var target = Shipped.Load(EspIdfEsp32.DevKitC);
        var chip = Shipped.Load("esp32");

        Assert.True(EspIdfBuild.Available(target));
        Assert.True(EspIdfBuild.Available(chip));
        Assert.Equal(("esp32", "6.1.1", "espidf-xtensa"),
            (target.Setting("espIdf.target"), target.Setting("espIdf.version"), target.Setting("espIdf.runtime")));
        Assert.Equal(("CHIPSHARP_ESP_IDF", "esp-idf"), (target.Setting("espIdf.idf.variable"), target.Setting("espIdf.idf.tool")));
        Assert.Equal(target.Setting("espIdf.idf.folder"), Shipped.Load("esp32s3-devkitc").Setting("espIdf.idf.folder"));

        // the ROM loads the second stage from 0x1000 on the ESP32 (esptool's esp32 BOOTLOADER_FLASH_OFFSET, the chip file's
        // "esptool.offset"), not 0x0 as on the S3; the table and the app where ESP-IDF's defaults put them
        Assert.Equal(("0x1000", "0x8000", "0x10000"),
            (target.Setting("espIdf.bootloader"), target.Setting("espIdf.partitionTable"), target.Setting("espIdf.app")));
        Assert.Equal(target.Setting("esptool.offset"), target.Setting("espIdf.bootloader"));

        // the CPU at ESP-IDF's default 160 MHz; the program's task on core 1, the APP CPU (ESP-IDF's Wi-Fi task is pinned to
        // core 0, CONFIG_ESP_WIFI_TASK_PINNED_TO_CORE_0), priority 5, its 16 KB stack and the managed heap's 64 KB static
        // block as on the S3 (the handoff, 2.2; the ESP32 has less internal RAM than the S3: a smaller heap here is the
        // implementer's to measure and say)
        Assert.Equal("160000000", target.Setting("espIdf.clockHz"));
        Assert.Equal(("1", "5", "16K", "64K", "wifi"), (target.Setting("espIdf.core"), target.Setting("espIdf.priority"),
            target.Setting("espIdf.stack"), target.Setting("espIdf.heap"), target.Setting("espIdf.network")));
        Assert.Equal("true", target.Setting("espIdf.capabilities.wifi"));

        // ADC2's channels 0-9, the radio's while Wi-Fi is on (the handoff, 2.2): the chip's analog inputs after ADC1's eight
        // (esp32.json "pinFunctions.adc", ESP-IDF's soc/esp32 adc_channel.h)
        int[] adc2 = [4, 0, 2, 15, 13, 12, 14, 27, 25, 26];
        Assert.Equal(adc2, target.Settings["espIdf"]!["adc2"]!.AsArray().Select(pin => pin!.GetValue<int>()));
        Assert.Equal(adc2, chip.Settings["pinFunctions"]!["adc"]!.AsArray().Skip(8).Select(pin => pin!.GetValue<int>()));

        // the chip's own build still has no Wi-Fi (HardwareContractTests: no chip has the "Wi-Fi" section)
        Assert.False(target.HasCapability("wifi"));
        Assert.DoesNotContain("Wi-Fi", HardwareContract.For(target).Select(function => function.Section));
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void The_ESP_IDF_target_of_each_ESP32_board_is_espidf_xtensa_for_cpu_esp32_at_160_MHz_with_its_projects_values(
        string board)
    {
        var target = Shipped.Load(board);

        var idf = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        // the same runtime as the S3's, compiled for the ESP32's core: esp-clang's -mcpu is the target's "cpu"
        Assert.Equal((board, "esp-idf", "espidf-xtensa", "esp-idf", "esp-rom"), (idf.Name, idf.Toolchain, idf.Runtime, idf.Image, idf.Flasher));
        Assert.Equal(("xtensa-esp-unknown-elf", "esp32"), (idf.Triple, idf.Cpu));
        Assert.Equal("160000000", idf.Setting("clockHz"));
        // the DevKitC's heap a 64 KB static block, its PSRAM region (an optional module's) dropped; the ESP32-CAM's in its
        // 4 MB PSRAM, a block ESP-IDF's heap gives (Wi-Fi wave 2's E3: its block's "psram"), its first region kept
        var cam = board == "esp32-cam";
        Assert.Equal(cam ? 4UL * 1024 * 1024 : 64UL * 1024, idf.HeapSize);
        Assert.Equal(cam ? new[] { "psram" } : Array.Empty<string>(), idf.HeapRegions);
        Assert.Null(idf.Settings["link"]?["flash"]);
        Assert.True(idf.HasCapability("wifi"));
        Assert.Equal([EspIdfBuild.Wifi], EspIdfBuild.FeaturesOf(idf));
        Assert.Equal("wifi", EspIdfBuild.Network(idf));

        // the generated project: ESP-IDF's target esp32, the board's 4 MB flash, the table at 0x8000, the app in 1.5 MB and
        // Storage in the rest (E3)
        var sdkconfig = EspIdfProject.Sdkconfig(idf, []);
        Assert.Contains("CONFIG_IDF_TARGET=\"esp32\"\n", sdkconfig, StringComparison.Ordinal);
        Assert.Contains("CONFIG_ESPTOOLPY_FLASHSIZE_4MB=y\n", sdkconfig, StringComparison.Ordinal);
        Assert.Contains("CONFIG_PARTITION_TABLE_OFFSET=0x8000\n", sdkconfig, StringComparison.Ordinal);
        Assert.Contains("CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ_160=y\n", sdkconfig, StringComparison.Ordinal);
        Assert.Contains("factory,  app,  factory, 0x10000, 0x180000,\nstorage,  data, undefined, 0x190000, 0x270000,\n",
            EspIdfProject.Partitions(idf), StringComparison.Ordinal);

        // the runtime's lines the handoff (4 B) says it must not miss hold on the ESP32 too: FreeRTOS at 1 kHz, and the
        // task watchdog not watching IDLE1, which a C# busy loop on core 1 starves
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), idf, "Test", _scratch));
        var runtime = Assert.IsAssignableFrom<IEspIdfRuntime>(registry.Get<IArchRuntime>(idf.Runtime!));
        var lines = runtime.Sdkconfig(idf, [EspIdfBuild.Wifi]);
        Assert.Contains("CONFIG_FREERTOS_HZ=1000", lines);
        Assert.Contains("CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU1=n", lines);

        // and the ESP32's own (the runtime's sdkconfig.esp32): FreeRTOS's tick on core timer 1, so that core 1's timer 0,
        // interrupt 6, is free for the glue's timer event (ESP-IDF reserves it for a tick on timer 0: esp_cpu_intr.c)
        Assert.Contains("CONFIG_FREERTOS_CORETIMER_1=y", lines);

        // the ESP32-CAM inherits the chip, so its block is the DevKitC's, with its heap in its PSRAM since Wi-Fi wave 2's E3
        // ("heap": "4M", "psram": "quad"); the board itself is as it was
        var block = Shipped.Load(EspIdfEsp32.DevKitC).Settings["espIdf"]!.DeepClone().AsObject();
        if (board == EspIdfEsp32.Cam)
        {
            block["heap"] = "4M";
            block["psram"] = "quad";
        }

        Assert.True(JsonNode.DeepEquals(block, target.Settings["espIdf"]), target.Settings["espIdf"]!.ToJsonString());
        Assert.Equal(("clang", "esp32", "esp", "40000000"), (target.Toolchain, target.Runtime, target.Image, target.Setting("clockHz")));
        Assert.Null(target.Settings["espIdf"]!["features"]);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void The_ESP32_boards_list_the_Wi_Fi_build_tools_as_the_S3s_which_chipsharp_setup_installs_with_wifi(string board)
    {
        // every new target's tools in chipsharp setup -t <board> (ESP-IDF's GCC for Xtensa has xtensa-esp32-elf-gcc beside
        // the S3's: EspIdfTools names the compiler after "espIdf.target")
        var tools = TargetTools.Read(Shipped.Load(board));

        Assert.Equal(WifiTools, tools.Wifi);
        // esptool is the boards' fallback (their flasher is esp-rom, ChipSharp's own), and one of the Wi-Fi build's tools
        Assert.Equal(["esp-clang"], tools.Needed(withEmulators: false));
        Assert.Equal(["esp-clang", "esptool"], tools.Needed(withEmulators: false, withWifi: false, withFallback: true));
        Assert.Equal(["esp-clang", .. WifiTools], tools.Needed(withEmulators: false, withWifi: true));
        Assert.Equal(["esp-clang", .. WifiTools], tools.Needed(withEmulators: false, withWifi: true, withFallback: true));
    }

    [Fact]
    public async Task The_flasher_writes_an_ESP32_ESP_IDF_app_with_its_bootloader_at_0x1000_and_its_partition_table()
    {
        // esptool a stand-in (no board, no port): the three files at the block's offsets, the ESP32's bootloader at 0x1000
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.7.0");
        var cp2102 = new SerialPortInfo("COM8", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);
        var flasher = new EsptoolFlasher(name => name == "CHIPSHARP_ESPTOOL" ? esptool.Path : null, () => [cp2102], _ => false);
        var board = Shipped.Load(EspIdfEsp32.DevKitC);
        var app = Write("WifiProto.bin", new EspImage
        {
            // chip id 0; segments in the ESP32's DROM (0x3F400000) and IROM (0x400D0000) windows, which only ESP-IDF's
            // bootloader maps
            ChipId = 0, Entry = 0x40081000,
            Segments = [new(0x3F400020, new byte[256]), new(0x3FFB0000, new byte[16]), new(0x400D0020, new byte[64])],
        }.Write());
        var bootloader = Write("WifiProto.bootloader.bin", new EspImage
        {
            ChipId = 0, Entry = 0x40080400, Segments = [new(0x3FFF0000, new byte[64]), new(0x40078000, new byte[64])],
        }.Write());
        var partitions = Write("WifiProto.partitions.bin", new byte[3072]);

        Assert.Equal([("0x1000", bootloader), ("0x8000", partitions), ("0x10000", app)], EsptoolFlasher.EspIdfFiles(app, board));
        await flasher.FlashAsync(app, board, new FlashOptions("COM8"), null, CancellationToken.None);

        Assert.Equal($"--chip esp32 -p COM8 -b 460800 write-flash 0x1000 {bootloader} 0x8000 {partitions} 0x10000 {app}",
            esptool.CommandLine);
    }

    // ---- chipsharp check ---------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Boards))]
    public void An_ESP32_board_lets_a_program_use_Wifi_through_its_ESP_IDF_build_with_everything_wave_1_has(string board)
    {
        // C's refusal of the ESP32 ("has a radio ... which ChipSharp does not drive yet") is gone: the board as loaded has the
        // block, so the check lets the program call Wifi (EspIdfRules.Lets), as on the S3 boards (EspIdfCheckTests)
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("wifi"));                  // the chip's own build still has no Wi-Fi

        var connects = WholeProgramPass.Check(Load(Connects), target);
        var everything = WholeProgramPass.Check(Load(WithWhatItHas), target);

        Assert.True(connects.IsSupported, connects.Summary);
        Assert.True(everything.IsSupported, everything.Summary);
        Assert.DoesNotContain(connects.Groups, group => group.Line.Contains("Wifi", StringComparison.Ordinal));
    }

    [Fact]
    public void In_a_Wifi_program_on_the_ESP32_the_DAC_passes_the_check_as_without_Wifi_since_its_ESP_IDF_build_has_it()
    {
        // the ESP32's own kind (the S3 has no DAC): its block turned "dac" off until Wi-Fi wave 2's E2a brought it
        // (src/ChipSharp.Runtime.EspIdf/espidf_dac.c; EspIdfAnalogE2aTests), so a Wifi program now has it, as the
        // freestanding build does
        var target = Shipped.Load(EspIdfEsp32.DevKitC);
        const string Dac = "Dac.Output(25); Dac.Write(25, 128);";

        var wifi = WholeProgramPass.Check(Load(Program(Dac + " Wifi.Connect(\"MyNetwork\", \"password\");")), target);
        var freestanding = WholeProgramPass.Check(Load(Program(Dac)), target);

        Assert.True(wifi.IsSupported, wifi.Summary);
        Assert.True(freestanding.IsSupported, freestanding.Summary);
        Assert.True(HardwareContract.Has(EspIdfBuild.On(target, [EspIdfBuild.Wifi]), "dac"));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(13, false)]
    [InlineData(27, false)]
    [InlineData(26, false)]
    [InlineData(36, true)]
    [InlineData(39, true)]
    [InlineData(32, true)]
    [InlineData(35, true)]
    public void ADC2s_pins_are_refused_while_Wifi_is_on_where_the_ESP32s_ESP_IDF_build_has_the_ADC(int pin, bool adc1)
    {
        // the shipped DevKitC, whose ESP-IDF build has the ADC since Wi-Fi wave 2's E2a (a test board said so before): ADC2
        // is the radio's while Wi-Fi is on (the block's "adc2"; the ESP32 datasheet: ADC2 "cannot be used" with Wi-Fi;
        // ESP-IDF's adc_oneshot.rst, "Hardware Limitations"); the DevKitC's analog pins (its "pinFunctions.adc"): ADC1's 36,
        // 39, 32-35, ADC2's 4, 13, 14, 27, 25, 26
        var target = Shipped.Load(EspIdfEsp32.DevKitC);

        var wifi = WholeProgramPass.Check(Load(Program($"Console.WriteLine(Adc.Read({pin})); Wifi.Connect(\"MyNetwork\", \"password\");")),
            target);
        var freestanding = WholeProgramPass.Check(Load(Program($"Console.WriteLine(Adc.Read({pin}));")), target);

        Assert.True(freestanding.IsSupported, freestanding.Summary);
        if (adc1)
        {
            Assert.True(wifi.IsSupported, wifi.Summary);
            return;
        }

        Assert.False(wifi.IsSupported);
        var line = Assert.Single(wifi.Groups, group => group.Line.Contains("ADC2", StringComparison.Ordinal)).Line;
        Assert.Contains($"GPIO {pin}", line, StringComparison.Ordinal);
        Assert.Matches("Wi-?Fi", line);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void Every_guard_the_ESP32s_ESP_IDF_build_turns_off_is_one_the_check_refuses(string board)
    {
        // C's guard test (EspIdfCheckTests) for the ESP32, whose freestanding build has more than the S3's (the DAC,
        // Uart.Close and DetectBaud): a guard the board has and its ESP-IDF build does not must be one EspIdfRules refuses,
        // or a program would pass the check and fail ESP-IDF's link
        var target = Shipped.Load(board);
        var variant = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        var off = HardwareContract.Functions
            .Where(function => function.Guard is { } guard && !guard.StartsWith("interrupts.", StringComparison.Ordinal)
                && HardwareContract.Has(target, guard) && !HardwareContract.Has(variant, guard))
            .Select(function => function.Guard!).Distinct().Order(StringComparer.Ordinal).ToList();

        Assert.NotEmpty(off);
        Assert.All(off, guard => Assert.Contains(guard, EspIdfRules.Capabilities));
        Assert.True(HardwareContract.Has(variant, "wifi"));
    }

    // ---- the build ---------------------------------------------------------------------------------------------------

    [XtensaFact] // esp-clang only
    public void A_program_without_Wifi_on_the_ESP32_is_the_freestanding_build_as_before_and_its_build_line_says_so()
    {
        // the switch (the handoff, 2.1) leaves every program that reaches no ESP-IDF feature as it was (section 7's
        // byte-identical proof is the coordinator's script); its build line now says which build, as on the S3
        var folder = Path.Combine(_scratch, "Blink");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Blink.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["using ChipSharp.Hardware;\n\nPin.Output(2);\nPin.Toggle(2);\nTiming.DelayMilliseconds(1);\n"],
            [PicoBuild.HardwareAssembly], "Blink"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = EspIdfEsp32.DevKitC,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        Assert.Equal("esp32-devkitc: the freestanding build, as the program uses no ESP-IDF feature (the CPU at 40 MHz)", result.BuildLine);
        Assert.Null(result.Memory.EspIdf);
        Assert.Equal("clang", result.Target.Toolchain);
    }

    [EspIdfTheory]
    [MemberData(nameof(Boards))]
    public async Task A_Wifi_program_on_each_ESP32_board_boots_in_QEMU_esp32_joins_over_open_eth_with_slirps_address_and_leaves(
        string board)
    {
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Console.WriteLine("before: " + Wifi.IsConnected + " " + Wifi.Address);
            Console.WriteLine("Connect: " + Wifi.Connect("ChipSharpNet", "password123", 15_000) + ", IsConnected " +
                Wifi.IsConnected + ", Address " + Wifi.Address);
            Wifi.Disconnect();
            Console.WriteLine("Disconnect: IsConnected " + Wifi.IsConnected + ", Address " + Wifi.Address);
            """, Path.Combine(_scratch, "Joins"), board, "openeth", "Joins");

        var cam = board == EspIdfEsp32.Cam;
        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: true, milliseconds: 30_000));

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal($"start\r\nbefore: False 0.0.0.0\r\nConnect: True, IsConnected True, Address {SlirpAddress}\r\n" +
            "Disconnect: IsConnected False, Address 0.0.0.0\r\n", Printed(run, "start"));
        Assert.DoesNotContain("Guru Meditation", All(run), StringComparison.Ordinal);

        // an ESP-IDF app for the board as loaded (its name stays), its line saying so, in the openeth budget of the S3's
        // (the handoff, 9: at most 360 KB); the ESP32-CAM's with its PSRAM's code and the cache workaround (E3: some 53 KB
        // more) within 420 KB
        Assert.Equal($"{board}-openeth: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)", build.BuildLine);
        Assert.IsType<EspIdfSizes>(build.Memory.EspIdf);
        var size = new FileInfo(build.OutputPath).Length;
        var budget = cam ? 420 : 360;
        Assert.True(size <= budget * 1024, $"the app image is {size:N0} bytes, over {budget} KB");
    }

    [EspIdfFact]
    public void A_Wifi_program_on_the_ESP32s_radio_builds_within_850_KB_and_its_static_RAM_fits()
    {
        // the network a user gets, "wifi" (QEMU cannot run the radio: built, not booted); the S3's budget (the handoff, 9:
        // 850 KB at ESP-IDF's defaults); the ESP32 has less internal RAM than the S3 (DRAM 320 KB in all, ESP-IDF's
        // dram0_0_seg less than that), so its static RAM with the 64 KB heap and 16 KB stack must still fit
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            if (Wifi.Connect("MyNetwork", "password"))
            {
                Console.WriteLine(Wifi.Address);
            }

            Wifi.Disconnect();
            """, Path.Combine(_scratch, "Radio"), EspIdfEsp32.DevKitC, "wifi", "Radio");

        var size = new FileInfo(build.OutputPath).Length;
        Assert.True(size <= 850 * 1024, $"the app image is {size:N0} bytes, over 850 KB");
        var sizes = Assert.IsType<EspIdfSizes>(build.Memory.EspIdf);
        Assert.True(sizes.Ram <= sizes.RamTotal, sizes.Text);
    }

    // ---- the runtime on the ESP32: piece B's programs (EspIdfRuntimeQemuTests), the same expected text --------------

    [EspIdfFact]
    public async Task On_the_ESP32_Console_WriteLine_ends_each_line_with_one_CR_LF_and_Console_Write_sends_its_bytes_as_they_are()
    {
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Console.WriteLine("one");
            Console.Write("two\nthree\r\n");
            Console.Write('x');
            Console.WriteLine();
            Console.WriteLine(42);
            Console.WriteLine("é ☕");
            Console.WriteLine("end");
            """, "ConsoleOut");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var printed = Printed(run, "start");
        Assert.Equal("start\r\none\r\ntwo\nthree\r\nx\r\n42\r\né ☕\r\nend\r\n", printed);
        Assert.DoesNotContain("\r\r\n", printed, StringComparison.Ordinal);
    }

    [EspIdfFact]
    public async Task On_the_ESP32_Console_ReadLine_and_Read_take_what_UART0_receives_byte_for_byte()
    {
        // UART0 is the console of the DevKitC's USB bridge (GPIO 1 and 3), ESP-IDF's console there too
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("ready");
            var line = Console.ReadLine();
            Console.WriteLine("got: " + line);
            Console.WriteLine(Console.Read() + " " + Console.Read());
            """, "ConsoleIn", sends: [new QemuSend(0, Encoding.UTF8.GetBytes("héllo\r\nab"), 1500)]);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready\r\ngot: héllo\r\n97 98\r\n", Printed(run, "ready"));
    }

    [EspIdfFact]
    public async Task On_the_ESP32_delays_take_what_they_ask_and_the_clock_starts_at_2000_and_counts_as_on_the_S3()
    {
        // B's two programs (delays; the clock) in one: Stopwatch is esp_timer's microseconds (TIMG0's LAC timer, ESP-IDF's),
        // FreeRTOS at 1 kHz so that 1 ms is 1 ms, no delay shorter than asked, Clock.Start sets the time
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {DateTime.Now.Kind} {DateTime.UtcNow.Kind}");
            var t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < 100; i++)
            {
                Timing.DelayMilliseconds(1);
            }

            var t1 = Stopwatch.GetTimestamp();
            var shortest = long.MaxValue;
            for (var i = 0; i < 20; i++)
            {
                var s = Stopwatch.GetTimestamp();
                Timing.DelayMilliseconds(1);
                var e = Stopwatch.GetTimestamp() - s;
                if (e < shortest)
                {
                    shortest = e;
                }
            }

            var t2 = Stopwatch.GetTimestamp();
            Timing.DelayMicroseconds(250);
            var t3 = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(200);
            var t4 = Stopwatch.GetTimestamp();
            Clock.Start(new DateTime(2026, 11, 27, 18, 0, 0));
            var ticks = Environment.TickCount64;
            Timing.DelayMilliseconds(1500);
            Console.WriteLine("frequency " + Stopwatch.Frequency);
            Console.WriteLine("100 x 1 ms " + (t1 - t0));
            Console.WriteLine("shortest 1 ms " + shortest);
            Console.WriteLine("250 us " + (t3 - t2));
            Console.WriteLine("200 ms " + (t4 - t3));
            Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine("ticks " + (Environment.TickCount64 - ticks));
            """, "DelaysClock");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Matches(@"^2000-01-01 00:00:0\d Local Utc$", lines[1]);
        Assert.Equal("frequency 1000000", lines[2]);
        Assert.InRange(Number(lines[3], "100 x 1 ms "), 100_000, 200_000);
        Assert.InRange(Number(lines[4], "shortest 1 ms "), 1_000, 2_000);
        Assert.InRange(Number(lines[5], "250 us "), 250, 999);
        Assert.InRange(Number(lines[6], "200 ms "), 200_000, 205_000);
        Assert.Equal("2026-11-27 18:00:01", lines[7]);
        Assert.InRange(Number(lines[8], "ticks "), 1500, 1510);
    }

    [EspIdfFact]
    public async Task On_the_ESP32_the_timer_event_runs_on_the_APP_CPU_so_Interrupts_Off_holds_it_off_until_Restore()
    {
        // B's program: the timer's interrupt allocated from the program's task on core 1; were it on core 0, the count would
        // go on while core 1's interrupts are off
        var run = await RunAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Timing.EveryMilliseconds(20);
            Timing.DelayMilliseconds(205);
            Timing.Stop();
            Console.WriteLine("ticks: " + Ticks.Count);

            Ticks.Count = 0;
            Timing.AfterMilliseconds(30);
            Timing.DelayMilliseconds(100);
            Console.WriteLine("once: " + Ticks.Count);

            Ticks.Count = 0;
            Timing.EveryMilliseconds(1);
            Timing.DelayMilliseconds(10);
            var state = Interrupts.Off();
            var held = Ticks.Count;
            var t = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - t < 20_000)
            {
            }

            var still = Ticks.Count;
            Interrupts.Restore(state);
            Timing.DelayMilliseconds(10);
            Timing.Stop();
            Console.WriteLine("held: " + (held > 0 && held == still) + ", again: " + (Ticks.Count > still));

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, "TimerEvent");

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nticks: 10\r\nonce: 1\r\nheld: True, again: True\r\n", Printed(run, "start"));
    }

    [EspIdfFact]
    public async Task The_pin_event_is_routed_to_the_APP_CPU_in_the_interrupt_matrix_as_QEMUs_trace_shows()
    {
        // QEMU models no GPIO input (QemuModelTests), so the event is seen set up: GPIO_PIN5_REG (0x3FF4409C) with INT_ENA's
        // APP CPU bit (bit 13; its PRO CPU bit is 15: the ESP32's esp32_registers.h, GPIO_PIN5_INT_ENA at 13, "bit0: APP
        // CPU interrupt enable ... bit3: PRO CPU"), the GPIO source (ETS_GPIO_INTR_SOURCE, 22: soc/esp32 interrupts.h)
        // routed to a CPU interrupt in the APP CPU's matrix (DPORT_APP_GPIO_INTERRUPT_MAP_REG, 0x3FF00270), never the PRO
        // CPU's (DPORT_PRO_GPIO_INTERRUPT_MAP_REG, 0x3FF0015C), which keeps ETS_INVALID_INUM, 6 (soc/esp32 soc.h; cpu_start.c's
        // core_intr_matrix_clear writes it for every source)
        var folder = Path.Combine(_scratch, "qemu");
        var run = await RunAsync("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Pin.Output(4);
            Pin.Write(4, true);
            Pin.Input(5, Pull.Up);
            Pin.WatchRising(5);
            Console.WriteLine("watching");
            Timing.DelayMilliseconds(20);
            Pin.Unwatch(5);
            Console.WriteLine("done");

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(4);
            """, "PinEvent", trace: ["memory_region_ops_write"], folder: folder);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nwatching\r\ndone\r\n", Printed(run, "start"));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x3FF4409C && (w.Value & (1u << 13)) != 0 && (w.Value & (1u << 15)) == 0);
        Assert.Contains(writes, w => w.Address == 0x3FF00270 && w.Value is not 6 and < 32);
        Assert.All(writes.Where(w => w.Address == 0x3FF0015C), w => Assert.Equal(6u, w.Value));
    }

    [EspIdfFact]
    public async Task TIMG0_stays_ESP_IDFs_so_esp_timer_and_the_programs_timer_event_count_the_same_second_while_Wifi_joins()
    {
        // TIMG0 is ESP-IDF's on the ESP32 (esp_timer's LAC timer, the task watchdog's MWDT0: see the class): were the glue to
        // program TIMG0's timer 1 as the freestanding runtime does, esp_timer (Stopwatch, lwIP's and DHCP's timeouts) or the
        // watchdog would break. The timer event at 1 kHz while Connect runs over open_eth, then a second of both
        var build = EspIdfEsp32.Build("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Timing.EveryMilliseconds(1);
            var joined = Wifi.Connect("ChipSharpNet", "password123", 15_000);
            var address = Wifi.Address;
            var before = Ticks.Count;
            var t1 = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(1000);
            var t2 = Stopwatch.GetTimestamp();
            var counted = Ticks.Count - before;
            Timing.Stop();
            Wifi.Disconnect();
            Console.WriteLine("joined " + joined + " " + address);
            Console.WriteLine("second " + (t2 - t1));
            Console.WriteLine("ticks " + counted);

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, Path.Combine(_scratch, "Timg0"), EspIdfEsp32.DevKitC, "openeth", "Timg0");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: true, milliseconds: 30_000));

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Lines(Printed(run, "start"));
        Assert.Equal($"joined True {SlirpAddress}", lines[1]);
        Assert.InRange(Number(lines[2], "second "), 1_000_000, 1_010_000);
        Assert.InRange(Number(lines[3], "ticks "), 990, 1002);
        Assert.DoesNotContain("task_wdt", All(run), StringComparison.Ordinal);
    }

    /// <summary>B's failure programs (EspIdfRuntimeQemuTests.Failures), each reaching Wifi in its Main: what each prints first, and .NET's words.</summary>
    private static readonly Dictionary<string, (string Source, string Printed, string Message)> Failures = new(StringComparer.Ordinal)
    {
        ["index"] = ("""
            using System;
            class Program
            {
                static int[] values = { 1, 2, 3 };
                static int At(int i) => values[i];
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(At(2));
                    Console.WriteLine(At(3));
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n3\r\n", "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array."),
        ["null"] = ("""
            using System;
            class Node
            {
                public int Value;
            }

            class Program
            {
                static Node empty;
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(empty.Value);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n", "Unhandled exception. System.NullReferenceException: Object reference not set to an instance of an object."),
        ["divide"] = ("""
            using System;
            class Program
            {
                static int zero;
                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(7 / zero);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n", "Unhandled exception. System.DivideByZeroException: Attempted to divide by zero."),
        ["throw"] = ("""
            using System;
            class Program
            {
                static void Check(int value)
                {
                    if (value > 2) throw new InvalidOperationException("too big: " + value);
                    Console.WriteLine(value);
                }

                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    for (int i = 0; i < 5; i++) Check(i);
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n0\r\n1\r\n2\r\n", "Unhandled exception. System.InvalidOperationException: too big: 3"),
        ["stack"] = ("""
            using System;
            class Program
            {
                static int Down(int n)
                {
                    if (n == 0) return 0;
                    int r = Down(n - 1);
                    return r * r % 7 + n;
                }

                static void Main()
                {
                    _ = ChipSharp.Hardware.Wifi.IsConnected;
                    Console.WriteLine("before");
                    Console.WriteLine(Down(10));
                    Console.WriteLine(Down(1_000_000_000));
                    Console.WriteLine("after");
                }
            }
            """, "before\r\n12\r\n", "Stack overflow."),
    };

    [EspIdfTheory]
    [InlineData("index")]
    [InlineData("null")]
    [InlineData("divide")]
    [InlineData("throw")]
    [InlineData("stack")]
    public async Task On_the_ESP32_a_failure_says_dotnets_words_and_stops_at_its_failure_stop_with_no_panic_and_no_reboot(string failure)
    {
        var (source, printed, message) = Failures[failure];

        var run = await RunAsync(source, "Failure_" + failure);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal(printed + message + "\r\n", Printed(run, "before"));
        var all = All(run);
        Assert.DoesNotContain("Guru Meditation", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Backtrace:", all, StringComparison.Ordinal);
        Assert.DoesNotContain("abort()", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Rebooting", all, StringComparison.Ordinal);
    }

    [EspIdfFact]
    public async Task On_the_ESP32_the_collector_keeps_what_the_stack_holds_while_ESP_IDFs_tasks_and_the_timer_event_run()
    {
        // B's churn (the prototype's Program.cs, twenty collections more, the timer event every millisecond, a Connect on no
        // network between): the stack scan of the ESP32's windowed registers (xthal_window_spill, as on the S3)
        var run = await RunAsync("""
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Timing.EveryMilliseconds(1);
            var keep = new List<string>();
            for (var i = 0; i < 20; i++)
            {
                keep.Add("keep " + i);
            }

            var churn = Churn(3000);
            Console.WriteLine("churned " + churn + ", keep[7] = " + keep[7] + ", keep[19] = " + keep[19]);
            for (var i = 0; i < 20; i++)
            {
                GC.Collect();
                Timing.DelayMilliseconds(1);
            }

            var connected = Wifi.Connect("ChipSharpNet", "password123", 500);
            churn = Churn(3000);
            var sum = 0;
            foreach (var s in keep)
            {
                sum += s.Length;
            }

            Timing.Stop();
            Console.WriteLine("after: churned " + churn + ", keep total length " + sum + ", connected " + connected +
                ", ticks " + (Ticks.Count > 20));

            static int Churn(int rounds)
            {
                var total = 0;
                for (var i = 0; i < rounds; i++)
                {
                    var text = "round " + i + " of " + rounds;
                    var parts = new List<string> { text, text + "!", i.ToString() };
                    total += parts[1].Length;
                }

                return total;
            }

            static class Ticks
            {
                public static volatile int Count;

                [Interrupt(Event.Timer)]
                static void Tick() => Count++;
            }
            """, "Churn", milliseconds: 30_000);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nchurned 55890, keep[7] = keep 7, keep[19] = keep 19\r\n" +
            "after: churned 55890, keep total length 130, connected False, ticks True\r\n", Printed(run, "start"));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    /// <summary>A program that uses each of Wifi's members once (EspIdfCheckTests' Connects).</summary>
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

    /// <summary>
    /// EspIdfCheckTests' WithWhatItHas, on pins both ESP32 boards leave a program (4 and 13: the DevKitC's and the
    /// ESP32-CAM's "pinFunctions.pin" and "pinEvent"): pins, delays, the clock, the timer and pin events, Interrupts.Off,
    /// the console both ways, the heap, try/catch.
    /// </summary>
    private const string WithWhatItHas = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int ticks;

            static void Main()
            {
                Pin.Output(4);
                Pin.Input(13, Pull.Up);
                Pin.WatchRising(13);
                Timing.EveryMilliseconds(10);
                var started = Stopwatch.GetTimestamp();
                if (Wifi.Connect("MyNetwork", "password", 10_000))
                {
                    Console.WriteLine("connected: " + Wifi.Address);
                }

                try
                {
                    var values = new int[2];
                    Console.WriteLine(values[Console.Read()]);
                }
                catch (IndexOutOfRangeException e)
                {
                    Console.WriteLine(e.Message);
                }

                var state = Interrupts.Off();
                Interrupts.Restore(state);
                Timing.DelayMilliseconds(1);
                Console.WriteLine(DateTime.Now.Second + " " + Stopwatch.GetElapsedTime(started).TotalMilliseconds + " " + ticks);
                Wifi.Disconnect();
            }

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(4);
        }
        """;

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Hardware, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "EspIdfEsp32Check"), "EspIdfEsp32Check.dll");

    /// <summary><paramref name="source"/> built for the DevKitC's test board of <paramref name="network"/> and booted in QEMU esp32.</summary>
    private async Task<QemuRun> RunAsync(string source, string name, string network = "none", bool nic = false,
        double milliseconds = 10_000, IReadOnlyList<QemuSend>? sends = null, IReadOnlyList<string>? trace = null,
        string? folder = null)
    {
        var build = EspIdfEsp32.Build(source, Path.Combine(_scratch, name), EspIdfEsp32.DevKitC, network, name);
        return await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic, milliseconds) with
        {
            Sends = sends ?? [],
            Trace = trace ?? [],
            Folder = folder,
        });
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_scratch, "program", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>
    /// What the program printed: UART0's bytes from the first <paramref name="first"/> on, without ESP-IDF's own log lines
    /// (esp_log's "L (time) tag: text"; open_eth's "E (...) esp_eth: ... mac filter not supported" at each start and stop).
    /// </summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = All(run);
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{first}' is not on UART0:\n{run}");
        return IdfLogLine.Replace(all[start..], "");
    }

    /// <summary>Everything UART0 sent, the boot's and the program's.</summary>
    private static string All(QemuRun run) => Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());

    private static readonly Regex IdfLogLine = new(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline);

    private static string[] Lines(string printed) => printed.Split("\r\n");

    private static long Number(string line, string label)
    {
        Assert.StartsWith(label, line, StringComparison.Ordinal);
        return long.Parse(line[label.Length..], CultureInfo.InvariantCulture);
    }

    /// <summary>The 32-bit writes of QEMU's trace (memory_region_ops_write) in the folder's qemu.log.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine.Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    private static readonly Regex WriteLine = new(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b");
}

/// <summary>
/// The classic ESP32's ESP-IDF builds in the tests (Wi-Fi wave 2, D1), as <see cref="EspIdfTestBuild"/> is the S3's: test
/// boards that inherit esp32-devkitc and esp32-cam, one for each network ("esp32-devkitc-openeth", "esp32-cam-none", ...:
/// <c>"espIdf": { "network": ... }</c>, the chip's block deep-merged), a build through the whole pipeline, and how to boot
/// the result in QEMU's esp32 machine: its merged flash image (the bootloader at 0x1000, the table at 0x8000, the app at
/// 0x10000), its ELF for the glue's stops, open_eth when asked. The boards do not say <c>"wifi": true</c> themselves, so
/// the check takes a Wifi program through the chip's block, as for a user's board. ESP-IDF's own <c>idf.py qemu</c> also
/// passes revision-3 eFuses, wdt_disable on the timer groups and -m 4M (tools/idf_py_actions/qemu_ext.py lines 55-67,
/// 296-303); ESP-IDF v6.1.1 boots revision 0 by default (CONFIG_ESP32_REV_MIN_0: esp_hw_support/port/esp32/
/// Kconfig.hw_support line 3), QEMU's own eFuses, and <see cref="QemuOptions.Efuse"/> takes
/// <see cref="QemuOptions.Esp32Revision3Efuse"/> should a run need it.
/// </summary>
internal static class EspIdfEsp32
{
    /// <summary>The ESP32-DevKitC.</summary>
    public const string DevKitC = "esp32-devkitc";

    /// <summary>The ESP32-CAM, whose board inherits the chip and so its "espIdf" block.</summary>
    public const string Cam = "esp32-cam";

    private static readonly Lazy<string> Folder = new(WriteTargets);

    /// <summary>The shipped targets and the test boards, written once for the tests' process.</summary>
    public static string TargetsFolder => Folder.Value;

    /// <summary>The test board of <paramref name="parent"/> (esp32-devkitc or esp32-cam) for <paramref name="network"/>.</summary>
    public static string Board(string parent = DevKitC, string network = "openeth") =>
        (parent is DevKitC or Cam) && EspIdfBuild.Networks.Contains(network)
            ? $"{parent}-{network}"
            : throw new ArgumentException($"No ESP32 test board for '{parent}' on '{network}'.", nameof(parent));

    /// <summary>
    /// Compiles <paramref name="source"/> (C# with ChipSharp.Hardware) as <paramref name="name"/>.dll in
    /// <paramref name="folder"/> and builds it for the test board of <paramref name="parent"/> and <paramref name="network"/>
    /// into <paramref name="folder"/>\out, the ELF kept beside the images, in its turn among the builds of that board's
    /// configuration (<see cref="EspIdfBuildTurns"/>).
    /// </summary>
    public static BuildResult Build(string source, string folder, string parent = DevKitC, string network = "openeth",
        string name = "Program", IReadOnlyList<string>? libraries = null)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, .. libraries ?? []], name));
        EspIdfTestBuild.CopyBeside(folder, libraries);
        var board = Board(parent, network);
        BuildResult Run() => ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = TargetsFolder,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });

        // in its turn among the builds of the test boards' kept folder, as the S3's (EspIdfTestBuild.BuildDll): the ESP32's
        // corpus is 159 programs of one configuration (EspIdfConformanceTests)
        return EspIdfBuildTurns.Take(board, EspIdfBuildTurns.ShapeOf(dll, new TargetLoader(TargetsFolder).Load(board)), Run);
    }

    /// <summary>
    /// How to boot <paramref name="result"/> in QEMU's esp32 machine, as <see cref="EspIdfTestBuild.Options"/> does the S3's;
    /// an app of the ESP32-CAM with the board's 4 MB of PSRAM (QEMU's -m 4M): ESP-IDF brings it up at start-up since Wi-Fi
    /// wave 2's E3 (the heap is there) and stops at "Failed to init external RAM!" without it, as the board would.
    /// </summary>
    public static QemuOptions Options(BuildResult result, bool nic = true, double milliseconds = 20_000) => new()
    {
        Machine = QemuMachine.Esp32,
        PsramMegabytes = result.Memory.HeapInPsram ? 4 : null,
        Flash = EspIdfTestBuild.MergedImage(result),
        Symbols = EspIdfTestBuild.Elf(result),
        EspIdf = true,
        Nic = nic,
        Milliseconds = milliseconds,
        BootMilliseconds = 5_000,
        WallClock = TimeSpan.FromMinutes(5),
    };

    private static string WriteTargets()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "esp-idf-esp32-targets-" + Guid.NewGuid().ToString("N"));
        return TargetFiles.WithShipped(folder, [.. ((string[])[DevKitC, Cam]).SelectMany(parent => EspIdfBuild.Networks.Select(network =>
            (Board(parent, network), $$"""{ "inherits": "{{parent}}", "espIdf": { "network": "{{network}}" } }""")))]);
    }
}
