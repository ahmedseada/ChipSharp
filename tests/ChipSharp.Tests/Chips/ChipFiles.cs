using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Targets;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Chips;

/// <summary>
/// The chips' descriptions in the repository (chips/), the headers made from them (src/ChipSharp.Chips/Generated), and
/// the targets they belong to.
/// </summary>
internal static class ChipFiles
{
    public static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The environment variable that makes the generated headers' test write them instead of comparing them.</summary>
    public const string RegenerateVariable = "CHIPSHARP_REGENERATE";

    /// <summary>
    /// The chips whose headers are generated and kept: the chip's target, built with SDCC (the PFS154, the STM8S103, and
    /// every other Padauk chip a shipped board has, <see cref="PadaukBoards"/>: a new one's headers are held without an
    /// edit) or with clang (the ESP32-C5, the CH32V003, the ESP32, the ESP32-S3, the ESP32-C6 and the ESP32-C3, whose
    /// descriptions take their registers from Espressif's and WCH's SVD; the STM32F103C8, the STM32F411CE and the
    /// STM32H743VI, from ST's; the nRF52840, from Nordic's).
    /// </summary>
    public static IReadOnlyList<string> Generated { get; } =
    [
        "pfs154", "stm8s103f3", "esp32c5", "ch32v003", "esp32", "esp32s3", "stm32f103c8", "esp32c6", "stm32f411ce", "nrf52840",
        "esp32c3", "stm32h743vi",
        .. PadaukBoards.Names.Select(PadaukBoards.Chip).Distinct().Where(chip => chip != "pfs154"),
    ];

    /// <summary><see cref="Generated"/>, one case each.</summary>
    public static TheoryData<string> GeneratedChips
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var chip in Generated)
            {
                data.Add(chip);
            }

            return data;
        }
    }

    public static string Folder => Path.Combine(Repository.Root, ChipCatalog.FolderName);

    public static string GeneratedFolder => Path.Combine(Repository.Root, "src", "ChipSharp.Chips", ChipCatalog.GeneratedFolderName);

    public static string Svd => Path.Combine(Folder, "svd", "RP2040.svd");

    /// <summary>Espressif's SVD file of the ESP32-C5, which chips/esp32c5.json takes the registers from.</summary>
    public static string Esp32c5Svd => Path.Combine(Folder, "svd", "esp32c5.svd");

    /// <summary>Espressif's SVD files of the ESP32 and the ESP32-S3, which chips/esp32.json and esp32s3.json take the registers from.</summary>
    public static string Esp32Svd => Path.Combine(Folder, "svd", "esp32.svd");

    public static string Esp32s3Svd => Path.Combine(Folder, "svd", "esp32s3.svd");

    /// <summary>Espressif's SVD file of the ESP32-C6, which chips/esp32c6.json takes the registers from.</summary>
    public static string Esp32c6Svd => Path.Combine(Folder, "svd", "esp32c6.svd");

    /// <summary>Espressif's SVD file of the ESP32-C3, which chips/esp32c3.json takes the registers from.</summary>
    public static string Esp32c3Svd => Path.Combine(Folder, "svd", "esp32c3.svd");

    /// <summary>WCH's SVD file of the CH32V003 (as ch32fun keeps it), which chips/ch32v003.json takes the registers from.</summary>
    public static string Ch32v003Svd => Path.Combine(Folder, "svd", "CH32V003xx.svd");

    /// <summary>The description of the chip target <paramref name="name"/>, as the catalog finds it.</summary>
    public static ChipDescription Read(string name) =>
        ChipCatalog.Read(ChipCatalog.FindFile(Targets.Load(name), Folder) ?? throw new InvalidOperationException(name));

    /// <summary>The headers of <paramref name="name"/>'s chip, as the tests make and keep them.</summary>
    public static IReadOnlyList<GeneratedFile> Headers(string name)
    {
        var target = Targets.Load(name);
        var file = ChipCatalog.FindFile(target, Folder)!;
        var source = $"{ChipCatalog.FolderName}/{Path.GetRelativePath(Folder, file).Replace('\\', '/')}";
        return ChipHeaders.All(ChipCatalog.Read(file), ChipCatalog.DialectOf(target), source);
    }
}
