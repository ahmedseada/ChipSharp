namespace ChipSharp.Flasher.Esptool.Loader;

/// <summary>
/// What the ROM loader of one Espressif chip does and does not do, as Espressif documents its serial protocol (the
/// esptool documentation's "Serial Protocol" chapter) and as esptool's ROM classes use it. Each chip is found by the
/// chip id its ROM's GET_SECURITY_INFO gives (the one an ESP image's header names: <c>EspChip.ChipId</c>), or, on the
/// ESP32 and the ESP8266, whose ROMs lack that command, by the magic word at <see cref="MagicAddress"/>.
/// </summary>
/// <param name="Esptool">esptool's name of the chip ("esp32s3"), which the target's <c>esptool.chip</c> gives.</param>
/// <param name="Name">The chip's name in messages ("ESP32-S3").</param>
/// <param name="ChipId">Its chip id (GET_SECURITY_INFO's, the image header's); null for the ESP8266, which has none.</param>
/// <param name="Magic">The word at <see cref="MagicAddress"/> its ROM is found by when GET_SECURITY_INFO is refused; null when it has the command.</param>
/// <param name="StatusLength">The status bytes at the end of each response's data: 2 on the ESP8266's ROM, 4 on the others'.</param>
/// <param name="Compressed">True when its ROM takes compressed writes (FLASH_DEFL_*): every one but the ESP8266's.</param>
/// <param name="Md5">True when its ROM gives a flash region's MD5 (SPI_FLASH_MD5), so a write is verified: every one but the ESP8266's.</param>
/// <param name="EncryptedFlag">True when its ROM's FLASH_BEGIN takes a fifth word, "encrypted" (the S2 and the chips after it).</param>
/// <param name="SpiAttach">True when the flash is attached (SPI_ATTACH) and its size set (SPI_SET_PARAMS) before a write: every one but the ESP8266.</param>
/// <param name="ChangesBaud">True when its ROM changes the port's speed (CHANGE_BAUDRATE): every one but the ESP8266's.</param>
public sealed record EspLoaderChip(string Esptool, string Name, int? ChipId, uint? Magic, int StatusLength, bool Compressed,
    bool Md5, bool EncryptedFlag, bool SpiAttach, bool ChangesBaud)
{
    /// <summary>Where the ESP32's and the ESP8266's ROM magic word is read (esptool's CHIP_DETECT_MAGIC_REG_ADDR).</summary>
    public const uint MagicAddress = 0x40001000u;

    public static EspLoaderChip Esp8266 { get; } = new("esp8266", "ESP8266", null, 0xFFF0C101u, 2, Compressed: false,
        Md5: false, EncryptedFlag: false, SpiAttach: false, ChangesBaud: false);

    public static EspLoaderChip Esp32 { get; } = new("esp32", "ESP32", 0, 0x00F01D83u, 4, Compressed: true, Md5: true,
        EncryptedFlag: false, SpiAttach: true, ChangesBaud: true);

    public static EspLoaderChip Esp32s3 { get; } = new("esp32s3", "ESP32-S3", 9, null, 4, Compressed: true, Md5: true,
        EncryptedFlag: true, SpiAttach: true, ChangesBaud: true);

    public static EspLoaderChip Esp32c3 { get; } = new("esp32c3", "ESP32-C3", 5, null, 4, Compressed: true, Md5: true,
        EncryptedFlag: true, SpiAttach: true, ChangesBaud: true);

    public static EspLoaderChip Esp32c6 { get; } = new("esp32c6", "ESP32-C6", 13, null, 4, Compressed: true, Md5: true,
        EncryptedFlag: true, SpiAttach: true, ChangesBaud: true);

    public static EspLoaderChip Esp32c5 { get; } = new("esp32c5", "ESP32-C5", 23, null, 4, Compressed: true, Md5: true,
        EncryptedFlag: true, SpiAttach: true, ChangesBaud: true);

    /// <summary>The chips ChipSharp flashes.</summary>
    public static IReadOnlyList<EspLoaderChip> All { get; } = [Esp8266, Esp32, Esp32s3, Esp32c3, Esp32c6, Esp32c5];

    /// <summary>The chip esptool calls <paramref name="esptool"/>; null for one ChipSharp does not flash.</summary>
    public static EspLoaderChip? Named(string esptool) =>
        All.FirstOrDefault(chip => string.Equals(chip.Esptool, esptool, StringComparison.OrdinalIgnoreCase));

    /// <summary>The chip with GET_SECURITY_INFO's <paramref name="chipId"/>; null for another.</summary>
    public static EspLoaderChip? ById(int chipId) => All.FirstOrDefault(chip => chip.ChipId == chipId && chip.Magic is null);

    /// <summary>The chip whose ROM magic word is <paramref name="magic"/>; null for another.</summary>
    public static EspLoaderChip? ByMagic(uint magic) => All.FirstOrDefault(chip => chip.Magic == magic);
}
