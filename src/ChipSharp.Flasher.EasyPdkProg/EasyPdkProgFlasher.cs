using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// The flasher "easypdkprog": writes a .hex into a Padauk chip (the PFS154) in the socket of the Easy PDK programmer,
/// Free-PDK's open-source programmer (https://free-pdk.github.io), with its command-line tool:
/// <code>
/// easypdkprog -n PFS154 -p COM7 write Blink.hex
/// </code>
/// The programmer is an STM32F072 on USB, a serial port to the computer (ST's virtual COM port ids, 0483:5740, its
/// product "Easy PDK Programmer"); any Easy PDK-compatible programmer works too, one that speaks its protocol on a serial
/// port at 115200 baud (on an ESP32, an RP2350, ...). easypdkprog erases the chip (the PFS154 is flash, MTP), checks it is
/// blank, writes the program, reads it back, runs the program's calibrations and writes the fuse word when the program
/// has one. The IC is the target's "easypdkprog.ic" (<c>-n</c>, as <c>easypdkprog list</c> names it). The port is
/// <see cref="FlashOptions.Port"/>, else the one serial port with ST's USB ids, else the one USB serial port that answers
/// the programmer's version request, else, when no port's ids are known (macOS), easypdkprog's own search
/// (<see cref="ProgrammerPorts.Choose"/>). easypdkprog itself is found by <see cref="FindEasyPdkProg"/>.
/// <para>
/// Calibration: the PFS154's internal oscillator (IHRC, 16 MHz) is trimmed by its register IHRCR (I/O 0x0b). easypdkprog
/// trims it for the program, after writing it, when the program asks with a marker: Free-PDK's
/// <c>EASY_PDK_CALIBRATE_IHRC(frequency, millivolts)</c>, ten consecutive <c>and a, #k</c> words (PDK14: 0x2c00 | k),
/// which do nothing but clobber A and the flags: 'R' (0x52), 'C' (0x43), 1 (the IHRC; 2 would be the ILRC), the
/// system clock's frequency in hertz in 4 bytes and the supply during calibration in millivolts in 2, each low byte
/// first, then IHRCR's address, 0x0b (<see cref="IhrcCalibrationMarker"/>). easypdkprog finds the words in the image,
/// writes a loop in their place that it times through PA3 (out) and PA4 (in), runs the chip at that supply, tunes IHRCR
/// until the system clock is the frequency (within 10%, else "Calibration failed"), and then writes the ten words again
/// as <c>nop, nop, mov a, #trim, nop, nop, mov ihrcr, a, nop, nop, nop, nop</c> (a word can be written again where its
/// bits only go from 1 to 0, and a NOP is 0). ChipSharp always lets it (it never passes <c>--nocalibrate</c>), and shows
/// each result. Without easypdkprog's calibration (in the simulator, or written with <c>--nocalibrate</c>) the words
/// stay ANDs and IHRCR keeps what it had; the PFS154's factory trim for 16 MHz is a <c>ret k</c> at word 0x7ed, which
/// easypdkprog never erases (it leaves words 0x7e0-0x7ef alone) and chipsim gives.
/// </para>
/// <para>
/// So the PDK14 runtime's start-up, before main and before anything else (interrupts off, PA3 and PA4 left as they are
/// after reset), is: <c>call 0x7ed; mov ihrcr, a</c> (the factory trim); <c>mov a, #0x3c; mov clkmd, a</c> for the
/// pfs154-bare's IHRC / 8 (CLKMD 0x3c: IHRC and ILRC on, IHRC / 8, the watchdog off; another divider for another
/// "clock"); then, at once, the marker for the target's "clockHz" at 5000 mV (the Easy PDK programmer's 5.0 V), as
/// inline assembly that SDCC keeps word for word: for 2 MHz <c>and a, #0x52 / #0x43 / #0x01 / #0x80 / #0x84 / #0x1e /
/// #0x00 / #0x88 / #0x13 / #0x0b</c>. The marker must reach the image exactly once for the IHRC, in code that runs once,
/// and nothing may rely on A across it.
/// </para>
/// <para>
/// One-time programmable chips (a target whose program memory has <c>"otp": true</c>: the PMS154C, ...): easypdkprog
/// does not erase them (easypdkprog.c: only a FLASH type is erased) and refuses to write one that is not blank ("ERROR:
/// Blank check failed.", exit code -10, nothing written). Before that, the program must fit the chip's program memory,
/// and the chip is read first (<see cref="ReadArguments"/>; PdkSharp, the owner's Easy PDK-compatible programmer, reads
/// OTP chips with 'R' since its step 6: its README, "One-time programmable ICs (step 6)") and compared with the program
/// (<see cref="OtpProgram"/>): a blank chip is written as a flash chip is; one that holds this program already, its
/// clock calibrated, is left as it is, and the flash succeeds; one that holds anything else is refused, and nothing is
/// written. A flash chip is written as before: no read first.
/// </para>
/// <para>
/// The cores: easypdkprog writes the PDK13's PMS150C (13-bit words, one-time programmable) and the PDK15's PFS173
/// (15-bit, flash) as it writes the PDK14 chips, with the same calibration (easypdkprog 1.3, fpdkicdata.c and
/// fpdkiccalib.c). Only the words' codes differ, which <see cref="PdkWords"/> gives for the target's "pdk.core": the
/// marker's <c>and a, #k</c>, the trim's words, a blank word (<see cref="OtpProgram"/>).
/// </para>
/// </summary>
public sealed partial class EasyPdkProgFlasher : IFlasher
{
    /// <summary>The environment variable that points at easypdkprog (easypdkprog.exe, or its folder).</summary>
    public const string EasyPdkProgVariable = "CHIPSHARP_EASYPDKPROG";

