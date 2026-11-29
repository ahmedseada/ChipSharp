using System.Globalization;
using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// chipsim runs a peripheral's event on time even when a register write queued it while the CPU runs on (found with the
/// ESP32's LEDC, whose period chain starts from a write): a step of many instructions stops at an event queued meanwhile
/// for an earlier tick (SimulatedChip.StepLimit), not only at the next event as it stood when the step began.
/// </summary>
public sealed class Esp32PwmWaitTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// A second Pwm.PulseMicroseconds right after the first waits until the first is taken: DUTY_START clears "a period or
    /// two later" (esp32_pwm.c), so at 50 Hz at most 40 ms, not the wait's 3-period time-out (61 ms).
    /// </summary>
    [XtensaFact]
    public void A_second_duty_at_once_waits_two_periods_at_most()
    {
        const string source = """
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Pwm.Output(18, 50);
            Pwm.PulseMicroseconds(18, 1000);
            var watch = Stopwatch.StartNew();
            Pwm.PulseMicroseconds(18, 1100);
            Console.WriteLine((int)watch.Elapsed.TotalMilliseconds);
            """;
        var program = XtensaBuild.Build(source, "PwmWait", _scratch, XtensaBuild.Board("esp32-devkitc"));

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = program.Elf, Milliseconds = 300 });

        var waited = int.Parse(Encoding.ASCII.GetString(run.SerialOf("UART0")).Trim(), CultureInfo.InvariantCulture);
        Assert.InRange(waited, 0, 41);
    }
}
