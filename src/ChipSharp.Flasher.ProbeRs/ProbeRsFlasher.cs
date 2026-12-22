using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.ProbeRs;

/// <summary>
/// The flasher "probe-rs": writes a program into an Arm chip (the Blue Pill's STM32F103C8) through a debug probe on its
/// SWD pins (an ST-LINK V2, a WCH-LinkE in its CMSIS-DAP mode, any probe probe-rs knows), with probe-rs
/// (https://probe.rs), then resets the chip, which runs it:
/// <code>
/// probe-rs download --chip STM32F103C8 --verify --non-interactive --disable-progressbars Blink.elf
/// probe-rs reset --chip STM32F103C8 --non-interactive
/// </code>
/// The target's "probeRs" settings give the chip, as probe-rs names it (<c>--chip</c>: probe-rs chip list; a GD32F103C8
/// sold as an STM32F103C8 is written as GD32F103C8), and whether to connect with the reset pin held
/// (<c>--connect-under-reset</c>, "probeRs.connectUnderReset": the probe's NRST must be wired to the board's). The
/// program is the .elf the build writes (a target with no "image"), which says its own addresses; a .hex too, and a .bin,
/// written at the flash's origin. <see cref="FlashOptions.Port"/> is the probe to use when more than one is plugged in
/// (<c>--probe</c>: VID:PID or VID:PID:serial, as <c>probe-rs list</c> shows them). When probe-rs fails, the flasher says
/// what is likely wrong, from what it printed and the probes plugged in (<see cref="Probes"/>). probe-rs itself is found by
/// <see cref="FindProbeRs"/>.
/// </summary>
public sealed class ProbeRsFlasher : IFlasher
{
    /// <summary>The environment variable that points at probe-rs (probe-rs.exe, or its folder).</summary>
    public const string ProbeRsVariable = "CHIPSHARP_PROBE_RS";

    /// <summary>Where ChipSharp looks for probe-rs on Windows after the PATH: D:\Tools\probe-rs.</summary>
    public const string ToolsFolder = @"D:\Tools\probe-rs";

    /// <summary>The tool's name, as its program file is called (probe-rs.exe on Windows).</summary>
    public const string ToolName = "probe-rs";

    /// <summary>Its id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\probe-rs-&lt;version&gt;.</summary>
    public const string ToolId = "probe-rs";

    /// <summary>What an ST-LINK V2 needs on Windows for probe-rs, for messages.</summary>
    internal const string StLinkDriver =
        "ST's ST-LINK driver (STSW-LINK009, https://www.st.com/en/development-tools/stsw-link009.html) or WinUSB (with " +
        "Zadig, https://zadig.akeo.ie: Options > List All Devices, the ST-LINK, WinUSB)";

    /// <summary>The ST-LINK V2's firmware probe-rs needs, for messages.</summary>
    internal const string StLinkFirmware =
        "firmware V2J26 or later (ST's ST-LINK upgrade, STSW-LINK007, https://www.st.com/en/development-tools/stsw-link007.html, " +
        "updates a clone too)";

    /// <summary>How to put a WCH-LinkE in its Arm mode (CMSIS-DAP), in which probe-rs reaches an Arm chip, for messages.</summary>
    internal const string WchLinkDap = "wlink mode-switch --dap, or WCH-LinkUtility's mode setting";

    private readonly Func<string, string?> _environment;
    private readonly Func<IReadOnlyList<UsbDeviceInfo>?> _devices;
    private readonly string _toolsFolder;

    public ProbeRsFlasher()
        : this(Environment.GetEnvironmentVariable, Probes.List)
    {
    }

    /// <summary>
    /// For tests: reads environment variables (CHIPSHARP_PROBE_RS, PATH) through <paramref name="environment"/>, lists the
    /// probes plugged in with <paramref name="devices"/> (null: this computer cannot say), and looks in
    /// <paramref name="toolsFolder"/> instead of <see cref="ToolsFolder"/>, so that what is installed on the computer running
    /// the tests does not decide them.
    /// </summary>
    internal ProbeRsFlasher(Func<string, string?> environment, Func<IReadOnlyList<UsbDeviceInfo>?> devices,
        string? toolsFolder = null)
    {
        _environment = environment;
        _devices = devices;
        _toolsFolder = toolsFolder ?? ToolsFolder;
    }