    /// <summary>Where ChipSharp looks for easypdkprog on Windows after the PATH, as for Zig: D:\Tools\easypdkprog.</summary>
    public const string ToolsFolder = @"D:\Tools\easypdkprog";

    /// <summary>Its id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\easypdkprog-&lt;version&gt;.</summary>
    public const string ToolId = "easypdkprog";

    private readonly Func<string, string?> _environment;
    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly Func<string, SerialQuestion, SerialReply> _ask;

    public EasyPdkProgFlasher()
        : this(Environment.GetEnvironmentVariable, SerialPorts.List, SerialQuery.Ask)
    {
    }

    /// <summary>
    /// For tests: reads environment variables (CHIPSHARP_EASYPDKPROG, PATH, LOCALAPPDATA, ProgramFiles) through
    /// <paramref name="environment"/>, lists the serial ports with <paramref name="ports"/>, and asks a port for the
    /// programmer's version with <paramref name="ask"/>.
    /// </summary>
    internal EasyPdkProgFlasher(Func<string, string?> environment, Func<IReadOnlyList<SerialPortInfo>> ports,
        Func<string, SerialQuestion, SerialReply> ask)
    {
        _environment = environment;
        _ports = ports;
        _ask = ask;
    }

    public string Name => "easypdkprog";

    /// <summary>What to do when easypdkprog is missing: Windows' advice, or that of Linux and macOS.</summary>
    internal static string Advice => OperatingSystem.IsWindows() ? WindowsAdvice : UnixAdvice;

    private static string UnixAdvice =>
        "easypdkprog writes a program into a Padauk chip in the socket of the Easy PDK programmer (Free-PDK's: " +
        "https://free-pdk.github.io), which chipsharp flash --flasher easypdkprog runs (the Padauk boards' own flasher is " +
        "ChipSharp's, easypdk-client): chipsharp setup -t pfs154-bare --with-fallback installs it; or download it from " +
        "https://github.com/free-pdk/easy-pdk-programmer-software/releases (for Linux EASYPDKPROG_LINUX_<date>_<version>.zip), " +
        $"unpack it and set {EasyPdkProgVariable} to its easypdkprog, or put its folder on the PATH.";

    private static string WindowsAdvice =>
        "easypdkprog writes a program into a Padauk chip in the socket of the Easy PDK programmer (Free-PDK's: " +
        "https://free-pdk.github.io), which chipsharp flash --flasher easypdkprog runs (the Padauk boards' own flasher is " +
        "ChipSharp's, easypdk-client): chipsharp setup -t pfs154-bare --with-fallback installs it; or download it from " +
        "https://github.com/free-pdk/easy-pdk-programmer-software/releases " +
        $"(for Windows EASYPDKPROG_WIN_<date>_<version>.zip), unpack it (e.g. to {ToolsFolder}, where ChipSharp finds it) " +
        $"and set {EasyPdkProgVariable} to its {ProgrammerTool.FileName("easypdkprog")}, or put its folder on the PATH.";

    /// <summary>
    /// easypdkprog: the environment variable CHIPSHARP_EASYPDKPROG (which must hold it: the file, or its folder), else
    /// easypdkprog on the PATH, else on Windows where its zip is usually unpacked: D:\Tools\easypdkprog,
    /// %LOCALAPPDATA%\Programs\easypdkprog, Program Files\easypdkprog (each also with the zip's own EASYPDKPROG folder
    /// in it), else the one <c>chipsharp setup</c> installed (<see cref="InstalledTools"/>); else an error that says where
    /// it looked and how to get it.
    /// </summary>
    public string FindEasyPdkProg()
    {
        if (ProgrammerTool.FromVariable("easypdkprog", EasyPdkProgVariable, _environment, Advice) is { } set)
        {
            return set;
        }

        var folders = Folders();
        var unpacked = folders.SelectMany(folder => new[] { folder, Path.Combine(folder, "EASYPDKPROG") });
        if ((ProgrammerTool.OnPath("easypdkprog", _environment) ?? ProgrammerTool.InFolders("easypdkprog", unpacked)
                ?? ProgrammerTool.Installed(ToolId, "easypdkprog", _environment)) is { } found)
        {
            return found;
        }

        var places = folders.Select(folder => $"'{folder}'").Concat(ProgrammerTool.InstalledPlace(ToolId, _environment)).ToList();
        var looked = places.Count == 0 ? "" : $" and in {string.Join(", ", places)}";
        throw new ChipSharpException($"easypdkprog was not found (looked on the PATH{looked}). {Advice}");
    }

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var settings = EasyPdkProgSettings.Read(target);
        // a one-time programmable chip: the program must fit it before easypdkprog is even looked for
        var otp = settings.Otp ? OtpProgram.Read(imagePath, target) : null;
        var easypdkprog = FindEasyPdkProg();
        var port = string.IsNullOrWhiteSpace(options.Port)
            ? ProgrammerPorts.Choose(_ports(), _ask, progress)
            : options.Port.Trim();
        var hex = Path.GetFullPath(imagePath);
        var arguments = Arguments(settings, port, hex);
        var where = port ?? "the Easy PDK programmer";

