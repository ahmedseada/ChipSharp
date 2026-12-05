using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' WS2812 on the simulated Uno, the Pico's program unchanged on D13 and D11, with the simulators'
/// WS2812 chain (tools/rp2040-sim/devices/ws2812.mjs): the bytes are the same, and the chain decodes the same colours
/// from them, but the Uno's bus takes <c>Ws2812.Frequency</c> down to 2 MHz (16 MHz / 8), where a 0 is high for 500 ns
/// and low for 1.5 µs, and the chain says so for each datasheet's table: why docs/components/displays.md lists the
/// Uno among the chips whose bus cannot draw the bits.
/// </summary>
public sealed class UnoWs2812Tests : IDisposable
{
    private const string Finished = "the program has finished";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task The_same_bytes_decode_to_the_same_colours_but_at_2_MHz_the_chain_says_the_pulses_are_out_of_time()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoWs2812", Ws2812SimulatorTests.Leds
            .Replace("SCK", "13", StringComparison.Ordinal).Replace("MOSI", "11", StringComparison.Ordinal)
            .Replace("RGBW", "", StringComparison.Ordinal), PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 200, "--spi", "0=ws2812");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(Finished, run.Stopped);
        var frames = Ws2812SimulatorTests.Frames.Select(frame => "SPI0 " + frame).ToArray();
        Assert.Equal(
            [
                "SPI0 mode 1, 2000000 Hz",
                "SPI0 WS2812 at 2000000 Hz a 0 is high 500 ns, low 1500 ns: a WS2812B-V5 wants high 220 to 380 ns, " +
                    "low 580 to 1000 ns",
                frames[0], frames[1], frames[2],
                "SPI0 WS2812 at 2000000 Hz a 1 is high 1500 ns, low 500 ns: a WS2812B before V5 wants high 650 to 950 ns, " +
                    "low 300 to 600 ns",
                "SPI0 WS2812 at 2000000 Hz a 0 is high 500 ns, low 1500 ns: a WS2812B before V5 wants high 250 to 550 ns, " +
                    "low 700 to 1000 ns",
                frames[3],
            ],
            run.After("SPI0"));
    }
}
