using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Build;

/// <summary>
/// Where a program's storage area is (ChipSharp.Hardware.Storage), as <c>chipsharp build</c> reports it for a program that
/// uses Storage (<see cref="Text"/>): the flash after the image, from its next erase unit to the end of the flash (the
/// linker script's two symbols in the .elf; on an ESP32 chip, the flash after the ROM-direct image to the board's
/// "esp.flashSize"; on the ESP8266, the flash after its image, the code at 0x10000 in it, to "esp8266.flashSize"; in an
/// ESP-IDF app, a program that uses Wifi, its partition table's data partition "storage": EspIdfProject.StoragePartition),
/// or the whole data EEPROM. The build keeps the area's addresses beside the program
/// (<c>&lt;program&gt;.storage</c>) and compares the next build's with them: a program that grew into the area of the
/// build before gets a <see cref="Warning"/>, as flashing it overwrites the data a program kept at the start of that
/// area.
/// </summary>
/// <param name="Memory">Where the area is: "flash", "eeprom", "SPI flash".</param>
/// <param name="Start">The area's first byte: an address, or an offset in an ESP32's SPI flash or in the EEPROM.</param>
/// <param name="End">One past its last byte.</param>
/// <param name="EraseSize">The bytes an erase works in.</param>
public sealed record StorageReport(string Memory, ulong Start, ulong End, ulong EraseSize)
{
    /// <summary>The file beside the program that keeps its area's addresses for the next build: &lt;program&gt;.storage.</summary>
    public const string Extension = ".storage";

    /// <summary>The area's bytes.</summary>
    public ulong Size => End > Start ? End - Start : 0;

    /// <summary>
    /// What the build says when the program now takes bytes the build before gave to Storage; null when it does not (or
    /// there was none before).
    /// </summary>
    public string? Warning { get; init; }

    /// <summary>
    /// "storage 1984 KB: flash 0x10010000-0x101fffff, erased 4096 bytes at a time"; "storage 1 KB: eeprom 0x0-0x3ff, ...";
    /// "storage none: the program fills the flash".
    /// </summary>
    public string Text => Size == 0
        ? $"storage none: the program fills the {Memory}"
        : string.Create(CultureInfo.InvariantCulture,
            $"storage {MemorySize.Text(Size)}: {Memory} 0x{Start:x}-0x{End - 1:x}, erased {EraseSize} " +
            $"{(EraseSize == 1 ? "byte" : "bytes")} at a time");

    /// <summary>
    /// The area of <paramref name="binary"/> for <paramref name="target"/>, a program that uses Storage; the ROM-direct
    /// image (<paramref name="romImage"/>) gives an ESP32 chip's. Compared with the addresses the build before kept in
    /// <paramref name="outputFolder"/> (a warning when the program grew into them), which it then replaces.
    /// </summary>
    public static StorageReport? Read(LinkedBinary binary, TargetDescription target, string? romImage, string outputFolder,
        string programName)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        if (StorageLayout.Read(target) is not { } layout)
        {
            return null;
        }

        StorageReport report;
        if (layout.Memory == StorageLayout.EspFlash && EspIdfBuild.IsOn(target))
        {
            // an ESP-IDF app's: its partition table's data partition (EspIdfProject.Partitions, Wi-Fi wave 2 E3), which stays
            // where it is however the program grows
            var (start, size) = EspIdfProject.StoragePartition(target) ?? (0UL, 0UL);
            report = new StorageReport("SPI flash", start, start + size, layout.EraseSize);
        }
        else if (layout.Memory == StorageLayout.EspFlash)
        {
            if (romImage is null)
            {
                return null;
            }

            var offset = target.Setting("esptool.offset") is { } text ? SizeParser.Parse(text) : EspChip.For(target).RomBootOffset;
            // the ESP8266's flash size is its "esp8266.flashSize" (its image from offset 0, the code at 0x10000 in it)
            var end = (target.Setting("esp.flashSize") ?? target.Setting("esp8266.flashSize")) is { } size
                ? SizeParser.Parse(size.Replace("B", "", StringComparison.Ordinal))
                : 0;
            var start = Align(offset + (ulong)new FileInfo(romImage).Length, layout.EraseSize);
            report = new StorageReport("SPI flash", start, Math.Max(start, end), layout.EraseSize);
        }
        else if (layout.AfterProgram(target))
        {
            var symbols = ElfFile.Read(binary.Path).Symbols;
            if (!symbols.TryGetValue(StorageLayout.StartSymbol, out var start)
                || !symbols.TryGetValue(StorageLayout.EndSymbol, out var end))
            {
                return null;
            }

            report = new StorageReport(layout.Memory, start, Math.Max(start, end), layout.EraseSize);
        }
        else
        {
            var region = target.Memory[layout.Memory];
            report = new StorageReport(layout.Memory, region.Origin, region.End, layout.EraseSize);
        }

        return report.ComparedWithBefore(Path.Combine(outputFolder, programName + Extension));
    }

    /// <summary>
    /// This report with a warning when the addresses kept in <paramref name="path"/> by the build before start lower
    /// than this area does (the program grew into them); then keeps this one's there.
    /// </summary>
    private StorageReport ComparedWithBefore(string path)
    {
        var report = this;
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var before, ..]
                && ulong.TryParse(before.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var start)
                && start < Start)
            {
                report = this with
                {
                    Warning = string.Create(CultureInfo.InvariantCulture,
                        $"The program now takes {Memory} up to 0x{Start - 1:x}, and the build before gave 0x{start:x}-" +
                        $"0x{Start - 1:x} to Storage: data a program kept there is lost when this one is flashed. Data " +
                        $"kept at the end of the area (offsets counted back from Storage.Size, as Settings keeps its) stays."),
                };
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture, $"0x{Start:x} 0x{End:x}\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the comparison is a help: a folder it cannot read or write leaves it out
        }

        return report;
    }

    private static ulong Align(ulong value, ulong unit) => (value + unit - 1) / unit * unit;
}