        if (otp is not null
            && !await IsBlankAsync(otp, settings, easypdkprog, port, target, progress, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        progress?.Report(new FlashProgress($"{where}: easypdkprog {ProgrammerTool.CommandLine(arguments)}", 0));
        var (exitCode, output) = await ProgrammerTool.RunAsync("easypdkprog", easypdkprog, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0 || ProgrammerTool.Says(output, "Nothing to write"))
        {
            throw new ChipSharpException(Failure(settings, port, hex, exitCode, output));
        }

        foreach (var calibration in Calibrations(output))
        {
            progress?.Report(new FlashProgress($"{where}: {calibration}", 1));
        }

        progress?.Report(new FlashProgress(
            $"{where}: written and verified; the {target.Name} runs it out of the programmer's socket (in it: " +
            $"easypdkprog {Start(port)})", 1));
    }

    /// <summary>
    /// easypdkprog's arguments: the IC (<c>-n</c>), the programmer's port when it is known (<c>-p</c>; COM10 and up as
    /// \\.\COM10, which Windows needs), and the write of the file (Intel HEX: easypdkprog reads only data records, at
    /// byte addresses, two bytes a word, low byte first). Erasing (a flash chip's only), the blank check, verifying and
    /// calibrating are easypdkprog's defaults.
    /// </summary>
    public static IReadOnlyList<string> Arguments(EasyPdkProgSettings settings, string? port, string hexPath) =>
        Command(settings, port, "write", hexPath);

    /// <summary>
    /// easypdkprog's arguments to read the chip in the programmer's socket into <paramref name="hexPath"/>, as
    /// <see cref="Arguments"/> writes one: <c>-n &lt;IC&gt; [-p &lt;port&gt;] read &lt;file&gt;</c>. easypdkprog 1.3
    /// (easypdkprog.c, its read command) reads all the chip's words, at the IC's read voltages (no write can happen at
    /// them), into Intel HEX (its default; <c>--bin</c> would make it raw): every byte, two a word, low byte first.
    /// </summary>
    public static IReadOnlyList<string> ReadArguments(EasyPdkProgSettings settings, string? port, string hexPath) =>
        Command(settings, port, "read", hexPath);

    private static List<string> Command(EasyPdkProgSettings settings, string? port, string command, string hexPath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(hexPath);

        List<string> arguments = ["-n", settings.Ic];
        if (!string.IsNullOrWhiteSpace(port))
        {
            arguments.AddRange(["-p", PortArgument(port)]);
        }

        arguments.AddRange([command, hexPath]);
        return arguments;
    }

    /// <summary>The command line that runs the chip in the programmer's socket: <c>[-p &lt;port&gt;] start</c>.</summary>
    private static string Start(string? port) =>
        ProgrammerTool.CommandLine(port is null ? ["start"] : ["-p", PortArgument(port), "start"]);

    /// <summary>
    /// Reads the one-time programmable chip in the programmer's socket (easypdkprog's read, into a file of its own in the
    /// temporary folder, deleted after) and compares it with <paramref name="program"/> (<see cref="OtpProgram.Compare"/>):
    /// true when it is blank, to be written; false when it holds this program already, which is reported: there is
    /// nothing to write. Otherwise an error that says what the chip holds; nothing is written.
    /// </summary>
    private static async Task<bool> IsBlankAsync(OtpProgram program, EasyPdkProgSettings settings, string easypdkprog,
        string? port, TargetDescription target, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        var where = port ?? "the Easy PDK programmer";
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "chipsharp-easypdkprog")).FullName;
        var read = Path.Combine(folder, $"{settings.Ic}-{Guid.NewGuid():N}.hex");
        try
        {
            var arguments = ReadArguments(settings, port, read);
            progress?.Report(new FlashProgress($"{where}: the {settings.Ic} is one-time programmable, so it is read " +
                $"first: easypdkprog {ProgrammerTool.CommandLine(arguments)}", 0));
            var (exitCode, output) = await ProgrammerTool.RunAsync("easypdkprog", easypdkprog, arguments, cancellationToken)
                .ConfigureAwait(false);
            if (exitCode != 0 || !File.Exists(read))
            {
                throw new ChipSharpException(ReadFailure(settings, port, exitCode, output));
            }

            var comparison = program.Compare(ChipWords(settings, target, read, program));
            var socket = $"The {settings.Ic} in the Easy PDK programmer{(port is null ? "" : $" on {port}")}";
            const string Burnt = "A one-time programmable chip is written once, for good: it cannot be erased or " +
                "written again.";
            switch (comparison.State)
            {
                case OtpChipState.Blank:
                    progress?.Report(new FlashProgress($"{where}: the {settings.Ic} is blank: writing it, once and for good", 0));
                    return true;
                case OtpChipState.ThisProgram:
                    var calibrated = comparison.Detail.Length == 0 ? "" : $" ({comparison.Detail})";
                    progress?.Report(new FlashProgress($"{where}: the {settings.Ic} already holds this program" +
                        $"{calibrated}, so nothing was written; the {target.Name} runs it out of the programmer's socket " +
                        $"(in it: easypdkprog {Start(port)})", 1));
                    return false;
                case OtpChipState.ThisProgramUncalibrated:
                    throw new ChipSharpException($"{socket} already holds this program, but not its calibrated clock: " +
                        $"{comparison.Detail} (the calibration failed, or the chip was written with --nocalibrate). " +
                        $"{Burnt} Put a new, blank {settings.Ic} in the socket and flash again. Nothing was written.");
                default:
                    throw new ChipSharpException($"{socket} already holds a program, and not this one: " +
                        $"{comparison.Detail}. {Burnt} Put a new, blank {settings.Ic} in the socket and flash again. " +
                        "Nothing was written.");
            }
        }
        finally
        {
            File.Delete(read);
        }
    }

    /// <summary>
    /// The words easypdkprog read from the chip into <paramref name="read"/>, from word 0 to the program memory's end; an
    /// error when the file is not Intel HEX, or does not give each word <paramref name="program"/> compares.
    /// </summary>
    private static ushort[] ChipWords(EasyPdkProgSettings settings, TargetDescription target, string read, OtpProgram program)
    {
        IntelHexFile file;
        try
        {
            file = IntelHexFile.Read(read);
        }
        catch (ChipSharpException e)
        {
            throw new ChipSharpException(
                $"What easypdkprog read from the {settings.Ic} is not Intel HEX ChipSharp can read ({e.Message}). Nothing " +
                "was written.", e);
        }

        var words = new ushort[program.End];
        var loaded = new bool[2 * program.End];
        foreach (var (address, data) in file.Blocks)
        {
            for (var i = 0; i < data.Length; i++)
            {
                var at = address + (long)i;
                if (at < loaded.Length)
                {
                    loaded[at] = true;
                    var word = (int)(at / 2);
                    words[word] = (ushort)(at % 2 == 0 ? (words[word] & 0xFF00) | data[i] : (words[word] & 0x00FF) | data[i] << 8);
                }
            }
        }

        for (var word = program.Start; word < program.End; word++)
        {
            if (!loaded[2 * word] || !loaded[2 * word + 1])
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"easypdkprog read fewer words from the {settings.Ic} than the {target.Name}'s program memory has " +
                    $"(none at word 0x{word:x3}, of words up to 0x{program.End - 1:x3}): check that the chip in the " +
                    $"socket is the {settings.Ic} (the target's \"easypdkprog.ic\"). Nothing was written."));
            }
        }

        return words;
    }

    /// <summary>
    /// The port as easypdkprog opens it: Windows' COM10 and up only as \\.\COM10 (easypdkprog opens the name it is given
    /// as a file, as its own search does), every other name as it is.
    /// </summary>
    public static string PortArgument(string port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);

        var match = ComPort().Match(port.Trim());
        return match.Success && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) >= 10
            ? $@"\\.\{port.Trim()}"
            : port.Trim();
    }

    /// <summary>
    /// The ten PDK14 words of the marker that asks easypdkprog to trim the IHRC (Free-PDK's
    /// <c>EASY_PDK_CALIBRATE_IHRC</c>): <c>and a, #k</c> (0x2c00 | k) for 'R', 'C', 1, the system clock's
    /// <paramref name="frequency"/> in hertz (4 bytes) and the <paramref name="millivolts"/> of the supply during
    /// calibration (2 bytes), each low byte first, and IHRCR's address (0x0b). In the .hex each word is two bytes, low
    /// first (0x52, 0x2c, 0x43, 0x2c, ...).
    /// </summary>
    public static IReadOnlyList<ushort> IhrcCalibrationMarker(uint frequency, ushort millivolts) =>
        IhrcCalibrationMarker(frequency, millivolts, PdkWords.Pdk14);

    /// <summary>
    /// The ten words of the IHRC calibration's marker (<see cref="IhrcCalibrationMarker(uint, ushort)"/>) in the code of
    /// <paramref name="core"/>: <c>and a, #k</c> is 0x1400 | k on the PDK13 (the PMS150C's image has 0x1452, 0x1443,
    /// ...), 0x2c00 | k on the PDK14, 0x5400 | k on the PDK15 (<see cref="PdkWords"/>); IHRCR is at 0x0b on each.
    /// </summary>
    public static IReadOnlyList<ushort> IhrcCalibrationMarker(uint frequency, ushort millivolts, PdkWords core)
    {
        ArgumentNullException.ThrowIfNull(core);
        byte[] values =
        [
            (byte)'R', (byte)'C', 1,
            (byte)frequency, (byte)(frequency >> 8), (byte)(frequency >> 16), (byte)(frequency >> 24),
            (byte)millivolts, (byte)(millivolts >> 8),
            0x0b,
        ];
        return [.. values.Select(value => (ushort)(core.AndAImmediate | value))];
    }

    /// <summary>
    /// The calibrations easypdkprog ran, from what it printed (<c>* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration
    /// result: 1998750Hz (0x84)  done.</c>), each as a line to show: "IHRC calibrated: 1998750 Hz for 2000000 Hz at
    /// 5.00 V (IHRCR 0x84)", or "bandgap calibrated (BGTR 0x..)".
    /// </summary>
    internal static IReadOnlyList<string> Calibrations(string output) =>
    [
        .. CalibrationLine().Matches(output).Select(match => match.Groups["kind"].Value switch
        {
            "BandGap" => $"bandgap calibrated (BGTR 0x{match.Groups["value"].Value.ToLowerInvariant()})",
            var kind => $"{kind} calibrated: {match.Groups["measured"].Value} Hz for {match.Groups["wanted"].Value} Hz at " +
                $"{match.Groups["volts"].Value} V ({kind}R 0x{match.Groups["value"].Value.ToLowerInvariant()})",
        }),
    ];

    /// <summary>
    /// What a failed easypdkprog says: which file, which IC, where and the exit code, what is likely wrong (from what
    /// easypdkprog printed: no programmer, another IC in the socket, its voltages, the calibration), and its last lines.
    /// </summary>
    internal static string Failure(EasyPdkProgSettings settings, string? port, string hexPath, int exitCode, string output)
    {
        var hint = Hint(settings, port, output, "write");
        return string.Create(CultureInfo.InvariantCulture,
            $"easypdkprog could not write '{Path.GetFileName(hexPath)}' into the {settings.Ic} in the Easy PDK " +
            $"programmer{(port is null ? "" : $" on {port}")} (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said("easypdkprog", output);
    }

    /// <summary>
    /// What a failed read of a one-time programmable chip says (<see cref="IsBlankAsync"/>): which IC, where and the exit
    /// code, that nothing was written, what is likely wrong and easypdkprog's last lines.
    /// </summary>
    internal static string ReadFailure(EasyPdkProgSettings settings, string? port, int exitCode, string output)
    {
        var hint = Hint(settings, port, output, "read");
        var ended = exitCode == 0
            ? "it wrote no file"
            : string.Create(CultureInfo.InvariantCulture, $"exit code {exitCode}");
        return $"easypdkprog could not read the {settings.Ic} in the Easy PDK programmer" +
            $"{(port is null ? "" : $" on {port}")} ({ended}). A one-time programmable chip is read before it is " +
            "written, so nothing was written." + (hint is null ? "" : " " + hint) + ProgrammerTool.Said("easypdkprog", output);
    }

    /// <summary>What is likely wrong when easypdkprog failed to <paramref name="action"/> ("write", "read") the chip.</summary>
    private static string? Hint(EasyPdkProgSettings settings, string? port, string output, string action)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);
        var probe = ProgrammerTool.CommandLine(port is null ? ["probe"] : ["-p", PortArgument(port), "probe"]);
        // an OTP chip cannot be written again (easypdkprog erases only flash chips: easypdkprog.c, FPDK_IS_FLASH_TYPE)
        var newChip = $"A one-time programmable chip cannot be written again: put a new, blank {settings.Ic} in the " +
            "socket and flash again.";

        if (Says("protocol mismatch"))
        {
            return "The programmer's firmware does not speak this easypdkprog's protocol: update the firmware with the " +
                "EASYPDKPROG.dfu that comes with easypdkprog (its Firmware\\README: dfu-util, the programmer's button held " +
                "while it is plugged in), or use the easypdkprog of the programmer's firmware.";
        }

        if (Says("No programmer found"))
        {
            return "No Easy PDK programmer answered on any serial port: plug it in by USB (Windows 10 and later have its " +
                "driver; older Windows need ST's virtual COM port driver, in easypdkprog's Windows_STM32VCPDriver folder), " +
                $"or give its port with --port, e.g. --port {SerialPorts.Example}.";
        }

        if (Says("connecting to programmer on port"))
        {
            return $"The programmer did not answer on {port}: check that it is the Easy PDK programmer's port (without " +
                "--port, chipsharp flash takes the one serial port with ST's USB ids, 0483:5740, else the one USB serial " +
                "port that answers the programmer's version request) and that nothing else has it open, such as a serial " +
                "monitor or easypdkprog start.";
        }

        if (Says("Unknown IC NAME"))
        {
            return $"easypdkprog does not know the IC '{settings.Ic}' (the target's \"easypdkprog.ic\"): easypdkprog list " +
                "shows those it does.";
        }

        if (Says("not implemented"))
        {
            return $"This easypdkprog cannot {action} the {settings.Ic}: update it.";
        }

        if (Says("not ihex8", "Invalid input file"))
        {
            return "easypdkprog reads Intel HEX with data and end-of-file records only, at byte addresses below 0x2000 " +
                "(two bytes a word): give it the .hex chipsharp build wrote.";
        }

        if (Says("setup vpp/vdd failed", "setup high vpp/high vdd failed"))
        {
            return "The programmer could not make the chip's programming voltages: plug it into another USB port (or a " +
                "powered hub), and check that nothing shorts the chip in the socket.";
        }

        if (Says("Unknown calibration"))
        {
            return "The program asks for a calibration this easypdkprog does not know: update easypdkprog and the " +
                "programmer's firmware.";
        }

        if (Says("Calibration failed", "out of range"))
        {
            return "The calibration of the program's clock did not reach its frequency: the start-up must reach the " +
                "calibration right after setting CLKMD to a clock the IHRC gives, leaving PA3 and PA4 (through which the " +
                "programmer times it) alone until then. The chip holds the program with the calibration loop still in " +
                (settings.Otp ? $"it. {newChip}" : "it: flash it again.");
        }

        if (Says("verify failed"))
        {
            return settings.Otp
                ? $"What easypdkprog read back from the chip differs from the file. {newChip} Check that it sits well in " +
                  "the socket."
                : "What easypdkprog read back from the chip differs from the file: flash it again; if it keeps failing, " +
                  "check that the chip sits well in the socket.";
        }

        // easypdkprog blank-checks every chip before it writes it (easypdkprog.c: its write command), an OTP one too:
        // the words chipsharp flash compares first read blank, so a word past them was written (the fuse, the last words)
        if (settings.Otp && Says("Blank check", "not blank"))
        {
            return $"The {settings.Ic} is not blank, though its program memory read blank: a word past it (the fuse, " +
                $"the chip's last words) was written before. {newChip} easypdkprog wrote nothing.";
        }

        if (Says("wrong icid", "ack failed", "Write failed", "Erase failed", "Blank check", "not blank", "Read failed"))
        {
            return $"The chip in the programmer's socket did not answer as a {settings.Ic} does: check that it is one, " +
                $"seated the right way round (pin 1 where the socket shows it); easypdkprog {probe} says which IC is there.";
        }

        return null;
    }

    /// <summary>The folders easypdkprog's zip is usually unpacked to on Windows (none elsewhere: there the PATH has it).</summary>
    private List<string> Folders()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var folders = new List<string> { ToolsFolder };
        void Add(string? root, params string[] parts)
        {
            if (!string.IsNullOrWhiteSpace(root))
            {
                folders.Add(Path.Combine([root.Trim('"'), .. parts]));
            }
        }

        Add(_environment("LOCALAPPDATA"), "Programs", "easypdkprog");
        Add(_environment("ProgramFiles"), "easypdkprog");
        return folders;
    }

    [GeneratedRegex(@"^COM(\d{1,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex ComPort();

    [GeneratedRegex(@"\* (?<kind>IHRC|ILRC|BandGap) (?:SYSCLK=(?<wanted>\d+)Hz @ (?<volts>[0-9.]+)V )?\.\.\. calibration result: (?:(?<measured>\d+)Hz )?\(0x(?<value>[0-9A-Fa-f]{1,2})\)")]
    private static partial Regex CalibrationLine();
}

/// <summary>
/// easypdkprog's settings for a board: the IC in the programmer's socket, as easypdkprog names it (<c>-n</c>), and
/// whether it is one-time programmable.
/// </summary>
/// <param name="Ic">The IC, e.g. "PFS154" (<c>easypdkprog list</c> names them).</param>
/// <param name="Otp">
/// True for a one-time programmable chip (the PMS154C, ...), which is read and compared with the program before it is
/// written (<see cref="OtpProgram"/>); false for a flash chip (the PFS154), written as it is.
/// </param>
public sealed record EasyPdkProgSettings(string Ic, bool Otp = false)
{
    /// <summary>The settings of <paramref name="target"/>: "easypdkprog.ic", and its program memory's "otp".</summary>
    public static EasyPdkProgSettings Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        return target.Setting("easypdkprog.ic") is { Length: > 0 } ic
            ? new EasyPdkProgSettings(ic, OtpProgram.IsOneTimeProgrammable(target))
            : throw new ChipSharpException(
                $"Target '{target.Name}' is flashed with easypdkprog but does not say which IC it is, as easypdkprog " +
                "names it (\"easypdkprog\": { \"ic\": \"PFS154\" }).");
    }
}

