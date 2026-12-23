using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// chipsim's STM32 commands: <c>chipsim stm32f103</c> and <c>chipsim stm32f411</c> run a program on the chip of a board
/// as Renode 1.17.1 runs it on ChipSharp's machine for that board (tests/ChipSharp.Tests/Renode/RenodeRun.cs), and write
/// what Renode's run gives: where the core stopped (the standard output's one line), the watches' events file and each
/// serial port's bytes (<see cref="Usage"/>). A run of tests/scenarios/armv7m is its row's options: the program, the time,
/// the pins driven and the bytes sent with their times. The time runs in steps between the world's acts, as RenodeRun
/// gives Renode its <c>emulation RunFor</c> commands: each act's time, then the end, each step's length worked out and
/// read as RenodeRun and Renode work it out (a TimeSpan of 100 ns ticks printed to the microsecond, then read as Renode's
/// TimeInterval reads it). Exit code: 0 when the program ran (to its end or for the whole time), 1 when the program is
/// not a valid ELF file for the chip, 2 for wrong arguments, 3 when the program went wrong (it stopped in
/// chipsharp_unhandled_exception or chipsharp_halt_failure).
/// </summary>
public static partial class Stm32Run
{
    /// <summary>A command: the chip's name, its boards (the first the default) and how to make the chip for a board.</summary>
    public sealed record Command(string Chip, IReadOnlyList<string> Boards, Func<string, Stm32Chip> Make);

    /// <summary>The commands, by their name on the command line.</summary>
    public static IReadOnlyDictionary<string, Command> Commands { get; } = new Dictionary<string, Command>(StringComparer.Ordinal)
    {
        ["stm32f103"] = new("STM32F103", Stm32F103Chip.Boards, board => new Stm32F103Chip(board)),
        ["stm32f411"] = new("STM32F411", Stm32F411Chip.Boards, board => new Stm32F411Chip(board)),
    };

    /// <summary>Whether <paramref name="name"/> is one of the STM32 commands.</summary>
    public static bool IsCommand(string name) => Commands.ContainsKey(name);

    /// <summary>What the STM32 commands take, and what they write.</summary>
    public const string Usage = """
        Usage: chipsim stm32f103 <program.elf> [--board bluepill|bluepill-usb] [--ms <simulated milliseconds, default 1000>]
                                 [--input <pin>=<high|low>[@<simulated milliseconds>ms]]...
                                 [--send [<port>=]<text>[@<simulated milliseconds>ms]]...
                                 [--send-file [<port>=]<file>[@<simulated milliseconds>ms]]...
                                 [--reset <simulated milliseconds>]... [--events <file>] [--serial <port>=<file>]...
               chipsim stm32f411 <program.elf> [--board blackpill-f411|blackpill-f411-usb] and the same options

        Runs a program (the .elf file chipsharp build writes for the board) on the board's STM32 as Renode 1.17.1 runs it
        on ChipSharp's machine for that board (tests/ChipSharp.Tests/Renode; docs/contributing/chipsim-arm.md): the
        Cortex-M core at 100 million instructions a second, Renode's peripheral models, ported to C#, where Renode's
        platform puts them, and the watches ChipSharp's runs add. stm32f103 is the Blue Pill's STM32F103C8 (the boards
        bluepill and bluepill-usb, the same machine: Renode's STM32F103 has no USB device, so a program built for
        bluepill-usb waits for its port for ever); stm32f411 the Black Pill's STM32F411CE on Renode's STM32F412 (the
        board blackpill-f411-usb adds Renode's USB core and its USB host terminal, which is serial port 0 there).

        It prints one line, where the core was when the time ran out, as ChipSharp's Renode runs end:

            Finished in chipsharp_halt                      the program ended
            Failed in chipsharp_unhandled_exception         it went wrong (or in chipsharp_halt_failure)
            TimeUp in wait_until                            the time ran out with the core in that function

        the function as Renode's sysbus FindSymbolAt names it ("name (entry)" at its first instruction, nothing when no
        symbol has the address).

        --ms is the simulated time the run lasts. --input drives a pin from outside from a time on, e.g. --input PB12=low@20ms
        (a pin by its name, PA0 to PC15, or by ChipSharp's number, the port times 16 plus the bit: 28 is PB12; the pins of
        the ports the machine watches, A, B and C); a pin nothing drives reads the level of the pull the program turned on,
        else low. --send gives a serial port bytes to receive at a time, e.g. --send "0=on\n@100ms" (port 0, the console's:
        USART1, or the USB host terminal of blackpill-f411-usb; its UTF-8 bytes, \r, \n, \t, \\ and \xHH standing for those
        bytes), all at once as the port's model receives them; --send-file the bytes of a file. A time not given is 0,
        before the first instruction. --reset resets the core at a time, as the board's reset button: it starts again from
        the program's vector table, the memories keep what they hold (the flash's storage area too) and the peripherals
        are not reset, as in ChipSharp's Renode runs. The run stops for each act at its time and goes on after it, as
        ChipSharp's Renode runs do; acts at the same time come in the order given, the inputs, then the bytes, then the
        resets.

        --events writes the watches' events, a line a change, as ChipSharp's Renode runs write them (tests/scenarios/armv7m):
        the time in milliseconds with six decimals, then "pin <n> <state>" (a pin's state as the GPIO's registers make
        it: low, high, input, input pull-up, input pull-down, input analog, alternate), "edge <n> <0 or 1>" (a peripheral's
        level on a pin in alternate mode, as a timer's PWM), "baud <port> <speed>" (the console UART's speed register
        written), "spi <bus> <byte>" (a byte written to a watched SPI controller's data register, in two hexadecimal
        digits) or "reset 0 cpu" (a --reset). --serial writes the bytes a serial port sent to a file, e.g. --serial 0=console.bin.

        Exit code: 0 when the program ran (to its end or for the whole time), 1 when the program is not a valid ELF file
        for the chip, 2 for wrong arguments, 3 when the program went wrong.
        """;

