using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it, on the
/// simulated RP2350-Zero: rp2350js's own PIO (cycle by cycle of the 150 MHz clock, its dividers and delays) drives the
/// pins, and the simulator's WS2812 chains (tools/rp2040-sim/devices/ws2812-pin.mjs, through tools/rp2350-sim) decode
/// their edges back into colours and hold them against the datasheets' tables: the Pico's program of five chains at once
/// (<see cref="Ws2812PinSimulatorTests"/>), the fifth PIO1's, every bit within the tables at the RP2350's own times; and
/// the RP2350's message for a pin it does not have. The board's own LED is <see cref="Rp2350SimulatorTests"/>'s.
/// </summary>
public sealed class Rp2350Ws2812Tests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Rp2350SimulatorFact]
    public async Task Five_chains_at_once_show_their_colours_with_every_bit_within_the_tables()
    {
        var uf2 = await BuildAsync(Ws2812PinSimulatorTests.Strips, "Ws2812Pins");

        var run = await Rp2350Simulator.RunAsync(uf2, 100, Ws2812PinSimulatorTests.Chains);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Ws2812PinSimulatorTests.Shown, Ws2812PinSimulatorTests.Frames(run));
        Assert.DoesNotContain(" wants ", run.Output, StringComparison.Ordinal);
        // the RP2350's 320 and 640 ns of a 1280 ns bit (a divider of 6, parts of 8, 8 and 16 cycles); the earlier
        // WS2812B's 400 and 800 of 1240 (6; 10, 10 and 11)
        Assert.Equal("WS2812 GPIO2 bits: 0 is 320/960 ns, 1 is 640/640 ns", Ws2812PinSimulatorTests.After(run, "WS2812 GPIO2 bits")[0]);
        Assert.Equal(["WS2812 GPIO4 bits: 0 is 400/840 ns, 1 is 800/440 ns"], Ws2812PinSimulatorTests.After(run, "WS2812 GPIO4 bits"));
        Assert.Equal(["WS2812 GPIO5 bits: 0 is 320/960 ns, 1 is 640/640 ns"], Ws2812PinSimulatorTests.After(run, "WS2812 GPIO5 bits"));
    }

    [Rp2350SimulatorFact]
    public async Task A_pin_the_RP2350A_does_not_have_stops_the_program_saying_so()
    {
        var uf2 = await BuildAsync("using ChipSharp.Hardware;\n\nBitstream.Open(30, 300, 625, 1250, 300_000);\n", "Ws2812Wrong");

        var run = await Rp2350Simulator.RunAsync(uf2, 50);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Equal(["UART0: Unhandled exception. System.ArgumentException: GPIO 30 does not exist: a bit stream's pin on the " +
            "RP2350A is GPIO 0 to 29. (Parameter 'pin')"], Ws2812PinSimulatorTests.After(run, "UART0: "));
    }

    /// <summary>
    /// <paramref name="source"/> compiled with ChipSharp.Hardware and ChipSharp.Components (which goes next to the
    /// program, where chipsharp build finds it) and built with chipsharp build -t rp2350-zero: the .uf2.
    /// </summary>
    private async Task<string> BuildAsync(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly,
            PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), overwrite: true);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "rp2350-zero", "-o",
            Path.Combine(folder, "rp2350-zero"));

        Assert.True(exitCode == 0, error + printed);
        return printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .First(line => line.EndsWith(".uf2", StringComparison.Ordinal));
    }
}
