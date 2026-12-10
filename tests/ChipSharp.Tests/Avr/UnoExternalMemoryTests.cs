using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' 5 V external memories on the simulated Uno (avr8js), unchanged from the Pico's, with the models
/// tools/avr-sim shares with rp2040js (spi-memory.mjs): a 23LC1024 SRAM on D10, an MB85RS64V FRAM on D9 and a 25LC256
/// EEPROM on D8, all on SPI (D13, D11, D12), each opened, written to its last bytes (the EEPROM across a page) and read
/// back; the answers said with <see cref="UnoSay"/>, on a chip with 2 KB of RAM and no heap.
/// </summary>
public sealed class UnoExternalMemoryTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task Sram23_Mb85rs_and_Eeprom25_run_on_the_Unos_SPI_against_the_simulated_chips()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoMemories", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 4_000_000, mode: 0);
            var ram = new Sram23(0, 10, 131_072);
            var fram = new Mb85rs(0, 9, 8192);
            var eeprom = new Eeprom25(0, 8, 32768);
            Say.Bool(ram.Open());
            Say.Bool(fram.Open());
            Say.Bool(eeprom.Open());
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
            back.Clear();
            Say.Bool(fram.Write(0x1FD8, data));
            Say.Bool(fram.Read(0x1FD8, back));
            Say.Bool(back.SequenceEqual(data));
            back.Clear();
            Say.Bool(eeprom.Write(0x0FF0, data));
            Say.Bool(eeprom.Read(0x0FF0, back));
            Say.Bool(back.SequenceEqual(data));
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 200, "--spi", "0=23lc1024@D10", "--spi", "0=mb85rs64@D9",
            "--spi", "0=25lc256@D8");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("TTT\nTTTTTTTTT\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Equal(["SPI0 23LC1024 mode sequential", "SPI0 23LC1024 write 0x01ffd8, 40 bytes"], run.After("SPI0 23LC1024"));
        Assert.Equal(["SPI0 MB85RS64 write 0x1fd8, 40 bytes"], run.After("SPI0 MB85RS64"));
        Assert.Equal(["SPI0 25LC256 write 0x0ff0, 16 bytes", "SPI0 25LC256 write 0x1000, 24 bytes"], run.After("SPI0 25LC256"));
    }
}
