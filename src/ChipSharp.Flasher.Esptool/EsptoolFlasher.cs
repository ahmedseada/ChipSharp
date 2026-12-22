using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;

namespace ChipSharp.Flasher.Esptool;

/// <summary>
/// The flasher "esptool": writes an ESP image (<c>.bin</c>) into an Espressif board's flash with esptool, through its USB
/// port, which esptool uses to reset the chip into the ROM's download mode:
/// <code>
/// esptool --chip esp32c5 -p COM5 -b 460800 write-flash 0x2000 Blink.rom.bin
/// esptool --chip esp32 -p COM7 -b 460800 write-flash 0x1000 Blink.rom.bin
/// esptool --chip esp32s3 -p COM6 -b 460800 write-flash 0x0 Blink.rom.bin
/// esptool --chip esp32c6 -p COM8 -b 460800 write-flash 0x0 Blink.rom.bin
/// esptool --chip esp32c3 -p COM9 -b 460800 write-flash 0x0 Blink.rom.bin
/// </code>
/// The target's "esptool" settings give the chip (<c>--chip</c>), the flash offset the image goes to (where the chip's
/// ROM looks for it: <see cref="EspChip.RomBootOffset"/>, which they must agree with) and the speed (<c>-b</c>). The image
/// is the ROM-direct one (<c>Name.rom.bin</c>); the ESP-IDF app (<c>Name.bin</c>) and an image for another chip are
/// refused (<see cref="CheckImage"/>). esptool 5 spells the command <c>write-flash</c>, esptool 4 <c>write_flash</c>;
/// <c>version</c> says which it is. The port is <see cref="FlashOptions.Port"/>, else the one that looks like the
/// board's (<see cref="EspPorts.Choose(IReadOnlyList{SerialPortInfo}, EspBoard)"/>, by the USB ids of the board's ports:
/// <see cref="EspBoard.For(TargetDescription)"/>, its file's or its chip's devkit's), and the messages name the board's
/// ports and buttons. esptool itself is found by <see cref="FindEsptool"/>.
/// </summary>
public sealed class EsptoolFlasher : IFlasher
{
    /// <summary>The environment variable that points at esptool (esptool.exe, esptool.py, or their folder).</summary>
    public const string EsptoolVariable = "CHIPSHARP_ESPTOOL";

    /// <summary>Its id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\esptool-&lt;version&gt;.</summary>
    public const string ToolId = "esptool";

    /// <summary>Where ChipSharp looks for esptool on Windows after the PATH, as for easypdkprog: D:\Tools\esptool\Scripts (a Python venv's).</summary>
    public const string ToolsFolder = @"D:\Tools\esptool\Scripts";

    /// <summary>Where Espressif's standalone esptool (the release's esptool-*-windows-amd64.zip, unpacked under D:\Tools\esptool) is looked for after <see cref="ToolsFolder"/>.</summary>
    public const string StandaloneFolder = @"D:\Tools\esptool\esptool-windows-amd64";

    private readonly EsptoolLocator _locator;
    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;

    public EsptoolFlasher()
        : this(Environment.GetEnvironmentVariable, SerialPorts.List, EsptoolLocator.Imports,
            OperatingSystem.IsWindows() ? [ToolsFolder, StandaloneFolder] : [])
    {
    }

    /// <summary>
    /// For tests: reads environment variables through <paramref name="environment"/>, lists the serial ports with
    /// <paramref name="ports"/> and asks <paramref name="canImportEsptool"/> whether a Python has esptool.
    /// </summary>
    internal EsptoolFlasher(Func<string, string?> environment, Func<IReadOnlyList<SerialPortInfo>> ports,
        Func<string, bool> canImportEsptool, IReadOnlyList<string>? toolsFolders = null)
    {
        _locator = new EsptoolLocator(environment, canImportEsptool, toolsFolders ?? []);
        _ports = ports;
    }

    public string Name => "esptool";

