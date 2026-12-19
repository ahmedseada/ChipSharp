using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Avrdude;

/// <summary>
/// The flasher "avrdude": uploads a .hex through the USB port of an Arduino with avrdude, as the Arduino IDE does. On
/// the Uno, the USB chip is a serial port to the ATmega328P, and the bootloader (optiboot, in the last 512 bytes of the
/// flash) runs for a moment after each reset, which opening the port causes; avrdude talks to it there:
/// <code>
/// avrdude -c arduino -p atmega328p -P COM5 -b 115200 -D -U flash:w:Blink.hex:i
/// </code>
/// The target's "avrdude" settings give the programmer (<c>-c</c>, the bootloader's protocol: "arduino" is STK500
/// version 1) and the speed (<c>-b</c>); its "mmcu" the chip (<c>-p</c>, or "avrdude.part"). <c>-D</c> leaves the
/// erasing to the bootloader, which erases each page as it writes it; then avrdude reads the flash back and compares.
/// The port is <see cref="FlashOptions.Port"/>, else the one serial port that looks like an Arduino's
/// (<see cref="ArduinoPorts.Choose"/>). avrdude itself is found by <see cref="FindAvrdude"/>.
/// <para>
/// A board whose bootloader comes up as a USB port of its own, as an ATmega32U4's Caterina does (the Pro Micro, the
/// Leonardo: "avrdude": { "programmer": "avr109", "touch1200": true }), is reset into it first, and avrdude flashes it on
/// the port that comes (<see cref="CaterinaPorts"/>), as the Arduino IDE does:
/// <code>
/// avrdude -c avr109 -p atmega32u4 -P COM9 -b 57600 -D -U flash:w:Blink.hex:i
/// </code>
/// </para>
/// <para>
/// A chip with no bootloader is flashed through an ISP programmer ("avrdude": { "isp": true }): the ATtiny85 through an
/// Arduino Uno running Arduino's ArduinoISP sketch, an STK500 version 1 at 19200 baud. Its flash is erased first, as
/// writing it through ISP needs (no <c>-D</c>), and the port is the programmer's, which the program must give
/// (<see cref="FlashOptions.Port"/>): ChipSharp never guesses which serial port is a programmer. The fuses are never
/// written:
/// <code>
/// avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U flash:w:Blink.hex:i
/// </code>
/// </para>
/// <para>
/// Such a chip may be written through a USBASP instead (<see cref="FlashOptions.Programmer"/> "usbasp", <c>chipsharp
/// flash --programmer usbasp</c>): a USB device with no serial port, which avrdude finds on USB itself, so no port and no
/// speed. Its ISP clock is set slow (<see cref="UsbaspBitClock"/>), for a chip that runs at 1 MHz, as a new one does:
/// <code>
/// avrdude -c usbasp -p attiny85 -B 10 -U flash:w:Blink.hex:i
/// </code>
/// </para>
/// </summary>
public sealed class AvrdudeFlasher : IFlasher
{
    /// <summary>The environment variable that points at avrdude (avrdude.exe, or its folder).</summary>
    public const string AvrdudeVariable = "CHIPSHARP_AVRDUDE";

    /// <summary>Its id in setup/tools.json: <c>chipsharp setup</c> installs it as &lt;tools folder&gt;\avrdude-&lt;version&gt;.</summary>
    public const string ToolId = "avrdude";

    /// <summary>The ISP programmer <see cref="FlashOptions.Programmer"/> can name: a USBASP, avrdude's "usbasp".</summary>
    public const string Usbasp = "usbasp";

    /// <summary>
    /// The USBASP's ISP clock, avrdude's <c>-B</c> (a period in microseconds, which every avrdude takes): 10, which avrdude
    /// makes the USBASP's 93.75 kHz (avrdude's usbasp.c, usbaspSCKoptions: the fastest at or below 1 / 10 us). A chip
    /// takes an ISP clock high and low for more than 2 of its own cycles each (ATmega328/P datasheet,
    /// Atmel-42735B 31.8, "Serial Downloading"; the ATtiny85's the same), below 250 kHz at 1 MHz, the clock a new chip
    /// runs at (CKDIV8 programmed). Without <c>-B</c> the USBASP's firmware picks 375 kHz (usbasp.2011-05-28's isp.c:
    /// USBASP_ISP_SCK_AUTO is USBASP_ISP_SCK_375), too fast for it; ArduinoISP's is 1 MHz / 6 for the same reason.
    /// </summary>
    public const string UsbaspBitClock = "10";