/// <summary>
/// Which of this computer's serial ports (<see cref="SerialPorts.List"/>) the Easy PDK programmer is on: Free-PDK's own,
/// found by its USB ids, or any Easy PDK-compatible one (its protocol on a serial port, on another board), found by
/// asking each USB serial port that could be one for its version, as easypdkprog does.
/// </summary>
public static partial class ProgrammerPorts
{
    /// <summary>
    /// The programmer's USB ids: its firmware's (an STM32F072's) are ST's virtual COM port's, which other STM32 boards
    /// with a USB serial port have too.
    /// </summary>
    public const int VendorId = 0x0483, ProductId = 0x5740;

    /// <summary>The speed easypdkprog opens the programmer's port at (serialcom.c), which the version request is sent at.</summary>
    public const int Baud = 115200;

    /// <summary>How long a port is given to answer the version request (easypdkprog gives it 50 ms).</summary>
    public static readonly TimeSpan AskTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The USB-to-UART bridges and the ESP32s' own USB Serial/JTAG that may carry an Easy PDK-compatible programmer, asked
    /// with DTR and RTS off: Espressif's USB Serial/JTAG (303A:1001), Silicon Labs' CP210x (10C4:EA60), WCH's CH340
    /// (1A86:7523) and CH9102 (1A86:55D4), FTDI's FT232R (0403:6001).
    /// </summary>
    public static IReadOnlyList<(int Vendor, int Product)> Bridges { get; } =
        [(0x303a, 0x1001), (0x10c4, 0xea60), (0x1a86, 0x7523), (0x1a86, 0x55d4), (0x0403, 0x6001)];

