using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Components;

/// <summary>A change of a pin in a simulator's pin log: when (simulated microseconds), the board's pin number, its state.</summary>
internal sealed record LoggedPin(double Microseconds, int Pin, string State);

/// <summary>
/// A pin driven from outside, as the simulators' --input does: the board's pin number, its level, and from when (simulated
/// microseconds; null: from the start).
/// </summary>
internal sealed record Drive(int Pin, bool High, double? Microseconds = null);

/// <summary>What a run printed on the board's console, its pin log (the board's pin numbers), and the simulator's whole output.</summary>
internal sealed record BoardRun(string Console, IReadOnlyList<LoggedPin> Pins, string Output)
{
    /// <summary>The console's lines, without their line endings.</summary>
    public IReadOnlyList<string> Lines => [.. Console.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    /// <summary>One pin's changes, in order.</summary>
    public IReadOnlyList<LoggedPin> Of(int pin) => [.. Pins.Where(p => p.Pin == pin)];

    /// <summary>One pin's changes of level (low and high, not its "input ..." states), in order.</summary>
    public IReadOnlyList<LoggedPin> Levels(int pin) => [.. Pins.Where(p => p.Pin == pin && p.State is "low" or "high")];

    public override string ToString() => $"console:\n{Console}\n{Output}";
}

/// <summary>
/// A board the timing tests run on, in its simulator, with nothing but the simulator's own facilities: the pins driven on a
/// schedule (--input), serial input (--send) and the pin log. The Pico in rp2040js and the Uno in avr8js print their pin
/// log to the microsecond (three decimals of milliseconds); chipsim's boards (the ESP32-C5, the CH32V003, the STM8S103, the
/// ESP32 and the ESP32-S3) are run in this process, and the time of each line of their pin log is taken from the chip's
/// clock as the line is printed, to its tick (62.5 ns).
/// </summary>
internal abstract partial class TimingBoard(string target, string name)
{
    /// <summary>The target chipsharp builds for (pico, uno, esp32c5-devkitc, ...).</summary>
    public string Target { get; } = target;

    /// <summary>A short name for the test output.</summary>
    public string Name { get; } = name;

    /// <summary>How finely the pin log gives times, in microseconds.</summary>
    public abstract double Resolution { get; }

    /// <summary>Builds C# with ChipSharp.Components for the board, as chipsharp build -t does: the image to run.</summary>
    public string Build(string scratch, string program, string source) =>
        SdCardPrograms.Build(scratch, program, source, Target).OutputPath;

    /// <summary>Runs <paramref name="image"/> for that much simulated time with the pins driven so, and more options of the simulator's.</summary>
    public abstract Task<BoardRun> RunAsync(string image, double milliseconds, IEnumerable<Drive> drives, params string[] options);

    /// <summary>A time in milliseconds as --input and --send take it: up to 6 decimals, no exponent.</summary>
    public static string Milliseconds(double microseconds) =>
        (microseconds / 1000).ToString("0.######", CultureInfo.InvariantCulture);

    public static readonly TimingBoard Pico = new PicoBoard();
    public static readonly TimingBoard Uno = new UnoBoard();
    public static readonly TimingBoard Esp32c5 = new ChipsimBoard("esp32c5-devkitc", "esp32c5", "USB", gpio: true);
    public static readonly TimingBoard Ch32v003 = new ChipsimBoard("ch32v003-evt", "ch32v003", "USART1", gpio: false);
    public static readonly TimingBoard Stm8 = new ChipsimBoard("stm8s103-board", "stm8s103", null, gpio: false);
    public static readonly TimingBoard Esp32 = new ChipsimBoard("esp32-devkitc", "esp32", "UART0", gpio: true);
    public static readonly TimingBoard Esp32s3 = new ChipsimBoard("esp32s3-devkitc", "esp32s3", "UART0", gpio: true);

    public override string ToString() => Name;

    /// <summary>The Pico in rp2040js (tools/rp2040-sim): pins by their GPIO number, the console on UART0.</summary>
    private sealed class PicoBoard() : TimingBoard("pico", "Pico")
    {
        public override double Resolution => 1;

        public override async Task<BoardRun> RunAsync(string image, double milliseconds, IEnumerable<Drive> drives, params string[] options)
        {
            var run = await Rp2040Simulator.RunAsync(image, (int)Math.Ceiling(milliseconds),
                [.. Inputs(drives, pin => pin.ToString(CultureInfo.InvariantCulture)), .. options]);
            Assert.True(run.ExitCode == 0, run.ToString());
            return new BoardRun(Encoding.ASCII.GetString(run.Uart0),
                [.. run.Pins.Select(p => new LoggedPin(Math.Round(p.Milliseconds * 1000, 3), p.Pin, p.State))], run.Output);
        }
    }

    /// <summary>The Uno in avr8js (tools/avr-sim): pins 0 to 13 as D0 to D13, 14 to 19 as A0 to A5, the console on USART0.</summary>
    private sealed class UnoBoard() : TimingBoard("uno", "Uno")
    {
        public override double Resolution => 1;

        public override async Task<BoardRun> RunAsync(string image, double milliseconds, IEnumerable<Drive> drives, params string[] options)
        {
            var run = await AvrSimulator.RunAsync(image, (int)Math.Ceiling(milliseconds), [.. Inputs(drives, UnoPin), .. options]);
            Assert.True(run.ExitCode == 0, run.ToString());
            return new BoardRun(Encoding.ASCII.GetString(run.Usart0),
                [.. run.Pins.Select(p => new LoggedPin(Math.Round(p.Milliseconds * 1000, 3), UnoNumber(p.Pin), p.State))], run.Output);
        }