    /// <summary>esptool: the variable CHIPSHARP_ESPTOOL, else the PATH, else <see cref="ToolsFolder"/>, else a Python that has it, else the one <c>chipsharp setup</c> installed; else an error that says how to get it.</summary>
    public EsptoolTool FindEsptool() => _locator.Find();

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var settings = EsptoolSettings.Read(target);
        var board = EspBoard.For(target);
        var image = Path.GetFullPath(imagePath);
        // an ESP-IDF app (a program that uses Wifi: src/ChipSharp.Abstractions/EspIdfBuild.cs) is three files; any other
        // image the ROM-direct one, checked as before
        var espIdf = EspIdfFiles(image, target);
        if (espIdf is null)
        {
            CheckImage(image, settings);
        }

        var esptool = FindEsptool();
        var port = string.IsNullOrWhiteSpace(options.Port) ? EspPorts.Choose(_ports(), board) : options.Port.Trim();

        var (_, said) = await ProgrammerTool.RunAsync("esptool", esptool.Path, [.. esptool.Prefix, "version"], cancellationToken)
            .ConfigureAwait(false);
        var major = MajorVersion(said);
        var arguments = espIdf is null ? Arguments(settings, major, port, image) : Arguments(settings, major, port, espIdf);

        progress?.Report(new FlashProgress($"{port}: {esptool.Display} {CommandLine(arguments)}", 0));
        var (exitCode, output) = await ProgrammerTool.RunAsync("esptool", esptool.Path, [.. esptool.Prefix, .. arguments],
            cancellationToken).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new ChipSharpException(Failure(settings, board, port, image, exitCode, output));
        }

        progress?.Report(new FlashProgress($"{port}: written and verified; the {target.Name} runs it", 1));
    }

    /// <summary>
    /// Refuses a file the ROM does not boot at the offset: one that is not an ESP image, one for another chip (its header's
    /// chip id), and the ESP-IDF app (<c>Name.bin</c>), which is for flash offset 0x10000 behind ESP-IDF's second-stage
    /// bootloader: it has segments at flash-mapped addresses (the chip's DROM and IROM: <see cref="EspChip.IsMapped"/>),
    /// which only that bootloader maps, and the ROM's offset (0x2000 on the C5, 0x1000 on the ESP32, 0x0 on the S3, the C6 and the C3) is
    /// where that bootloader would be. <c>chipsharp build</c> writes the ROM-direct image beside it, <c>Name.rom.bin</c>,
    /// whose segments are all in RAM; the error names it.
    /// </summary>
    internal static void CheckImage(string imagePath, EsptoolSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.Equals(settings.Chip, Esp8266Chip, StringComparison.OrdinalIgnoreCase))
        {
            CheckEsp8266Image(imagePath, settings);
            return;
        }

        var name = Path.GetFileName(imagePath);
        EspImage image;
        try
        {
            image = EspImage.Read(File.ReadAllBytes(imagePath));
        }
        catch (ChipSharpException e)
        {
            throw new ChipSharpException($"'{name}' cannot be written at {settings.Offset}, where the {settings.Chip}'s ROM " +
                $"boots an image from: {e.Message} Flash the program's .dll, or the .rom.bin chipsharp build wrote.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"'{imagePath}' cannot be read: {e.Message}", e);
        }

        var chip = EspChip.All.FirstOrDefault(c => string.Equals(c.Esptool, settings.Chip, StringComparison.OrdinalIgnoreCase));
        if (chip is not null && image.ChipId != chip.ChipId)
        {
            var other = EspChip.ById(image.ChipId);
            throw new ChipSharpException($"'{name}' is an image for {(other is null ? "another chip" : "the " + other.Name)} (chip id " +
                $"{image.ChipId} in its header), not for the {chip.Name} (chip id {chip.ChipId}) this board has: build the program for " +
                "this board's target (-t), or flash the image with its own board's.");
        }

        var mapping = chip ?? EspChip.ById(image.ChipId) ?? EspChip.Esp32c5;
        if (image.Segments.Any(segment => mapping.IsMapped(segment.Address)))
        {
            var program = Path.GetFileNameWithoutExtension(name);
            var rom = $"{program}.{EspImageFormat.RomSuffix}.bin";
            throw new ChipSharpException($"'{name}' is the ESP-IDF app image (for flash offset 0x10000, behind ESP-IDF's " +
                $"bootloader: Wokwi, or a board that keeps its factory bootloader), not the image the {settings.Chip}'s ROM boots " +
                $"at {settings.Offset}: flash '{rom}', the ROM-direct image chipsharp build wrote beside it, or the program's " +
                ".dll (chipsharp flash builds it and writes the ROM-direct image).");
        }
    }

    /// <summary>
    /// The three files of an ESP-IDF app at their flash offsets (the Wi-Fi study, section 2.1 step 4), when
    /// <paramref name="imagePath"/> is one: the target's chip file has an "espIdf" block (src/ChipSharp.Abstractions/
    /// EspIdfBuild.cs) with the offsets ("bootloader", "partitionTable", "app"), and the image is the app chipsharp build
    /// wrote (an ESP image for the target's chip with segments the bootloader maps from the flash) with Name.bootloader.bin
    /// and Name.partitions.bin beside it: ESP-IDF's bootloader, the partition table, then the app. Null for any other image,
    /// and for such an image with neither of the two beside it (the freestanding build's Name.bin, for Wokwi), which
    /// <see cref="CheckImage"/> refuses naming the ROM-direct image.
    /// </summary>
    /// <exception cref="ChipSharpException">It is such an app, with one of the two beside it and not the other.</exception>
    public static IReadOnlyList<(string Offset, string Path)>? EspIdfFiles(string imagePath, TargetDescription target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        if (!EspIdfBuild.Available(target) || target.Setting("esp.chipId") is null || !File.Exists(imagePath))
        {
            return null;
        }

        EspImage image;
        try
        {
            image = EspImage.Read(File.ReadAllBytes(imagePath));
        }
        catch (ChipSharpException)
        {
            return null; // not an ESP image: CheckImage says so
        }

        var chip = EspChip.For(target);
        if (image.ChipId != chip.ChipId || !image.Segments.Any(segment => chip.IsMapped(segment.Address)))
        {
            return null; // another chip's image, or the ROM-direct one: CheckImage says what it is
        }

        var program = Path.Combine(Path.GetDirectoryName(imagePath)!, Path.GetFileNameWithoutExtension(imagePath));
        string Offset(string key) => target.Setting($"{EspIdfBuild.Key}.{key}") is { Length: > 0 } offset
            ? offset
            : throw new ChipSharpException($"Target '{target.Name}': '{EspIdfBuild.Key}.{key}' is missing, the flash offset of an ESP-IDF app's file.");
        (string Offset, string Path)[] files =
        [
            (Offset("bootloader"), program + ".bootloader.bin"),
            (Offset("partitionTable"), program + ".partitions.bin"),
            (Offset("app"), Path.GetFullPath(imagePath)),
        ];
        var missing = files.Where(file => !File.Exists(file.Path)).Select(file => $"'{Path.GetFileName(file.Path)}'").ToList();
        if (missing.Count == 2)
        {
            // neither ESP-IDF file beside it: the freestanding build's Name.bin (for Wokwi, written beside Name.rom.bin), or an
            // app taken from its folder, which CheckImage refuses naming the ROM-direct image and the .dll, as it did before
            // the board's chip file had an "espIdf" block (the ESP32-C3's, C6's and C5's since Wi-Fi wave 2's D2)
            return null;
        }

        return missing.Count == 0
            ? files
            : throw new ChipSharpException($"'{Path.GetFileName(imagePath)}' is an ESP-IDF app (a program that uses Wifi), which " +
                $"chipsharp flash writes with ESP-IDF's bootloader and the partition table chipsharp build wrote beside it: " +
                $"{string.Join(" and ", missing)} {(missing.Count == 1 ? "is" : "are")} not there. Flash the program's .dll " +
                "(chipsharp flash builds it and writes the three).");
    }

    /// <summary>esptool's name of the ESP8266, whose image is the version 1 image (<see cref="Esp8266Image"/>), not an ESP32's.</summary>
    public const string Esp8266Chip = "esp8266";

    /// <summary>
    /// Refuses a file the ESP8266's ROM does not boot at flash offset 0: one that is not its version 1 image (the ESP32s'
    /// images start with the same 0xe9, then an extended header the ESP8266's ROM does not read: their segments would load
    /// wrong), or whose segments are not in IRAM and DRAM (the ROM loads only RAM; the code for the flash is past the image,
    /// at its own offset, in the file <c>chipsharp build</c> writes).
    /// </summary>
    private static void CheckEsp8266Image(string imagePath, EsptoolSettings settings)
    {
        var name = Path.GetFileName(imagePath);
        Esp8266Image image;
        try
        {
            image = Esp8266Image.Read(File.ReadAllBytes(imagePath));
        }
        catch (ChipSharpException e)
        {
            throw new ChipSharpException($"'{name}' cannot be written at {settings.Offset}, where the ESP8266's ROM boots an " +
                $"image from: {e.Message} Flash the program's .dll, or the .bin chipsharp build wrote for an ESP8266 board.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"'{imagePath}' cannot be read: {e.Message}", e);
        }

        if (image.Segments.FirstOrDefault(s => !Esp8266ImageFormat.RomLoad.Any(r => s.Address >= r.Start && s.Address < r.End))
            is { } stray)
        {
            throw new ChipSharpException($"'{name}' is not an image the ESP8266's ROM boots: it loads a segment at " +
                $"0x{stray.Address:x8}, outside its IRAM and DRAM (an ESP32's image, or another chip's). Build the program for " +
                "this board's target (-t), or flash the image with its own board's.");
        }
    }

    /// <summary>
    /// esptool's arguments: <c>--chip</c>, the port, the speed, then the write of the image at the offset:
    /// <c>write-flash</c> for esptool 5 and later (and when the version is not known), <c>write_flash</c> for esptool 4
    /// and earlier.
    /// </summary>
    public static IReadOnlyList<string> Arguments(EsptoolSettings settings, int? majorVersion, string port, string imagePath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        return
        [
            "--chip", settings.Chip, "-p", port, "-b", settings.Baud.ToString(CultureInfo.InvariantCulture),
            majorVersion is < 5 ? "write_flash" : "write-flash", settings.Offset, imagePath,
        ];
    }

    /// <summary>
    /// esptool's arguments for several files at their offsets in one write (an ESP-IDF app's three:
    /// <see cref="EspIdfFiles"/>): <c>--chip</c>, the port, the speed, <c>write-flash</c> (<c>write_flash</c> for esptool 4),
    /// then each offset and file, as ESP-IDF's own flash_args lists them.
    /// </summary>
    public static IReadOnlyList<string> Arguments(EsptoolSettings settings, int? majorVersion, string port,
        IReadOnlyList<(string Offset, string Path)> files)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        ArgumentNullException.ThrowIfNull(files);

        return
        [
            "--chip", settings.Chip, "-p", port, "-b", settings.Baud.ToString(CultureInfo.InvariantCulture),
            majorVersion is < 5 ? "write_flash" : "write-flash", .. files.SelectMany(file => new[] { file.Offset, file.Path }),
        ];
    }

    /// <summary>The major version in what <c>esptool version</c> prints ("esptool v5.0.0", "esptool.py v4.8.1"); null when there is none.</summary>
    public static int? MajorVersion(string output)
    {
        var match = Regex.Match(output ?? "", @"(?<![\w.])v?(\d+)\.\d+");
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The arguments as a command line shows them: those with a space in quotes.</summary>
    public static string CommandLine(IEnumerable<string> arguments) => ProgrammerTool.CommandLine(arguments);

    /// <summary>
    /// What a failed esptool says: which file and port, the exit code, what is likely wrong (with <paramref name="board"/>'s
    /// buttons), and esptool's last lines.
    /// </summary>
    internal static string Failure(EsptoolSettings settings, EspBoard board, string port, string imagePath, int exitCode,
        string output)
    {
        var hint = Hint(settings, board, port, output);
        return string.Create(CultureInfo.InvariantCulture,
            $"esptool could not flash '{Path.GetFileName(imagePath)}' to the board on {port} (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said("esptool", output);
    }

    private static string? Hint(EsptoolSettings settings, EspBoard board, string port, string output)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);

        if (Says("could not open port", "permissionerror", "access is denied", "resource busy"))
        {
            return $"{port} could not be opened: check that it is the board's port and that nothing else has it open, such " +
                "as a serial monitor.";
        }

        if (Says("invalid choice", "is not a valid chip", "unsupported chip", "no such command", "invalid value for '--chip'"))
        {
            return $"This esptool does not know the chip {settings.Chip}: update it (py -m pip install -U esptool).";
        }

        if (Says("this chip is", "chip type"))
        {
            return $"The chip on that board is not a {settings.Chip}: flash it with its own board's target (-t).";
        }

        if (Says("failed to connect", "wrong boot mode", "no serial data received", "timed out waiting for packet header",
                "write timeout", "serial exception"))
        {
            return $"The chip on {port} is not in download mode: {board.DownloadMode}, and flash again (esptool normally " +
                "does this by itself through the USB port's reset lines); check that it is the board's port and the cable " +
                "carries data.";
        }

        if (Says("md5", "verification failed", "hash of data verified failed"))
        {
            return "What esptool read back from the flash differs from the file: try again (another USB cable or port).";
        }

        return null;
    }
}

