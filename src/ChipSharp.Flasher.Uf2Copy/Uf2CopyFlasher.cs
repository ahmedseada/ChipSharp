using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.Uf2Copy;

/// <summary>A drive of this computer: where its files are (E:\, /media/me/RPI-RP2) and its name (volume label).</summary>
public sealed record Uf2Drive(string Root, string? Label);

/// <summary>
/// The flasher "uf2-copy": copies a .uf2 onto the drive a board's UF2 boot loader shows, as one would by hand. The
/// Raspberry Pi Pico's boot ROM shows the drive RPI-RP2 when BOOTSEL is held as the board is plugged in; the board
/// writes each block into its flash as it arrives, then restarts and runs the program (and the drive goes away). The
/// drive's name is the target's "uf2Drive" (rp2040.json; NICENANO for the nRF52840 SuperMini's Adafruit bootloader); the
/// drive is <see cref="FlashOptions.Port"/> (a drive or a folder), else the one drive of that name. A boot loader's drive
/// has INFO_UF2.TXT, which is checked before the copy. The target's "uf2Enter", when it has one, says how the board shows
/// its drive in the messages ("double-tap the board's reset button"); the Pico's BOOTSEL otherwise. A board whose
/// console is its chip's own USB port ("consolePort": "usb") is rebooted into BOOTSEL through that port first, unless
/// its drive is there already (<see cref="Uf2Touch"/>); --port is then the drive, or the program's serial port.
/// </summary>
public sealed class Uf2CopyFlasher : IFlasher
{
    /// <summary>The file every UF2 boot loader's drive has (the boot loader's version and board).</summary>
    public const string InfoFile = "INFO_UF2.TXT";

    private readonly Func<IEnumerable<Uf2Drive>> _drives;
    private readonly Uf2Touch _touch;

    public Uf2CopyFlasher()
        : this(SystemDrives)
    {
    }

    /// <summary>For tests: the drives there are, from <paramref name="drives"/>.</summary>
    internal Uf2CopyFlasher(Func<IEnumerable<Uf2Drive>> drives)
        : this(drives, new Uf2Touch(drives))
    {
    }

    /// <summary>For tests: the drives there are, from <paramref name="drives"/>, and the touch's stand-ins.</summary>
    internal Uf2CopyFlasher(Func<IEnumerable<Uf2Drive>> drives, Uf2Touch touch)
    {
        _drives = drives;
        _touch = touch;
    }

    public string Name => "uf2-copy";

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var label = target.Setting("uf2Drive") is { Length: > 0 } named
            ? named
            : throw new ChipSharpException(
                $"Target '{target.Name}' is flashed by copying its .uf2 to the boot loader's drive, but does not say " +
                "that drive's name (\"uf2Drive\", e.g. \"RPI-RP2\" for a Pico).");
        var enter = target.Setting("uf2Enter");
        var given = string.IsNullOrWhiteSpace(options.Port) ? null : options.Port.Trim();
        var folder = !Uf2Touch.ConsoleOnUsb(target)
            ? given ?? FindDrive(label, enter)
            : given is not null && Directory.Exists(given)
                ? given
                : await _touch.FindDriveAsync(target, label, given, enter, progress, cancellationToken).ConfigureAwait(false);
        CheckDrive(folder, label, enter);

        var source = Path.GetFullPath(imagePath);
        var destination = Path.Combine(folder, Path.GetFileName(source));
        var size = new FileInfo(source).Length;
        progress?.Report(new FlashProgress(
            string.Create(CultureInfo.InvariantCulture, $"{folder}: copying {Path.GetFileName(source)} ({size} bytes)"), 0));
        await CopyAsync(source, destination, cancellationToken).ConfigureAwait(false);
        progress?.Report(new FlashProgress(
            $"{folder}: copied; the {target.Name} writes it into its flash, restarts and runs it", 1));
    }

    /// <summary>
    /// The one drive named <paramref name="label"/>; otherwise an error that says how to get it (<paramref name="enter"/>,
    /// the target's "uf2Enter", or the Pico's BOOTSEL), or which there are.
    /// </summary>
    internal string FindDrive(string label, string? enter = null)
    {
        var drives = _drives().Where(drive => IsNamed(drive, label)).ToList();
        return drives.Count switch
        {
            1 => drives[0].Root,
            0 => throw new ChipSharpException(
                $"No drive named {label} was found: {Enter(enter)}, and its boot loader shows as a drive of that name; " +
                $"or give the drive with --port, e.g. --port {(OperatingSystem.IsWindows() ? @"E:\" : OperatingSystem.IsMacOS() ? $"/Volumes/{label}" : $"/media/{Environment.UserName}/{label}")}."),
            _ => throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{drives.Count} drives are named {label}: {string.Join(", ", drives.Select(d => d.Root))}. Say which " +
                $"is the board's with --port, e.g. --port {drives[0].Root}.")),
        };
    }

    /// <summary>A drive of that name, by its label or (where drives are folders, on Linux and macOS) its folder's name.</summary>
    internal static bool IsNamed(Uf2Drive drive, string label) =>
        string.Equals(drive.Label, label, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileName(drive.Root.TrimEnd('/', '\\')), label, StringComparison.OrdinalIgnoreCase);

    /// <summary>How the board shows its boot loader's drive: the target's "uf2Enter", else the Pico's BOOTSEL.</summary>
    internal static string Enter(string? enter) => string.IsNullOrWhiteSpace(enter)
        ? "hold the board's BOOTSEL button while plugging it in by USB (or while pressing its reset)"
        : enter.Trim();

    /// <summary>The folder must be a UF2 boot loader's drive: it has INFO_UF2.TXT.</summary>
    private static void CheckDrive(string folder, string label, string? enter)
    {
        var shows = string.IsNullOrWhiteSpace(enter)
            ? "which shows when BOOTSEL is held while the board is plugged in"
            : $"which shows when you {enter.Trim()}";
        if (!Directory.Exists(folder))
        {
            throw new ChipSharpException(
                $"'{folder}' is not there: give the drive of the board's boot loader ({label}), {shows}.");
        }

        if (!File.Exists(Path.Combine(folder, InfoFile)))
        {
            throw new ChipSharpException(
                $"'{folder}' is not a UF2 boot loader's drive (it has no {InfoFile}): give the board's ({label}), {shows}.");
        }
    }

    /// <summary>
    /// Copies the image, its bytes written through to the drive. The board restarts once it has the last block, and
    /// the drive goes with it: an error after every byte was written (closing the file) is not one.
    /// </summary>
    private static async Task CopyAsync(string source, string destination, CancellationToken cancellationToken)
    {
        var written = false;
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
                FileOptions.Asynchronous);
            await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            written = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!written)
            {
                throw new ChipSharpException($"Cannot copy '{source}' to '{destination}': {e.Message}", e);
            }
        }
    }

    /// <summary>The drives there are now, with their labels; those not ready (a card reader with no card) left out.</summary>
    private static List<Uf2Drive> SystemDrives()
    {
        var drives = new List<Uf2Drive>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady)
                {
                    drives.Add(new Uf2Drive(drive.RootDirectory.FullName, drive.VolumeLabel));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a drive that will not say: not a boot loader's
            }
        }

        return drives;
    }
}
