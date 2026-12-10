using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' 5 V external memory on the simulated Uno (avr8js), unchanged from the Pico's, with the models
/// tools/avr-sim shares with rp2040js (spi-memory.mjs): a 23LC1024 SRAM on D10, on SPI (D13, D11, D12),
/// opened, written to its last bytes and read back; the answers said with <see cref="UnoSay"/>, on a chip with
/// 2 KB of RAM and no heap.
/// </summary>
public sealed class UnoExternalMemoryTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task Sram23_runs_on_the_Unos_SPI_against_the_simulated_chip()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoMemories", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 4_000_000, mode: 0);
            var ram = new Sram23(0, 10, 131_072);
            Say.Bool(ram.Open());
            Say.Line();

            Span<byte> data = stackalloc byte[40];
            Span<byte> back = stackalloc byte[40];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 9 + 1);
            }

            Say.Bool(ram.Write(0x1FFD8, data));
            Say.Bool(ram.Read(0x1FFD8, back));
            Say.Bool(back.SequenceEqual(data));
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 200, "--spi", "0=23lc1024@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("T\nTTT\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(["SPI0 23LC1024 mode sequential", "SPI0 23LC1024 write 0x01ffd8, 40 bytes"], run.After("SPI0 23LC1024"));
    }
}