/// <summary>esptool's settings for a board: the chip (<c>--chip</c>), the flash offset of the image and the speed (<c>-b</c>).</summary>
/// <param name="Chip">The chip, as esptool names it, e.g. "esp32c5".</param>
/// <param name="Offset">Where in the flash the image goes, e.g. "0x2000": the ESP32-C5's ROM loads its image from there.</param>
/// <param name="Baud">The serial port's speed, e.g. 460800.</param>
public sealed record EsptoolSettings(string Chip, string Offset, int Baud)
{
    /// <summary>The speed when the target gives none.</summary>
    public const int DefaultBaud = 460800;

    /// <summary>The settings of <paramref name="target"/>: "esptool.chip", "esptool.offset" and, optionally, "esptool.baud".</summary>
    public static EsptoolSettings Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        string Required(string key, string example) =>
            target.Setting(key) is { Length: > 0 } value
                ? value
                : throw new ChipSharpException($"Target '{target.Name}' is flashed with esptool but does not say {example}.");

        var chip = Required("esptool.chip", "which chip it is (\"esptool\": { \"chip\": \"esp32c5\" })");
        var offset = Required("esptool.offset", "where the image goes in the flash (\"esptool\": { \"offset\": \"0x2000\" })");
        var baudText = target.Setting("esptool.baud");
        var baud = DefaultBaud;
        if (baudText is not null && !(int.TryParse(baudText, NumberStyles.None, CultureInfo.InvariantCulture, out baud) && baud > 0))
        {
            throw new ChipSharpException(
                $"Target '{target.Name}': \"esptool.baud\" must be a number of bits a second, e.g. 460800, not '{baudText}'.");
        }

