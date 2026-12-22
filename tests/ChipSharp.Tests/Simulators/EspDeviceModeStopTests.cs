using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// SpiPeripheral on the ESP32 and the ESP32-S3 in chipsim, for what it can show there: chipsim's SPI is a controller only, so
/// no transfer reaches the program, but the runtime's own look at what it is given does. A transfer longer than the chip takes
/// (64 bytes in the ESP32's registers, 4095 in one of the S3's DMA descriptors), a bus that is not open, a reply longer than
/// its buffer, and a pin that is no select stop the program with their words; and what fits opens. The device side itself has
/// been run by hand in a copy of chipsim (docs/hardware/spi-peripheral.md), and on no board.
/// </summary>
public sealed class EspDeviceModeStopTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [PicoTheory]
    [InlineData("esp32-devkitc", "esp32", 64, "sck: 18, tx: 19, rx: 23, select: 5", 25)]
    [InlineData("esp32s3-devkitc", "esp32s3", 4_095, "sck: 12, tx: 13, rx: 11, select: 10", 4)]
    public async Task What_the_chip_cannot_do_as_a_peripheral_stops_the_program_with_what_it_can(string target, string chip, int most, string pins, int input)
    {
        // which of five it does is said by three pins, so that one build shows them all
        var image = await ChipBuilds.CliBuildAsync($$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static readonly byte[] Most = new byte[{{most}}];
                static readonly byte[] TooLong = new byte[{{most + 1}}];
                static readonly byte[] Received = new byte[8];
                static readonly byte[] Reply = new byte[8];

                static void Main()
                {
                    var which = 0;
                    for (var i = 0; i < 3; i++)
                    {
                        Pin.Input({{input}} + i);
                        which += Pin.Read({{input}} + i) ? 1 << i : 0;
                    }

                    switch (which)
                    {
                        case 0:
                            SpiPeripheral.Open(0, {{pins}}, mode: 1, Most, Reply);
                            break;
                        case 1:
                            SpiPeripheral.Open(0, {{pins}}, mode: 1, TooLong, Reply);
                            break;
                        case 2:
                            SpiPeripheral.Reply(1, 1);
                            break;
                        case 3:
                            SpiPeripheral.Open(0, {{pins}}, mode: 1, Received, Reply);
                            SpiPeripheral.Reply(0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
                            break;
                        default:
                            var select = which + 96;                             // no pin of the chip, which the check does not know
                            SpiPeripheral.Open(0, {{pins[..pins.LastIndexOf(' ')]}} select, mode: 1, Received, Reply);
                            break;
                    }

                    Console.WriteLine("no stop");
                }
            }
            """, "Stops", target, _scratch, ".bin");
        string Text(int which)
        {
            var levels = Enumerable.Range(0, 3).SelectMany(i => new[] { "--input", $"GPIO{input + i}={((which >> i & 1) != 0 ? "high" : "low")}" });
            return Simulation.Run(SimulationOptions.Parse(chip, [image, "--ms", "50", .. levels])).ToString();
        }

        Assert.Contains("no stop", Text(0));
        Assert.Contains($"SpiPeripheral.Open's received and reply buffers have {most + 1} and 8 bytes: the {(chip == "esp32" ? "ESP32" : "ESP32-S3")} " +
            $"takes transfers of {most} bytes at the most as a peripheral.", Text(1));
        Assert.Contains("SPI1 is not open as a peripheral: call SpiPeripheral.Open(1, sck, tx, rx, select, mode, received, reply) first.", Text(2));
        Assert.Contains("A reply of 9 bytes is longer than the reply buffer SpiPeripheral.Open was given (8 bytes).", Text(3));
        Assert.Contains("GPIO 100 is not a select pin", Text(4));
    }
}