    /// <summary>
    /// The USB ids of ChipSharp's own USB console (the targets' "usb": pid.codes' test id, on the RP2040, the RP2350 and
    /// the ATmega32U4: pico-usb, rp2350-zero-usb, promicro), asked with DTR and RTS on, as is every Raspberry Pi device
    /// (vendor 2E8A: pico-sdk's USB console, the Debug Probe): their consoles send only while the PC has the port open.
    /// </summary>
    public const int ChipSharpVendorId = 0x1209, ChipSharpProductId = 0x0001, RaspberryPiVendorId = 0x2e8a;

    /// <summary>Free-PDK's GETVERINFO: the command 'I' with no payload (fpdkproto.h), [command][payload length][payload].</summary>
    internal static byte[] VersionRequest => [(byte)'I', 0];

    /// <summary>The longest version easypdkprog reads (FPDKCOM_GetVersion's buffer: a 3-byte header and 128 bytes).</summary>
    internal const int VersionLimit = 128;

    /// <summary>
    /// The port the programmer is on, of <paramref name="ports"/>: the one with its USB ids (ST's, 0483:5740); else, when
    /// none has them, the one that answers the version request (<see cref="Ask"/>) of those that could be a programmer
    /// (<see cref="Bridges"/>, ChipSharp's and Raspberry Pi's USB consoles), each asked with <paramref name="ask"/>; the
    /// port taken that way, and why, is reported to <paramref name="progress"/>. Null when no port's ids are known (macOS
    /// names them only): easypdkprog then asks every port itself. Otherwise an error that lists the ports, what each port
    /// that was asked answered, and what to do: plug the programmer in, or name its port with --port.
    /// </summary>
    public static string? Choose(IReadOnlyList<SerialPortInfo> ports, Func<string, SerialQuestion, SerialReply> ask,
        IProgress<FlashProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(ask);

        var programmers = ports.Where(port => port.IsUsb(VendorId, ProductId)).ToList();
        if (programmers.Count == 1)
        {
            return programmers[0].Name;
        }

        static string Listed(IEnumerable<SerialPortInfo> list) => string.Join(", ", list);
        if (programmers.Count > 1)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{programmers.Count} serial ports have the Easy PDK programmer's USB ids (0483:5740, ST's virtual COM " +
                $"port's, which other STM32 boards have too): {Listed(programmers)}. Say which is the programmer's with " +
                $"--port, e.g. --port {programmers[0].Name}."));
        }

        if (ports.Count > 0 && ports.All(port => port.VendorId is null))
        {
            return null;
        }

        var answers = new List<(SerialPortInfo Port, ProgrammerAnswer Answer)>();
        foreach (var port in ports)
        {
            if (LinesOn(port) is { } linesOn)
            {
                answers.Add((port, Ask(port.Name, linesOn, ask)));
            }
        }

        var found = answers.Where(answer => answer.Answer.Version is not null).ToList();
        if (found.Count == 1)
        {
            progress?.Report(new FlashProgress($"{found[0].Port}: the Easy PDK programmer: no port has ST's USB ids " +
                $"(0483:5740), and this one answered the version request with \"{found[0].Answer.Version}\"", 0));
            return found[0].Port.Name;
        }

        if (found.Count > 1)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{found.Count} serial ports answered the Easy PDK programmer's version request: " +
                $"{string.Join(", ", found.Select(answer => $"{answer.Port} (\"{answer.Answer.Version}\")"))}. Say which " +
                $"is the programmer's with --port, e.g. --port {found[0].Port.Name}."));
        }

        const string Compatible = "Free-PDK's Easy PDK programmer is found by its USB ids (ST's, 0483:5740); any Easy " +
            "PDK-compatible programmer works too, found by asking the USB serial ports (an ESP32's, a USB-to-UART " +
            "bridge's, a Raspberry Pi board's, a ChipSharp board's own) for its version.";
        var asked = answers.Count == 0
            ? ""
            : $" Asked for its version: {string.Join("; ", answers.Select(answer => $"{answer.Port.Name} {answer.Answer.Said}"))}.";
        throw new ChipSharpException(ports.Count == 0
            ? "No serial port was found: plug the Easy PDK programmer in by USB, or give its port with --port (e.g. " +
              $"--port {SerialPorts.Example}). {Compatible} On Windows its port shows in Device Manager, under \"Ports " +
              "(COM & LPT)\", as a USB serial device."
            : $"None of the serial ports is an Easy PDK programmer: {Listed(ports)}.{asked} {Compatible} Plug it in by USB, " +
              $"or give its port with --port, e.g. --port {ports[^1].Name}.");
    }

    /// <summary>
    /// How a port is asked for the programmer's version: false (DTR and RTS off) for a bridge's, true (on) for a USB
    /// console's, null for a port that is never asked (another kind, or one whose ids are not known).
    /// </summary>
    internal static bool? LinesOn(SerialPortInfo port) => (port.VendorId, port.ProductId) switch
    {
        ({ } vendor, { } product) when Bridges.Contains((vendor, product)) => false,
        (ChipSharpVendorId, ChipSharpProductId) or (RaspberryPiVendorId, not null) => true,
        _ => null,
    };

    /// <summary>
    /// Asks <paramref name="port"/> for the programmer's version (<see cref="VersionRequest"/>, at <see cref="Baud"/>,
    /// within <see cref="AskTimeout"/>) and reads the answer as easypdkprog does (<see cref="Read"/>).
    /// </summary>
    internal static ProgrammerAnswer Ask(string port, bool linesOn, Func<string, SerialQuestion, SerialReply> ask)
    {
        var reply = ask(port, new SerialQuestion(VersionRequest, Baud, AskTimeout, IsWhole, linesOn));
        return reply.Failed is { } failed ? new ProgrammerAnswer(null, $"did not open ({failed})") : Read(reply.Bytes);
    }

    /// <summary>
    /// True when <paramref name="bytes"/> hold the programmer's whole answer, a frame [type][length low][length high]
    /// [payload] (fpdkcom.c, the programmer's fpdkusb.c): its header and its payload's bytes have come, or the first byte
    /// is no frame's type ('A', 'E', 'D'), or the length is more than easypdkprog reads.
    /// </summary>
    internal static bool IsWhole(IReadOnlyList<byte> bytes) =>
        bytes.Count > 0 && (!IsFrameType(bytes[0])
            || (bytes.Count >= 3 && (bytes.Count >= 3 + Length(bytes) || Length(bytes) > VersionLimit)));

    /// <summary>
    /// What the answer to the version request says, as easypdkprog reads it (FPDKCOM_GetVersion): the first frame must be
    /// an ack, 'A', of at most 128 bytes, whose payload sscanf reads as
    /// <c>"FREE-PDK EASY PROG - HW:%u.%u SW:%u.%u PROTO:%u.%u\n"</c> (a space or the newline of the format matches any
    /// white space, or none; what follows the six numbers does not matter). The version when it is the programmer's
    /// (any protocol: easypdkprog itself says when the firmware's is not its own); else what came instead.
    /// </summary>
    internal static ProgrammerAnswer Read(IReadOnlyList<byte> bytes)
    {
        var milliseconds = AskTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture);
        if (bytes.Count == 0)
        {
            return new ProgrammerAnswer(null, $"did not answer within {milliseconds} ms");
        }

        if (!IsFrameType(bytes[0]))
        {
            return new ProgrammerAnswer(null, $"answered bytes that are no Easy PDK frame ({Hex(bytes)})");
        }

        if (bytes.Count < 3 || (Length(bytes) <= VersionLimit && bytes.Count < 3 + Length(bytes)))
        {
            return new ProgrammerAnswer(null, $"answered part of a frame within {milliseconds} ms ({Hex(bytes)})");
        }

        if (bytes[0] != (byte)'A')
        {
            return new ProgrammerAnswer(null, bytes[0] == (byte)'E'
                ? "answered with an error frame ('E')"
                : "sent the running chip's data ('D') instead of its version");
        }

        if (Length(bytes) > VersionLimit)
        {
            return new ProgrammerAnswer(null,
                $"answered a version of {Length(bytes)} bytes, more than the {VersionLimit} easypdkprog reads");
        }

        var text = new string([.. bytes.Skip(3).Take(Length(bytes)).TakeWhile(b => b != 0).Select(b => (char)b)]);
        return VersionText().IsMatch(text)
            ? new ProgrammerAnswer(text.TrimEnd(), "answered as an Easy PDK programmer")
            : new ProgrammerAnswer(null, $"answered \"{Printable(text)}\", not the Easy PDK programmer's version");
    }

    private static bool IsFrameType(byte type) => type is (byte)'A' or (byte)'E' or (byte)'D';

    private static int Length(IReadOnlyList<byte> bytes) => bytes[1] | bytes[2] << 8;

    private static string Hex(IReadOnlyList<byte> bytes) =>
        string.Join(' ', bytes.Take(8).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))) + (bytes.Count > 8 ? " ..." : "");

    private static string Printable(string text)
    {
        var printable = new string([.. text.Select(c => c is >= ' ' and <= '~' ? c : ' ')]).Trim();
        return printable.Length > 60 ? printable[..60] + "..." : printable;
    }

    [GeneratedRegex(@"^FREE-PDK\s*EASY\s*PROG\s*-\s*HW:\s*\d+\.\s*\d+\s*SW:\s*\d+\.\s*\d+\s*PROTO:\s*\d+\.\s*\d+")]
    private static partial Regex VersionText();
}

/// <summary>
/// What a port answered the Easy PDK programmer's version request: <paramref name="Version"/> when it is a programmer
/// ("FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3"), else null; <paramref name="Said"/> says what came, for messages.
/// </summary>
public sealed record ProgrammerAnswer(string? Version, string Said);
