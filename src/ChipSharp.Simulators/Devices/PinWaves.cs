using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>A --wave: a square wave driven on a pin from outside, half high and half low, from the start or from a time on; 0 Hz stops it, the pin low.</summary>
public sealed record PinWave(string Pin, double Hertz, double? AtMilliseconds);

/// <summary>
/// A --loop: a part that runs a loop as a Padauk chip's calibration loop does (docs/hardware/pulse-counter.md, "Why
/// Gate"), on a clock of <see cref="Hertz"/>: each pass is 7 of its cycles, <see cref="Clock"/> high
/// from the pass's start for 4 and low for 3, and <see cref="Sample"/> read 2 cycles after the rising edge; a pass that
/// sees it high is a step. From the start or from a time on; 0 Hz stops it, the pin low.
/// </summary>
public sealed record PinLoop(string Clock, string Sample, double Hertz, double? AtMilliseconds);

/// <summary>
/// Signals chipsim drives on a chip's pins from outside, for its counters (ChipSharp.Hardware.PulseCounter), with the
/// options tools/rp2040-sim and tools/rp2350-sim take too:
/// <code>
/// --wave &lt;pin&gt;=&lt;hertz&gt;[@&lt;ms&gt;ms]              a square wave on the pin, from the start or from a time on (a
///                                         rising edge then); 0 stops it, the pin low. Its edges are not printed
/// --loop &lt;clock pin&gt;,&lt;sample pin&gt;=&lt;hertz&gt;[@&lt;ms&gt;ms]   a part in a Padauk chip's calibration loop on a clock of
///                                         that many hertz: the clock pin high 4 cycles and low 3 of each 7-cycle pass
///                                         (a signal of hertz / 7), the sample pin read 2 cycles after each rising edge;
///                                         each run of passes that saw it high is printed once it ends:
///                                         "loop: GPIO21 high in 16 passes"
/// </code>
/// Each change of a pin's level is the chip's input at once, as an --input's (GpioPort.DriveFromOutside), timed as
/// tools/rp2040-sim/devices/pin-waves.mjs times it: each edge at its whole nanosecond from the start, never drifting, and
/// the chip's time steps round that (on a chip that counts ticks of 16 MHz, the nearest tick). Their alarms are a
/// signal's (<see cref="SimulatedChip.Schedule"/>'s signal), not the inputs that keep a sleeping chip's run going: a
/// program that has finished stops the run while a wave goes on.
/// </summary>
public static partial class PinWaves
{
    /// <summary>The wave a --wave value names, e.g. "GPIO18=286000@10ms"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static PinWave ParseWave(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = WavePattern().Match(value);
        if (!match.Success || !TryHertz(match.Groups[2].Value, out var hertz))
        {
            throw new UsageException($"--wave takes a pin, a frequency in hertz up to 8000000 and maybe a time, e.g. " +
                $"GPIO18=286000 or PA3=1000@10ms (0 stops it), not '{value}'.");
        }

