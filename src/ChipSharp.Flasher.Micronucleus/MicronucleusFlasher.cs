using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Micronucleus;

/// <summary>
/// The flasher "micronucleus": writes a .hex into a Digispark (an ATtiny85 with the micronucleus bootloader) through its
/// USB plug, with micronucleus's own command-line tool (https://github.com/micronucleus/micronucleus, commandline/), as
/// Digistump's Arduino core does:
/// <code>
/// micronucleus --run --timeout 60 Blink.hex
/// </code>
/// micronucleus waits for the bootloader to come (it does when the board is plugged in, for some 6 s), writes the program
/// below it, and with <c>--run</c> starts it at once; <c>--timeout</c> (the target's "micronucleus.timeout", 60 s unless
/// it says another) is how long it waits. So the board is plugged in after the flash starts: a board plugged in already
/// runs its program, and must be plugged in again. The bootloader is USB 16d0:0753, which on Windows needs the libusb
/// driver (Digistump's driver package, or Zadig); without it micronucleus never sees the board, and times out.
/// micronucleus itself is found by <see cref="FindMicronucleus"/>. <see cref="FlashOptions.Port"/> is not used: the
/// bootloader is found by its USB ids.
/// </summary>
public sealed class MicronucleusFlasher : IFlasher
{
    /// <summary>The environment variable that points at micronucleus (micronucleus.exe, or its folder).</summary>
    public const string MicronucleusVariable = "CHIPSHARP_MICRONUCLEUS";

    /// <summary>Where ChipSharp looks for micronucleus on Windows after the PATH: D:\Tools\micronucleus.</summary>
    public const string ToolsFolder = @"D:\Tools\micronucleus";

    /// <summary>Its id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\micronucleus-&lt;version&gt;.</summary>
    public const string ToolId = "micronucleus";

    /// <summary>How long micronucleus waits for the board to be plugged in, unless the target says another.</summary>
    public const int DefaultTimeout = 60;

    /// <summary>The bootloader's USB ids (micronucleus's usbconfig.h and micronucleus_lib.h: 0x16d0, 0x0753).</summary>
    public const string UsbIds = "16d0:0753";

    /// <summary>On Windows, the driver the bootloader needs for micronucleus (libusb), for messages.</summary>
    internal const string Driver =
        "the libusb driver: Digistump's driver package (https://github.com/digistump/DigistumpArduino/releases, " +
        "Digistump.Drivers.zip: Install Drivers), or Zadig (https://zadig.akeo.ie: plug the board in, and within its 6 s " +
        $"pick \"Unknown Device\" or \"Digispark Bootloader\", USB {UsbIds}, then libusb-win32, Install Driver)";

    private readonly Func<string, string?> _environment;
    private readonly string _toolsFolder;

    public MicronucleusFlasher()
        : this(Environment.GetEnvironmentVariable)
    {
    }

    /// <summary>
    /// For tests: reads environment variables (CHIPSHARP_MICRONUCLEUS, PATH) through <paramref name="environment"/>, and
    /// looks in <paramref name="toolsFolder"/> instead of <see cref="ToolsFolder"/>, so that what is installed on the
    /// computer running the tests does not decide them.
    /// </summary>
    internal MicronucleusFlasher(Func<string, string?> environment, string? toolsFolder = null)
    {
        _environment = environment;
        _toolsFolder = toolsFolder ?? ToolsFolder;
    }

    public string Name => "micronucleus";

    /// <summary>What to do when micronucleus is missing: Windows' advice, or that of Linux and macOS.</summary>
    internal static string Advice => OperatingSystem.IsWindows() ? WindowsAdvice : UnixAdvice;

    private static string UnixAdvice =>
        "micronucleus writes a program into a Digispark (an ATtiny85 with the micronucleus bootloader) through its USB " +
        "plug, when chipsharp flash --flasher micronucleus runs it. chipsharp setup -t digispark --with-fallback installs it; " +
        "or get it from " +
        "https://github.com/micronucleus/micronucleus/releases (micronucleus, in v2.6's " +
        "micronucleus-cli-...-x86_64-Linux.zip for Linux) or with Digistump's Arduino core " +
        $"(~/.arduino15/packages/digistump/tools/micronucleus); set {MicronucleusVariable} to it, or put its folder on the " +
        "PATH. On Linux the bootloader needs a udev rule (the project's 49-micronucleus.rules), or root.";

    private static string WindowsAdvice =>
        "micronucleus writes a program into a Digispark (an ATtiny85 with the micronucleus bootloader) through its USB " +
        "plug. Get it from https://github.com/micronucleus/micronucleus/releases (micronucleus.exe, in v2.6's " +
        "micronucleus-cli-...-x86_64-MINGW64_NT-....zip for Windows) or with Digistump's Arduino core " +
        "(Arduino15\\packages\\digistump\\tools\\micronucleus); put it in " +
        $"{ToolsFolder}, where ChipSharp finds it, set {MicronucleusVariable} to its " +
        $"{ProgrammerTool.FileName("micronucleus")}, or put its folder on the PATH. On Windows the bootloader needs {Driver}.";