    private sealed record Act(double AtMilliseconds, Action<Stm32Chip> Do);

    /// <summary>
    /// Runs the command line <paramref name="arguments"/> (the command's name first); the stop line goes to
    /// <paramref name="stdout"/>, messages to <paramref name="stderr"/>. Returns the exit code.
    /// </summary>
    public static int Run(IReadOnlyList<string> arguments, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (arguments.Count == 0 || !Commands.TryGetValue(arguments[0], out var command))
        {
            throw new ArgumentException("The first argument is the STM32 command's name.", nameof(arguments));
        }

        if (arguments.Count == 2 && arguments[1] is "-h" or "--help")
        {
            stdout.Write(Usage.ReplaceLineEndings("\n") + "\n");
            return 0;
        }

        Options options;
        Stm32Chip chip;
        byte[] program;
        try
        {
            options = Options.Parse(command, arguments);
            chip = command.Make(options.Board);
            try
            {
                program = File.ReadAllBytes(options.Program);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                stderr.Write($"chipsim: cannot read the program '{options.Program}': {e.Message}\n");
                return 1;
            }
        }
        catch (UsageException e)
        {
            stderr.Write($"chipsim: {e.Message}\n{Usage.ReplaceLineEndings("\n").Split('\n')[0]}\n");
            return 2;
        }

        var events = options.Events is null ? null : new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        try
        {
            chip.Load(program, options.Program, events);
        }
        catch (ImageException e)
        {
            stderr.Write($"chipsim: {e.Message}\n");
            return 1;
        }

        try
        {
            var acts = options.Acts(chip);
            Run(chip, acts, options.Milliseconds);
        }
        catch (UsageException e)
        {
            stderr.Write($"chipsim: {e.Message}\n{Usage.ReplaceLineEndings("\n").Split('\n')[0]}\n");
            return 2;
        }

        if (options.Events is { } eventsFile)
        {
            File.WriteAllText(eventsFile, events!.ToString(), new UTF8Encoding(false));
        }

        foreach (var (port, file) in options.Serial)
        {
            File.WriteAllBytes(file, chip.Sent(port));
        }

        var stoppedIn = chip.StoppedIn;
        var stop = StopOf(stoppedIn);
        stdout.Write($"{stop} in {stoppedIn}\n");
        return stop == "Failed" ? 3 : 0;
    }

