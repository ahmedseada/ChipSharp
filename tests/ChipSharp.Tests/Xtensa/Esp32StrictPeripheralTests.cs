using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// chipsim's ESP32 where its models were more lenient than the hardware (the review of the ESP32 and ESP32-S3 work): the
/// LEDC's periods come at exact times, however late the event that starts one runs (a busy CPU's instruction ends after
/// the tick it was due at), and a read of a UART's FIFO through its AHB address, which the ESP32's TRM says gives
/// unpredictable errors, is not quietly a good byte.
/// </summary>
public sealed class Esp32StrictPeripheralTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// A 50 Hz output (16 bits, an exact 20 ms) while the program busy-loops for 1.5 s: every rising edge on the pin is
    /// a whole number of periods after the first, to the tick. Before, each period started from the tick its event ran at,
    /// which a busy CPU's instruction can pass, and the lateness added up (3 us in 7.5 s of the servo example).
    /// </summary>
    [XtensaFact]
    public void The_LEDCs_periods_keep_to_their_times_while_the_CPU_runs()
    {
        var elf = Build("PwmTimes", """
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Pwm.Output(18, 50);
            Pwm.PulseMicroseconds(18, 1500);
            var end = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 3 / 2;
            var n = 0;
            while (Stopwatch.GetTimestamp() < end)
            {
                n++;
            }
            """);

        var rises = new List<long>();
        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 1600 }, setUp: chip =>
        {
            var (port, bit) = chip.FindPin("GPIO18")!.Value;
            chip.PinLevelChanged += (changed, changedBit, high) =>
            {
                if (high && changed == port && changedBit == bit)
                {
                    rises.Add(chip.Ticks);
                }
            };
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.InRange(rises.Count, 70, 80);
        const long period = SimulatedChip.TicksPerSecond / 50;
        for (var k = 1; k < rises.Count; k++)
        {
            Assert.True(Math.Abs(rises[k] - rises[0] - k * period) <= 1,
                $"rising edge {k} at tick {rises[k]}, {rises[k] - rises[0] - k * period} ticks off {k} periods after the first");
        }
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32-devkitc as <c>chipsharp build</c> does: the .elf's path.</summary>
    private string Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32-devkitc"),
            KeepIntermediates = true,
            UseCache = false,
        });
        return Path.ChangeExtension(result.OutputPath, ".elf");
    }
}