    /// <summary>
    /// micronucleus: the environment variable CHIPSHARP_MICRONUCLEUS (which must hold it: the file, or its folder), else
    /// micronucleus on the PATH, else on Windows D:\Tools\micronucleus, else the one <c>chipsharp setup</c> installed
    /// (<see cref="InstalledTools"/>); else an error that says where it looked and how to get it.
    /// </summary>
    public string FindMicronucleus()
    {
        if (ProgrammerTool.FromVariable("micronucleus", MicronucleusVariable, _environment, Advice) is { } set)
        {
            return set;
        }

        string[] folders = OperatingSystem.IsWindows() ? [_toolsFolder] : [];
        if ((ProgrammerTool.OnPath("micronucleus", _environment) ?? ProgrammerTool.InFolders("micronucleus", folders)
                ?? ProgrammerTool.Installed(ToolId, "micronucleus", _environment)) is { } found)
        {
            return found;
        }

        var places = folders.Select(folder => $"'{folder}'").Concat(ProgrammerTool.InstalledPlace(ToolId, _environment)).ToList();
        var looked = places.Count == 0 ? "" : $" and in {string.Join(", ", places)}";
        throw new ChipSharpException($"micronucleus was not found (looked on the PATH{looked}). {Advice}");
    }

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var hex = Path.GetFullPath(imagePath);
        if (!string.Equals(Path.GetExtension(hex), ".hex", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException(
                $"micronucleus writes Intel HEX files here, and '{Path.GetFileName(hex)}' is not a .hex: give it the .hex " +
                $"chipsharp build wrote for target '{target.Name}'.");
        }

        var timeout = Timeout(target);
        var micronucleus = FindMicronucleus();
        var arguments = Arguments(hex, timeout);
        var seconds = timeout.ToString(CultureInfo.InvariantCulture);

        progress?.Report(new FlashProgress($"micronucleus {ProgrammerTool.CommandLine(arguments)}", 0));
        progress?.Report(new FlashProgress(
            $"plug the {target.Name} in now: micronucleus waits {seconds} s for its bootloader (a board plugged in already " +
            "runs its program: unplug it and plug it in again)", 0));
        var (exitCode, output) = await ProgrammerTool.RunAsync("micronucleus", micronucleus, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new ChipSharpException(Failure(target, hex, timeout, exitCode, output));
        }

        progress?.Report(new FlashProgress($"written; the {target.Name} runs it", 1));
    }

    /// <summary>
    /// micronucleus's arguments: start the program once it is written (<c>--run</c>), wait so long for the board
    /// (<c>--timeout</c>, seconds), the file (Intel HEX, micronucleus's default type).
    /// </summary>
    public static IReadOnlyList<string> Arguments(string hexPath, int timeout = DefaultTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hexPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, 1);

        return ["--run", "--timeout", timeout.ToString(CultureInfo.InvariantCulture), hexPath];
    }

    /// <summary>The target's "micronucleus.timeout", seconds: <see cref="DefaultTimeout"/> when it says none.</summary>
    public static int Timeout(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Setting("micronucleus.timeout") switch
        {
            null => DefaultTimeout,
            var text when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds is >= 1 and <= 3600 => seconds,
            var text => throw new ChipSharpException($"Target '{target.Name}': \"micronucleus.timeout\" must be the seconds " +
                $"micronucleus waits for the board, 1 to 3600, not '{text}'."),
        };
    }

    /// <summary>
    /// What a failed micronucleus says: which file and the exit code, what is likely wrong (from what it printed: no
    /// board came, the program is too big, the USB transfer failed), and its last lines.
    /// </summary>
    internal static string Failure(TargetDescription target, string hexPath, int timeout, int exitCode, string output)
    {
        var hint = Hint(target, timeout, output);
        return string.Create(CultureInfo.InvariantCulture,
            $"micronucleus could not write '{Path.GetFileName(hexPath)}' to the {target.Name} (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said("micronucleus", output);
    }

    private static string? Hint(TargetDescription target, int timeout, string output)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);
        var seconds = timeout.ToString(CultureInfo.InvariantCulture);

        if (Says("too big"))
        {
            var room = target.Memory.TryGetValue("flash", out var flash)
                ? $" ({flash.Size.ToString(CultureInfo.InvariantCulture)} bytes on the {target.Name})"
                : "";
            return $"The program does not fit below the bootloader{room}: make it smaller. An older micronucleus leaves less " +
                "room than a newer one.";
        }

        if (Says("Device search timed out", "timed out"))
        {
            return $"No Digispark bootloader came within {seconds} s. Plug the board in after chipsharp flash starts (one " +
                "plugged in already runs its program: unplug it and plug it in again), with a USB cable that carries data. " +
                (OperatingSystem.IsWindows()
                    ? $"On Windows the bootloader (USB {UsbIds}) needs {Driver}: without it micronucleus never sees the board. "
                    : "") +
                "A USB 3 port can miss the bootloader's low-speed USB: try a USB 2 port or a hub.";
        }

        if (Says("Error loading or parsing hex file", "Error opening", "No data in input file"))
        {
            return "micronucleus could not read the file: give it the .hex chipsharp build wrote.";
        }

        if (Says("Flash erase error", "Flash write error", "Run error", "Connection to device lost",
                "Automatic reconnection not working"))
        {
            return "The USB transfer to the bootloader failed: unplug the board, run chipsharp flash again and plug it in " +
                "then; a USB 2 port or a hub is often surer than a USB 3 port.";
        }

        return null;
    }
}