        private static string UnoPin(int pin) => pin < 14
            ? "D" + pin.ToString(CultureInfo.InvariantCulture)
            : "A" + (pin - 14).ToString(CultureInfo.InvariantCulture);

        private static int UnoNumber(string pin) => int.Parse(pin[1..], CultureInfo.InvariantCulture) + (pin[0] == 'A' ? 14 : 0);
    }

    /// <summary>
    /// A board of chipsim's, run in this process: pins by their GPIO number (the ESP32s) or as PA3, PC0 (port letter,
    /// bit: the CH32V003's and the STM8S103's numbers are the port's index times 8 plus the bit), the console on the port
    /// named (null: the chip's first).
    /// </summary>
    private sealed partial class ChipsimBoard(string target, string simulated, string? console, bool gpio) : TimingBoard(target, simulated)
    {
        public override double Resolution => 1e6 / SimulatedChip.TicksPerSecond;

        public override Task<BoardRun> RunAsync(string image, double milliseconds, IEnumerable<Drive> drives, params string[] options)
        {
            var precise = new List<LoggedPin>();
            var run = Simulation.Run(SimulationOptions.Parse(Name,
                [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. Inputs(drives, PinName), .. options]),
                setUp: simulated =>
                {
                    // the pin log's lines, each at the chip's time as it is printed
                    var log = simulated.Log;
                    simulated.Log = line =>
                    {
                        var match = PinLine().Match(line);
                        if (match.Success)
                        {
                            precise.Add(new LoggedPin(simulated.Ticks * 1e6 / SimulatedChip.TicksPerSecond,
                                Number(match.Groups[1].Value), match.Groups[2].Value));
                        }

                        log?.Invoke(line);
                    };
                });
            Assert.True(run.ExitCode == 0, run.ToString());
            var text = Encoding.UTF8.GetString(console is null ? run.Serial : run.SerialOf(console));
            return Task.FromResult(new BoardRun(text, precise, run.Output));
        }

        private string PinName(int pin) => gpio
            ? "GPIO" + pin.ToString(CultureInfo.InvariantCulture)
            : $"P{(char)('A' + pin / 8)}{pin % 8}";

        private int Number(string pin) => pin.StartsWith("GPIO", StringComparison.Ordinal)
            ? int.Parse(pin[4..], CultureInfo.InvariantCulture)
            : (pin[1] - 'A') * 8 + (pin[2] - '0');

        [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (P[A-F][0-7]|GPIO\d+) (?!PWM )(.+)$")]
        private static partial Regex PinLine();
    }

    /// <summary>The --input options for the drives, the pins named as the simulator names them.</summary>
    private static IEnumerable<string> Inputs(IEnumerable<Drive> drives, Func<int, string> name) => drives.SelectMany(drive =>
        new[]
        {
            "--input",
            $"{name(drive.Pin)}={(drive.High ? "high" : "low")}" +
                (drive.Microseconds is { } at ? $"@{Milliseconds(at)}ms" : ""),
        });
}

/// <summary>
/// Pins driven on a schedule, the way a part answers: phases of a level for some microseconds, one after another, as
/// <see cref="Drive"/>s from a time on. The level of the last phase holds.
/// </summary>
internal static class PinTimeline
{
    /// <summary>The drives of <paramref name="pin"/> for the phases, from <paramref name="microseconds"/> on.</summary>
    public static List<Drive> From(int pin, double microseconds, IEnumerable<(bool High, double Microseconds)> phases)
    {
        var drives = new List<Drive>();
        var at = microseconds;
        foreach (var (high, length) in phases)
        {
            drives.Add(new Drive(pin, high, at));
            at += length;
        }

        return drives;
    }

    /// <summary>
    /// A DHT22's answer to a start (the AM2302 datasheet's 7.3): low 80 us, high 80 us, then 40 bits, most significant
    /// first, each low 50 us and high 27 us (0) or 70 us (1), then low 50 us and let go (high).
    /// </summary>
    public static List<(bool High, double Microseconds)> Dht(ReadOnlySpan<byte> five)
    {
        var phases = new List<(bool, double)> { (false, 80), (true, 80) };
        foreach (var value in five)
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                phases.Add((false, 50));
                phases.Add((true, (value >> bit & 1) != 0 ? 70 : 27));
            }
        }

        phases.Add((false, 50));
        phases.Add((true, 0));
        return phases;
    }

    /// <summary>
    /// An NEC frame on a receiver module's output (low during a 38 kHz burst): a 9 ms burst, a 4.5 ms space, the address,
    /// its inverse (or the extended address's high byte), the command and its inverse, least significant bit first, each
    /// bit a 562.5 us burst and a space of 562.5 us (0) or 1687.5 us (1), and a last burst; then idle (high).
    /// </summary>
    public static List<(bool High, double Microseconds)> Nec(int address, int command)
    {
        var phases = new List<(bool, double)> { (false, 9000), (true, 4500) };
        var bytes = address > 0xFF
            ? new[] { address & 0xFF, address >> 8, command, ~command & 0xFF }
            : new[] { address, ~address & 0xFF, command, ~command & 0xFF };
        foreach (var value in bytes)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                phases.Add((false, 562.5));
                phases.Add((true, (value >> bit & 1) != 0 ? 1687.5 : 562.5));
            }
        }

        phases.Add((false, 562.5));
        phases.Add((true, 0));
        return phases;
    }

    /// <summary>An NEC repeat code: a 9 ms burst, a 2.25 ms space, a last burst; then idle.</summary>
    public static List<(bool High, double Microseconds)> NecRepeat() => [(false, 9000), (true, 2250), (false, 562.5), (true, 0)];
}