    public string Name => "probe-rs";

    /// <summary>What to do when probe-rs is missing: Windows' advice, or that of Linux and macOS.</summary>
    internal static string Advice => OperatingSystem.IsWindows() ? WindowsAdvice : UnixAdvice;

    private static string UnixAdvice =>
        "probe-rs writes a program into an Arm chip (the Blue Pill's STM32F103C8) through a debug probe on its SWD pins (an " +
        "ST-LINK V2, a WCH-LinkE in its CMSIS-DAP mode, ...), when chipsharp flash --flasher probe-rs runs it. chipsharp " +
        "setup -t <board> --with-fallback installs it; or download it from " +
        "https://github.com/probe-rs/probe-rs/releases (for Linux probe-rs-tools-x86_64-unknown-linux-gnu.tar.xz) and set " +
        $"{ProbeRsVariable} to its {ToolName}, or put its folder on the PATH. On Linux a probe needs probe-rs's udev rules, " +
        "or root.";

    private static string WindowsAdvice =>
        "probe-rs writes a program into an Arm chip (the Blue Pill's STM32F103C8) through a debug probe on its SWD pins (an " +
        "ST-LINK V2, a WCH-LinkE in its CMSIS-DAP mode, ...). Download it from https://github.com/probe-rs/probe-rs/releases " +
        $"(for Windows probe-rs-tools-x86_64-pc-windows-msvc.zip) and unpack it (e.g. to {ToolsFolder}, where ChipSharp " +
        $"finds it); or set {ProbeRsVariable} to its {ProgrammerTool.FileName(ToolName)}, or put its folder on the PATH. " +
        $"On Windows an ST-LINK V2 needs {StLinkDriver}.";

    /// <summary>
    /// probe-rs: the environment variable CHIPSHARP_PROBE_RS (which must hold it: the file, or its folder), else probe-rs
    /// on the PATH, else on Windows D:\Tools\probe-rs, else the one <c>chipsharp setup</c> installed
    /// (<see cref="InstalledTools"/>); else an error that says where it looked and how to get it.
    /// </summary>
    public string FindProbeRs()
    {
        if (ProgrammerTool.FromVariable(ToolName, ProbeRsVariable, _environment, Advice) is { } set)
        {
            return set;
        }

        var folders = OperatingSystem.IsWindows() ? new[] { _toolsFolder } : [];
        if ((ProgrammerTool.OnPath(ToolName, _environment) ?? ProgrammerTool.InFolders(ToolName, folders)
                ?? ProgrammerTool.Installed(ToolId, ToolName, _environment)) is { } found)
        {
            return found;
        }

        var places = folders.Select(folder => $"'{folder}'").Concat(ProgrammerTool.InstalledPlace(ToolId, _environment)).ToList();
        var looked = places.Count == 0 ? "" : $" and in {string.Join(", ", places)}";
        throw new ChipSharpException($"probe-rs was not found (looked on the PATH{looked}). {Advice}");
    }

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var settings = ProbeRsSettings.Read(target);
        var probeRs = FindProbeRs();
        var image = Path.GetFullPath(imagePath);
        var probe = string.IsNullOrWhiteSpace(options.Port) ? null : options.Port.Trim();
        var origin = Path.GetExtension(image).Equals(".bin", StringComparison.OrdinalIgnoreCase) ? FlashOrigin(target) : null;
        var download = DownloadArguments(settings, image, probe, origin);
        var where = "the probe" + (probe is null ? "" : $" {probe}");

