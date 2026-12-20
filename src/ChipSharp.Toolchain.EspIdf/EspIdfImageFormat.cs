using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// The image "esp-idf" (<see cref="EspIdfBuild.Image"/>): an ESP-IDF app as esptool writes it, three files at the offsets
/// of the target's "espIdf" block (the bootloader, the partition table, the app: the Wi-Fi study, section 2.1 step 4).
/// </summary>
public sealed class EspIdfImageFormat : IImageFormat
{
    public string Name => EspIdfBuild.Image;

    /// <summary>The app's image is a .bin, as ESP-IDF writes it.</summary>
    public string Extension => "bin";

    public void Package(LinkedBinary binary, TargetDescription target, Stream output)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);
        throw new ChipSharpException($"The ESP-IDF image for '{target.Name}' cannot be written by this build of ChipSharp yet.");
    }
}
