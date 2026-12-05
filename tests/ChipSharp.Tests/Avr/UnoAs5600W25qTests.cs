using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// ChipSharp.Components' As5600 and W25q on the simulated Uno (avr8js), unchanged from the Pico's, with the models
/// tools/avr-sim shares with rp2040js: the AS5600 on the Uno's I2C bus (A4, A5) with its magnet at half a turn, its start
/// position moved there (ZPOS written with its upper four bits kept), and a W25Q32 on SPI (D13, D11, D12, its chip select
/// on D10): the JEDEC ID, an erase and a program across a page's end read back; the numbers said with
/// <see cref="UnoSay"/>, on a chip with no heap.
/// </summary>
public sealed class UnoAs5600W25qTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [AvrSimulatorFact]
    public async Task As5600_and_W25q_run_on_the_Unos_buses_against_the_simulated_parts()
    {
        var program = UnoProgram.BuildCSharp(_scratch, "UnoAngleFlash", """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Say.Open();
            I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
            var knob = new As5600(0);
            Say.Bool(knob.Open());
            Say.Space();
            Say.Number((int)knob.Magnet());
            Say.Space();
            Say.Number(knob.RawAngle());
            Say.Space();
            Say.Number(As5600.ToCentidegrees(knob.RawAngle()));
            Say.Space();
            Say.Bool(knob.SetZeroPosition(knob.RawAngle()));
            Say.Space();
            Say.Number(knob.Angle());
            Say.Line();

            Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 4_000_000, mode: 0);
            var flash = new W25q(0, 10);
            Say.Bool(flash.Open());
            Say.Space();
            Say.Hex(flash.JedecId >> 16);
            Say.Hex(flash.JedecId >> 8);
            Say.Hex(flash.JedecId);
            Say.Space();
            Span<byte> data = stackalloc byte[20];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 7);
            }

            Span<byte> back = stackalloc byte[20];
            Say.Bool(flash.EraseSector(0x3000));
            Say.Bool(flash.Program(0x30F8, data));
            Say.Bool(flash.Read(0x30F8, back));
            Say.Bool(back.SequenceEqual(data));
            Say.Line();
            """ + UnoSay.Source, PicoBuild.ComponentsAssembly);

        var run = await AvrSimulator.RunAsync(program.Hex, 500, "--i2c", "0:0x36=as5600@2048", "--spi", "0=w25q32@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("T 4 2048 18000 T 0\nT EF4016 TTTT\n", Encoding.ASCII.GetString(run.Usart0));
        Assert.Contains("I2C0 0x36 write 0c, read 08 00", run.After("I2C0 0x36"));
        Assert.Contains("I2C0 0x36 write 01 58 00", run.After("I2C0 0x36"));
        Assert.DoesNotContain(run.After("I2C0 0x36"), line => line.Contains("write ff", StringComparison.Ordinal));
        Assert.Equal(
            [
                "SPI0 W25Q32 erase sector 0x003000",
                "SPI0 W25Q32 program 0x0030f8, 8 bytes",
                "SPI0 W25Q32 program 0x003100, 12 bytes",
            ],
            run.After("SPI0 W25Q32"));
    }
}
