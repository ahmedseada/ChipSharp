using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32's two DACs (esp32_adc.c's second part) in chipsim's esp32, whose model (EspDac) prints each change of
/// GPIO25's and GPIO26's voltage: both channels at once, each on its own; <c>Volts</c>'s nearest step, a half step up,
/// 0 below 0 V and 255 above the top; <c>Output</c> at 0 V even over a step a program before left in the register, and
/// back to 0 V on an output; <c>Stop</c>'s 0 V before the DAC goes off; and the messages of a program's mistakes.
/// </summary>
public sealed partial class Esp32DacTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The step Dac.Volts gives on the ESP32: volts * 255 / 3.3 + 0.5, its whole part, 0 to 255.</summary>
    private static int Step(double volts)
    {
        var step = volts * 255 / 3.3 + 0.5;
        return step <= 0 ? 0 : step >= 255 ? 255 : (int)step;
    }

    [XtensaFact]
    public void Both_DACs_hold_their_steps_each_on_its_own_from_0_V_and_go_to_0_V_before_off()
    {
        double[] volts = [0.0, 0.5, 1.6, 3.0, 3.29, 3.3, 10.0, -0.1, double.PositiveInfinity, 1.0];
        var elf = Build("DacLevels", $$"""
            using ChipSharp.Hardware;

            // a step a program before left in DAC1's register, its channel off: Output must not show it
            Registers.Write(0x3FF48484, 200u << 19);
            Dac.Output(25);
            Dac.Output(26);
            for (var i = 0; i < Levels.Volts.Length; i++)
            {
                Dac.Volts(25, Levels.Volts[i]);
                Dac.Write(26, i * 25);
                Timing.DelayMilliseconds(1);
            }

            Dac.Output(25);
            Timing.DelayMilliseconds(1);
            Dac.Stop(25);
            Dac.Stop(26);

            static class Levels
            {
                public static readonly double[] Volts = { {{string.Join(", ", volts.Select(v => double.IsPositiveInfinity(v)
                    ? "double.PositiveInfinity" : v.ToString("R", CultureInfo.InvariantCulture)))}} };
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 100 });

        Assert.True(run.ExitCode == 0, run.ToString());
        // each pin's changes: the steps (null once off), as the model prints them
        List<int?> Changes(string pin) => [.. run.After(pin + " DAC ").Select(line => DacLine().Match(line))
            .Select(m => m.Success ? int.Parse(m.Groups["step"].Value, CultureInfo.InvariantCulture) : (int?)null)];
        List<int?> expected1 = [0];
        foreach (var step in volts.Select(Step).Append(0))
        {
            if (expected1[^1] != step)
            {
                expected1.Add(step);
            }
        }

        expected1.Add(null);
        Assert.Equal(expected1, Changes("GPIO25"));
        Assert.Equal([0, .. Enumerable.Range(1, volts.Length - 1).Select(i => (int?)(i * 25)), 0, null], Changes("GPIO26"));
        Assert.Equal([0, 39, 124, 232, 254, 255, 0, 255, 77, 0, null], expected1);

        // the voltage printed is 3.3 V * step / 255
        Assert.Contains(run.After("GPIO26 DAC "), line => line.EndsWith("GPIO26 DAC 2.588 V (step 200)", StringComparison.Ordinal));
        // nothing on GPIO25 before Output's 0 V, and Stop's 0 V held 10 us before off
        var times = run.Times("GPIO25 DAC ");
        Assert.True(times[^1] - times[^2] >= 0.010 - 0.002, run.ToString());
    }

    [XtensaFact]
    public void A_DAC_with_the_cosine_generator_as_its_source_says_so_and_Output_takes_the_register_instead()
    {
        // the reset's source (SENS_SAR_DAC_CTRL2's CW_EN1 set), powered by hand: the model says it is not modelled
        var elf = Build("DacCosine", """
            using ChipSharp.Hardware;

            Registers.Write(0x3FF48484, (1u << 18) | (1u << 10));
            Timing.DelayMilliseconds(1);
            Dac.Output(25);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 50 });

        Assert.True(run.ExitCode == 0, run.ToString());
        // Output turns a channel it did not start off first, with step 0, then on
        Assert.Equal(["on, the cosine generator's wave (not modelled)", "off", "0.000 V (step 0)"],
            run.After("GPIO25 DAC ").Select(line => line[(line.IndexOf(" DAC ", StringComparison.Ordinal) + 5)..]));
    }

    [XtensaTheory]
    [InlineData("Dac.Write(25, 100);",
        "System.InvalidOperationException: GPIO 25 is not a DAC output yet: call Dac.Output(25) first.")]
    [InlineData("Dac.Output(Pins.Wrong);",
        "System.ArgumentException: GPIO 27 is not a DAC output: on the ESP32 they are GPIO 25 (DAC1) and GPIO 26 (DAC2). " +
        "(Parameter 'pin')")]
    [InlineData("Dac.Output(25); Dac.Write(25, Pins.Step);", "System.ArgumentOutOfRangeException: The ESP32's DAC has no step " +
        "256: its steps are 0 (0 V) to 255 (3.3 V). (Parameter 'value')")]
    [InlineData("Dac.Output(26); Dac.Volts(26, double.NaN);", "System.ArgumentOutOfRangeException: A voltage is a number of " +
        "volts, not NaN. (Parameter 'volts')")]
    public void A_mistake_stops_the_program_saying_what_is_wrong(string statements, string message)
    {
        var elf = Build("DacMistake", $$"""
            using ChipSharp.Hardware;

            {{statements}}

            static class Pins
            {
                public static volatile int Wrong = 27;
                public static volatile int Step = 256;
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = elf, Milliseconds = 50 });

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("Unhandled exception. " + message, Encoding.ASCII.GetString(run.SerialOf("UART0")));
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32-devkitc as <c>chipsharp build</c> does: the .elf's
    /// path.</summary>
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

    [GeneratedRegex(@"DAC [0-9.]+ V \(step (?<step>\d+)\)$")]
    private static partial Regex DacLine();
}