        progress?.Report(new FlashProgress($"{where}: probe-rs {ProgrammerTool.CommandLine(download)}", 0));
        var (exitCode, output) = await ProgrammerTool.RunAsync(ToolName, probeRs, download, cancellationToken).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new ChipSharpException(Failure(settings, probe, Plugged(), image, exitCode, output));
        }

        progress?.Report(new FlashProgress($"{where}: written and checked; resetting the {settings.Chip}", 0.9));
        var reset = ResetArguments(settings, probe);
        (exitCode, output) = await ProgrammerTool.RunAsync(ToolName, probeRs, reset, cancellationToken).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new ChipSharpException($"probe-rs wrote '{Path.GetFileName(image)}' into the {settings.Chip}, but could not " +
                $"reset it (exit code {exitCode}): press the board's reset button, and it runs the program." +
                ProgrammerTool.Said(ToolName, output));
        }

        progress?.Report(new FlashProgress($"{where}: written, and the {settings.Chip} restarted; the {target.Name} runs it", 1));
    }

    /// <summary>
    /// probe-rs download's arguments: the chip (<c>--chip</c>), the probe when one is given (<c>--probe</c>), the reset
    /// pin held while it connects when the board says (<c>--connect-under-reset</c>), the flash read back after writing
    /// (<c>--verify</c>), no question (<c>--non-interactive</c>: with two probes and none given it stops, saying so) and no
    /// progress bars; then the file: an .elf (or .hex) says its own addresses, a .bin is written at
    /// <paramref name="binAddress"/>.
    /// </summary>
    public static IReadOnlyList<string> DownloadArguments(ProbeRsSettings settings, string imagePath, string? probe = null,
        string? binAddress = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        var extension = Path.GetExtension(imagePath);
        string[] format = extension.Equals(".bin", StringComparison.OrdinalIgnoreCase)
            ? ["--binary-format", "bin", "--base-address", binAddress ?? "0x08000000"]
            : extension.Equals(".hex", StringComparison.OrdinalIgnoreCase) ? ["--binary-format", "hex"] : [];
        return
        [
            "download", .. Connection(settings, probe), "--verify", "--non-interactive", "--disable-progressbars", .. format,
            imagePath,
        ];
    }

    /// <summary>probe-rs reset's arguments: the chip, the probe and the reset pin as for the download.</summary>
    public static IReadOnlyList<string> ResetArguments(ProbeRsSettings settings, string? probe = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ["reset", .. Connection(settings, probe), "--non-interactive"];
    }

    /// <summary>The flash's origin, where a .bin is written: the region "link.code" names (the STM32F103's 0x08000000).</summary>
    public static string FlashOrigin(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var region = target.Setting("link.code") is { } code && target.Memory.TryGetValue(code, out var named)
            ? named
            : target.Memory.TryGetValue("flash", out var flash) ? flash : null;
        return region is null ? "0x08000000" : string.Create(CultureInfo.InvariantCulture, $"0x{region.Origin:x8}");
    }

    /// <summary>
    /// What a failed probe-rs says: which file, which chip, through which probe and the exit code, what is likely wrong
    /// (from what it printed, and the probes plugged in: none, an ST-LINK without a driver or with old firmware, a
    /// WCH-LinkE in its RISC-V mode, two probes, a clone chip, the wires), and its last lines.
    /// </summary>
    internal static string Failure(ProbeRsSettings settings, string? probe, IReadOnlyList<(UsbDeviceInfo Device, string Kind)>? plugged,
        string imagePath, int exitCode, string output)
    {
        var hint = Hint(settings, probe, plugged, output);
        return string.Create(CultureInfo.InvariantCulture,
            $"probe-rs could not write '{Path.GetFileName(imagePath)}' into the {settings.Chip} through the probe" +
            $"{(probe is null ? "" : $" {probe}")} (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said(ToolName, output);
    }

    private static string? Hint(ProbeRsSettings settings, string? probe, IReadOnlyList<(UsbDeviceInfo Device, string Kind)>? plugged,
        string output)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);

        if (Says("firmware", "V2J") && Says("outdated", "too old", "not supported", "minimum", "upgrade"))
        {
            return $"The ST-LINK's firmware is too old for probe-rs: an ST-LINK V2 needs {StLinkFirmware}; then flash again.";
        }

        if (Says("more than one probe", "multiple probes"))
        {
            return "More than one probe is plugged in: say which with --port, as probe-rs list shows it, VID:PID or " +
                "VID:PID:serial (e.g. --port 0483:3748).";
        }

        if (Says("No probe", "no probes", "probe was not found", "Probe not found", "could not be opened", "Access denied",
                "LIBUSB_ERROR", "USB error", "not found in the USB", "No connected probes"))
        {
            return UsbHint(plugged);
        }

        if (Says("2ba01477"))
        {
            return $"The chip answered with the core ID 0x2BA01477: it is a CKS32F103 clone, sold as an STM32F103C8, which " +
                "probe-rs writes as one; if the write still fails, its flash is not ST's, and the board cannot be flashed this " +
                "way.";
        }

        if (Says("not found in the target database", "Chip not found", "unknown chip", "could not find chip"))
        {
            return $"probe-rs does not know the chip \"{settings.Chip}\" (the target's \"probeRs.chip\"): probe-rs chip list " +
                "names those it knows (STM32F103C8; GD32F103C8 for a GigaDevice part).";
        }

        if (Says("read-out protect", "readout protect", "RDP", "locked", "Flash is protected"))
        {
            return $"The {settings.Chip}'s flash is read-protected: unlock it, which erases it, with probe-rs erase --chip " +
                $"{settings.Chip} --allow-erase-all (or ST's STM32CubeProgrammer), then flash again.";
        }

        if (Says("Verification failed", "verify failed", "verification error"))
        {
            return $"What was read back is not what was written: a GD32F103C8 sold as an STM32F103C8 is written as " +
                "GD32F103C8 (the target's \"probeRs.chip\"); a chip whose flash is worn or not ST's cannot be written this way.";
        }

        if (Says("timeout", "Timeout", "SWD", "ArmError", "DebugProbe", "could not connect", "Failed to attach",
                "Connecting to the chip was unsuccessful", "target did not respond", "No ACK", "WAIT response"))
        {
            var underReset = settings.ConnectUnderReset
                ? ""
                : " A program that keeps the chip from answering (that turns SWD off, or sleeps in a way the probe cannot " +
                  "wake) needs the reset pin: wire the probe's RST to the board's R pin and set \"probeRs.connectUnderReset\": " +
                  "true, or hold the board's reset button, start chipsharp flash, and let go of it.";
            return $"The probe did not reach the {settings.Chip}: wire its SWDIO to the board's DIO (PA13), SWCLK to CLK " +
                "(PA14), GND to GND and 3.3V to 3.3 (or power the board through its USB port), and check that the board has " +
                $"power.{underReset}";
        }

        return null;
    }

    /// <summary>Why probe-rs found no probe it could open, from those plugged in.</summary>
    private static string UsbHint(IReadOnlyList<(UsbDeviceInfo Device, string Kind)>? plugged)
    {
        if (plugged is null)
        {
            return "probe-rs found no probe it could open: plug the probe in by USB; on Windows an ST-LINK V2 needs " +
                $"{StLinkDriver}, and a WCH-LinkE its Arm mode ({WchLinkDap}).";
        }

        if (plugged.Count == 0)
        {
            return "No debug probe is plugged in (no USB device has an ST-LINK's or a WCH-LinkE's ids): plug the ST-LINK in by " +
                $"USB; on Windows it needs {StLinkDriver}.";
        }

        var riscv = plugged.FirstOrDefault(link => link.Kind == Probes.WchLinkRiscv);
        if (riscv.Device is not null)
        {
            return $"The WCH-LinkE ({riscv.Device}) is in its RISC-V mode, in which probe-rs cannot reach an Arm chip: switch " +
                $"it to its Arm mode, CMSIS-DAP ({WchLinkDap}), then flash again.";
        }

        var stLink = plugged.FirstOrDefault(link => link.Kind.StartsWith("ST-LINK", StringComparison.Ordinal));
        if (stLink.Device is not null)
        {
            return $"The {stLink.Kind} ({stLink.Device}) is plugged in, but probe-rs could not open it: on Windows it needs " +
                $"{StLinkDriver}; an ST-LINK V2 needs {StLinkFirmware}.";
        }

        return $"The probes plugged in are {string.Join(", ", plugged.Select(link => link.Device))}: probe-rs could not open " +
            "them (on Windows a probe needs WinUSB or its maker's driver).";
    }

    private static IEnumerable<string> Connection(ProbeRsSettings settings, string? probe) =>
    [
        "--chip", settings.Chip,
        .. string.IsNullOrWhiteSpace(probe) ? [] : new[] { "--probe", probe.Trim() },
        .. settings.ConnectUnderReset ? ["--connect-under-reset"] : Array.Empty<string>(),
    ];

    private IReadOnlyList<(UsbDeviceInfo Device, string Kind)>? Plugged() =>
        _devices() is { } devices ? Probes.Among(devices) : null;
}

