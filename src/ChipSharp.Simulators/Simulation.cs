using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Ch32v003;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Simulators.Esp32c5;
using ChipSharp.Simulators.Esp32c6;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Simulators.Stm8;

namespace ChipSharp.Simulators;

/// <summary>Wrong arguments: what is wrong, for the usage message.</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>An --input: a pin driven from outside, high or low, from the start or from a time on.</summary>
public sealed record PinInput(string Pin, bool High, double? AtMilliseconds);

/// <summary>
/// A --send: bytes sent to a serial port of the chip (<paramref name="Port"/>, by its name: "UART0", "USB"; null for its
/// first), from the start or from a time on.
/// </summary>
public sealed record SerialSend(byte[] Bytes, double? AtMilliseconds, string? Port = null);

/// <summary>What to simulate: the chip, the image, for how long, and what comes from outside.</summary>
public sealed partial class SimulationOptions
{
    /// <summary>The chip, as <see cref="Simulation.Chips"/> names it: "pfs154", "pms150c", "pfs173", "stm8s103", "esp32c5", "esp32c6", "esp32c3", "ch32v003", "esp32", "esp32s3", "esp8266".</summary>
    public required string Chip { get; init; }

    /// <summary>
    /// The image: an Intel HEX file (the PFS154, the STM8S103), an ELF file or an ESP image (the ESP32-C5), an Intel HEX
    /// file, a .bin or an ELF file (the CH32V003).
    /// </summary>
    public required string Image { get; init; }

    /// <summary>How long to run, in simulated milliseconds.</summary>
    public double Milliseconds { get; init; } = 1000;

    /// <summary>Files to write every byte a serial port sent to, by the port's name ("UART1": --uart1, "USART1": --usart1).</summary>
    public IReadOnlyDictionary<string, string> SerialFiles { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<PinInput> Inputs { get; init; } = [];

    public IReadOnlyList<SerialSend> Sends { get; init; } = [];

    /// <summary>
    /// --flash-file: the file the chip's kept memory (<see cref="SimulatedChip.KeptMemory"/>) is read from before the run
    /// (when it is there) and written to after it; null for none.
    /// </summary>
    public string? FlashFile { get; init; }

    /// <summary>The devices on the chip's buses (--i2c, --spi).</summary>
    public IReadOnlyList<BusDevice> Devices { get; init; } = [];

    /// <summary>The voltages on its analog inputs (--adc).</summary>
    public IReadOnlyList<AnalogInput> Analog { get; init; } = [];

    /// <summary>The voltages on the inputs of the devices that have them (--adc 0x48:A0=1.25V: an ADS1115's).</summary>
    public IReadOnlyList<DeviceAnalogInput> DeviceAnalog { get; init; } = [];

    /// <summary>A character LCD on pins of its own (--lcd), or null.</summary>
    public LcdPinsOption? Lcd { get; init; }

    /// <summary>A TM1638 LED and key board on three pins (--tm1638), or null.</summary>
    public Tm1638Option? Tm1638 { get; init; }

    /// <summary>The file --profile writes where the CPU's cycles went to (Devices/Profile.cs), or null for none.</summary>
    public string? Profile { get; init; }

    /// <summary>The address --profile-from starts the profile's window at, or null for the start.</summary>
    public long? ProfileFrom { get; init; }

    /// <summary>The runtime's functions that wait, from --profile-waits' file.</summary>
    public IReadOnlyList<ProfileWait> ProfileWaits { get; init; } = [];

    /// <summary>The square waves on its pins (--wave).</summary>
    public IReadOnlyList<PinWave> Waves { get; init; } = [];

    /// <summary>The calibration loops on its pins (--loop).</summary>
    public IReadOnlyList<PinLoop> Loops { get; init; } = [];

    /// <summary>The devices that watch its pins (--pin: a chain of WS2812 LEDs).</summary>
    public IReadOnlyList<PinDevice> PinDevices { get; init; } = [];

    /// <summary>The pin a program sends its console's text on, bit by bit (--console: the Padauk chips' PA7), or null.</summary>
    public PinConsoleOption? Console { get; init; }

    /// <summary>--stack: print how deep the program's stack went, at the end of the run (the Padauk chips).</summary>
    public bool Stack { get; init; }

    /// <summary>A Padauk chip in a programmer's socket on the chip's pins (--padauk), or null.</summary>
    public PadaukSocketOption? Padauk { get; init; }

    /// <summary>
    /// The ESP32-C5 program is an ESP image started as ESP-IDF's second-stage bootloader starts an app (--idf-bootloader): the
    /// image must pass the bootloader's checks, and the chip is left as the bootloader leaves it (PLL, watchdog).
    /// </summary>
    public bool IdfBootloader { get; init; }

    /// <summary>
    /// The options of the command line after the chip: the image, --ms, --uart0, --uart1, --usart1, --usb, --input,
    /// --send, --i2c, --spi and --adc
    /// (see <see cref="Simulation.Usage"/>). Throws <see cref="UsageException"/> when they are wrong.
    /// </summary>
    public static SimulationOptions Parse(string chip, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string? image = null;
        var serialFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        var milliseconds = 1000.0;
        var inputs = new List<PinInput>();
        var sends = new List<SerialSend>();
        var devices = new List<BusDevice>();
        var analog = new List<AnalogInput>();
        var deviceAnalog = new List<DeviceAnalogInput>();
        LcdPinsOption? lcd = null;
        Tm1638Option? tm1638 = null;
        string? profile = null;
        long? profileFrom = null;
        IReadOnlyList<ProfileWait> profileWaits = [];
        var waves = new List<PinWave>();
        var loops = new List<PinLoop>();
        var pinDevices = new List<PinDevice>();
        PinConsoleOption? console = null;
        PadaukSocketOption? padauk = null;
        var idfBootloader = false;
        var stack = false;
        string? flashFile = null;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                if (image is not null)
                {
                    throw new UsageException($"only one image, please ('{image}' and '{argument}').");
                }

                image = argument;
                continue;
            }

            if (argument is not ("--ms" or "--uart0" or "--uart1" or "--usart1" or "--usb" or "--input" or "--send" or "--i2c"
                or "--spi" or "--adc" or "--idf-bootloader" or "--send-file" or "--flash-file" or "--wave" or "--loop"
                or "--pin" or "--console" or "--stack" or "--padauk" or "--lcd" or "--tm1638" or "--profile" or "--profile-from"
                or "--profile-waits"))
            {
                throw new UsageException($"unknown option '{argument}'.");
            }

            if (argument == "--idf-bootloader")
            {
                idfBootloader = true;
                continue;
            }

            if (argument == "--stack")
            {
                stack = true;
                continue;
            }

            if (++i == arguments.Count)
            {
                throw new UsageException($"{argument} needs a value.");
            }

            var value = arguments[i];
            switch (argument)
            {
                case "--ms":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out milliseconds) ||
                        !(milliseconds > 0) || double.IsInfinity(milliseconds))
                    {
                        throw new UsageException($"--ms must be a positive number of milliseconds, not '{value}'.");
                    }