        return new PinWave(match.Groups[1].Value.ToUpperInvariant(), hertz, Time(match.Groups[3]));
    }

    /// <summary>The loop a --loop value names, e.g. "GPIO18,GPIO21=2000000"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static PinLoop ParseLoop(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = LoopPattern().Match(value);
        if (!match.Success || !TryHertz(match.Groups[3].Value, out var hertz))
        {
            throw new UsageException($"--loop takes the clock pin, the sample pin, the part's clock in hertz up to 8000000 " +
                $"and maybe a time, e.g. GPIO18,GPIO21=2000000 (0 stops it), not '{value}'.");
        }

        return new PinLoop(match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value.ToUpperInvariant(), hertz,
            Time(match.Groups[4]));
    }

    /// <summary>Starts <paramref name="waves"/> and <paramref name="loops"/> on <paramref name="chip"/>'s pins.</summary>
    public static void Attach(SimulatedChip chip, IReadOnlyList<PinWave> waves, IReadOnlyList<PinLoop> loops,
        Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(waves);
        ArgumentNullException.ThrowIfNull(loops);
        ArgumentNullException.ThrowIfNull(pin);
        foreach (var group in waves.GroupBy(wave => wave.Pin))
        {
            var wave = new Wave(chip, pin(group.Key));
            foreach (var part in group)
            {
                OptionTime.At(chip, part.AtMilliseconds ?? 0, () => wave.Start(part.Hertz), signal: true);
            }
        }

        foreach (var group in loops.GroupBy(loop => (loop.Clock, loop.Sample)))
        {
            var loop = new Loop(chip, pin(group.Key.Clock), pin(group.Key.Sample));
            foreach (var part in group)
            {
                OptionTime.At(chip, part.AtMilliseconds ?? 0, () => loop.Start(part.Hertz), signal: true);
            }
        }
    }

    private static bool TryHertz(string text, out double hertz) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out hertz) && hertz is >= 0 and <= 8_000_000;

    private static double? Time(Group group) =>
        group.Success ? double.Parse(group.Value, CultureInfo.InvariantCulture) : null;

    // Runs the next step of a wave or loop at that many nanoseconds from the chip's time (pin-waves.mjs:
    // alarm.schedule(Math.max(0, ...))): one already due runs as soon as the chip's time allows.
    private static void After(SimulatedChip chip, double nanoseconds, Action step)
    {
        if (nanoseconds > 0)
        {
            chip.Schedule(nanoseconds, step, signal: true);
        }
        else
        {
            chip.RunSoon(step);
        }
    }

    /// <summary>A square wave on a pin: each part of it from its start (a rising edge) at its frequency, until the next.</summary>
    private sealed class Wave(SimulatedChip chip, (GpioPort Port, int Bit) pin)
    {
        private int _version;

        public void Start(double hertz)
        {
            var version = ++_version;
            if (hertz <= 0)
            {
                pin.Port.DriveFromOutside(pin.Bit, false);
                return;
            }

            var start = chip.Nanoseconds;
            var half = 1e9 / (2 * hertz);
            long edge = 0;
            void Next()
            {
                if (version != _version)
                {
                    return;
                }

                pin.Port.DriveFromOutside(pin.Bit, edge % 2 == 0);
                edge++;
                After(chip, start + JsText.Round(edge * half) - chip.Nanoseconds, Next);
            }

            Next();
        }
    }

    /// <summary>The calibration loop's part: its passes, each a rising edge, a sample and a falling edge.</summary>
    private sealed class Loop(SimulatedChip chip, (GpioPort Port, int Bit) clock, (GpioPort Port, int Bit) sample)
    {
        private const int PassCycles = 7, HighCycles = 4, SampleCycle = 2;

        private int _version;
        private int _seen;

        public void Start(double hertz)
        {
            var version = ++_version;
            if (hertz <= 0)
            {
                clock.Port.DriveFromOutside(clock.Bit, false);
                return;
            }

            var start = chip.Nanoseconds;
            var cycle = 1e9 / hertz;
            long pass = 0;
            double At(int at) => start + JsText.Round((pass * PassCycles + at) * cycle) - chip.Nanoseconds;
            void Rise()
            {
                if (version == _version)
                {
                    clock.Port.DriveFromOutside(clock.Bit, true);
                    After(chip, At(SampleCycle), Sample);
                }
            }

            void Sample()
            {
                if (version != _version)
                {
                    return;
                }

                if (chip.DrivenHigh(sample.Port, sample.Bit))
                {
                    _seen++;
                }
                else if (_seen > 0)
                {
                    chip.Print(string.Create(CultureInfo.InvariantCulture,
                        $"loop: {sample.Port.PinName(sample.Bit)} high in {_seen} pass{(_seen == 1 ? "" : "es")}"));
                    _seen = 0;
                }

                After(chip, At(HighCycles), Fall);
            }

            void Fall()
            {
                if (version == _version)
                {
                    clock.Port.DriveFromOutside(clock.Bit, false);
                    pass++;
                    After(chip, At(0), Rise);
                }
            }

            Rise();
        }
    }

    [GeneratedRegex(@"^(P[A-Fa-f][0-7]|GPIO\d{1,2})=(\d+(?:\.\d+)?)(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex WavePattern();

    [GeneratedRegex(@"^(P[A-Fa-f][0-7]|GPIO\d{1,2}),(P[A-Fa-f][0-7]|GPIO\d{1,2})=(\d+(?:\.\d+)?)(?:@(\d+(?:\.\d+)?)ms)?\z",
        RegexOptions.IgnoreCase)]
    private static partial Regex LoopPattern();
}
