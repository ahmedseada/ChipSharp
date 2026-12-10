using System.Text;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The STM32H743's DAC1 (stm32h743_adc.c's second part) in Renode's STM32H743 with the overlay's model of DAC1
/// (<see cref="RenodeMachine.H743"/>, <see cref="RenodeScript.DacWatch"/>): both channels at once, each on its own, the
/// steps <c>Volts</c> gives against 3.3 V / 4096, and a mistake's message.
/// </summary>
public sealed class H743DacRenodeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [RenodeFact]
    [RunsLong]
    public async Task Both_channels_hold_their_steps_each_on_its_own_and_a_write_before_Output_says_so()
    {
        var chip = RenodeChipSimulator.WeactH743;
        var dac = chip.Dac!;
        const string Source = """
            using ChipSharp.Hardware;

            Dac.Output(4);
            Dac.Output(5);
            Dac.Write(4, 1000);
            Dac.Volts(5, 1.0);
            Timing.DelayMilliseconds(2);
            Dac.Volts(4, 3.0);
            Dac.Write(5, 4095);
            Timing.DelayMilliseconds(2);
            Dac.Stop(4);
            Timing.DelayMilliseconds(2);
            Dac.Write(4, 1);
            """;
        var image = chip.Build(Source, "H743Dac", Path.Combine(_scratch, "H743Dac"));

        var run = await chip.RunAsync(image, new ChipStimulus(100));

        Assert.True(run.Stop == ChipStop.Failed, run.ToString());
        // the events give the volts to a millionth: compared to a ten-thousandth
        static double? Round(double? volts) => volts is { } v ? Math.Round(v, 4) : null;
        double?[] Levels(int pin) => [.. run.Dac.Where(level => level.Pin == pin).Select(level => Round(level.Volts))];
        Assert.Equal([0, Round(dac.Volts(1000)), Round(dac.Volts(dac.Step(3.0))), 0, null], Levels(4));
        // the write before Output fails the program: its failure stop takes PA5, still an output, to 0 V and off
        Assert.Equal([0, Round(dac.Volts(dac.Step(1.0))), Round(dac.Volts(4095)), 0, null], Levels(5));
        Assert.Equal((1241, 3724), (dac.Step(1.0), dac.Step(3.0)));
        Assert.StartsWith("Unhandled exception. System.InvalidOperationException: Pin 4 is not a DAC output yet: call " +
            "Dac.Output(4) first.", Encoding.ASCII.GetString(run.SerialOf(chip.ConsolePort)));
    }
}