        Agree(target, chip, offset);
        return new EsptoolSettings(chip, offset, baud);
    }

    /// <summary>
    /// The chip and the offset agree with the image's chip (<c>"esp.chipId"</c>, when the target has one ChipSharp
    /// knows): esptool's name of it, and the flash offset its ROM boots from (BOOTLOADER_FLASH_OFFSET), where the
    /// ROM-direct image must go.
    /// </summary>
    private static void Agree(TargetDescription target, string chip, string offset)
    {
        if (target.Setting("esp.chipId") is null)
        {
            return;
        }

        var esp = EspChip.For(target);
        if (!string.Equals(chip, esp.Esptool, StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"Target '{target.Name}': \"esptool.chip\" is \"{chip}\", but its image is the " +
                $"{esp.Name}'s (\"esp.chipId\" {esp.ChipId}), which esptool calls \"{esp.Esptool}\".");
        }

        var digits = offset.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? offset[2..] : offset;
        if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) || value != esp.RomBootOffset)
        {
            throw new ChipSharpException($"Target '{target.Name}': \"esptool.offset\" is \"{offset}\", but the {esp.Name}'s ROM boots " +
                $"the image from {EspChip.Offset(esp.RomBootOffset)} (esptool's BOOTLOADER_FLASH_OFFSET), where chipsharp flash writes " +
                "the ROM-direct image.");
        }
    }
}