/// <summary>probe-rs's settings for a board: the chip (<c>--chip</c>) and whether to connect with the reset pin held.</summary>
/// <param name="Chip">The chip, as probe-rs names it, e.g. "STM32F103C8".</param>
/// <param name="ConnectUnderReset">True to hold the chip's reset pin while connecting (<c>--connect-under-reset</c>).</param>
public sealed record ProbeRsSettings(string Chip, bool ConnectUnderReset = false)
{
    /// <summary>The settings of <paramref name="target"/>: "probeRs.chip" and, optionally, "probeRs.connectUnderReset".</summary>
    public static ProbeRsSettings Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var chip = target.Setting("probeRs.chip") is { Length: > 0 } value
            ? value
            : throw new ChipSharpException(
                $"Target '{target.Name}' is flashed with probe-rs but does not say which chip it is, as probe-rs names it " +
                "(\"probeRs\": { \"chip\": \"STM32F103C8\" }; probe-rs chip list names them).");
        var underReset = target.Setting("probeRs.connectUnderReset") switch
        {
            null => false,
            var text when bool.TryParse(text, out var flag) => flag,
            var text => throw new ChipSharpException(
                $"Target '{target.Name}': \"probeRs.connectUnderReset\" must be true or false, not '{text}'."),
        };
        return new ProbeRsSettings(chip, underReset);
    }
}

