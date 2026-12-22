using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// How big an ESP-IDF app is, as <c>chipsharp build</c> reports it: the app's image against its partition (1.5 MB, or the
/// rest of the flash where it leaves no room for Storage's: <see cref="EspIdfProject.AppPartition"/>), the code and
/// constants it runs from the flash, and the chip's internal RAM its static data and code take, from ESP-IDF's own size
/// tool (<c>python -m esp_idf_size --format json2 &lt;map&gt;</c>, what <c>idf.py size</c> runs: the Wi-Fi study, section
/// 2.7), whose output the toolchain keeps beside the ELF (<see cref="FileSuffix"/>). The managed heap and the program's
/// stack are static blocks of the glue, so they are in the internal RAM's figure (but a heap in a board's PSRAM, a block
/// ESP-IDF's heap gives at start-up: Wi-Fi wave 2, piece E3).
/// </summary>
/// <param name="App">The app's image (Name.bin), in bytes.</param>
/// <param name="Partition">Its partition's size.</param>
/// <param name="FlashCode">The code it runs from the flash (esp_idf_size's "Flash Code").</param>
/// <param name="FlashData">The constants it reads from the flash ("Flash Data").</param>
/// <param name="Ram">The internal RAM its static data and code take ("DIRAM", data and instructions, and "IRAM").</param>
/// <param name="RamTotal">That RAM's size, as esp_idf_size gives it.</param>
public sealed record EspIdfSizes(ulong App, ulong Partition, ulong FlashCode, ulong FlashData, ulong Ram, ulong RamTotal)
{
    /// <summary>The file the toolchain keeps esp_idf_size's output in, beside the ELF: Name.size.json.</summary>
    public const string FileSuffix = ".size.json";

    /// <summary>
    /// "ESP-IDF app 323 KB of its 8128 KB partition (4.0%): code 190.9 KB and constants 69.6 KB in flash, internal RAM
    /// 148.7 KB of 350.4 KB (42.4%)".
    /// </summary>
    public string Text => string.Create(CultureInfo.InvariantCulture,
        $"ESP-IDF app {MemorySize.Text(App)} of its {MemorySize.Text(Partition)} partition ({100.0 * App / Math.Max(1, Partition):0.0}%): " +
        $"code {MemorySize.Text(FlashCode)} and constants {MemorySize.Text(FlashData)} in flash, internal RAM " +
        $"{MemorySize.Text(Ram)} of {MemorySize.Text(RamTotal)} ({100.0 * Ram / Math.Max(1, RamTotal):0.0}%)");

    /// <summary>The sizes of the ESP-IDF app whose ELF is <paramref name="elf"/>, linked for <paramref name="target"/>.</summary>
    /// <exception cref="ChipSharpException">The size tool's output or the app's image is missing or unreadable.</exception>
    public static EspIdfSizes Read(string elf, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(elf);
        ArgumentNullException.ThrowIfNull(target);
        var json = Path.ChangeExtension(elf, null) + FileSuffix;
        var app = Path.ChangeExtension(elf, null) + EspIdfToolchain.AppSuffix;
        try
        {
            var layout = JsonNode.Parse(File.ReadAllText(json))?["layout"] as JsonArray
                ?? throw new ChipSharpException($"'{json}' is not esp_idf_size's output: it has no \"layout\".");
            (ulong Used, ulong Total) Of(string name) => layout.OfType<JsonObject>().FirstOrDefault(part => (string?)part["name"] == name)
                is { } part ? ((ulong?)part["used"] ?? 0, (ulong?)part["total"] ?? 0) : (0, 0);
            var diram = Of("DIRAM");
            var iram = Of("IRAM");
            var dram = Of("DRAM");
            // the C5's one region of internal RAM (D2)
            var sram = Of("HP SRAM");
            var (code, constants) = Flash(layout);
            return new EspIdfSizes((ulong)new FileInfo(app).Length, EspIdfProject.AppPartition(target),
                code, constants, diram.Used + iram.Used + dram.Used + sram.Used, diram.Total + iram.Total + dram.Total + sram.Total);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException
                                      or InvalidOperationException)
        {
            throw new ChipSharpException($"The sizes of the ESP-IDF app '{elf}' cannot be read ('{json}'): {e.Message}", e);
        }
    }

    /// <summary>
    /// The code and the constants the app runs from the flash: esp_idf_size's "Flash Code" and "Flash Data" where it has both
    /// (the ESP32-S3, the ESP32, the ESP32-C3: code and constants each through their own bus); else, where the code and the
    /// constants share one window of the flash (the ESP32-C6's "Flash Code" holds both, the ESP32-C5's "Flash": Wi-Fi wave
    /// 2's D2), its ".text" part and the rest of its parts (.rodata, .appdesc, .init_array, .tdata).
    /// </summary>
    private static (ulong Code, ulong Constants) Flash(JsonArray layout)
    {
        var regions = layout.OfType<JsonObject>().ToDictionary(part => (string?)part["name"] ?? "", StringComparer.Ordinal);
        ulong Used(JsonObject region) => (ulong?)region["used"] ?? 0;
        if (regions.TryGetValue("Flash Data", out var data))
        {
            return (regions.TryGetValue("Flash Code", out var code) ? Used(code) : 0, Used(data));
        }

        var shared = regions.GetValueOrDefault("Flash Code") ?? regions.GetValueOrDefault("Flash");
        if (shared is null)
        {
            return (0, 0);
        }

        var text = shared["parts"]?[".text"]?["size"] is JsonValue size && size.TryGetValue(out ulong bytes) ? bytes : 0;
        return (text, Used(shared) - Math.Min(text, Used(shared)));
    }
}
