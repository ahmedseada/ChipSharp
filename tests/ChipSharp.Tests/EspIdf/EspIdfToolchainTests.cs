using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Contract;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The ESP-IDF project an ESP-IDF build generates (src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs): where the runtime's
/// glue goes, the component's CMakeLists.txt (sources, components, the network, the objects), main.c, sdkconfig.defaults,
/// the partition table, and the header that declares the glue's symbols.
/// </summary>
public sealed class EspIdfToolchainTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static TargetDescription DevKitC() => EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);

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

        Assert.Contains("idf_component_register(SRCS \"espidf_xtensa.c\" \"espidf_wifi.c\"\n", text, StringComparison.Ordinal);
        Assert.Contains("INCLUDE_DIRS \"include\"\n", text, StringComparison.Ordinal);
        Assert.Contains("REQUIRES esp_wifi esp_netif esp_event nvs_flash esp_eth\n", text, StringComparison.Ordinal);
        Assert.Contains("WHOLE_ARCHIVE)\n", text, StringComparison.Ordinal);
        Assert.Contains("target_compile_definitions(${COMPONENT_LIB} PRIVATE CHIPSHARP_ESP_IDF=1 CHIPSHARP_NET_openeth=1)\n", text,
            StringComparison.Ordinal);
        Assert.Contains("        \"WifiProto.ll.o\"\n        \"chipsharp_heap.c.o\"\n        )\n", text, StringComparison.Ordinal);
        Assert.Contains("target_link_libraries(${COMPONENT_LIB} INTERFACE \"${CMAKE_CURRENT_LIST_DIR}/objects/${object}\")", text,
            StringComparison.Ordinal);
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
                "CONFIG_ESP_SYSTEM_PANIC_PRINT_HALT=y", "CONFIG_FREERTOS_HZ=1000",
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

        var kconfig = string.Join('\n', Directory.GetFiles(Path.Combine(idf, "components"), "Kconfig*", SearchOption.AllDirectories)
            .Select(File.ReadAllText));
        var names = EspIdfProject.Sdkconfig(DevKitC(), []).Split('\n')
            .Where(line => line.StartsWith("CONFIG_", StringComparison.Ordinal))
            .Select(line => line["CONFIG_".Length..line.IndexOf('=')])
            .Where(name => name != "IDF_TARGET") // set by the build system itself, not a Kconfig file of components/
            .ToList();
        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.Matches(new Regex($@"(?m)^\s*(menu)?config {name}\s*$"), kconfig));
    }

    [Fact]
    public void The_partition_table_has_nvs_and_phy_init_then_the_app_in_the_rest_of_the_flash()
    {
        var csv = EspIdfProject.Partitions(DevKitC()).Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#'));

        Assert.Equal(
            [
                "nvs,      data, nvs,     0x9000,  0x6000,",
                "phy_init, data, phy,     0xf000,  0x1000,",
                "factory,  app,  factory, 0x10000, 0x7f0000,",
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

    /// <summary>A declaration of <paramref name="symbol"/>: its name, then "(" or "[", at the end of a line's declaration.</summary>
    private static bool Declares(string header, string symbol) =>
        Regex.IsMatch(header, $@"(?m)^[^/\n]*\b{Regex.Escape(symbol)}\s*[\(\[][^\n]*;");
}
