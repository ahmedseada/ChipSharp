namespace ChipSharp.Tests.Avr;

/// <summary>
/// What the AVR boards' example tests share: the storage line chipsharp build prints for a program that keeps values
/// (Storage, Settings), the README's simulator options with the EEPROM's file in the test's own folder, and the
/// 74HC595's outputs at each latch, as the simulator's shift register prints them.
/// </summary>
internal static class AvrExampleRuns
{
    /// <summary>The third line chipsharp build prints for a program that keeps values, on the ATmega328P and the ATmega32U4: their 1 KB EEPROM.</summary>
    public const string Eeprom1Kb = "storage 1 KB: eeprom 0x0-0x3ff, erased 1 byte at a time";

    /// <summary>The same on the ATtiny85 (and the Digispark): its 512-byte EEPROM.</summary>
    public const string Eeprom512 = "storage 512 bytes: eeprom 0x0-0x1ff, erased 1 byte at a time";

    /// <summary>The segments each digit lights on a 7-segment display, bit 0 = A (SevenSegment's shapes, the examples' Digits).</summary>
    public static readonly byte[] Digits = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    /// <summary>
    /// The README's simulator options with its --eeprom-file (a path in the example's chipsharp-output) replaced by
    /// <paramref name="file"/>: two runs on one file are two start-ups of one chip.
    /// </summary>
    public static string[] WithEepromFile(string[] options, string file)
    {
        var at = Array.IndexOf(options, "--eeprom-file");
        Assert.True(at >= 0 && at + 1 < options.Length, $"the simulator's command has no --eeprom-file: {string.Join(' ', options)}");
        return [.. options[..(at + 1)], file, .. options[(at + 2)..]];
    }

    /// <summary>
    /// The 74HC595's outputs on <paramref name="bus"/> (its lines "SPI0 74HC595 Q3 low"), Q0 as bit 0, after each latch
    /// that changed them: when, and the eight outputs.
    /// </summary>
    public static List<(double Milliseconds, int Outputs)> Latched(AvrSimulatorRun run, string bus = "SPI0")
    {
        var prefix = bus + " 74HC595 Q";
        var (lines, times) = (run.After(prefix), run.Times(prefix));
        var latched = new List<(double Milliseconds, int Outputs)>();
        var outputs = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var bit = 1 << (lines[i][prefix.Length] - '0');
            outputs = lines[i].EndsWith(" high", StringComparison.Ordinal) ? outputs | bit : outputs & ~bit;
            if (latched.Count > 0 && latched[^1].Milliseconds == times[i])
            {
                latched[^1] = (times[i], outputs);
            }
            else
            {
                latched.Add((times[i], outputs));
            }
        }

        return latched;
    }
}

/// <summary>
/// examples/uno-pwm-fade and nano-pwm-fade (the same C#) as the simulator prints them today, run for 2.1 s: D9's PWM at
/// 1 kHz (Timer1), its pulse 20 us longer every 20 ms up to the whole period, then shorter down to none. These values are
/// kept in this one place on purpose: a change to how the ATmega328P's runtime makes D9's edges changes the first period
/// and the times below, and only here. The shortest pulse asked for, 20 us, comes out at its counts since compare A is
/// set to each next edge from the edge's own count (it came out 49.63 us before).
/// </summary>
internal static class AtmegaPwmFade
{
    /// <summary>The run's length, the README's --ms.</summary>
    public const int Milliseconds = 2100;

    /// <summary>The first period the simulator measures: when it starts, and how long D9 is high (the pulse of 20 us asked for).</summary>
    public const double FirstPeriodAt = 21.165, FirstHighMicroseconds = 20.00;

    /// <summary>When the pulse becomes the whole period (D9 held high), and when it becomes none (held low).</summary>
    public const double SteadyHighAt = 1006.665, SteadyLowAt = 2009.517;

    /// <summary>D9's periods and its steady levels in a run of the fade.</summary>
    public static void Check(AvrSimulatorRun run)
    {
        var d9 = run.Pwm.Where(period => period.Pin == "D9").ToList();
        Assert.True(d9.Count > 0, run.ToString());
        Assert.Equal((FirstPeriodAt, 1000.0, FirstHighMicroseconds), (d9[0].Milliseconds, d9[0].Hertz, d9[0].HighMicroseconds));
        // half the period at about half a second, on the way up and on the way down
        Assert.Contains(d9, period => period.Milliseconds is > 450 and < 550 && Math.Abs(period.HighMicroseconds - 500) <= 0.1);
        Assert.Contains(d9, period => period.Milliseconds is > 1450 and < 1550 && Math.Abs(period.HighMicroseconds - 500) <= 0.1);
        Assert.Equal([SteadyHighAt], run.Times("D9 PWM steady high"));
        Assert.Equal([SteadyLowAt], run.Times("D9 PWM steady low"));
        // 1 kHz while the pulse is well inside the period (near the top, a period whose compare is moved while it runs
        // measures longer or shorter)
        Assert.All(d9.Where(period => period.HighMicroseconds is > 60 and < 900), period => Assert.InRange(period.Hertz, 999.9, 1000.1));
        // nothing but D9
        Assert.Empty(run.Pins);
    }
}
