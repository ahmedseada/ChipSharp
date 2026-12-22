using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The Padauk programmer's devices in rp2350-sim (rp2040-sim's devices: ads1115.mjs, mcp4822.mjs) for the RP2350-Zero, a
/// PdkSharp host: ChipSharp.Components' Ads1115 on I2C0 (GPIO 4 and 5) and Mcp4822 on SPI0 (GPIO 18 and 19, its chip
/// select on 17), with the Pico's programs and the same lines (<see cref="ProgrammerDevices"/>).
/// </summary>
public sealed class Rp2350ProgrammerDeviceTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Rp2350SimulatorFact]
    public async Task Ads1115_on_the_RP2350_Zero_reads_the_simulated_ADS1115s_inputs()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Adc(4, 5), "AdcRp2350", "rp2350-zero", _scratch);

        var run = await Rp2350Simulator.RunAsync(uf2, 700, ProgrammerDevices.Ads1115Inputs);

        Assert.True(run.ExitCode == 0, run.ToString());
        ProgrammerDevices.AssertAds1115(ProgrammerDevices.After(run.Output, "UART0: "), ProgrammerDevices.After(run.Output, ""));
    }

    [Rp2350SimulatorFact]
    public async Task Ads1115s_registers_by_hand_on_the_RP2350_Zero()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Raw(4, 5), "AdcRawRp2350", "rp2350-zero", _scratch);

        var run = await Rp2350Simulator.RunAsync(uf2, 100, "--i2c", "0:0x48=ads1115", "--adc", "0x48:A0=1V", "--adc", "0x48:A0=1.5V@1.5ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        ProgrammerDevices.AssertRaw(ProgrammerDevices.After(run.Output, "UART0: "), ProgrammerDevices.After(run.Output, ""));
    }

    [Rp2350SimulatorFact]
    public async Task Mcp4822_on_the_RP2350_Zero_writes_what_the_simulated_MCP4822_logs()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Dac(18, 19, 17), "DacRp2350", "rp2350-zero", _scratch);

        var run = await Rp2350Simulator.RunAsync(uf2, 100, "--spi", "0=mcp4822@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(ProgrammerDevices.Mcp4822Lines, ProgrammerDevices.Mcp4822(run.Output));
        Assert.Equal(["done"], ProgrammerDevices.After(run.Output, "UART0: "));
    }
}