    private readonly AvrdudeLocator _locator;
    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly CaterinaPorts _caterina;

    public AvrdudeFlasher()
        : this(Environment.GetEnvironmentVariable, SerialPorts.List, new CaterinaPorts())
    {
    }

    /// <summary>
    /// For tests: reads environment variables (CHIPSHARP_AVRDUDE, PATH, LOCALAPPDATA, ...) through
    /// <paramref name="environment"/>, and lists the serial ports with <paramref name="ports"/>. A board reset into its
    /// bootloader by a touch at 1200 baud is not flashed: the touch would open a real port.
    /// </summary>
    internal AvrdudeFlasher(Func<string, string?> environment, Func<IReadOnlyList<SerialPortInfo>> ports)
        : this(environment, ports, new CaterinaPorts(ports,
            port => throw new InvalidOperationException($"A test touched {port} at 1200 baud."), Task.Delay, () => TimeSpan.Zero))
    {
    }

    /// <summary>For tests: as the one above, with <paramref name="caterina"/> finding a touched board's bootloader.</summary>
    internal AvrdudeFlasher(Func<string, string?> environment, Func<IReadOnlyList<SerialPortInfo>> ports,
        CaterinaPorts caterina)
    {
        _locator = new AvrdudeLocator(environment);
        _ports = ports;
        _caterina = caterina;
    }

    public string Name => "avrdude";

    /// <summary>
    /// avrdude, and the configuration file to give it when it would not find its own: the environment variable
    /// CHIPSHARP_AVRDUDE (which must hold it), else avrdude on the PATH, else the copy the Arduino IDE installed (the
    /// newest), else the one <c>chipsharp setup</c> installed, else an error that says where it looked and how to get
    /// avrdude.
    /// </summary>
    public AvrdudeTool FindAvrdude() => _locator.Find();

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var settings = AvrdudeSettings.Read(target);
        var usbasp = ThroughUsbasp(settings, target, options);
        var avrdude = FindAvrdude();
        var hex = Path.GetFullPath(imagePath);
        if (usbasp)
        {
            var through = UsbaspArguments(settings, hex, avrdude.ConfigFile);
            progress?.Report(new FlashProgress($"USBASP: avrdude {CommandLine(through)}", 0));
            var (code, said) = await ProgrammerTool.RunAsync("avrdude", avrdude.Path, through, cancellationToken)
                .ConfigureAwait(false);
            if (code != 0)
            {
                throw new ChipSharpException(UsbaspFailure(settings, IspPins.Read(target), hex, code, said));
            }

            progress?.Report(new FlashProgress($"USBASP: written and verified; the {target.Name} runs it", 1));
            return;
        }

        var port = settings.Touch1200
            ? await _caterina.FindAsync(target, options.Port, progress, cancellationToken).ConfigureAwait(false)
            : !string.IsNullOrWhiteSpace(options.Port) ? options.Port.Trim()
            : settings.Isp ? throw new ChipSharpException(IspPortMissing(settings, target))
            : ArduinoPorts.Choose(_ports());
        var arguments = Arguments(settings, port, hex, avrdude.ConfigFile);

        progress?.Report(new FlashProgress($"{port}: avrdude {CommandLine(arguments)}", 0));
        var (exitCode, output) = await ProgrammerTool.RunAsync("avrdude", avrdude.Path, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new ChipSharpException(Failure(settings, port, hex, exitCode, output, IspPins.Read(target)));
        }