                    break;
                case "--flash-file":
                    flashFile = value;
                    break;
                case "--send-file":
                    var file = SendPattern().Match(value);
                    byte[] bytes;
                    try
                    {
                        bytes = File.ReadAllBytes(file.Groups[2].Value);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        throw new UsageException($"--send-file: cannot read '{file.Groups[2].Value}': {e.Message}");
                    }

                    sends.Add(new SerialSend(bytes, Time(file.Groups[3]),
                        file.Groups[1].Success ? file.Groups[1].Value.ToUpperInvariant() : null));
                    break;
                case "--uart0" or "--uart1" or "--usart1" or "--usb":
                    serialFiles[argument[2..].ToUpperInvariant()] = value;
                    break;
                case "--i2c":
                    devices.Add(DeviceCatalog.ParseI2c(value));
                    break;
                case "--spi":
                    devices.Add(DeviceCatalog.ParseSpi(value));
                    break;
                case "--adc":
                    // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device; a pin's to the chip's ADC
                    if (DeviceCatalog.ParseDeviceAnalog(value) is { } deviceInput)
                    {
                        deviceAnalog.Add(deviceInput);
                    }
                    else
                    {
                        analog.Add(DeviceCatalog.ParseAnalog(value));
                    }

                    break;
                case "--lcd":
                    lcd = LcdOnPins.Parse(value);
                    break;
                case "--tm1638":
                    tm1638 = Tm1638OnPins.Parse(value);
                    break;
                case "--profile":
                    profile = value;
                    break;
                case "--profile-from":
                    profileFrom = ChipSharp.Simulators.Devices.Profile.ParseFrom(value);
                    break;
                case "--profile-waits":
                    profileWaits = ChipSharp.Simulators.Devices.Profile.ReadWaits(value);
                    break;
                case "--wave":
                    waves.Add(PinWaves.ParseWave(value));
                    break;
                case "--loop":
                    loops.Add(PinWaves.ParseLoop(value));
                    break;
                case "--pin":
                    pinDevices.Add(Ws2812Pin.Parse(value));
                    break;
                case "--console":
                    console = PinConsole.Parse(value);
                    break;
                case "--padauk":
                    padauk = PadaukSocket.Parse(value);
                    break;
                case "--input":
                    var input = InputPattern().Match(value);
                    if (!input.Success)
                    {
                        throw new UsageException("--input takes a pin, a level and maybe a time, e.g. PA3=high, " +
                            $"PA3=low@100ms or GPIO9=low, not '{value}'.");
                    }

