using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// The image "esp-idf" (<see cref="EspIdfBuild.Image"/>): an ESP-IDF app as esptool writes it, three files at the offsets
/// of the target's "espIdf" block (the Wi-Fi study, section 2.1 step 4: the bootloader at 0x0 on the S3, the partition
/// table at 0x8000, the app at 0x10000), which the toolchain left beside the app's ELF (<see cref="EspIdfToolchain"/>):
/// <list type="bullet">
/// <item>Name.bin: the app (what ESP-IDF's bootloader loads from its partition); <c>chipsharp flash</c> writes it with the
/// two others (src/ChipSharp.Flasher.Esptool/EsptoolFlasher.cs).</item>
/// <item>Name.bootloader.bin, Name.partitions.bin: ESP-IDF's second-stage bootloader and the partition table.</item>
/// <item>Name.merged.bin: the three in one image for flash offset 0x0, 0xFF between them (as esptool's merge-bin writes
/// them, without --pad-to-size): for QEMU, which pads it to the flash's size, and Wokwi.</item>
/// </list>
/// None is a variant <c>chipsharp flash</c> takes in place of Name.bin (<see cref="ImageVariant.Flashed"/>): the flasher
/// finds the bootloader and the partition table beside the app.
/// </summary>
public sealed class EspIdfImageFormat : IImageFormat
{
    /// <summary>The bootloader's variant: Name.bootloader.bin.</summary>
    public const string BootloaderSuffix = "bootloader";

    /// <summary>The partition table's variant: Name.partitions.bin.</summary>
    public const string PartitionsSuffix = "partitions";

    /// <summary>The merged image's variant: Name.merged.bin.</summary>
    public const string MergedSuffix = "merged";

    public string Name => EspIdfBuild.Image;

    /// <summary>The app's image is a .bin, as ESP-IDF writes it.</summary>
    public string Extension => "bin";

    public IReadOnlyList<ImageVariant> Variants { get; } =
    [
        new(BootloaderSuffix, "ESP-IDF's bootloader", Flashed: false),
        new(PartitionsSuffix, "the partition table", Flashed: false),
        new(MergedSuffix, "the three in one image for flash offset 0x0 (QEMU, Wokwi)", Flashed: false),
    ];

    public string MainMeaning => "the ESP-IDF app";

    public IReadOnlyList<ImageVariant> VariantsFor(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return
        [
            new(BootloaderSuffix, $"ESP-IDF's bootloader, for flash offset {Hex(EspIdfProject.Offset(target, "bootloader"))}", false),
            new(PartitionsSuffix, $"the partition table, for {Hex(EspIdfProject.Offset(target, "partitionTable"))}", false),
            new(MergedSuffix, "the three in one image for flash offset 0x0 (QEMU, Wokwi)", false),
        ];
    }

    public string MainMeaningFor(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return $"the ESP-IDF app, for flash offset {Hex(EspIdfProject.Offset(target, "app"))} (chipsharp flash writes the three)";
    }

    public void Package(LinkedBinary binary, TargetDescription target, Stream output)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);
        output.Write(Part(binary, EspIdfToolchain.AppSuffix));
    }

    public void PackageVariant(string suffix, LinkedBinary binary, TargetDescription target, Stream output)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);
        output.Write(suffix switch
        {
            BootloaderSuffix => Part(binary, EspIdfToolchain.BootloaderSuffix),
            PartitionsSuffix => Part(binary, EspIdfToolchain.PartitionsSuffix),
            MergedSuffix => Merge(target, Part(binary, EspIdfToolchain.BootloaderSuffix),
                Part(binary, EspIdfToolchain.PartitionsSuffix), Part(binary, EspIdfToolchain.AppSuffix)),
            _ => throw new NotSupportedException($"The {Name} image has no variant '{suffix}'."),
        });
    }

    /// <summary>
    /// The bootloader, the partition table and the app at their offsets in one image from offset 0, 0xFF between them;
    /// an error when one overlaps the next.
    /// </summary>
    public static byte[] Merge(TargetDescription target, byte[] bootloader, byte[] partitions, byte[] app)
    {
        ArgumentNullException.ThrowIfNull(target);
        (ulong Offset, byte[] Bytes, string What)[] parts =
        [
            (EspIdfProject.Offset(target, "bootloader"), bootloader, "the bootloader"),
            (EspIdfProject.Offset(target, "partitionTable"), partitions, "the partition table"),
            (EspIdfProject.Offset(target, "app"), app, "the app"),
        ];
        for (var i = 0; i + 1 < parts.Length; i++)
        {
            if (parts[i].Offset + (ulong)parts[i].Bytes.Length > parts[i + 1].Offset)
            {
                throw new ChipSharpException($"Target '{target.Name}': {parts[i].What} ({parts[i].Bytes.Length} bytes at " +
                    $"{Hex(parts[i].Offset)}) runs into {parts[i + 1].What} at {Hex(parts[i + 1].Offset)}.");
            }
        }

        var image = new byte[parts[^1].Offset + (ulong)parts[^1].Bytes.Length];
        Array.Fill(image, (byte)0xFF);
        foreach (var (offset, bytes, _) in parts)
        {
            bytes.CopyTo(image, (long)offset);
        }

        return image;
    }

    private static byte[] Part(LinkedBinary binary, string suffix)
    {
        var path = Path.ChangeExtension(binary.Path, null) + suffix;
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"The ESP-IDF build left no '{path}' beside '{binary.Path}': {e.Message}", e);
        }
    }

    private static string Hex(ulong value) => "0x" + value.ToString("x", CultureInfo.InvariantCulture);
}
