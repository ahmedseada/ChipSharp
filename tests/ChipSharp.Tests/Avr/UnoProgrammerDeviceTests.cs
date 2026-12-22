using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The Padauk programmer's devices in avr-sim (the devices rp2040-sim has: ads1115.mjs, mcp4822.mjs): ChipSharp.Components'
/// Ads1115 on the Uno's I2C (A4 and A5) against the simulated ADS1115, and Mcp4822 on its SPI (D13, D11, its chip select
/// on D9) against the simulated MCP4822, with the Pico's programs and the same lines (<see cref="ProgrammerDevices"/>).
/// </summary>
public sealed class UnoProgrammerDeviceTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task Ads1115_on_the_Uno_reads_the_simulated_ADS1115s_inputs()
    {
        var hex = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Adc(18, 19), "AdcUno", "uno", _scratch);

        var run = await AvrSimulator.RunAsync(hex, 700, ProgrammerDevices.Ads1115Inputs);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped, StringComparison.Ordinal);
        ProgrammerDevices.AssertAds1115(ProgrammerDevices.After(run.Output, "USART0: "), ProgrammerDevices.After(run.Output, ""));
        Assert.EndsWith("nothing at 0x49\r\n", Encoding.ASCII.GetString(run.Usart0), StringComparison.Ordinal);
    }

    [AvrSimulatorFact]
    public async Task Mcp4822_on_the_Uno_writes_what_the_simulated_MCP4822_logs()
    {
        var hex = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Dac(13, 11, 9), "DacUno", "uno", _scratch);

        var run = await AvrSimulator.RunAsync(hex, 100, "--spi", "0=mcp4822@D9");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(ProgrammerDevices.Mcp4822Lines, ProgrammerDevices.Mcp4822(run.Output));
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.Usart0));
    }
}