    /// <summary>How RenodeRun names a run's end from the function the core is in: Finished, Failed or TimeUp.</summary>
    public static string StopOf(string stoppedIn) => stoppedIn switch
    {
        "chipsharp_halt" => "Finished",
        "chipsharp_unhandled_exception" or "chipsharp_halt_failure" or "fail" => "Failed",
        _ => "TimeUp",
    };

    /// <summary>
    /// The nanoseconds of an <c>emulation RunFor</c> of <paramref name="milliseconds"/> as RenodeRun gives it and Renode
    /// reads it: RenodeRun's TimeSpan of 100 ns ticks (rounded), printed as hh:mm:ss.ffffff (to the microsecond, the rest
    /// dropped); Renode's TimeInterval.TryParse, which reads the decimals as a double times 10^9, truncated.
    /// </summary>
    public static long RunForNanoseconds(double milliseconds)
    {
        var text = TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond))
            .ToString(@"hh\:mm\:ss\.ffffff", CultureInfo.InvariantCulture);
        var parts = text.Split(':', '.');
        var hours = ulong.Parse(parts[0], CultureInfo.InvariantCulture);
        var minutes = ulong.Parse(parts[1], CultureInfo.InvariantCulture);
        var seconds = ulong.Parse(parts[2], CultureInfo.InvariantCulture);
        var decimals = (ulong)(double.Parse("0." + parts[3], CultureInfo.InvariantCulture) * 1_000_000_000);
        return (long)(decimals + seconds * 1_000_000_000 + minutes * 60_000_000_000 + hours * 3_600_000_000_000);
    }

    // RenodeRun's loop: the acts in time order (stable: the order given), a RunFor to each act's time, then to the end
    private static void Run(Stm32Chip chip, IReadOnlyList<Act> acts, double milliseconds)
    {
        var now = 0.0;
        foreach (var act in acts.OrderBy(act => act.AtMilliseconds))
        {
            if (act.AtMilliseconds > now)
            {
                chip.RunFor(RunForNanoseconds(act.AtMilliseconds - now));
                now = act.AtMilliseconds;
            }

            act.Do(chip);
        }

        if (milliseconds > now)
        {
            chip.RunFor(RunForNanoseconds(milliseconds - now));
        }
    }

    private sealed partial class Options
    {
        private readonly List<(int Pin, string Name, bool High, double At)> _inputs = [];
        private readonly List<(int Port, byte[] Bytes, double At)> _sends = [];
        private readonly List<double> _resets = [];

        public required string Program { get; init; }

        public required string Board { get; init; }

        public double Milliseconds { get; private set; } = 1000;

        public string? Events { get; private set; }

        public List<(int Port, string File)> Serial { get; } = [];

        public static Options Parse(Command command, IReadOnlyList<string> arguments)
        {
            string? program = null;
            string? board = null;
            var rest = new List<(string Option, string Value)>();
            for (var i = 1; i < arguments.Count; i++)
            {
                var argument = arguments[i];
                if (!argument.StartsWith("--", StringComparison.Ordinal))
                {
                    if (program is not null)
                    {
                        throw new UsageException($"only one program, please ('{program}' and '{argument}').");
                    }

                    program = argument;
                    continue;
                }

                if (argument is not ("--board" or "--ms" or "--input" or "--send" or "--send-file" or "--reset" or "--events" or "--serial"))
                {
                    throw new UsageException($"unknown option '{argument}'.");
                }

                if (++i == arguments.Count)
                {
                    throw new UsageException($"{argument} needs a value.");
                }

                if (argument == "--board")
                {
                    board = arguments[i];
                    if (!command.Boards.Contains(board, StringComparer.Ordinal))
                    {
                        throw new UsageException($"the {command.Chip} runs the boards {string.Join(", ", command.Boards)}, not '{board}'.");
                    }

                    continue;
                }

                rest.Add((argument, arguments[i]));
            }

            var options = new Options
            {
                Program = program ?? throw new UsageException("which program (.elf)?"),
                Board = board ?? command.Boards[0],
            };
            foreach (var (option, value) in rest)
            {
                options.Add(option, value);
            }

            return options;
        }

        // the acts, now that the chip says which pins and ports it has
        public List<Act> Acts(Stm32Chip chip)
        {
            var acts = new List<Act>();
            foreach (var (pin, name, high, at) in _inputs)
            {
                if (!chip.Watches.HasPin(pin))
                {
                    throw new UsageException($"the {chip.Name}'s machine has no pin {name} it watches (PA0 to PC15, 0 to 47).");
                }

                acts.Add(new Act(at, c => c.Drive(pin, high)));
            }

            foreach (var (port, bytes, at) in _sends)
            {
                CheckPort(chip, port);
                acts.AddRange(bytes.Select(b => new Act(at, c => c.Send(port, b))));
            }

            acts.AddRange(_resets.Select(at => new Act(at, c => c.ResetCore())));
            foreach (var (port, _) in Serial)
            {
                CheckPort(chip, port);
            }

            return acts;
        }

        private static void CheckPort(Stm32Chip chip, int port)
        {
            if (!chip.SerialPortNumbers.Contains(port))
            {
                throw new UsageException($"the {chip.Name}'s machine has no serial port {port}; its ports: {string.Join(", ", chip.SerialPortNumbers)}.");
            }
        }

        private void Add(string option, string value)
        {
            switch (option)
            {
            case "--ms":
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || !(ms > 0) || double.IsInfinity(ms))
                {
                    throw new UsageException($"--ms must be a positive number of milliseconds, not '{value}'.");
                }

                Milliseconds = ms;
                break;
            case "--events":
                Events = value;
                break;
            case "--reset":
                if (!double.TryParse(value.EndsWith("ms", StringComparison.Ordinal) ? value[..^2] : value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var reset) || !(reset >= 0) || double.IsInfinity(reset))
                {
                    throw new UsageException($"--reset takes a time in milliseconds, e.g. 200 or 200ms, not '{value}'.");
                }

                _resets.Add(reset);
                break;
            case "--serial":
                var serial = SerialPattern().Match(value);
                if (!serial.Success)
                {
                    throw new UsageException($"--serial takes a port and a file, e.g. 0=console.bin, not '{value}'.");
                }

                Serial.Add((int.Parse(serial.Groups[1].Value, CultureInfo.InvariantCulture), serial.Groups[2].Value));
                break;
            case "--input":
                var input = InputPattern().Match(value);
                if (!input.Success || PinNumber(input.Groups[1].Value) is not { } pin)
                {
                    throw new UsageException($"--input takes a pin, a level and maybe a time, e.g. PB12=low@20ms or 28=high, not '{value}'.");
                }

                _inputs.Add((pin, input.Groups[1].Value, input.Groups[2].Value.Equals("high", StringComparison.OrdinalIgnoreCase),
                    Time(input.Groups[3])));
                break;
            case "--send":
                var send = SendPattern().Match(value);
                _sends.Add((Port(send.Groups[1]), SimulationOptions.Unescape(send.Groups[2].Value), Time(send.Groups[3])));
                break;
            default:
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

                _sends.Add((Port(file.Groups[1]), bytes, Time(file.Groups[3])));
                break;
            }
        }

        // PA0 to PK15 (the port times 16 plus the bit), or that number
        private static int? PinNumber(string name)
        {
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return number;
            }

            var letter = char.ToUpperInvariant(name[1]);
            return int.TryParse(name.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var bit) && bit < 16
                ? (letter - 'A') * 16 + bit
                : null;
        }

        private static int Port(Group group) =>
            group.Success ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 0;

        private static double Time(Group group) =>
            group.Success ? double.Parse(group.Value, CultureInfo.InvariantCulture) : 0;

        [GeneratedRegex(@"^(P[A-Ka-k]\d{1,2}|\d{1,3})=(high|low)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.IgnoreCase)]
        private static partial Regex InputPattern();

        [GeneratedRegex(@"^(?:(\d+)=)?(.*?)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.Singleline)]
        private static partial Regex SendPattern();

        [GeneratedRegex(@"^(\d+)=(.+)\z", RegexOptions.Singleline)]
        private static partial Regex SerialPattern();
    }
}
