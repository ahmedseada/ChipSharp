using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// A program the measurements build and run: a program of the backend conformance corpora (<see cref="ConformancePrograms"/>:
/// it prints and ends, on every chip that takes it; <paramref name="Chip"/> is null), or an example project (its C#
/// files, on its own chip only, with the devices its circuit has on the simulator's buses, for a fixed window of
/// simulated time: an example never ends).
/// </summary>
internal sealed record MeasureProgram(string Name, bool IsExample, IReadOnlyList<string> Sources, string? Chip,
    IReadOnlyList<string> SimulatorOptions, double Milliseconds)
{
    /// <summary>How long a corpus program may run, in simulated milliseconds: every one ends well before.</summary>
    public const double CorpusMilliseconds = 600_000;

    /// <summary>How long an example runs: the same window for every engine.</summary>
    public const double ExampleMilliseconds = 2_000;

    /// <summary>The file name the program is built under ("samples/Square": samples_Square).</summary>
    public string FileName => new([.. Name.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')]);

    /// <summary>Whether the program is built for <paramref name="chip"/>: a corpus program on every chip, an example on its own.</summary>
    public bool RunsOn(MeasureChip chip) => Chip is null || Chip == chip.Name;

    /// <summary>Every corpus program, then every example of the measured chips.</summary>
    public static IReadOnlyList<MeasureProgram> All { get; } = [.. Corpus(), .. Examples()];

    private static IEnumerable<MeasureProgram> Corpus() => ConformancePrograms.All.Select(program =>
        new MeasureProgram(program.Name, false, [program.Source], null, [], CorpusMilliseconds));

    private static IEnumerable<MeasureProgram> Examples()
    {
        foreach (var chip in MeasureChip.All.Where(chip => chip.ExamplePrefix is not null))
        {
            foreach (var folder in Directory.GetDirectories(Repository.Examples, chip.ExamplePrefix + "*").Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(folder);
                yield return new MeasureProgram("examples/" + name, true,
                    [.. Directory.GetFiles(folder, "*.cs").Order(StringComparer.Ordinal).Select(File.ReadAllText)], chip.Name,
                    DevicesOf(name), ExampleMilliseconds);
            }
        }
    }

    /// <summary>
    /// The devices an example's circuit has, as the simulator's options (the examples' own tests give the same): the LCDs,
    /// the DS1307s, the MPU-6050, the shift register, a knob half way, and the commands typed at a serial prompt. No
    /// button is pressed.
    /// </summary>
    private static string[] DevicesOf(string example) => example switch
    {
        "pico-uart-echo" => ["--send", @"0=led on\r@50ms", "--send", @"0=status\r\n@100ms", "--send", @"0=hello, Pico\n@150ms",
            "--send", @"0=led off\r@200ms", "--send", @"0=status\n@250ms"],
        "esp32c5-serial" => ["--send", @"USB=on\n@100ms", "--send", @"USB=blink 200\n@200ms", "--send", @"USB=status\n@500ms",
            "--send", @"USB=off\n@600ms", "--send", @"USB=hello world\n@800ms"],
        "stm8-serial" or "ch32v003-serial" => ["--send", @"on\r\n@20ms", "--send", @"status\r@60ms", "--send", @"off\n@100ms",
            "--send", @"hello\x08!\r\n@140ms", "--send", @"status\r\n@200ms"],
        "uno-serial" => ["--send", @"hi Uno\r\n@1300ms"],
        "pico-adc-pwm" => ["--adc", "26=1.65V"],
        "pico-clock" => ["--i2c", "1:0x27=lcd1602", "--i2c", "1:0x68=ds1307@2026-11-27T18:00:00"],
        "pico-i2c-lcd1602" => ["--i2c", "1:0x27=lcd1602"],
        "pico-i2c-mpu6050" => ["--i2c", "0:0x68=mpu6050"],
        "pico-spi-shift-register" => ["--spi", "0=74hc595@17"],
        "uno-lcd-clock" => ["--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00"],
        "uno-traffic-light" => ["--i2c", "0:0x27=lcd1602"],
        "uno-servo" => ["--adc", "A0=2.5V"],
        "stm8-lcd" => ["--i2c", "0:0x27=lcd1602", "--adc", "PD3=1.65V"],
        "esp32c5-lcd-clock" => ["--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00"],
        "esp32c5-lcd-traffic-light" => ["--i2c", "0:0x27=lcd1602"],
        "ch32v003-lcd" => ["--i2c", "0:0x27=lcd1602", "--adc", "PD4=1.65V"],
        "ch32v003-lcd-clock" => ["--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00"],
        _ => [],
    };

    public override string ToString() => Name;
}
