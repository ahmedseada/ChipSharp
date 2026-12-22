using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool.Loader;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;

namespace ChipSharp.Flasher.Esptool;

/// <summary>
/// The flasher "esp-rom": ChipSharp's own client of an Espressif chip's ROM loader (<see cref="EspRomLoader"/>), in place
/// of esptool (the flasher "esptool", which stays: <c>chipsharp flash --flasher esptool</c>). It writes what esptool's
/// write-flash writes for the board, from the same target settings ("esptool": the chip, the ROM's offset, the speed)
/// and with the same checks of the image (<see cref="EsptoolFlasher.CheckImage"/>; an ESP-IDF app's three files,
/// <see cref="EsptoolFlasher.EspIdfFiles"/>):
/// <list type="number">
/// <item>resets the chip into its ROM's download mode through the port's DTR and RTS (a USB-UART bridge's sequence, or
/// the chip's own USB Serial/JTAG's, by the port's USB ids 303a:1001); a <c>socket://host:port</c> port (a TCP serial
/// port: Espressif's QEMU started in download mode) has no lines and is not reset;</item>
/// <item>syncs with the loader at 115200 bit/s and checks the chip is the board's (GET_SECURITY_INFO's chip id, or the
/// ESP32's and the ESP8266's ROM magic word);</item>
/// <item>attaches the flash with the target's size ("esp.flashSize"), moves to the target's speed ("esptool.baud")
/// where the ROM can;</item>
/// <item>writes each file, compressed where the ROM inflates (every chip but the ESP8266), and checks each region's MD5
/// where the ROM gives it (every chip but the ESP8266);</item>
/// <item>resets the chip so that it runs the program.</item>
/// </list>
/// Proven in Espressif's QEMU (download mode over a TCP serial port) on the ESP32, the ESP32-C3, the ESP32-C6 and the
/// ESP32-C5; the ESP32-S3 (whose ROM loader QEMU does not run) and the ESP8266 (which QEMU has no machine for) share the
/// protocol but are not yet tried on a board.
/// </summary>
public sealed class EspRomFlasher : IFlasher
{
    /// <summary>The flasher's name, which a target's "flasher" gives.</summary>
    public const string FlasherName = "esp-rom";

    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;

    public EspRomFlasher()
        : this(SerialPorts.List)
    {
    }

    /// <summary>For tests: lists the serial ports with <paramref name="ports"/>.</summary>
    internal EspRomFlasher(Func<IReadOnlyList<SerialPortInfo>> ports)
    {
        _ports = ports;
    }

    public string Name => FlasherName;

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var settings = EsptoolSettings.Read(target);
        var board = EspBoard.For(target);
        var image = Path.GetFullPath(imagePath);
        // an ESP-IDF app (a program that uses Wifi) is three files; any other image the ROM-direct one, checked as esptool's
        var espIdf = EsptoolFlasher.EspIdfFiles(image, target);
        if (espIdf is null)
        {
            EsptoolFlasher.CheckImage(image, settings);
        }