/// <summary>The debug probes probe-rs reaches an Arm chip through, told apart by their USB ids.</summary>
public static class Probes
{
    /// <summary>A WCH-LinkE in its RISC-V mode (1a86:8010), in which probe-rs cannot reach an Arm chip.</summary>
    public const string WchLinkRiscv = "WCH-LinkE (RISC-V mode)";

    /// <summary>The kinds probe-rs is used with here, by USB vendor and product id.</summary>
    public static readonly IReadOnlyList<(int VendorId, int ProductId, string Kind)> Kinds =
    [
        (0x0483, 0x3744, "ST-LINK/V1"),
        (0x0483, 0x3748, "ST-LINK/V2"),
        (0x0483, 0x374b, "ST-LINK/V2-1"),
        (0x0483, 0x374e, "STLINK-V3"),
        (0x0483, 0x374f, "STLINK-V3"),
        (0x1a86, 0x8012, "WCH-LinkE (CMSIS-DAP mode)"),
        (0x1a86, 0x8010, WchLinkRiscv),
    ];

    /// <summary>The probes among <paramref name="devices"/>, with their kind.</summary>
    public static IReadOnlyList<(UsbDeviceInfo Device, string Kind)> Among(IEnumerable<UsbDeviceInfo> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        return
        [
            .. devices.Select(device => (Device: device, Kind: Kinds.FirstOrDefault(kind =>
                    kind.VendorId == device.VendorId && kind.ProductId == device.ProductId).Kind))
                .Where(probe => probe.Kind is not null)
                .Select(probe => (probe.Device, probe.Kind!)),
        ];
    }

    /// <summary>ST's and WCH's USB devices plugged in now; null when this computer cannot say.</summary>
    public static IReadOnlyList<UsbDeviceInfo>? List()
    {
        var st = UsbDevices.List(0x0483);
        var wch = UsbDevices.List(0x1a86);
        return st is null || wch is null ? null : [.. st, .. wch];
    }
}