        progress?.Report(new FlashProgress($"{port}: written and verified; the {target.Name} runs it", 1));
    }

    /// <summary>
    /// Whether <paramref name="options"/> name the USBASP (<see cref="FlashOptions.Programmer"/> "usbasp", any case):
    /// only for a chip written through ISP, and with no port, which a USBASP has none of. No programmer: false.
    /// </summary>
    /// <exception cref="ChipSharpException">Another programmer, a target with a bootloader, or a port with the USBASP.</exception>
    private static bool ThroughUsbasp(AvrdudeSettings settings, TargetDescription target, FlashOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Programmer))
        {
            return false;
        }

        var programmer = options.Programmer.Trim();
        if (!string.Equals(programmer, Usbasp, StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"--programmer {programmer}: chipsharp flash writes a chip through usbasp (a " +
                $"USBASP on USB), or, without --programmer, through the target's own ISP programmer.");
        }

        if (!settings.Isp)
        {
            throw new ChipSharpException($"chipsharp flash -t {target.Name} writes the program through the board's " +
                $"bootloader ({settings.Programmer} at {settings.Baud.ToString(CultureInfo.InvariantCulture)} baud, on its " +
                "USB port), so --programmer has nothing to do: it is for a chip with no bootloader, written through ISP (a " +
                "target whose \"avrdude\" has \"isp\": true, as attiny85 and atmega328p-bare). Leave it out.");
        }

        return string.IsNullOrWhiteSpace(options.Port)
            ? true
            : throw new ChipSharpException($"--programmer usbasp writes the chip through a USBASP, a USB device with no " +
                $"serial port, which avrdude finds on USB itself: leave --port ({options.Port.Trim()}) out.");
    }

    /// <summary>
    /// avrdude's arguments: the configuration file first when there is one to give (<c>-C</c>), then the programmer,
    /// the chip, the port, the speed, <c>-D</c> (no chip erase: the bootloader erases what it writes; not through ISP,
    /// which writes an erased flash only) and the write of the flash from the Intel HEX file
    /// (<c>-U flash:w:&lt;file&gt;:i</c>).
    /// </summary>
    public static IReadOnlyList<string> Arguments(AvrdudeSettings settings, string port, string hexPath,
        string? configFile = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        ArgumentException.ThrowIfNullOrWhiteSpace(hexPath);

        List<string> arguments = configFile is null ? [] : ["-C", configFile];
        arguments.AddRange(
        [
            "-c", settings.Programmer, "-p", settings.Part, "-P", port,
            "-b", settings.Baud.ToString(CultureInfo.InvariantCulture),
        ]);
        if (!settings.Isp)
        {
            arguments.Add("-D");
        }

        arguments.AddRange(["-U", $"flash:w:{hexPath}:i"]);
        return arguments;
    }

    /// <summary>
    /// avrdude's arguments for a flash through a USBASP (<see cref="Usbasp"/>): the configuration file first when there
    /// is one to give, the programmer "usbasp", the chip, the ISP clock (<c>-B</c>, <see cref="UsbaspBitClock"/>) and the
    /// write of the flash; no port and no speed (avrdude finds the USBASP on USB), no <c>-D</c> (through ISP the flash is
    /// erased first), no fuse.
    /// </summary>
    public static IReadOnlyList<string> UsbaspArguments(AvrdudeSettings settings, string hexPath, string? configFile = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(hexPath);

        List<string> arguments = configFile is null ? [] : ["-C", configFile];
        arguments.AddRange(["-c", Usbasp, "-p", settings.Part, "-B", UsbaspBitClock, "-U", $"flash:w:{hexPath}:i"]);
        return arguments;
    }

    /// <summary>What a flash through an ISP programmer says without --port.</summary>
    private static string IspPortMissing(AvrdudeSettings settings, TargetDescription target) =>
        $"chipsharp flash -t {target.Name} writes the chip through an ISP programmer ({settings.Programmer} at " +
        $"{settings.Baud.ToString(CultureInfo.InvariantCulture)} baud: an Arduino Uno running the ArduinoISP sketch), " +
        "whose serial port it must be given: add --port with the Uno's port (COM5, or /dev/ttyACM0), as the Arduino IDE " +
        "shows it under Tools > Port. Through a USBASP instead: add --programmer usbasp, and no port.";

    /// <summary>The arguments as a command line shows them: those with a space in quotes.</summary>
    public static string CommandLine(IEnumerable<string> arguments) => ProgrammerTool.CommandLine(arguments);

    /// <summary>
    /// What a failed avrdude says: which file, which port and the exit code, what is likely wrong (from what avrdude
    /// printed: the port would not open, the bootloader did not answer, the chip is another), and avrdude's last lines.
    /// </summary>
    internal static string Failure(AvrdudeSettings settings, string port, string hexPath, int exitCode, string output,
        IspPins? pins = null)
    {
        var hint = Hint(settings, port, output, pins);
        return string.Create(CultureInfo.InvariantCulture,
            $"avrdude could not flash '{Path.GetFileName(hexPath)}' to the board on {port} (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said("avrdude", output);
    }

    private static string? Hint(AvrdudeSettings settings, string port, string output, IspPins? pins)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);

        if (Says("can't open device", "cannot open port", "could not open port", "ser_open()"))
        {
            return $"{port} could not be opened: check that it is the board's port (without --port, chipsharp flash takes " +
                "the one serial port that looks like an Arduino's) and that nothing else has it open, such as a serial monitor.";
        }

        if (settings.Isp && Says("rc=-1", "initialization failed", "Device signature = 0x000000", "Device signature = 00 00 00",
                "Device signature = 0xffffff", "Device signature = ff ff ff", "Invalid device signature",
                "cannot read signature", "not responding"))
        {
            return $"The programmer on {port} did not reach the chip: check the ISP wiring " +
                $"({pins?.Uno ?? "the Uno's D10 to the chip's RESET, D11 to MOSI, D12 to MISO, D13 to SCK, 5 V and GND"}), " +
                "that the Uno runs the ArduinoISP sketch (its heartbeat LED on D9 breathes), and that a 10 uF capacitor " +
                "joins the Uno's RESET and GND (minus to GND), so that opening the port does not reset the Uno. " +
                NotReachedAtAll;
        }

        if (Says("expected signature"))
        {
            return $"The chip on that board is not the target's ({settings.Part}): flash it with its own board's target (-t).";
        }

        if (Says("verification error", "content mismatch"))
        {
            return "What avrdude read back from the flash differs from the file: try again (another USB cable or port).";
        }

        if (settings.Touch1200 && Says("not in sync", "not responding", "timeout", "timed out", "butterfly",
                "programmer is not responding", "error: programmer did not respond"))
        {
            return $"The bootloader on {port} did not answer as Caterina should: it waits about 8 s after a reset, then " +
                "runs the program again. Run chipsharp flash again (it resets the board through the program's port), or " +
                "double-tap RST to GND right before it, and close any serial monitor that has a port of the board.";
        }

        if (Says("not in sync", "not responding", "getsync", "stk500_recv", "timeout", "timed out"))
        {
            return $"The board on {port} did not answer as its bootloader should: check that it is the target's board " +
                $"on that port (another board's bootloader may need another programmer or speed than {settings.Programmer} " +
                $"at {settings.Baud.ToString(CultureInfo.InvariantCulture)} baud: the target's \"avrdude\" settings), " +
                "close any serial monitor that has the port, and unplug the board and plug it in again.";
        }

        return null;
    }

    /// <summary>What an ISP flash that did not reach the chip says last, whichever the programmer.</summary>
    private const string NotReachedAtAll =
        "A chip whose fuses pick a crystal runs, and answers, only with the crystal in place (and its two 22 pF " +
        "capacitors). A chip whose reset is disabled (high fuse with RSTDISBL programmed, such as 0x5D) answers no ISP " +
        "programmer again: only a high-voltage programmer brings it back.";

    /// <summary>
    /// What a failed avrdude through a USBASP says: which file and the exit code, what is likely wrong (no USBASP found:
    /// unplugged, or no driver on Windows; the chip not reached: the wiring, the power, the clock), and avrdude's last
    /// lines.
    /// </summary>
    internal static string UsbaspFailure(AvrdudeSettings settings, IspPins? pins, string hexPath, int exitCode,
        string output)
    {
        bool Says(params string[] texts) => ProgrammerTool.Says(output, texts);

        string? hint = null;
        if (Says("find USB device", "USB device with vid="))
        {
            hint = "avrdude found no USBASP on USB: check that it is plugged in (Windows' Device Manager shows it as " +
                "USBasp, USB 16c0:05dc) and, on Windows, that it has a libusb driver, which it needs once: Zadig " +
                "(https://zadig.akeo.ie) installs it (Options > List All Devices, USBasp, libusb-win32, Install Driver).";
        }
        else if (Says("target doesn't answer", "program enable", "rc=-1", "initialization failed",
                     "Device signature = 0x000000", "Device signature = 00 00 00", "Device signature = 0xffffff",
                     "Device signature = ff ff ff", "Invalid device signature", "cannot read signature", "not responding"))
        {
            hint = "The USBASP did not reach the chip: check the wiring " +
                $"({pins?.Usbasp ?? "the USBASP's RST, MOSI, MISO, SCK, VCC and GND to the chip's"}), and that the chip has " +
                "5 V: the USBASP's own on pin 2 with its supply jumper on, or the breadboard's, the grounds joined. " +
                (Says("cannot set sck period")
                    ? "This USBASP's firmware cannot slow its ISP clock (avrdude: \"cannot set sck period\"), which a chip " +
                      "at 1 MHz needs: put the jumper on its slow-SCK pins (JP3, \"Slow SCK\"). "
                    : "") +
                NotReachedAtAll;
        }
        else if (Says("expected signature"))
        {
            hint = $"The chip on the USBASP is not the target's ({settings.Part}): flash it with its own target (-t).";
        }
        else if (Says("verification error", "content mismatch"))
        {
            hint = "What avrdude read back from the flash differs from the file: try again, with shorter wires to the chip.";
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"avrdude could not flash '{Path.GetFileName(hexPath)}' through the USBASP (exit code {exitCode}).") +
            (hint is null ? "" : " " + hint) + ProgrammerTool.Said("avrdude", output);
    }
}