        var port = string.IsNullOrWhiteSpace(options.Port) ? EspPorts.Choose(_ports(), board) : options.Port.Trim();
        IReadOnlyList<(string Offset, string Path)> files = espIdf ?? [(settings.Offset, image)];
        await Task.Run(() => Flash(settings, board, target, port, files, progress), cancellationToken).ConfigureAwait(false);
    }

    private void Flash(EsptoolSettings settings, EspBoard board, TargetDescription target, string port,
        IReadOnlyList<(string Offset, string Path)> files, IProgress<FlashProgress>? progress)
    {
        var expected = EspLoaderChip.Named(settings.Chip) ?? throw new ChipSharpException(
            $"Target '{target.Name}': the flasher {FlasherName} does not know the chip \"{settings.Chip}\": flash it with " +
            "--flasher esptool.");
        var reset = ResetFor(port);
        var regions = files.Select(file => (Offset: ParseOffset(file.Offset), file.Path, Data: File.ReadAllBytes(file.Path))).ToList();
        try
        {
            using var link = SerialLink.Open(port, EspRomLoader.RomBaud);
            var loader = new EspRomLoader(link);
            progress?.Report(new FlashProgress($"{port}: connecting to the {expected.Name}'s ROM loader ({FlasherName}: " +
                "ChipSharp's own; --flasher esptool runs esptool)", 0));
            loader.Connect(reset);
            var chip = loader.Detect();
            if (chip != expected)
            {
                throw new ChipSharpException($"The chip on {port} is an {chip.Name}, not the {expected.Name} the {target.Name} " +
                    "has: flash it with its own board's target (-t).");
            }

            loader.AttachFlash(FlashSize(target));
            var speed = loader.ChangeBaud(settings.Baud)
                ? string.Create(CultureInfo.InvariantCulture, $", at {settings.Baud} bit/s")
                : "";
            long total = regions.Sum(region => (long)region.Data.Length), done = 0;
            foreach (var (offset, path, data) in regions)
            {
                var name = Path.GetFileName(path);
                var where = EspChip.Offset(offset);
                progress?.Report(new FlashProgress($"{port}: writing {name} at {where}{speed}", (double)done / total * 0.95));
                var sent = loader.WriteFlash(offset, data, compress: true);
                var compressed = sent < data.Length ? $" ({Size(sent)} sent compressed)" : "";
                done += data.Length;
                if (chip.Md5)
                {
                    var (md5, length) = EspRomLoader.ExpectedMd5(data);
                    var read = loader.FlashMd5(offset, length);
                    if (read != md5)
                    {
                        throw new ChipSharpException($"What the flash at {where} holds after writing {name} differs from the " +
                            $"file (its MD5 {read}, the file's {md5}): flash again (another USB cable or port).");
                    }

                    progress?.Report(new FlashProgress($"{port}: {name} at {where}: {Size(data.Length)}{compressed}, verified (MD5)",
                        (double)done / total * 0.95));
                }
                else
                {
                    progress?.Report(new FlashProgress($"{port}: {name} at {where}: {Size(data.Length)} written (the " +
                        $"{chip.Name}'s ROM gives no MD5 to verify it with)", (double)done / total * 0.95));
                }
            }

            loader.HardReset(reset);
            progress?.Report(new FlashProgress(reset == EspReset.None
                ? $"{port}: written and verified; the chip runs it when it starts from its flash"
                : $"{port}: written and verified; the {target.Name} runs it", 1));
        }
        catch (EspLoaderException e) when (e.NoAnswer)
        {
            throw new ChipSharpException($"The chip on {port} is not in download mode: {board.DownloadMode}, and flash again " +
                "(ChipSharp normally does this by itself through the USB port's reset lines); check that it is the board's " +
                $"port and the cable carries data. ({e.Message})", e);
        }
        catch (EspLoaderException e)
        {
            throw new ChipSharpException($"The board on {port} could not be flashed: {e.Message} Flash again, or with " +
                "--flasher esptool.", e);
        }
        catch (IOException e)
        {
            throw new ChipSharpException($"The connection to the board on {port} broke off: {e.Message}", e);
        }
    }

    /// <summary>
    /// How the chip on <paramref name="port"/> is reset into download mode: none through a TCP serial port; the chip's own
    /// USB Serial/JTAG's sequence when the port is its (USB 303a:1001); else a USB-UART bridge's.
    /// </summary>
    internal EspReset ResetFor(string port) =>
        port.StartsWith(SerialLink.SocketPrefix, StringComparison.OrdinalIgnoreCase) ? EspReset.None
        : _ports().FirstOrDefault(p => string.Equals(p.Name, port, StringComparison.OrdinalIgnoreCase)) is { } info
          && info.IsUsb(0x303A, 0x1001)
            ? EspReset.UsbSerialJtag
            : EspReset.Classic;

    /// <summary>The target's flash size ("esp.flashSize": "4MB"), in bytes; 4 MB when it does not say.</summary>
    internal static uint FlashSize(TargetDescription target)
    {
        var text = target.Setting("esp.flashSize")?.Trim().ToUpperInvariant();
        return text is not null && text.EndsWith("MB", StringComparison.Ordinal)
            && uint.TryParse(text[..^2], NumberStyles.None, CultureInfo.InvariantCulture, out var megabytes) && megabytes is > 0 and <= 128
            ? megabytes * 1024 * 1024
            : 4u * 1024 * 1024;
    }

    /// <summary>"0x10000" (or decimal) as a number.</summary>
    internal static uint ParseOffset(string offset)
    {
        var text = offset.Trim();
        var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return uint.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new ChipSharpException($"'{offset}' is not a flash offset, e.g. 0x10000.");
    }

    private static string Size(long bytes) => bytes >= 1024
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes");
}
