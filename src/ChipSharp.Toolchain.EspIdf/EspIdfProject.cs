using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// The ESP-IDF project an ESP-IDF build generates around a program (the Wi-Fi study's prototype, idf-app, generalized:
/// the handoff of 2026-12-20, section 2.4). Its files, from the project's folder:
/// <code>
/// CMakeLists.txt                     ESP-IDF's project.cmake, MINIMAL_BUILD (only what main needs, and what that needs)
/// sdkconfig.defaults                 the toolchain's lines (the chip, the flash, the partition table, the clock, the boot
///                                    log, the failure's stop), then the runtime's (IEspIdfRuntime.Sdkconfig)
/// partitions.csv                     nvs, phy_init, the app (1.5 MB), and Storage's area in the rest of the flash
/// main/CMakeLists.txt, main/main.c   app_main() starts the program's task (chipsharp_start_task) and returns
/// components/chipsharp/
///   CMakeLists.txt                   the glue's C files; REQUIRES the features' components and the runtime's
///                                    (IEspIdfRuntime.Components); WHOLE_ARCHIVE; the network's
///                                    CHIPSHARP_NET_&lt;network&gt;=1; the objects linked as they are, through
///                                    objects/objects.rsp, so that it is the same for every program of the configuration
///   include/                         chipsharp_hardware.h, chipsharp_espidf.h, the glue's headers
///   objects/                         esp-clang's objects: the program, the runtime's portable files (IArchRuntime.Startup);
///                                    objects.rsp, their list for the linker, and objects.stamp, their hash
///   *.c                              the runtime's glue (IEspIdfRuntime.Glue), built by ESP-IDF's GCC
/// components/esp-zigbee-lib/         in a program that uses Zigbee alone:
///   CMakeLists.txt                   links Espressif's Zigbee stack from where chipsharp setup put it
/// </code>
/// A runtime's glue file goes where <see cref="PathOf"/> says: a .c file in the component, a header in its include folder.
/// </summary>
public static class EspIdfProject
{
    /// <summary>The project's name (CMake's <c>project()</c>): ESP-IDF's app is build/chipsharp.elf and build/chipsharp.bin.</summary>
    public const string Name = "chipsharp";

    /// <summary>The component of the program and its glue.</summary>
    public const string ComponentFolder = "components/chipsharp";

    /// <summary>The component's headers: chipsharp_hardware.h, <see cref="EspIdfBuild.GlueHeaderFileName"/>, the glue's.</summary>
    public const string IncludeFolder = ComponentFolder + "/include";

    /// <summary>esp-clang's objects of the program and the runtime's portable files.</summary>
    public const string ObjectsFolder = ComponentFolder + "/objects";

    /// <summary>
    /// The linker's response file in <see cref="ObjectsFolder"/>: the objects (<see cref="ObjectsResponse"/>), which the
    /// component's CMakeLists.txt links with <c>-Wl,@</c>.
    /// </summary>
    public const string ObjectsResponseFileName = "objects.rsp";

    /// <summary>The objects' hash in <see cref="ObjectsFolder"/> (<see cref="ObjectsStamp"/>), on which the link depends.</summary>
    public const string ObjectsStampFileName = "objects.stamp";

    /// <summary>The component that links Espressif's Zigbee stack, in the project of a program that uses Zigbee.</summary>
    public const string ZigbeeFolder = "components/" + EspIdfBuild.ZigbeeComponent;

    /// <summary>The main component: app_main.</summary>
    public const string MainFolder = "main";

    /// <summary>The custom partition table's file (sdkconfig's CONFIG_PARTITION_TABLE_CUSTOM_FILENAME).</summary>
    public const string PartitionsFileName = "partitions.csv";

    /// <summary>
    /// Where a file of the runtime's glue goes in the project, from its folder: a C file (.c) in
    /// <see cref="ComponentFolder"/>, a header (.h) in <see cref="IncludeFolder"/>.
    /// </summary>
    /// <exception cref="ChipSharpException">The file is neither, or its name has a folder.</exception>
    public static string PathOf(GeneratedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.FileName.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new ChipSharpException($"The ESP-IDF glue's file '{file.FileName}' has a folder in its name: give its name alone.");
        }