                    inputs.Add(new PinInput(input.Groups[1].Value.ToUpperInvariant(),
                        input.Groups[2].Value.Equals("high", StringComparison.OrdinalIgnoreCase), Time(input.Groups[3])));
                    break;
                default:
                    var send = SendPattern().Match(value);
                    sends.Add(new SerialSend(Unescape(send.Groups[2].Value), Time(send.Groups[3]),
                        send.Groups[1].Success ? send.Groups[1].Value.ToUpperInvariant() : null));
                    break;
            }
        }

        return new SimulationOptions
        {
            Chip = chip,
            Image = image ?? throw new UsageException(chip.ToLowerInvariant() switch
            {
                "esp32c5" or "esp32c6" or "esp32c3" or "esp32" or "esp32s3" => "which image (.elf, or an ESP image)?",
                "esp8266" => "which image (.elf, or the ESP8266 flash image chipsharp build writes, .bin)?",
                "ch32v003" => "which image (.hex, .bin or .elf)?",
                _ => "which .ihx image?",
            }),
            Milliseconds = milliseconds,
            SerialFiles = serialFiles,
            Inputs = inputs,
            Sends = sends,
            Devices = devices,
            Analog = analog,
            DeviceAnalog = deviceAnalog,
            Lcd = lcd,
            Tm1638 = tm1638,
            Profile = profile,
            ProfileFrom = profileFrom,
            ProfileWaits = profileWaits,
            Waves = waves,
            Loops = loops,
            PinDevices = pinDevices,
            Console = console,
            IdfBootloader = idfBootloader,
            FlashFile = flashFile,
            Stack = stack,
            Padauk = padauk,
        };

        static double? Time(Group group) =>
            group.Success ? double.Parse(group.Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The bytes of --send's text: its UTF-8, with \r, \n, \t, \\ and \xHH as those bytes.</summary>
    public static byte[] Unescape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new List<byte>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(text[i].ToString()));
                continue;
            }

            var next = text[++i];
            switch (next)
            {
                case 'r':
                    bytes.Add(0x0D);
                    break;
                case 'n':
                    bytes.Add(0x0A);
                    break;
                case 't':
                    bytes.Add(0x09);
                    break;
                case '\\':
                    bytes.Add(0x5C);
                    break;
                case 'x' when i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2]):
                    bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 2;
                    break;
                default:
                    throw new UsageException($"--send: '\\{next}' is not one of \\r, \\n, \\t, \\\\ and \\xHH.");
            }
        }

        return [.. bytes];
    }

    /// <summary>The bytes as --send takes them: printable ASCII as it is, the rest escaped.</summary>
    public static string Escape(IEnumerable<byte> bytes) => string.Concat(bytes.Select(b => b switch
    {
        0x0D => "\\r",
        0x0A => "\\n",
        0x09 => "\\t",
        0x5C => "\\\\",
        >= 0x20 and < 0x7F => ((char)b).ToString(),
        _ => $"\\x{b:x2}",
    }));

    [GeneratedRegex(@"^(P[A-Fa-f][0-7]|GPIO\d{1,2})=(high|low)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^(?:(US?ART\d|USB)=)?(.*?)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex SendPattern();
}

/// <summary>What a run printed, how it ended, and the chip as it was at the end.</summary>
public sealed partial class SimulationResult(int exitCode, IReadOnlyList<string> lines, IReadOnlyDictionary<string, byte[]> serial,
    SimulatedChip chip)
{
    /// <summary>0: the program ran (to its end, or for the whole time); 3: it went wrong.</summary>
    public int ExitCode { get; } = exitCode;

    /// <summary>Every line printed, the "booting" line first and the "stopped" line last.</summary>
    public IReadOnlyList<string> Lines { get; } = lines;

    /// <summary>The bytes the chip's first serial port sent (UART1 on the STM8S103, UART0 on the ESP32-C5).</summary>
    public byte[] Serial { get; } = chip.SerialOutputs.Count > 0 ? serial[chip.SerialOutputs[0].Name] : [];

    /// <summary>The bytes every serial port sent, by its name ("UART0", "USB"; "CONSOLE", the text --console read).</summary>
    public IReadOnlyDictionary<string, byte[]> SerialPorts { get; } = serial;

    /// <summary>The bytes the serial port <paramref name="port"/> sent; none for a port the chip does not have.</summary>
    public byte[] SerialOf(string port) => SerialPorts.TryGetValue(port, out var bytes) ? bytes : [];

    /// <summary>The chip, after the run: its memories and registers.</summary>
    public SimulatedChip Chip { get; } = chip;

    /// <summary>The lines, one after the other.</summary>
    public string Output => string.Join('\n', Lines);

    /// <summary>Why the run stopped: the last line, without its time.</summary>
    public string Stopped => Lines.Count > 0 && Lines[^1].Length > 16 ? Lines[^1][16..] : "";

    /// <summary>The lines printed after their time that start with <paramref name="prefix"/>, without the time.</summary>
    public IReadOnlyList<string> After(string prefix) =>
    [
        .. Lines.Where(line => line.Length > 16 && line[0] == '[' && line[16..].StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[16..]),
    ];

    /// <summary>The times, in simulated milliseconds, of the lines that start with <paramref name="prefix"/> after their time.</summary>
    public IReadOnlyList<double> Times(string prefix) =>
    [
        .. Lines.Where(line => line.Length > 16 && line[0] == '[' && line[16..].StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => double.Parse(line[1..11], CultureInfo.InvariantCulture)),
    ];

    /// <summary>Every pin change printed, in order (not an input's, nor a PWM output's edges).</summary>
    public IReadOnlyList<PinChange> Pins =>
    [
        .. Lines.Select(line => PinLine().Match(line)).Where(match => match.Success).Select(match => new PinChange(
            double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value, match.Groups[3].Value)),
    ];

    /// <summary>The lines the serial port wrote, without their time and line endings.</summary>
    public IReadOnlyList<string> SerialLines =>
        [.. Lines.Select(line => SerialLine().Match(line)).Where(match => match.Success).Select(match => match.Groups[1].Value)];

    public override string ToString() => $"exit code {ExitCode}\n{Output}";

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (P[A-F][0-7]|GPIO\d+) (?!PWM )(.+)$")]
    private static partial Regex PinLine();

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (?:US?ART\d|USB|CONSOLE): (.*)$")]
    private static partial Regex SerialLine();
}

/// <summary>A pin change a run printed: when (simulated milliseconds), which pin (PA3), its new state ("high", "input pull-up").</summary>
public sealed record PinChange(double Milliseconds, string Pin, string State);

/// <summary>
/// Runs a program on a simulated chip, as tools/avr-sim/run.mjs does on the Uno: it prints every pin change and every
/// line the serial port writes, with the simulated time, drives pins and sends text from outside on a timeline, and
/// stops after the time given, or earlier when the program finishes or goes wrong (<see cref="Usage"/>).
/// </summary>
public static partial class Simulation
{
    /// <summary>The chips, by the name the command takes, and how each loads an image.</summary>
    public static IReadOnlyDictionary<string, Func<string, SimulatedChip>> Chips { get; } =
        new Dictionary<string, Func<string, SimulatedChip>>(StringComparer.OrdinalIgnoreCase)
        {
            ["pfs154"] = path => Pdk14Chip.Load(Pdk14Models.Pfs154, path),
            ["pfs172"] = path => Pdk14Chip.Load(Pdk14Models.Pfs172, path),
            ["pfs122"] = path => Pdk14Chip.Load(Pdk14Models.Pfs122, path),
            ["pms154c"] = path => Pdk14Chip.Load(Pdk14Models.Pms154c, path),
            ["pms171b"] = path => Pdk14Chip.Load(Pdk14Models.Pms171b, path),
            ["pms152"] = path => Pdk14Chip.Load(Pdk14Models.Pms152, path),
            ["pms150c"] = path => Pdk14Chip.Load(Pdk14Models.Pms150c, path),
            ["pms150g"] = path => Pdk14Chip.Load(Pdk14Models.Pms150g, path),
            ["pfs173"] = path => Pdk14Chip.Load(Pdk14Models.Pfs173, path),
            ["stm8s103"] = Stm8s103.Load,
            ["esp32c5"] = Esp32c5Chip.Load,
            ["esp32c6"] = Esp32c6Chip.Load,
            ["esp32c3"] = Esp32c3.Esp32c3Chip.Load,
            ["ch32v003"] = Ch32v003Chip.Load,
            ["esp32"] = EspXtensaChip.LoadEsp32,
            ["esp32s3"] = EspXtensaChip.LoadEsp32s3,
            ["esp8266"] = Esp8266.Esp8266Chip.Load,
        };

    /// <summary>What the command line takes, and what it prints.</summary>
    public const string Usage = """
        Usage: chipsim <pfs154|pfs172|pfs122|pms154c|pms171b|pms152|pms150c|pms150g|pfs173|stm8s103|esp32c5|esp32c6|esp32c3|ch32v003|esp32|esp32s3|esp8266> <image> [--ms <simulated milliseconds, default 1000>]
                                                                   [--uart0|--uart1|--usart1|--usb <file to write that port's bytes to>]
                                                                   [--input <pin>=<high|low>[@<simulated milliseconds>ms]]...
                                                                   [--send [<port>=]<text>[@<simulated milliseconds>ms]]...
                                                                   [--i2c 0:<address>=<device>[@<date, angle or magnet>][=<file.png>]]...
                                                                   [--spi 0=<device>[@<pin>[,<pin>...]][=<file or values>]]...
                                                                   [--adc <pin>=<volts>V|<reading>[@<simulated milliseconds>ms]]...
                                                                   [--adc <ADS1115's address>:A<n>=<volts>V[@<simulated milliseconds>ms]]...
                                                                   [--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]
                                                                   [--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<simulated milliseconds>ms],...]]
                                                                   [--profile <file> [--profile-from <address>] [--profile-waits <file>]]
                                                                   [--wave <pin>=<hertz>[@<simulated milliseconds>ms]]...
                                                                   [--loop <pin>,<pin>=<hertz>[@<simulated milliseconds>ms]]...
                                                                   [--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]...
                                                                   [--console <pin>[@<baud>]] [--stack]
                                                                   [--padauk <chip>,pa3=<pin>,pa6=<pin>[,pa4=<pin>],vdd=<source>,vpp=<source>,...]
                                                                   [--send-file [<port>=]<file>[@<simulated milliseconds>ms]]...
                                                                   [--flash-file <file to keep the chip's flash or EEPROM in>]
                                                                   [--idf-bootloader]

        Runs an image on a simulated chip and prints what the program does, each with the simulated time: an Intel HEX
        image (as SDCC writes it: sdcc -mpdk14, sdcc -mstm8) on a Padauk PFS154 or an STM8S103 (sdcc -mpdk13 on the
        Padauk PMS150C or PMS150G, PDK13 chips with no port B; sdcc -mpdk15 on the PFS173, a PDK15 chip), an ELF file (as ld.lld
        writes it for riscv32) or an ESP image on an Espressif ESP32-C5, started as its ROM's loader leaves it (its pins
        GPIO0-GPIO28; UART0, the default serial port, and USB, the USB Serial/JTAG console), ESP32-C6 (GPIO0-GPIO30, the
        same ports; not yet tried on a real board) or ESP32-C3 (GPIO0-GPIO21, the same ports; not yet tried on a real
        board), an Intel HEX file, a .bin
        (at 0x08000000) or an ELF file in the flash of a WCH CH32V003, started at 0 as reset leaves it (its pins PA1,
        PA2, PC0-PC7 and PD0-PD7; USART1 on PD5 and PD6, or where AFIO's remap puts it), an ELF file (as ld.lld writes
        it for xtensa) or an ESP image on an Espressif ESP32 (Xtensa LX6; GPIO0-19, 21-23, 25-27, 32-39; UART0) or
        ESP32-S3 (Xtensa LX7; GPIO0-21, 26-48; UART0 and USB, the USB Serial/JTAG console), started as the ROM's loader
        leaves it.

        chipsim atmega328p <image.hex> and chipsim atmega32u4 <image.hex> run an ATmega328P (the Uno's, the Nano's) or an
        ATmega32U4 (the Pro Micro's) image as tools/avr-sim/run.mjs runs it on avr8js, with run.mjs's options (--ms,
        --usart0, --input D2=high, --send, --send-file, --eeprom-file, --adc A0=2.5V, --i2c, --spi, --pin, --lcd,
        --serial 0=dfplayer, --profile, --clock, the 32U4's --usb-*) and run.mjs's lines: chipsim atmega328p --help says
        more.

        chipsim rp2040 <image.uf2> runs a Raspberry Pi Pico's image as tools/rp2040-sim/run.mjs runs it on rp2040js, with
        every one of run.mjs's options (--ms, --uart0, --input 15=high, --send, --send-file, --flash-file, --break,
        --uart-timing, --i2c, --spi, --adc, --pin, --lcd, --tm1638, --i2s, --wave, --loop, --padauk, --serial, --profile,
        the --usb-* options) and run.mjs's lines, with PIO, DMA and the USB host; a part chipsim's shared devices do not
        have yet stops the run with a message.

        chipsim rp2350 <image.uf2> runs an RP2350 board's image (the RP2350-Zero's, the Pico Plus 2's) as
        tools/rp2350-sim/run.mjs runs it on rp2350js, booted by Raspberry Pi's RP2350 boot ROM (A2's bootrom-combined.bin,
        which ChipSharp does not include: chipsharp setup -t rp2350-zero --with-emulators fetches it, or the file
        CHIPSHARP_RP2350_BOOTROM names), with every one of run.mjs's options (--ms, --uart0, --input 15=high, --send,
        --flash-file, --break, --uart-timing, --i2c, --spi, --adc, --pin, --lcd, --wave, --loop, --padauk, --psram,
        --no-psram, the --usb-* options) and run.mjs's lines, with PIO, DMA and the USB host.

        chipsim two-chips <controller's image> <device's image> runs two programs at once and wires them together, as
        tools/rp2040-sim/two-chips.mjs does: a .uf2 on an RP2040 or an RP2350 (by its UF2 family), a .hex on an Uno; the
        first one's I2C or SPI controller to the second one's, which its program made a device (--i2c 0=0, --spi
        0=0@17=17), or a serial port of each on a line with levels and times (--uart 1=0; --lin 1=1, one wire), with
        two-chips.mjs's --low, --show, --input, --wire, --late and --ms and its lines ("A: " and "B: " each chip's, "line: "
        the serial line's): chipsim two-chips --help says more.

        chipsim stm32f103 <program.elf> and chipsim stm32f411 <program.elf> run a Blue Pill's or a Black Pill's program as
        Renode 1.17.1 runs it on ChipSharp's machines for those boards (Renode's peripheral models, ported to C#; the
        recorded runs of tests/scenarios/armv7m), with --board, --ms, --input PB12=low@20ms, --send, --send-file, --events
        and --serial: they print where the core stopped and write the watches' events and the serial ports' bytes, as
        ChipSharp's Renode runs do. chipsim stm32f103 --help says more.

        chipsim attiny85 <image.hex> runs an ATtiny85 image (the chip on its own at 8 MHz, or --board digispark at
        16.5 MHz) as run.mjs --chip attiny85 runs it (tools/avr-sim/attiny85.mjs), with its options (--board, --clock,
        --console, --ms, --usart0, --input PB2=low, --adc PB4=2.5V, --i2c, --spi, --pin, --eeprom-file) and its lines:
        chipsim attiny85 --help says more.

        --input drives a pin from outside, as a button or another chip would, e.g. --input PA3=high, or
        --input PA3=low@100ms (the pin changes then, and the change is printed). Give a pin several times to change it
        several times. A pin no --input drives reads high when the program turns its pull-up on, else low.

        --send sends text to a serial port's RX (the STM8S103's UART1 on PD6, the ESP32-C5's UART0, or USB=... its USB
        Serial/JTAG port, the CH32V003's USART1), byte after byte at the port's speed (10 bits a byte), from that time (or the start), e.g.
        --send "on\n@100ms" or --send "USB=on\n": its UTF-8 bytes, \r, \n, \t, \\ and \xHH standing for those bytes.
        --send-file sends the bytes of a file the same way, e.g. --send-file USB=upload.bin@100ms: binary, as the live
        loader's frames are (chipsharp run --live's upload). Sends to a port follow each other. A byte that arrives while a UART's receiver is off, or its FIFO full, is lost,
        as on the chip; the USB host holds its bytes until the chip has room.

        --i2c and --spi put the Pico and Uno simulators' devices (tools/rp2040-sim/devices, in C#) on the STM8S103's
        buses, I2C0 (PB5, PB4) and SPI0 (PC5, PC6, PC7): --i2c 0:0x27=lcd1602 a 16x2 LCD on a PCF8574 backpack at 0x27
        (lcd2004: 20x4), --i2c 0:0x68=ds1307 a DS1307 real-time clock from the PC's time (ds1307@2026-11-27T18:00:00
        from a date, ds1307@halted a new one), --i2c 0:0x68=mpu6050, 0:0x76=bmp280, 0:0x50=stuck (holds the clock low);
        --spi 0=74hc595@PC4 a 74HC595 shift register with its latch on PC4, --spi 0=loopback RX wired to TX (@<pin>: only
        while that pin is low). An I2C address without a device does not answer. The other devices of the Node.js
        simulators are there too, with the same options and lines (tools/rp2040-sim/devices/catalog.mjs lists them; their
        C# is in src/ChipSharp.Simulators/Devices): --i2c as5600[@<raw angle>|@none|@weak|@strong], mb85rc04 to mb85rc1m
        (I2C FRAMs), ads1115 (its inputs from --adc 0x48:A0=1.25V[@<ms>ms]), qmc5883l and hmc5883l[@overflow] (compasses),
        adxl345, ina226[@overflow], max17048, mcp9808, lm75[@half], sht4x, bmp180, tcs34725, apds9960[@up|@down|@left|@right],
        max30102[@<beats a minute>], vl53l0x[@<mm>|@none], pcf8563[@<date>|@halted], mcp4725, mpr121[@<touched
        electrodes>|@overcurrent], pcf8575[@<pins held low>], ht16k33[@<rows|matrix|digits>[-k<line>:<key>]] (an LED
        driver with key scan), ssd1309 and ssd1327[=<file.png>] (OLEDs, their rows of text, and their picture at the end),
        scd4x, sgp30, ens160, mlx90614, veml7700, ltr390, mpu9250, bno055 (air, light, heat and motion sensors) and pn532
        (an NFC reader);
        --spi w25q16 to w25q128@<chip select>[=<file>] (a NOR flash, its bytes from the file and back to it), ws2812,
        sk6812rgbw and apa102 (LEDs on TX), mcp4822@<chip select>,
        the memories 23k640 to 23lc1024, aps6404, fm25l04, mb85rs16 to mb85rs4m and 25lc010 to 25lc1024 @<chip
        select>[=<file>], sdcard@<chip select>=<disk image>, mcp2515@<chip select>=<8|16>,<bitrate>[,alone|,short],
        sx1276@<chip select>=<hertz>[,<spreading factor>,<kHz>], max6675 and max31855@<chip select>[=<celsius>[@<ms>ms],...],
        xpt2046@<chip select>[,<irq>][=<x>/<y>/<ohms>|up[@<ms>ms],...], pcd8544 and gc9a01@<cs>,<dc>[,<reset>][=<file.png>],
        ssd1680-213 and ssd1680-290@<cs>,<dc>,<reset>,<busy>[=<file.png>], the TFTs ili9488, ili9488-ips, st7796,
        st7796-ips, st7796-mirrored, ili9341, st7789 (-square, -small) and st7735 (-black, -green, -square, -mini,
        -mini-plugin)@<cs>,<dc>[,<reset>][=<file.png>], the last ten also by their 3-wire interface (9-bit frames, no D/C
        pin) as <name>-3wire@<cs>[,<reset>][=<file.png>], pn532@<ss>[=<card>], w5500@<cs>[,<reset>][=...] (Ethernet, its
        sockets the PC's) and sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<factor>,<kHz>] (a LoRa radio).

        --lcd puts a character LCD (an HD44780) on pins of its own, with no backpack: --lcd PD2,PD3,PC4,PC5,PC6,PC7=lcd1602
        has RS, E and D4 to D7 on those pins, RW on GND (a seventh pin lights the backlight; lcd2004: 20x4). It prints what
        it shows ("LCD pins: |...|"), and any pulse of E shorter than the datasheet's times; its pins' own changes are not
        printed.

        --tm1638 puts a TM1638 LED and key board (the LED&KEY board) on three pins, as tools/rp2040-sim's --tm1638 does:
        --tm1638 PD2,PD3,PD4 has STB on PD2, CLK on PD3 and DIO on PD4 (open drain: the program drives it low or lets it
        go, the board's pull-up holding it high), and =0,1@500ms,0@600ms presses S1 (bit 0; S8 is bit 7) from 500 ms to
        600 ms. It prints its digits, LEDs and brightness when they change, and each key read that finds a key
        ("TM1638 keys 01 00 00 00"); its pins' own changes are not printed.

        --profile writes where the CPU's cycles went to a file when the run stops, as tools/rp2040-sim/profile.mjs writes
        it: the cycles of each instruction address (in bytes) from the first time the program reaches --profile-from's
        address, those of the waits --profile-waits lists ([[start, end, kind], ...]) apart, for the tests' measurements.

        --adc sets the voltage on an analog input of the STM8S103 (AIN2-AIN6: PC4, PD2, PD3, PD5, PD6; 0 to 3.3 V against
        VDD, 1.65V reads 512 of 1023; or 512, a reading), from the start or from a time on, e.g. --adc PD3=1.65V@10ms.

        On the ESP32-C5 the same options reach I2C0 and SPI0 (GP-SPI2) on whatever pins the program gives them, a latch or
        chip select as GPIOn (--spi 0=74hc595@GPIO23), and the analog inputs GPIO1-GPIO6 (0 to 3.3 V, 12 bits: 1.65V reads
        2048); its PWM outputs (the LEDC) are measured on their pins like the STM8S103's and the PFS154's. On the CH32V003
        they reach I2C0 (I2C1: SDA PC1, SCL PC2), SPI0 (SPI1: SCK PC5, MOSI PC6, MISO PC7) and the analog inputs A0-A7
        (PA2, PA1, PC4, PD2, PD3, PD5, PD6, PD4: 0 to 3.3 V, 10 bits, 1.65V reads 512); TIM1's and TIM2's channels are
        measured as PWM on their pins.

        --wave drives a square wave on a pin, half high and half low, from the start or from a time on (a rising edge
        then), e.g. --wave GPIO18=286000 or --wave PA3=1000@10ms; 0 stops it, the pin low. --loop runs a part on two pins
        as a Padauk chip runs its calibration loop on a clock of that many hertz: each pass of 7 cycles drives the first
        pin high for 4 and low for 3, and reads the second 2 cycles after the rising edge, e.g. --loop GPIO18,GPIO21=2000000
        (a 285714 Hz signal); 0 stops it. Their edges are not printed; a loop prints each run of passes that saw its
        second pin high once it ends.

        --pin puts a device on a pin that watches its edges, as tools/rp2040-sim's --pin does: --pin GPIO48=ws2812 a
        chain of WS2812B LEDs on a bit stream (ws2812-classic: earlier WS2812Bs; sk6812rgbw: RGBW ones). It prints each
        frame's colours, the highs and lows of its bits, and any bit outside the datasheets' tables; the pin's own
        changes are not printed. Its times are chipsim's, ticks of 16 MHz (62.5 ns).

        --console reads the text a program sends bit by bit on a pin, 8N1, as a USB-UART adapter's RX or easypdkprog's
        run mode would: the Padauk chips' console, on PA7 (--console PA7), which has no UART. Its speed is the one
        given (--console PA7@115200), else its first character's, which must be a 'U' (0x55, its bits alternate), as
        the Padauk console's first is; that first 'U' is not text, as easypdkprog shows none of it. Each line is printed
        as "CONSOLE: ..."; the pin's own changes are not.

        --padauk puts a Padauk chip in a programmer's socket on the chip's pins, in programming mode, as
        tools/rp2040-sim's --padauk does (tools/rp2040-sim/devices/padauk-socket.mjs says what the chip does; the chips:
        pfs154, pfs173, pfs172, pfs122, pms150c, pms150g, pms154c, pms171b, pms152, pms133, or empty; the PMS150G keeps
        its words scrambled, which the socket undoes), for a programmer's firmware on the ESP32, e.g. --padauk
        pfs154,pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2,vpp=GPIO25x3.941,boost=GPIO27,
        vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142 (no spaces): its PA3, PA6 and PA4 on those pins, VDD the DAC
        on GPIO26 times a stage's gain of 2, VPP GPIO25's times 3.941, both on while GPIO27 is high (the +15 V switch),
        and a sixth of each on GPIO34 and GPIO35, less the 0.142 V the ESP32's ADC1 reads low (chipsim's reads exactly),
        over any --adc there. A supply can be <volts>V instead, or a PWM pin's level through two RC stages of rc=<ms>
        (0.47 unless given); file=<file> keeps the chip's program memory (2 bytes a word, or Intel HEX as .hex or .ihx).
        Its lines start with "socket <CHIP>".

        --stack prints, at the end of a run on a Padauk chip, how deep the program's stack went: from where the program
        set SP first (SDCC's start-up, the end of its variables) to its deepest, and at worst, the deepest the program
        went with interrupts on plus the deepest the interrupt went on top, against the chip's RAM.

        Output lines:

            [    0.123 ms] PA3 high                  a pin changed: low or high when driven, else input or input pull-up
            [    0.200 ms] UART1 baud 9600           the program set UART1's speed
            [    1.234 ms] UART1: Hello              a line written to UART1 (without its line ending); USB: the same
                                                     for the ESP32-C5's USB Serial/JTAG port, USART1 the CH32V003's
            [    0.050 ms] CPU clock 240 MHz         the program changed the CPU's clock (the ESP32-C5, the CH32V003)
            [  100.000 ms] input: PA3 low            an --input with a time changed the pin from outside
            [  100.000 ms] input: UART1 "on\n"       a --send starts sending
            [   10.000 ms] input: PD3 1.650 V (512)  an --adc with a time changed an analog input
            [    2.100 ms] I2C0 100000 Hz            the clock the program set, when a transfer first uses it
            [    2.500 ms] I2C0 0x68 write 75, read 68
                                                     a transfer, its bytes each way in hex (": no answer" when nothing
                                                     answered, "(refused)" when the device refused a byte)
            [    3.000 ms] SPI0 mode 0, 1000000 Hz   the SPI mode and clock, when a transfer first uses them
            [    3.100 ms] SPI0 74HC595 Q3 high      a shift register's output changed (its latch went high)
            [   60.000 ms] LCD 0x27: |Hello           |
                                                     a row of an LCD, once what it shows has changed and settled
            [   12.000 ms] PB4 PWM 1000.00 Hz, duty 25.00% (250.00 us high)
                                                     a pin a timer drives, measured from its edges: printed when a period
                                                     differs from the one before, instead of every edge
            [   15.000 ms] PB4 PWM steady low        a timer's pin with no edge for 2.5 periods
            [    0.420 ms] WS2812 GPIO48 ff0000 0000ff   the LEDs of a --pin chain after a frame, red, green, blue each
            [    0.420 ms] WS2812 GPIO48 bits: 0 is 312/938 ns, 1 is 625/625 ns   its bits' highs and lows, when new
            [   20.000 ms] loop: GPIO21 high in 16 passes
                                                     a --loop's passes that saw its second pin high, once they end
            [    0.531 ms] CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)
                                                     --console's first character's speed, as measured
            [    1.765 ms] CONSOLE: Hello World!     a line --console read (without its line ending); "CONSOLE error:
                                                     ..." a character off the speed or without its stop bit
            [ 1000.000 ms] stack: 28 bytes at its deepest (SP 0x0c to 0x28), 40 at worst (18 for the interrupt on 0x22,
                           the deepest with interrupts on), 12 of 64 bytes of RAM left at worst; 3 interrupts
                                                     --stack's line, before the last
            [  334.104 ms] socket PFS154 read command at VDD 2.00 V, VPP 4.50 V; answered 0x0aa1
                                                     --padauk's chip: a command, a read, a write, an erase
            [ 1000.000 ms] stopped: <why>            the last line

        The run stops after the simulated time, or earlier: when the program has finished (it sleeps with nothing left
        to wake it: stopsys or stopexe on the PFS154, halt or wfi on the STM8S103, wfi on the ESP32-C5 with no interrupt
        enabled above the threshold to come, wfi on the CH32V003 with interrupts off or none the PFIC would take to
        come, waiti on the ESP32 and ESP32-S3 with no interrupt enabled above its level to come), or went wrong (the
        ESP32's and ESP32-S3's break, an exception or interrupt whose vector is still the ROM's, a call of the ROM, a
        watchdog's reset (the ROM leaves MWDT0 and RWDT running, and the S3's super watchdog), the PFS154's reset
        instruction or its watchdog, the STM8S103's break or its IWDG, the
        ESP32-C5's ebreak, an exception without a trap handler, a ROM function the simulator does not have or a
        watchdog's reset (the ROM leaves MWDT0, RWDT and the super watchdog running), the CH32V003's ebreak, a trap with
        no handler, its IWDG or WWDG, a software reset, a peripheral used with its clock off or not simulated yet, 48 MHz
        without a flash wait state, an instruction or an address the chip does not have, memory the image does not
        fill, an interrupt with no handler, a pop past the top of the stack).

        Exit code: 0 when the program ran (to its end or for the whole time), 1 when the image is not valid, 2 for wrong
        arguments, 3 when the program went wrong.
        """;

    /// <summary>
    /// Runs <paramref name="options"/>; every line printed also goes to <paramref name="echo"/>. <paramref name="setUp"/>
    /// can set up the chip before it starts (e.g. its <see cref="SimulatedChip.Hooks"/>). Throws
    /// <see cref="ImageException"/> for an image that is not valid, <see cref="UsageException"/> for wrong options.
    /// </summary>
    public static SimulationResult Run(SimulationOptions options, Action<string>? echo = null, Action<SimulatedChip>? setUp = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Chips.TryGetValue(options.Chip, out var load))
        {
            throw new UsageException($"there is no chip '{options.Chip}': {string.Join(", ", Chips.Keys)}.");
        }

        if (options.IdfBootloader)
        {
            if (!options.Chip.Equals("esp32c5", StringComparison.OrdinalIgnoreCase))
            {
                throw new UsageException("--idf-bootloader is for the esp32c5.");
            }

            Esp32c5Image.CheckForIdfBootloader(options.Image);
        }

        var chip = load(options.Image);
        if (options.Stack && chip is not Pdk14Chip)
        {
            throw new UsageException($"--stack is for the Padauk chips, not the {chip.Name}.");
        }

        if (options.IdfBootloader && chip is Esp32c5Chip started)
        {
            started.StartLikeIdfBootloader();
        }

        var lines = new List<string>();
        void Log(string line)
        {
            lines.Add(line);
            echo?.Invoke(line);
        }

        var pins = options.Inputs.Select(input => (input, Pin(chip, input.Pin))).ToList();
        if ((options.Sends.Count > 0 || options.SerialFiles.Count > 0) && chip.SerialInputs.Count == 0)
        {
            throw new UsageException($"the {chip.Name} has no UART for --send or --uart1.");
        }

        var ports = chip.SerialInputs.ToDictionary(input => input.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var port in options.Sends.Select(send => send.Port).OfType<string>().Concat(options.SerialFiles.Keys))
        {
            if (!ports.ContainsKey(port))
            {
                throw new UsageException($"the {chip.Name} has no {port}; its serial ports: {string.Join(", ", ports.Keys)}.");
            }
        }

        if (options.FlashFile is { } kept && File.Exists(kept))
        {
            if (chip.KeptMemory is null)
            {
                throw new UsageException($"the {chip.Name} keeps nothing the simulator writes, for --flash-file.");
            }

            chip.RestoreKeptMemory(File.ReadAllBytes(kept));
        }

        chip.Log = Log;
        var profile = options.Profile is null ? null : new Profile(chip, options.ProfileFrom, options.ProfileWaits);
        chip.Profiler = profile ?? chip.Profiler;
        setUp?.Invoke(chip);
        Log(string.Create(CultureInfo.InvariantCulture,
            $"booting {options.Image} on the {chip.Name} ({chip.ImageBytes} bytes of program memory), running " +
            $"{options.Milliseconds} ms of simulated time"));

        foreach (var (input, (port, bit)) in pins)
        {
            if (input.AtMilliseconds is not { } at)
            {
                port.DriveFromOutside(bit, input.High);
                continue;
            }

            chip.At(Tick(at), () =>
            {
                chip.Print($"input: {port.PinName(bit)} {(input.High ? "high" : "low")}");
                port.DriveFromOutside(bit, input.High);
            }, external: true);
        }

        foreach (var group in options.Sends.GroupBy(send => send.Port ?? chip.SerialInputs[0].Name, StringComparer.OrdinalIgnoreCase))
        {
            ScheduleSends(chip, ports[group.Key], [.. group]);
        }

        DeviceCatalog.Attach(chip, options.Devices, options.Analog, options.DeviceAnalog, name => Pin(chip, name));
        PinWaves.Attach(chip, options.Waves, options.Loops, name => Pin(chip, name));
        var finishPins = Ws2812Pin.Attach(chip, options.PinDevices, name => Pin(chip, name));
        var finishLcd = LcdOnPins.Attach(chip, options.Lcd, name => Pin(chip, name));
        var finishTm1638 = Tm1638OnPins.Attach(chip, options.Tm1638, name => Pin(chip, name));
        var console = PinConsole.Attach(chip, options.Console, name => Pin(chip, name));
        var socket = PadaukSocket.Attach(chip, options.Padauk, name => Pin(chip, name));
        chip.Run(Tick(options.Milliseconds));
        finishPins();
        finishLcd();
        finishTm1638();
        console?.Finish();
        socket?.Finish();
        foreach (var bus in chip.I2cBuses)
        {
            bus.Finish();
        }

        foreach (var bus in chip.SpiBuses)
        {
            bus.Finish();
        }

        foreach (var output in chip.SerialOutputs)
        {
            output.Finish();
        }

        var sent = chip.SerialOutputs.ToDictionary(output => output.Name, output => output.Bytes.ToArray(),
            StringComparer.OrdinalIgnoreCase);
        if (console is not null)
        {
            sent[PinConsole.Name] = [.. console.Text.Bytes];
        }

        foreach (var (port, file) in options.SerialFiles)
        {
            File.WriteAllBytes(file, sent[port]);
        }

        if (options.FlashFile is { } keep && chip.KeptMemory is { } memory)
        {
            File.WriteAllBytes(keep, memory);
        }

        if (profile is not null)
        {
            profile.Write(options.Profile!, chip.Nanoseconds);
        }

        if (options.Stack && chip is Pdk14Chip padauk)
        {
            chip.Print(padauk.Stack.Describe(padauk.Model.RamBytes));
        }

        chip.Print($"stopped: {chip.StopReason ?? string.Create(CultureInfo.InvariantCulture, $"{options.Milliseconds} ms of simulated time have passed")}");
        return new SimulationResult(chip.Failed ? 3 : 0, lines, sent, chip);
    }

    /// <summary>The command line: the chip, then <see cref="SimulationOptions.Parse"/>'s options. Returns the exit code.</summary>
    public static int Command(string[] arguments, TextWriter output, TextWriter errors)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        try
        {
            if (arguments.Length == 0 || arguments[0] is "-h" or "--help")
            {
                output.WriteLine(Usage);
                return arguments.Length == 0 ? 2 : 0;
            }

            if (Avr.AtmegaRun.IsChip(arguments[0]))
            {
                // the AVR chips: tools/avr-sim/run.mjs's options and lines (Avr/AtmegaRun.cs)
                if (arguments.Length == 2 && arguments[1] is "-h" or "--help")
                {
                    output.WriteLine(Avr.AtmegaRun.Usage);
                    return 0;
                }

                // its standard output in UTF-8, as Node writes run.mjs's, line by line (a run on a TCP port is watched live)
                using var utf8 = ReferenceEquals(output, Console.Out)
                    ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true } : null;
                return Avr.AtmegaRun.Command(arguments, (TextWriter?)utf8 ?? output, errors);
            }

            if (arguments[0] == "rp2040")
            {
                // the RP2040: tools/rp2040-sim/run.mjs's options and lines (Rp2/Rp2040Run.cs), its standard output in UTF-8
                using var utf8 = ReferenceEquals(output, Console.Out)
                    ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) : null;
                return Rp2.Rp2040Run.Run(arguments[1..], (TextWriter?)utf8 ?? output, errors);
            }

            if (arguments[0] == "rp2350")
            {
                // the RP2350: tools/rp2350-sim/run.mjs's options and lines (Rp2/Rp2350Run.cs), its standard output in UTF-8
                using var utf8 = ReferenceEquals(output, Console.Out)
                    ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) : null;
                return Rp2.Rp2350Run.Run(arguments[1..], (TextWriter?)utf8 ?? output, errors);
            }

            if (arguments[0] == "two-chips")
            {
                // two chips wired together: tools/rp2040-sim/two-chips.mjs's options and lines (Rp2/TwoChips.cs), its standard
                // output in UTF-8; --help alone prints the usage (two-chips.mjs has none but the comment at its top)
                if (arguments.Length == 2 && arguments[1] is "-h" or "--help")
                {
                    output.WriteLine(Rp2.TwoChips.Usage);
                    return 0;
                }

                using var utf8 = ReferenceEquals(output, Console.Out)
                    ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) : null;
                return Rp2.TwoChips.Run(arguments[1..], (TextWriter?)utf8 ?? output, errors);
            }

            if (Stm32.Stm32Run.IsCommand(arguments[0]))
            {
                // the STM32 chips as ChipSharp's Renode machines run them (Stm32/Stm32Run.cs): the stop line on the
                // standard output, the events and the serial ports' bytes in files
                return Stm32.Stm32Run.Run(arguments, output, errors);
            }

            if (arguments[0] == "attiny85")
            {
                // the ATtiny85: tools/avr-sim/attiny85.mjs's options and lines (Avr/Attiny85Run.cs)
                if (arguments.Length == 2 && arguments[1] is "-h" or "--help")
                {
                    output.WriteLine(Avr.Attiny85Run.Usage);
                    return 0;
                }

                // its standard output in UTF-8, as Node writes attiny85.mjs's, line by line
                using var utf8 = ReferenceEquals(output, Console.Out)
                    ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true } : null;
                return Avr.Attiny85Run.Command(arguments, (TextWriter?)utf8 ?? output, errors);
            }

            var options = SimulationOptions.Parse(arguments[0], arguments[1..]);
            return Run(options, output.WriteLine).ExitCode;
        }
        catch (UsageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            errors.WriteLine(Usage.Split('\n')[0]);
            return 2;
        }
        catch (ImageException e)
        {
            errors.WriteLine($"chipsim: {e.Message}");
            return 1;
        }
    }

    /// <summary>The ticks of a time in simulated milliseconds.</summary>
    public static long Tick(double milliseconds) => (long)Math.Round(milliseconds * SimulatedChip.TicksPerSecond / 1000);

    private static (GpioPort Port, int Bit) Pin(SimulatedChip chip, string name)
    {
        if (chip.FindPin(name) is { } pin)
        {
            return pin;
        }

        var all = chip.Ports.SelectMany(p => Enumerable.Range(0, 8).Where(b => (p.Pins & (1 << b)) != 0).Select(p.PinName));
        throw new UsageException($"the {chip.Name} has no pin {name}; it has {string.Join(", ", all)}.");
    }

    /// <summary>One send after the other, in the order given, each from its time (or once the one before is done).</summary>
    private static void ScheduleSends(SimulatedChip chip, ISerialInput serial, IReadOnlyList<SerialSend> sends)
    {
        var queue = new Queue<SerialSend>(sends);
        SerialSend? send = null;
        var next = 0;
        void SendByte()
        {
            if (send is null)
            {
                send = queue.Dequeue();
                next = 0;
                chip.Print($"input: {serial.Name} \"{SimulationOptions.Escape(send.Bytes)}\"");
            }

            if (next < send.Bytes.Length)
            {
                serial.Receive(send.Bytes[next++]);
            }

            var byteTicks = 10L * SimulatedChip.TicksPerSecond / (serial.BaudRate > 0 ? serial.BaudRate : 9600);
            if (next < send.Bytes.Length)
            {
                chip.At(chip.Ticks + byteTicks, SendByte, external: true);
            }
            else if (queue.Count > 0)
            {
                send = null;
                chip.At(Math.Max(chip.Ticks + byteTicks, Tick(queue.Peek().AtMilliseconds ?? 0)), SendByte, external: true);
            }
        }

        chip.At(Tick(sends[0].AtMilliseconds ?? 0), SendByte, external: true);
    }
}