/// <summary>avrdude's settings for a board: the programmer (<c>-c</c>), the chip (<c>-p</c>) and the speed (<c>-b</c>).</summary>
/// <param name="Programmer">How avrdude talks to the board, e.g. "arduino": the STK500 v1 protocol of the Uno's bootloader.</param>
/// <param name="Part">The chip, as avrdude names it, e.g. "atmega328p".</param>
/// <param name="Baud">The serial port's speed the bootloader listens at, e.g. 115200 (the Uno's optiboot).</param>
/// <param name="Touch1200">
/// Whether the board is reset into its bootloader by a touch of its program's port at 1200 baud, and flashed on the port
/// that then appears (boards.txt's use_1200bps_touch and wait_for_upload_port: an ATmega32U4's Caterina).
/// </param>
/// <param name="Isp">
/// Whether the chip is written through an ISP programmer (the ATtiny85, through an Arduino Uno as ISP) rather than a
/// bootloader: its flash is erased first, and the programmer's port must be given.
/// </param>
public sealed record AvrdudeSettings(string Programmer, string Part, int Baud, bool Touch1200 = false, bool Isp = false)
{
    /// <summary>
    /// The settings of <paramref name="target"/>: "avrdude.programmer" and "avrdude.baud" (the board's: they are its
    /// bootloader's), and "avrdude.part", else the chip's "mmcu".
    /// </summary>
    public static AvrdudeSettings Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        string Required(string key, string example) =>
            target.Setting(key) is { Length: > 0 } value
                ? value
                : throw new ChipSharpException(
                    $"Target '{target.Name}' is flashed with avrdude but does not say {example}.");

        var programmer = Required("avrdude.programmer",
            "how avrdude talks to its bootloader (\"avrdude\": { \"programmer\": \"arduino\" } for an Uno's)");
        var part = target.Setting("avrdude.part") is { Length: > 0 } named
            ? named
            : Required("mmcu", "which chip it is (\"mmcu\", or \"avrdude\": { \"part\": \"atmega328p\" })");
        var baudText = Required("avrdude.baud",
            "the speed its bootloader listens at (\"avrdude\": { \"baud\": 115200 } for an Uno's)");
        bool Flag(string key) => target.Setting(key) switch
        {
            null or "false" => false,
            "true" => true,
            var other => throw new ChipSharpException(
                $"Target '{target.Name}': \"{key}\" must be true or false, not '{other}'."),
        };
        var touch = Flag("avrdude.touch1200");
        var isp = Flag("avrdude.isp");
        return int.TryParse(baudText, NumberStyles.None, CultureInfo.InvariantCulture, out var baud) && baud > 0
            ? new AvrdudeSettings(programmer, part, baud, touch, isp)
            : throw new ChipSharpException(
                $"Target '{target.Name}': \"avrdude.baud\" must be a number of bits a second, e.g. 115200, not '{baudText}'.");
    }
}
