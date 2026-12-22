using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Contract;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The ESP-IDF toolchain (src/ChipSharp.Toolchain.EspIdf): the project it generates (EspIdfProject.cs: where the runtime's
/// glue goes, the component's CMakeLists.txt, main.c, sdkconfig.defaults, the partition table, the header that declares the
/// glue's symbols), the objects' names, the configuration's key; and the whole pipeline with ESP-IDF where it is here:
/// the Wi-Fi prototype's program built for the DevKitC-1 as an ESP-IDF app and booted in QEMU (its lines, the address
/// from QEMU's DHCP, the collections' checks), the same program without Wifi built freestanding as before, a second
/// program only linked again, the memory report, the Wi-Fi network's build within its budget.
/// </summary>
public sealed class EspIdfToolchainTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static TargetDescription DevKitC() => EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);

    /// <summary>
    /// The Wi-Fi prototype's program (D:\Projects\Embedded\ChipSharp-research\wifi-prototype\program\Program.cs): strings
    /// and lists through many collections around Wifi.Connect, IsConnected, Address and Disconnect; the objects only the
    /// stack holds must survive them (the Wi-Fi study, section 7).
    /// </summary>
    internal const string Prototype = """
        using System;
        using System.Collections.Generic;
        using ChipSharp.Hardware;

        Console.WriteLine("ChipSharp program in an ESP-IDF task");

        var keep = new List<string>();
        for (var i = 0; i < 20; i++)
        {
            keep.Add("keep " + i);
        }

        var churn = Churn(3000);
        Console.WriteLine("churned " + churn + " (expect 55890), keep[7] = " + keep[7] + ", keep[19] = " + keep[19]);

        var ok = Wifi.Connect("ChipSharpNet", "password123", 15_000);
        Console.WriteLine("Wifi.Connect: " + ok + ", IsConnected " + Wifi.IsConnected + ", Address " + Wifi.Address);

        churn = Churn(3000);
        var sum = 0;
        foreach (var s in keep)
        {
            sum += s.Length;
        }

        Console.WriteLine("after Connect: churned " + churn + " (expect 55890), keep total length " + sum + " (expect 130)");
        Wifi.Disconnect();
        Console.WriteLine("Disconnect: IsConnected " + Wifi.IsConnected + ", Address " + Wifi.Address);
        Console.WriteLine("done");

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
        """;

    [Fact]
    public void A_glue_C_file_goes_in_the_component_and_a_header_in_its_include_folder()
    {
        Assert.Equal("components/chipsharp/espidf_xtensa.c", EspIdfProject.PathOf(new GeneratedFile("espidf_xtensa.c", "")));
        Assert.Equal("components/chipsharp/include/espidf_wifi.h", EspIdfProject.PathOf(new GeneratedFile("espidf_wifi.h", "")));
        Assert.Equal("The ESP-IDF glue's file 'sdkconfig.wifi' is neither C (.c) nor a header (.h).",
            Assert.Throws<ChipSharpException>(() => EspIdfProject.PathOf(new GeneratedFile("sdkconfig.wifi", ""))).Message);
        Assert.Throws<ChipSharpException>(() => EspIdfProject.PathOf(new GeneratedFile("sub/espidf.c", "")));
    }

    [Fact]
    public void The_component_requires_the_features_components_and_esp_eth_for_QEMUs_network()
    {
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash"], EspIdfProject.Requires([EspIdfBuild.Wifi], "wifi"));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash"], EspIdfProject.Requires([EspIdfBuild.Wifi], "none"));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "esp_eth"], EspIdfProject.Requires([EspIdfBuild.Wifi], "openeth"));
    }

    [Fact]
    public void The_components_CMakeLists_builds_the_glue_and_links_the_objects_as_they_are()
    {
        var text = EspIdfProject.ComponentCMakeLists(["espidf_xtensa.c", "espidf_wifi.c"],
            ["WifiProto.ll.o", "chipsharp_heap.c.o"], EspIdfProject.Requires([EspIdfBuild.Wifi], "openeth"), "openeth");
        var other = EspIdfProject.ComponentCMakeLists(["espidf_xtensa.c", "espidf_wifi.c"],
            ["Other.ll.o"], EspIdfProject.Requires([EspIdfBuild.Wifi], "openeth"), "openeth");

        Assert.Contains("idf_component_register(SRCS \"espidf_xtensa.c\" \"espidf_wifi.c\"\n", text, StringComparison.Ordinal);
        Assert.Contains("INCLUDE_DIRS \"include\"\n", text, StringComparison.Ordinal);
        Assert.Contains("REQUIRES esp_wifi esp_netif esp_event nvs_flash esp_eth\n", text, StringComparison.Ordinal);
        Assert.Contains("WHOLE_ARCHIVE)\n", text, StringComparison.Ordinal);
        Assert.Contains("target_compile_definitions(${COMPONENT_LIB} PRIVATE CHIPSHARP_ESP_IDF=1 CHIPSHARP_NET_openeth=1)\n", text,
            StringComparison.Ordinal);
        // the objects through a response file on the link line, and the link depends on their hash (the Wi-Fi gaps:
        // the file is the same for every set of objects, so another program is only linked again, no CMake run)
        Assert.Contains("target_link_libraries(${COMPONENT_LIB} INTERFACE \"-Wl,@../components/chipsharp/objects/objects.rsp\")\n",
            text, StringComparison.Ordinal);
        Assert.Contains("set_property(TARGET ${COMPONENT_LIB} APPEND PROPERTY INTERFACE_LINK_DEPENDS " +
            "\"${CMAKE_CURRENT_LIST_DIR}/objects/objects.stamp\")\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("WifiProto.ll.o", text, StringComparison.Ordinal);
        Assert.Equal(text, other);
        Assert.Equal("objects.rsp", EspIdfProject.ObjectsResponseFileName);
        Assert.Equal("objects.stamp", EspIdfProject.ObjectsStampFileName);
        Assert.Equal("../components/chipsharp/objects/WifiProto.ll.o\n../components/chipsharp/objects/chipsharp_heap.c.o\n",
            EspIdfProject.ObjectsResponse(["WifiProto.ll.o", "chipsharp_heap.c.o"]));

        // the stamp: a hash of the objects' names and bytes, which changes with either
        byte[][] bytes = [[1, 2, 3], [4]];
        var stamp = EspIdfProject.ObjectsStamp(["a.o", "b.o"], bytes);
        Assert.Matches("^[0-9a-f]{64}\n$", stamp);
        Assert.Equal(stamp, EspIdfProject.ObjectsStamp(["a.o", "b.o"], [[1, 2, 3], [4]]));
        Assert.NotEqual(stamp, EspIdfProject.ObjectsStamp(["a.o", "c.o"], bytes));
        Assert.NotEqual(stamp, EspIdfProject.ObjectsStamp(["a.o", "b.o"], [[1, 2, 3], [5]]));
    }

    [Fact]
    public void The_project_is_ESP_IDFs_with_a_minimal_build_and_main_starts_the_programs_task()
    {
        Assert.Contains("include($ENV{IDF_PATH}/tools/cmake/project.cmake)\n", EspIdfProject.ProjectCMakeLists(), StringComparison.Ordinal);
        Assert.Contains("idf_build_set_property(MINIMAL_BUILD ON)\n", EspIdfProject.ProjectCMakeLists(), StringComparison.Ordinal);
        Assert.EndsWith("project(chipsharp)\n", EspIdfProject.ProjectCMakeLists(), StringComparison.Ordinal);
        Assert.Equal("idf_component_register(SRCS \"main.c\" REQUIRES chipsharp)\n", EspIdfProject.MainCMakeLists());
        Assert.Contains("#include \"chipsharp_espidf.h\"\n", EspIdfProject.MainSource(), StringComparison.Ordinal);
        Assert.Contains("void app_main(void)\n{\n    chipsharp_start_task();\n}\n", EspIdfProject.MainSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void Sdkconfig_has_the_chip_the_flash_the_table_the_clock_a_quiet_log_and_a_halting_panic_then_the_runtimes_lines()
    {
        var lines = EspIdfProject.Sdkconfig(DevKitC(), ["CONFIG_FREERTOS_HZ=1000"]).Split('\n')
            .Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();

        Assert.Equal(
            [
                "CONFIG_IDF_TARGET=\"esp32s3\"", "CONFIG_ESPTOOLPY_FLASHSIZE_8MB=y", "CONFIG_PARTITION_TABLE_CUSTOM=y",
                "CONFIG_PARTITION_TABLE_CUSTOM_FILENAME=\"partitions.csv\"", "CONFIG_PARTITION_TABLE_OFFSET=0x8000",
                "CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ_160=y", "CONFIG_LOG_DEFAULT_LEVEL_WARN=y", "CONFIG_BOOTLOADER_LOG_LEVEL_WARN=y",
                "CONFIG_ESP_SYSTEM_PANIC_PRINT_HALT=y", "CONFIG_MBEDTLS_CERTIFICATE_BUNDLE=n", "CONFIG_APP_REPRODUCIBLE_BUILD=y",
                "CONFIG_FREERTOS_HZ=1000",
            ],
            lines);
    }

    /// <summary>Each name is a config symbol of ESP-IDF v6.1.1's Kconfig files, where that ESP-IDF is on this PC.</summary>
    [Fact]
    public void Sdkconfigs_names_are_ESP_IDFs()
    {
        var idf = DevKitC().Setting("espIdf.idf.folder")!;
        if (!Directory.Exists(Path.Combine(idf, "components")))
        {
            return; // no ESP-IDF here: the names were checked where it is (D:\Tools\esp-idf\esp-idf-v6.1.1)
        }

        // the components' Kconfig files and ESP-IDF's own at its root (the build's options: APP_REPRODUCIBLE_BUILD)
        var kconfig = string.Join('\n', Directory.GetFiles(Path.Combine(idf, "components"), "Kconfig*", SearchOption.AllDirectories)
            .Append(Path.Combine(idf, "Kconfig")).Select(File.ReadAllText));
        var names = EspIdfProject.Sdkconfig(DevKitC(), []).Split('\n')
            .Where(line => line.StartsWith("CONFIG_", StringComparison.Ordinal))
            .Select(line => line["CONFIG_".Length..line.IndexOf('=')])
            .Where(name => name != "IDF_TARGET") // set by the build system itself, not a Kconfig file of components/
            .ToList();
        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.Matches(new Regex($@"(?m)^\s*(menu)?config {name}\s*$"), kconfig));
    }

    [Fact]
    public void The_partition_table_has_nvs_and_phy_init_then_the_app_in_1536_KB_and_Storage_in_the_rest_of_the_flash()
    {
        var csv = EspIdfProject.Partitions(DevKitC()).Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#'));

        // the app's partition 1.5 MB, Storage's the rest (Wi-Fi wave 2's E3; the app had all of it before)
        Assert.Equal(
            [
                "nvs,      data, nvs,     0x9000,  0x6000,",
                "phy_init, data, phy,     0xf000,  0x1000,",
                "factory,  app,  factory, 0x10000, 0x180000,",
                "storage,  data, undefined, 0x190000, 0x670000,",
            ],
            csv);
    }

    [Fact]
    public void The_glue_header_and_the_contracts_header_declare_every_glue_symbol_and_the_task_start()
    {
        var header = EspIdfToolchain.GlueHeader;

        Assert.Contains("#include \"chipsharp_hardware.h\"", header, StringComparison.Ordinal);
        Assert.All([.. EspIdfBuild.GlueSymbols, EspIdfBuild.StartTaskSymbol], symbol => Assert.True(
            Declares(header, symbol) || Declares(HardwareHeader.Text, symbol), $"{symbol} is declared in neither header"));
        Assert.Equal(10, EspIdfBuild.GlueSymbols.Count);
    }

    [Fact]
    public void The_programs_object_has_one_name_so_that_another_program_is_only_linked_again()
    {
        Assert.Equal(["program.ll.o", "chipsharp_heap.c.o", "chipsharp_catch.c.o"],
            EspIdfToolchain.ObjectNames(["WifiProto.ll", "chipsharp_heap.c", "chipsharp_catch.c"]));
        Assert.Equal(["a.ll.o", "b.ll.o"], EspIdfToolchain.ObjectNames(["a.ll", "b.ll"]));
    }

    [Fact]
    public void Each_configuration_has_a_folder_of_its_own_and_the_glue_and_the_program_are_not_part_of_its_key()
    {
        var tools = new EspIdfTools(@"D:\idf", "6.1.1", @"D:\py\python.exe", @"D:\gcc\bin\xtensa-esp32s3-elf-gcc.exe",
            @"D:\cmake\bin\cmake.exe", @"D:\ninja\ninja.exe", @"D:\tools");
        var target = DevKitC();
        Dictionary<string, string> Project(string sdkconfig, string glue) => new()
        {
            ["CMakeLists.txt"] = EspIdfProject.ProjectCMakeLists(), ["sdkconfig.defaults"] = sdkconfig,
            ["partitions.csv"] = EspIdfProject.Partitions(target), ["components/chipsharp/espidf_xtensa.c"] = glue,
            ["components/chipsharp/CMakeLists.txt"] = glue,
        };

        var key = EspIdfToolchain.Key(tools, target, "openeth", [EspIdfBuild.Wifi], Project("A", "glue 1"));

        Assert.Matches("^[0-9a-f]{12}$", key);
        Assert.Equal(key, EspIdfToolchain.Key(tools, target, "openeth", [EspIdfBuild.Wifi], Project("A", "glue 2")));
        Assert.NotEqual(key, EspIdfToolchain.Key(tools, target, "openeth", [EspIdfBuild.Wifi], Project("B", "glue 1")));
        Assert.NotEqual(key, EspIdfToolchain.Key(tools, target, "wifi", [EspIdfBuild.Wifi], Project("A", "glue 1")));
        Assert.NotEqual(key, EspIdfToolchain.Key(tools with { Version = "6.1.2" }, target, "openeth", [EspIdfBuild.Wifi],
            Project("A", "glue 1")));
    }

    [Fact]
    public void The_tools_are_found_in_ESP_IDFs_tools_folder_beside_it_and_a_missing_one_says_how_to_get_it()
    {
        // an ESP-IDF tree and its tools as IDF_TOOLS_PATH lays them out, made of stand-ins
        var idf = Path.Combine(_scratch, "esp-idf", "esp-idf-v6.1.1");
        Directory.CreateDirectory(Path.Combine(idf, "tools", "cmake"));
        File.WriteAllText(Path.Combine(idf, "tools", "idf.py"), "");
        File.WriteAllText(Path.Combine(idf, "tools", "cmake", "project.cmake"), "");
        File.WriteAllText(Path.Combine(idf, "tools", "cmake", "version.cmake"),
            "set(IDF_VERSION_MAJOR 6)\nset(IDF_VERSION_MINOR 1)\nset(IDF_VERSION_PATCH 1)\n");
        File.WriteAllText(Path.Combine(idf, "tools", "tools.json"), """
            { "tools": [
              { "name": "xtensa-esp-elf", "export_paths": [["xtensa-esp-elf", "bin"]], "versions": [{ "name": "esp-15.2.0_20251204", "status": "recommended" }] },
              { "name": "cmake", "export_paths": [["bin"]], "versions": [{ "name": "4.0.3", "status": "recommended" }] },
              { "name": "ninja", "export_paths": [[""]], "versions": [{ "name": "1.12.1", "status": "recommended" }] } ] }
            """);
        var tools = Path.Combine(_scratch, "esp-idf", "tools");
        string Make(params string[] parts)
        {
            var path = Path.Combine([tools, .. parts]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
            return path;
        }

        var gcc = Make("tools", "xtensa-esp-elf", "esp-15.2.0_20251204", "xtensa-esp-elf", "bin", "xtensa-esp32s3-elf-gcc.exe");
        var cmake = Make("tools", "cmake", "4.0.3", "bin", "cmake.exe");
        var python = Make("python_env", "idf6.1_py3.12_env", "Scripts", "python.exe");
        Make("python_env", "idf6.1_py3.12_env", "pyvenv.cfg");
        var board = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);
        var environment = new Dictionary<string, string?>
        {
            ["CHIPSHARP_ESP_IDF"] = idf, ["CHIPSHARP_TOOLS"] = Path.Combine(_scratch, "setup-tools"), ["PATH"] = @"C:\Windows",
        };

        var missing = Assert.Throws<ChipSharpException>(() => EspIdfTools.Find(board, name => environment.GetValueOrDefault(name)));
        Assert.StartsWith($"Ninja (ninja.exe) was not found (looked in '{Path.Combine(tools, "tools", "ninja", "1.12.1")}' and in " +
            $"'{Path.Combine(_scratch, "setup-tools", "ninja-*")}' (chipsharp setup's)).", missing.Message);
        Assert.EndsWith("chipsharp setup -t esp32s3-devkitc --with-wifi installs it and its tools.", missing.Message);

        var ninja = Make("tools", "ninja", "1.12.1", "ninja.exe");
        var found = EspIdfTools.Find(board, name => environment.GetValueOrDefault(name));

        Assert.Equal(new EspIdfTools(idf, "6.1.1", python, gcc, cmake, ninja, tools), found);
        var variables = found.Variables(name => environment.GetValueOrDefault(name));
        Assert.Equal((idf, tools, Path.Combine(tools, "python_env", "idf6.1_py3.12_env"), "6.1", "0", "1"),
            (variables["IDF_PATH"], variables["IDF_TOOLS_PATH"], variables["IDF_PYTHON_ENV_PATH"], variables["ESP_IDF_VERSION"],
             variables["IDF_COMPONENT_MANAGER"], variables["IDF_SKIP_CHECK_SUBMODULES"]));
        Assert.Equal(string.Join(Path.PathSeparator, Path.GetDirectoryName(gcc), Path.GetDirectoryName(cmake), Path.GetDirectoryName(ninja),
            Path.GetDirectoryName(python), @"C:\Windows"), variables["PATH"]);

        // another version of ESP-IDF than the chip file's is refused
        File.WriteAllText(Path.Combine(idf, "tools", "cmake", "version.cmake"),
            "set(IDF_VERSION_MAJOR 6)\nset(IDF_VERSION_MINOR 0)\nset(IDF_VERSION_PATCH 0)\n");
        Assert.StartsWith($"ESP-IDF at '{idf}' is version 6.0.0; ChipSharp builds a program that uses Wifi, Ble, EspNow, " +
            "ThreadNetwork, Zigbee or Ethernet on 'esp32s3-devkitc' with ESP-IDF 6.1.1", Assert.Throws<ChipSharpException>(() => EspIdfTools.Find(board, name => environment.GetValueOrDefault(name))).Message);
    }

    /// <summary>
    /// The Wi-Fi prototype's program builds for the DevKitC-1 (its test board with QEMU's network) as an ESP-IDF app and runs
    /// in QEMU: every line, the address QEMU's DHCP gave, and the collections' checks (55890, 130) on both sides of Connect.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public async Task The_prototypes_program_builds_as_an_ESP_IDF_app_and_runs_in_QEMU_with_the_address_of_QEMUs_DHCP()
    {
        var result = EspIdfTestBuild.Build(Prototype, _scratch, "openeth", "WifiProto");

        Assert.Equal("esp32s3-devkitc-openeth: an ESP-IDF 6.1.1 app, as the program uses wifi (the CPU at 160 MHz)", result.BuildLine);
        var run = await EspIdfTestBuild.RunAsync(result, nic: true, until: ["done"]);

        Assert.True(run.Stop is QemuStop.Said or QemuStop.Finished, run.ToString());
        var lines = run.Text.ReplaceLineEndings("\n").Split('\n').Where(line => !line.StartsWith("[idf]", StringComparison.Ordinal)
            && !line.StartsWith("E (", StringComparison.Ordinal) && !line.StartsWith("W (", StringComparison.Ordinal) && line.Length > 0).ToList();
        Assert.Equal(
            [
                "ChipSharp program in an ESP-IDF task",
                "churned 55890 (expect 55890), keep[7] = keep 7, keep[19] = keep 19",
                "Wifi.Connect: True, IsConnected True, Address 10.0.2.15",
                "after Connect: churned 55890 (expect 55890), keep total length 130 (expect 130)",
            ],
            lines.Take(4));
        Assert.Contains("Disconnect: IsConnected False, Address ", run.Text, StringComparison.Ordinal);
        Assert.Contains("0.0.0.0", run.Text, StringComparison.Ordinal);
        Assert.Equal("done", lines[^1]);
        // ESP-IDF's own log at warnings and errors only (the toolchain's sdkconfig): no "I (" line
        Assert.DoesNotContain("\nI (", Encoding.UTF8.GetString(run.Boot) + run.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The images and the report of an ESP-IDF build: Name.bin (the app, an ESP image whose segments ESP-IDF's bootloader
    /// maps from the flash), the bootloader (an ESP image for the S3, chip id 9) and the partition table (nvs, phy_init, the
    /// app in 1.5 MB, Storage in the rest of the 8 MB), the merged image with each at its offset; the memory report from ESP-IDF's size tool;
    /// the openeth program within its budget (360 KB: the handoff of 2026-12-20, section 9). Then a changed program is only
    /// linked again (a few of Ninja's steps in its own log, not a whole build), and its image has the change.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public void An_ESP_IDF_build_writes_the_three_files_and_reports_ESP_IDFs_sizes_and_a_changed_program_is_only_linked_again()
    {
        var result = EspIdfTestBuild.Build(Prototype, _scratch, "openeth", "WifiProto");

        var app = File.ReadAllBytes(result.OutputPath);
        var bootloader = File.ReadAllBytes(Path.ChangeExtension(result.OutputPath, ".bootloader.bin"));
        var partitions = File.ReadAllBytes(Path.ChangeExtension(result.OutputPath, ".partitions.bin"));
        var merged = File.ReadAllBytes(EspIdfTestBuild.MergedImage(result));
        Assert.Equal(9, EspImage.Read(bootloader).ChipId);
        Assert.Equal(9, EspImage.Read(app).ChipId);
        Assert.Contains(EspImage.Read(app).Segments, segment => EspChip.Esp32s3.IsMapped(segment.Address));
        Assert.Equal([("nvs", 0x9000u, 0x6000u), ("phy_init", 0xF000u, 0x1000u), ("factory", 0x10000u, 0x180000u),
            ("storage", 0x190000u, 0x670000u)], Partitions(partitions));
        Assert.Equal(0x10000 + app.Length, merged.Length);
        Assert.Equal(bootloader, merged[..bootloader.Length]);
        Assert.Equal(partitions, merged[0x8000..(0x8000 + partitions.Length)]);
        Assert.Equal(app, merged[0x10000..]);
        Assert.All(merged[bootloader.Length..0x8000], b => Assert.Equal(0xFF, b));

        var sizes = Assert.IsType<EspIdfSizes>(result.Memory.EspIdf);
        Assert.Equal((ulong)app.Length, sizes.App);
        Assert.Equal(0x180000UL, sizes.Partition);
        Assert.InRange(sizes.Ram, 64UL * 1024 + 16 * 1024, sizes.RamTotal);
        Assert.True(sizes.FlashCode > 0 && sizes.FlashData > 0, sizes.Text);
        Assert.True(sizes.App <= 360 * 1024, $"the openeth program's app is {sizes.App} bytes, over its budget of 360 KB");
        Assert.StartsWith($"ESP-IDF app {MemorySize.Text(sizes.App)} of its 1536 KB partition", result.Memory.Text, StringComparison.Ordinal);
        Assert.EndsWith("(the managed heap's 64 KB and the program's stack of 16 KB in it)", result.Memory.Text, StringComparison.Ordinal);

        var changed = Prototype.Replace("Console.WriteLine(\"done\");", "Console.WriteLine(\"done, linked again\");", StringComparison.Ordinal);
        var clock = Stopwatch.StartNew();
        var again = EspIdfTestBuild.Build(changed, Path.Combine(_scratch, "again"), "openeth", "WifiProto");
        clock.Stop();

        Assert.True(File.ReadAllBytes(again.OutputPath).AsSpan().IndexOf("done, linked again"u8) >= 0, "the change is not in the app");
        // only linked again: Ninja's steps in ESP-IDF's log of that build (6 for a relink measured; a whole build is about a
        // thousand). The steps prove it whatever else runs on the PC; the time does not (2.9 s measured alone, 44 s once under
        // a full parallel run), so it is only reported
        // this build's own log, copied beside its outputs while the project's folder was locked: another test's build of
        // the same configuration, beside this one, writes the folder's log but not this copy
        var log = File.ReadAllText(Assert.Single(again.IntermediatePaths,
            path => path.EndsWith(EspIdfToolchain.LogSuffix, StringComparison.OrdinalIgnoreCase)));
        var steps = Regex.Matches(log, @"(?m)^\[\d+/(\d+)\]").Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0).Max();
        Assert.True(steps is >= 1 and <= 20,
            $"the second build ran {steps} of Ninja's steps in {clock.Elapsed.TotalSeconds:0.0} s: a relink runs a few, a whole build about a thousand");
    }

    /// <summary>
    /// The same program without its Wifi lines builds for the same board as before: the freestanding build (the ESP image and
    /// the ROM-direct one, the CPU at 40 MHz), not ESP-IDF's.
    /// </summary>
    [XtensaFact]
    public void The_same_program_without_Wifi_is_the_freestanding_build_as_before()
    {
        var source = string.Join('\n', Prototype.Split('\n').Where(line => !line.Contains("Wifi", StringComparison.Ordinal)));

        var result = EspIdfTestBuild.Build(source, _scratch, "openeth", "NoWifi");

        Assert.Equal("esp32s3-devkitc-openeth: the freestanding build, as the program uses no ESP-IDF feature (the CPU at 40 MHz)",
            result.BuildLine);
        Assert.Null(result.Memory.EspIdf);
        Assert.Equal(["NoWifi.rom.bin"], result.Variants.Select(v => Path.GetFileName(v.Path)));
        Assert.DoesNotContain(EspImage.Read(File.ReadAllBytes(Path.ChangeExtension(result.OutputPath, ".rom.bin"))).Segments,
            segment => EspChip.Esp32s3.IsMapped(segment.Address));
    }

    /// <summary>
    /// A Wi-Fi program on the chip's radio (the network "wifi", ESP-IDF's defaults) builds, within its budget: 850 KB, under
    /// the 1 MB partition of ESP-IDF's default table (the handoff of 2026-12-20, section 9; 797,680 bytes measured by the
    /// Wi-Fi study, section 2.7). QEMU cannot run the radio (section 2.8): built only.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public void A_program_on_the_chips_radio_builds_within_its_budget()
    {
        var result = EspIdfTestBuild.Build(Prototype, _scratch, "wifi", "WifiRadio");

        var sizes = Assert.IsType<EspIdfSizes>(result.Memory.EspIdf);
        Assert.True(sizes.App <= 850 * 1024, $"the Wi-Fi program's app is {sizes.App} bytes, over its budget of 850 KB");
        Assert.True(sizes.App > 500 * 1024, $"the Wi-Fi program's app is {sizes.App} bytes: is the radio's driver in it?");
    }

    /// <summary>The entries of an ESP-IDF partition table (32-byte records from 0xAA50 on: name, offset, size).</summary>
    private static List<(string Name, uint Offset, uint Size)> Partitions(byte[] table)
    {
        var entries = new List<(string, uint, uint)>();
        for (var i = 0; i + 32 <= table.Length && table[i] == 0xAA && table[i + 1] == 0x50; i += 32)
        {
            entries.Add((Encoding.ASCII.GetString(table, i + 12, 16).TrimEnd('\0'), BitConverter.ToUInt32(table, i + 4),
                BitConverter.ToUInt32(table, i + 8)));
        }

        return entries;
    }

    /// <summary>
    /// Wave 2's gaps: a program with other objects (here one that makes objects, so its build has the heap's files, then
    /// one that makes none) is only linked again: the component's CMakeLists.txt is the same, so CMake does not run again
    /// ("Configuring" is in neither build's log after the first build of the configuration), and the link reads the
    /// objects from objects.rsp.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public void A_program_with_other_objects_is_only_linked_again_with_no_CMake_run()
    {
        const string WithObjects = """
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            var list = new List<int> { 1, 2 };
            Console.WriteLine(list.Count);
            """;
        const string WithoutObjects = """
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine(42);
            """;

        var first = EspIdfTestBuild.Build(WithObjects, Path.Combine(_scratch, "objects"), "openeth", "Relink");
        var second = EspIdfTestBuild.Build(WithoutObjects, Path.Combine(_scratch, "none"), "openeth", "Relink");
        var third = EspIdfTestBuild.Build(WithObjects, Path.Combine(_scratch, "objects-again"), "openeth", "Relink");

        string Log(BuildResult result) => File.ReadAllText(Assert.Single(result.IntermediatePaths,
            path => path.EndsWith(EspIdfToolchain.LogSuffix, StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("Configuring", Log(second), StringComparison.Ordinal);
        Assert.DoesNotContain("Configuring", Log(third), StringComparison.Ordinal);
        Assert.True(File.Exists(first.OutputPath) && File.Exists(second.OutputPath) && File.Exists(third.OutputPath));
    }

    /// <summary>A declaration of <paramref name="symbol"/>: its name, then "(" or "[", at the end of a line's declaration.</summary>
    private static bool Declares(string header, string symbol) =>
        Regex.IsMatch(header, $@"(?m)^[^/\n]*\b{Regex.Escape(symbol)}\s*[\(\[][^\n]*;");
}