        return Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".c" => ComponentFolder + "/" + file.FileName,
            ".h" => IncludeFolder + "/" + file.FileName,
            _ => throw new ChipSharpException($"The ESP-IDF glue's file '{file.FileName}' is neither C (.c) nor a header (.h)."),
        };
    }

    /// <summary>
    /// The ESP-IDF components the program's component requires: the features' (<see cref="EspIdfFeature.Components"/>), then
    /// the runtime's (<paramref name="runtime"/>, <see cref="IEspIdfRuntime.Components"/>), in order, each once, and esp_eth
    /// for the network "openeth" (QEMU's OpenCores MAC, the prototype's CMakeLists.txt).
    /// </summary>
    public static IReadOnlyList<string> Requires(IReadOnlyList<EspIdfFeature> features, string network,
        IReadOnlyList<string>? runtime = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        var requires = features.SelectMany(feature => feature.Components).Concat(runtime ?? [])
            .Distinct(StringComparer.Ordinal).ToList();
        if (string.Equals(network, "openeth", StringComparison.OrdinalIgnoreCase) && !requires.Contains("esp_eth"))
        {
            requires.Add("esp_eth");
        }

        return requires;
    }

    /// <summary>The project's CMakeLists.txt.</summary>
    public static string ProjectCMakeLists() =>
        "# ChipSharp's ESP-IDF build (written by chipsharp build: src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs)\n" +
        "cmake_minimum_required(VERSION 3.22)\n" +
        "include($ENV{IDF_PATH}/tools/cmake/project.cmake)\n" +
        "# only the components main needs, and what they need\n" +
        "idf_build_set_property(MINIMAL_BUILD ON)\n" +
        $"project({Name})\n";

    /// <summary>main/CMakeLists.txt.</summary>
    public static string MainCMakeLists() => "idf_component_register(SRCS \"main.c\" REQUIRES chipsharp)\n";

    /// <summary>main/main.c: ESP-IDF's app_main (in its main task) starts the program's task and returns.</summary>
    public static string MainSource() =>
        "// ESP-IDF's app_main, in its main task: starts the ChipSharp program's task (the glue's) and returns.\n" +
        $"#include \"{EspIdfBuild.GlueHeaderFileName}\"\n\n" +
        "void app_main(void)\n{\n" +
        $"    {EspIdfBuild.StartTaskSymbol}();\n" +
        "}\n";

    /// <summary>
    /// components/chipsharp/CMakeLists.txt: the glue's C files (<paramref name="glueSources"/>, file names), the components
    /// it requires, the whole component linked in (WHOLE_ARCHIVE: nothing in ESP-IDF calls the glue but main), the
    /// network's define on the glue, and the objects in <see cref="ObjectsFolder"/> linked as they are. The objects
    /// (<paramref name="objects"/>, file names, only checked here) are not named in it: <see cref="ObjectsResponse"/>
    /// lists them for the linker, read where this component's libraries are on the link line (GNU ld's response file,
    /// <c>-Wl,@</c>: each object in the place listing it here put it, so the link is the same), and the link depends on
    /// <see cref="ObjectsStamp"/>, which changes with any object. So the text, and CMake's configuration with it, is the
    /// same for every program of a configuration: a program whose objects are others (one that makes objects after one
    /// that makes none: chipsharp_heap.c's object) is only linked again, where a changed CMakeLists.txt made CMake
    /// configure the folder again (34-56 s).
    /// </summary>
    public static string ComponentCMakeLists(IReadOnlyList<string> glueSources, IReadOnlyList<string> objects,
        IReadOnlyList<string> requires, string network)
    {
        ArgumentNullException.ThrowIfNull(glueSources);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(requires);
        return new StringBuilder()
            .Append("# The ChipSharp program as an ESP-IDF component (written by chipsharp build: ")
            .Append("src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs).\n")
            .Append("# objects/: the program and the runtime's portable files, compiled by esp-clang, linked as they are;\n")
            .Append("# the C files: the runtime's glue (IEspIdfRuntime.Glue), built by ESP-IDF's GCC.\n")
            .Append("idf_component_register(SRCS ").Append(string.Join(' ', glueSources.Select(Quote))).Append('\n')
            .Append("                       INCLUDE_DIRS \"include\"\n")
            .Append("                       REQUIRES ").Append(string.Join(' ', requires)).Append('\n')
            .Append("                       WHOLE_ARCHIVE)\n")
            .Append("target_compile_definitions(${COMPONENT_LIB} PRIVATE ").Append(Define).Append(" CHIPSHARP_NET_")
            .Append(network.ToLowerInvariant()).Append("=1)\n")
            .Append("# the objects: objects/objects.rsp lists them for the linker (paths from the build folder, where the link\n")
            .Append("# runs), read here on the link line; the link depends on objects/objects.stamp, their hash. This file is the\n")
            .Append("# same for every program, so a program with other objects is only linked again.\n")
            .Append("target_link_libraries(${COMPONENT_LIB} INTERFACE \"-Wl,@").Append(ObjectsFromBuild).Append('/')
            .Append(ObjectsResponseFileName).Append("\")\n")
            .Append("set_property(TARGET ${COMPONENT_LIB} APPEND PROPERTY INTERFACE_LINK_DEPENDS ")
            .Append("\"${CMAKE_CURRENT_LIST_DIR}/objects/").Append(ObjectsStampFileName).Append("\")\n")
            .ToString();
    }

    /// <summary>
    /// <see cref="ZigbeeFolder"/>'s CMakeLists.txt, what the stack's own (esp-zigbee-lib 2.1.1's CMakeLists.txt) does for the
    /// native radio and the release archives: its headers, its three small C files (src/utils), and its archives for the chip,
    /// of a router's stack or the smaller one of end devices. Its own cannot be used from where it is: ESP-IDF names a
    /// component by its folder, and setup's has the version in its name. Its Kconfig is left out with it: all it does for
    /// these choices is select two of mbedTLS's options, which the runtime's sdkconfig.zigbee has.
    /// </summary>
    /// <param name="library">The stack's folder (<see cref="EspIdfTools.FindZigbee"/>).</param>
    /// <param name="chip">ESP-IDF's name of the chip, that of its folder of archives: "esp32c6".</param>
    /// <param name="router">Whether the program may ask for a router (<see cref="EspIdfZigbee.Router"/>).</param>
    public static string ZigbeeCMakeLists(string library, string chip, bool router)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        ArgumentException.ThrowIfNullOrWhiteSpace(chip);
        return "# Espressif's Zigbee stack, esp-zigbee-lib (written by chipsharp build:\n" +
            "# src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs): its headers, its C files and its compiled archives, from where it is\n" +
            $"set(library {Quote(library.Replace('\\', '/'))})\n" +
            "idf_component_register(SRC_DIRS \"${library}/src/utils\"\n" +
            "                       INCLUDE_DIRS \"${library}/include\"\n" +
            "                       REQUIRES driver vfs ieee802154 mbedtls openthread\n" +
            "                       WHOLE_ARCHIVE)\n" +
            $"add_prebuilt_library(esp_zigbee_lib \"${{library}}/lib/{chip}/libesp-zigbee.release.a\")\n" +
            $"add_prebuilt_library(esp_zigbee_core_lib \"${{library}}/lib/{chip}/libesp-zigbee-core.{(router ? "zczr" : "zed")}.release.a\")\n" +
            $"add_prebuilt_library(esp_zigbee_idf_lib \"${{library}}/lib/{chip}/libesp-zigbee-idf.native.release.a\"\n" +
            "                     PRIV_REQUIRES esp_timer vfs ieee802154 openthread mbedtls nvs_flash)\n" +
            "target_link_libraries(${COMPONENT_LIB} INTERFACE esp_zigbee_lib esp_zigbee_core_lib esp_zigbee_idf_lib)\n";
    }

    /// <summary>
    /// <see cref="ObjectsFolder"/> from the project's build folder (CMake's <c>-B build</c>), where Ninja runs the link: the
    /// response file and the paths in it are relative to it, so they need no quotes whatever the project's folder is.
    /// </summary>
    private const string ObjectsFromBuild = "../" + ObjectsFolder;

    /// <summary>
    /// <see cref="ObjectsResponseFileName"/>: each of <paramref name="objects"/> (file names in <see cref="ObjectsFolder"/>),
    /// in order, a line of its own, as a path from the build folder.
    /// </summary>
    public static string ObjectsResponse(IReadOnlyList<string> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        return string.Concat(objects.Select(name => ObjectsFromBuild + "/" + name + "\n"));
    }

    /// <summary>
    /// <see cref="ObjectsStampFileName"/>: a SHA-256 of <paramref name="objects"/>' names and bytes (<paramref name="bytes"/>,
    /// each object's, in the same order), so that it changes when any object or the list does and the link runs again.
    /// </summary>
    public static string ObjectsStamp(IReadOnlyList<string> objects, IReadOnlyList<byte[]> bytes)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(bytes);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        for (var i = 0; i < objects.Count; i++)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(objects[i] + "\0"));
            hash.AppendData(bytes[i]);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() + "\n";
    }

    /// <summary>The glue's own define: <see cref="EspIdfBuild.Define"/>, as esp-clang's objects have it.</summary>
    private const string Define = EspIdfBuild.Define + "=1";

    /// <summary>
    /// sdkconfig.defaults: the toolchain's lines for <paramref name="target"/> (an <see cref="EspIdfBuild.On"/> copy), then
    /// <paramref name="runtimeLines"/> (<see cref="IEspIdfRuntime.Sdkconfig"/>). The toolchain's (names checked in ESP-IDF
    /// v6.1.1's Kconfig files): the chip (CONFIG_IDF_TARGET, the block's "target"), the flash's size ("esp.flashSize":
    /// esptool_py's Kconfig.projbuild), the custom partition table at the block's offset (partition_table's
    /// Kconfig.projbuild), the CPU's clock from "clockHz" (esp_system's port/soc/&lt;chip&gt;/Kconfig.cpu), ESP-IDF's
    /// log at warnings and errors, the app's and the bootloader's (log's Kconfig.level, bootloader's Kconfig.log: the
    /// program's own text stands alone on the console), a panic that prints and halts instead of rebooting
    /// (esp_system's Kconfig: a failure stops the program, as the freestanding build's does), and no root certificate
    /// bundle (mbedtls's Kconfig: for TLS, which ChipSharp has no API for; its generator needs Python's cryptography).
    /// </summary>
    public static string Sdkconfig(TargetDescription target, IReadOnlyList<string> runtimeLines)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(runtimeLines);
        var text = new StringBuilder()
            // no board's name: boards whose ESP-IDF builds are the same share a build folder (EspIdfToolchain.Key)
            .Append("# ChipSharp's ESP-IDF build (written by chipsharp build: src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs)\n")
            .Append("CONFIG_IDF_TARGET=\"").Append(Required(target, "espIdf.target")).Append("\"\n")
            .Append("CONFIG_ESPTOOLPY_FLASHSIZE_").Append(Required(target, "esp.flashSize").ToUpperInvariant()).Append("=y\n")
            .Append("CONFIG_PARTITION_TABLE_CUSTOM=y\n")
            .Append("CONFIG_PARTITION_TABLE_CUSTOM_FILENAME=\"").Append(PartitionsFileName).Append("\"\n")
            .Append("CONFIG_PARTITION_TABLE_OFFSET=0x").Append(Offset(target, "partitionTable").ToString("x", CultureInfo.InvariantCulture))
            .Append('\n')
            .Append("CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ_").Append(Megahertz(target)).Append("=y\n")
            .Append("# the program's text alone on the console: ESP-IDF's and its bootloader's log at warnings and errors\n")
            .Append("CONFIG_LOG_DEFAULT_LEVEL_WARN=y\n")
            .Append("CONFIG_BOOTLOADER_LOG_LEVEL_WARN=y\n")
            .Append("# a failure stops the program (no reboot), as the freestanding build's does\n")
            .Append("CONFIG_ESP_SYSTEM_PANIC_PRINT_HALT=y\n")
            .Append("# no root certificate bundle (mbedTLS's, for TLS, which ChipSharp has no API for yet): ESP-IDF makes it with a\n")
            .Append("# Python script that needs the cryptography package (components/mbedtls/esp_crt_bundle/gen_crt_bundle.py)\n")
            .Append("CONFIG_MBEDTLS_CERTIFICATE_BUNDLE=n\n")
            .Append("# a reproducible build (ESP-IDF's Kconfig): no compile time and date in the app description, and no folder's path\n")
            .Append("# in the program (its macros' and debug information's paths mapped), so that the same program gives the same image\n")
            .Append("# whenever and wherever it is built, as the freestanding build's does\n")
            .Append("CONFIG_APP_REPRODUCIBLE_BUILD=y\n");
        if (runtimeLines.Count > 0)
        {
            text.Append("# the runtime's (").Append(target.Runtime).Append(")\n");
            foreach (var line in runtimeLines)
            {
                text.Append(line).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The app partition's size where the flash has room for Storage's after it (<see cref="StoragePartition"/>): 1.5 MB,
    /// ESP-IDF's own choice for a big app without OTA (components/partition_table/partitions_singleapp_large.csv, factory
    /// 1500K, here rounded up to whole 64 KB pages, 1536 KB, as an app partition starts and the next starts on 64 KB:
    /// gen_esp32part.py's alignment). A Wi-Fi app measured 775,712 to 838,544 bytes (docs/targets/esp-idf.md: the
    /// ESP32-CAM's with its PSRAM the biggest), BLE with Wi-Fi 1,043,525 (the BLE study, section 0): both fit with room.
    /// Wi-Fi wave 2, piece E3.
    /// </summary>
    public const ulong AppPartitionBytes = 0x180000;

    /// <summary>The label of Storage's data partition (src/ChipSharp.Runtime.EspIdf/espidf_storage.c finds it by it).</summary>
    public const string StorageLabel = "storage";

    /// <summary>The bytes Storage's partition has at least, or the table has none: Settings' two 4 KB units (ChipSharp.Components).</summary>
    private const ulong StorageLeast = 0x2000;

    /// <summary>
    /// partitions.csv: nvs (24 KB) and phy_init (4 KB) after the partition table, as ESP-IDF's partitions_singleapp.csv;
    /// the app (factory) at the block's "app" offset, <see cref="AppPartitionBytes"/>; and Storage's area
    /// (ChipSharp.Hardware.Storage), a data partition labelled <see cref="StorageLabel"/> of subtype "undefined" (ESP-IDF's
    /// ESP_PARTITION_SUBTYPE_DATA_UNDEFINED, 0x06: a data partition no ESP-IDF component claims), from the app partition's
    /// end to the end of the flash ("esp.flashSize"), the same for every program of the board (Wi-Fi wave 2, piece E3). It
    /// ends where the freestanding build's area ends (src/ChipSharp.Runtime.Espressif/espressif_storage.c: after the image
    /// to the end of the flash), so what Settings keeps at the end of the area (ChipSharp.Components' Settings: two units
    /// counted back from Storage.Size) is in the same sectors in both builds, and a program keeps its settings when Wifi
    /// comes into it or goes. On a flash too small for both, the app takes the rest of the flash and there is no Storage
    /// partition (Storage.Size is then 0), as before E3: the coordinator's decision of 2026-12-20 (an app that grows never
    /// needs another table). ESP-IDF's gen_esp32part.py takes no empty size, so the sizes are written out.
    /// </summary>
    /// <exception cref="ChipSharpException">The offsets leave no room, or the flash's size is not one ESP-IDF knows.</exception>
    public static string Partitions(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var table = Offset(target, "partitionTable");
        var app = Offset(target, "app");
        var flash = FlashBytes(target);
        const ulong Nvs = 0x6000, Phy = 0x1000, Table = 0x1000;
        if (table + Table + Nvs + Phy > app || app % 0x10000 != 0 || app >= flash)
        {
            throw new ChipSharpException($"Target '{target.Name}': the ESP-IDF partition table at 0x{table:x} and the app at " +
                $"0x{app:x} leave no room for nvs and phy_init between them, or the app is not on a 64 KB boundary inside the " +
                $"{flash / (1024 * 1024)} MB flash ('espIdf.partitionTable', 'espIdf.app', 'esp.flashSize').");
        }

        string Hex(ulong value) => "0x" + value.ToString("x", CultureInfo.InvariantCulture);
        var text = "# Name,   Type, SubType, Offset,  Size, Flags (written by chipsharp build: src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs)\n" +
            $"nvs,      data, nvs,     {Hex(table + Table)},  {Hex(Nvs)},\n" +
            $"phy_init, data, phy,     {Hex(table + Table + Nvs)},  {Hex(Phy)},\n" +
            $"factory,  app,  factory, {Hex(app)}, {Hex(AppPartition(target))},\n";
        return StoragePartition(target) is { } storage
            ? text + $"{StorageLabel},  data, undefined, {Hex(storage.Offset)}, {Hex(storage.Size)},\n"
            : text;
    }

    /// <summary>
    /// The app partition's size in <see cref="Partitions"/>: <see cref="AppPartitionBytes"/> where Storage's partition
    /// follows it, else the rest of the flash.
    /// </summary>
    public static ulong AppPartition(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var app = Offset(target, "app");
        var flash = FlashBytes(target);
        return StoragePartition(target) is not null ? AppPartitionBytes : flash > app ? flash - app : 0;
    }

    /// <summary>
    /// Storage's data partition in <see cref="Partitions"/>: its flash offset (the app partition's end) and size (to the end
    /// of the flash); null when the flash leaves it less than two 4 KB sectors.
    /// </summary>
    public static (ulong Offset, ulong Size)? StoragePartition(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var start = Offset(target, "app") + AppPartitionBytes;
        var flash = FlashBytes(target);
        return flash >= start + StorageLeast ? (start, flash - start) : null;
    }

    /// <summary>The flash offset the block gives as <paramref name="key"/> ("bootloader", "partitionTable", "app").</summary>
    public static ulong Offset(TargetDescription target, string key)
    {
        var text = Required(target, "espIdf." + key);
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var offset)
            ? offset
            : throw new ChipSharpException($"Target '{target.Name}': 'espIdf.{key}' is \"{text}\"; it is a flash offset, e.g. \"0x8000\".");
    }

    /// <summary>The flash's size ("esp.flashSize": "8MB"), in bytes.</summary>
    public static ulong FlashBytes(TargetDescription target)
    {
        var text = Required(target, "esp.flashSize");
        return text.EndsWith("MB", StringComparison.OrdinalIgnoreCase)
            && ulong.TryParse(text.AsSpan(0, text.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var megabytes)
            && megabytes is 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128
            ? megabytes * 1024 * 1024
            : throw new ChipSharpException($"Target '{target.Name}': 'esp.flashSize' is \"{text}\"; ESP-IDF takes 1MB to 128MB.");
    }

    private static string Megahertz(TargetDescription target)
    {
        var text = Required(target, "clockHz");
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var hertz) && hertz % 1_000_000 == 0
            ? (hertz / 1_000_000).ToString(CultureInfo.InvariantCulture)
            : throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; ESP-IDF runs the CPU at whole megahertz.");
    }

    private static string Required(TargetDescription target, string dottedPath) =>
        target.Setting(dottedPath) is { Length: > 0 } value
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': '{dottedPath}' is missing, which an ESP-IDF build needs.");

    private static string Quote(string text) => "\"" + text + "\"";
}
