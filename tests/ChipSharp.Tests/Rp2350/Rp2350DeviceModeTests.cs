using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The RP2350 as the device of another board's bus (I2cTarget and SpiPeripheral), in the simulated pair
/// (chipsim two-chips): with an RP2350 as the controller, by the device's events and by polling. The device's side
/// of the simulator is written from the datasheet by the same hand as the runtime: it shows that the two agree, not that a
/// chip does. The Pico's and the Uno's are <see cref="DeviceModeSimulatorTests"/>.
/// </summary>
public sealed class Rp2350DeviceModeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [SimulatorTheory]
    [Rp2350InlineData(true)]
    [Rp2350InlineData(false)]
    public async Task An_I2C_write_reaches_an_RP2350_and_a_read_gets_its_reply(bool byEvent)
    {
        var device = await ChipBuilds.CliBuildAsync(Device("I2cTarget", "I2cTarget.Open(0, sda: 4, scl: 5, address: 66, Received, Reply);",
            "if (length == 2 && Message[0] == 7)\n{\n    I2cTarget.Reply(0, Message[1], (byte)(Message[1] + 1));\n    s_stored = Message[1];\n}", byEvent),
            "Target", "rp2350-zero", _scratch);
        var controller = await ChipBuilds.CliBuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> read = stackalloc byte[2];
            I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
            Timing.DelayMilliseconds(10);
            Console.WriteLine($"probe {I2c.Probe(0, 66)} {I2c.Probe(0, 67)}");
            for (var value = 100; value < 103; value++)
            {
                Console.WriteLine($"write {I2c.Write(0, 66, 7, (byte)value)}");
                Timing.DelayMilliseconds(2);
                Console.WriteLine($"read {I2c.Read(0, 66, read)} {read[0]} {read[1]}");
            }

            while (true)
            {
            }
            """, "I2cController", "rp2350-zero", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 60, "--i2c", "0=0");

        Assert.True(exitCode == 0, output);
        Assert.Contains("A: probe True False", output);
        Assert.Contains("A: read True 100 101", output);
        Assert.Contains("A: read True 102 103", output);
        Assert.Contains("B: stored 102", output);
    }

    [SimulatorTheory]
    [Rp2350InlineData(1, true)]
    [Rp2350InlineData(3, true)]
    [Rp2350InlineData(1, false)]
    public async Task An_SPI_transfer_comes_back_from_an_RP2350_one_transfer_later(int mode, bool byEvent)
    {
        var device = await ChipBuilds.CliBuildAsync(Device("SpiPeripheral",
            $"SpiPeripheral.Open(0, sck: 18, tx: 19, rx: 16, select: 17, mode: {mode}, Received, Reply);",
            "if (length > 0)\n{\n    SpiPeripheral.Reply(0, Message.AsSpan(0, length));\n    s_stored = Message[0];\n}", byEvent),
            "Peripheral", "rp2350-zero", _scratch);
        var controller = await ChipBuilds.CliBuildAsync($$"""
            using System;
            using ChipSharp.Hardware;

            Pin.Output(17);
            Pin.Write(17, true);
            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: {{mode}});
            Timing.DelayMilliseconds(10);
            Span<byte> read = stackalloc byte[3];
            for (var start = 1; start < 8; start += 3)
            {
                Pin.Write(17, false);
                Spi.Transfer(0, [(byte)start, (byte)(start + 1), (byte)(start + 2)], read);
                Pin.Write(17, true);
                Timing.DelayMilliseconds(3);
                Console.WriteLine($"{start}: {read[0]} {read[1]} {read[2]}");
            }

            while (true)
            {
            }
            """, "SpiController", "rp2350-zero", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 60, "--spi", "0=0@17=17");

        Assert.True(exitCode == 0, output);
        Assert.Contains("A: 1: 255 255 255", output);                            // nothing to say yet: the filler
        Assert.Contains("A: 4: 1 2 3", output);
        Assert.Contains("A: 7: 4 5 6", output);
        Assert.Contains("B: stored 7", output);
    }

    /// <summary>A device that takes each message with <paramref name="take"/>, in its event's handler or in Main's loop, and says what it stored.</summary>
    private static string Device(string type, string open, string take, bool byEvent) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Message = new byte[8];
            static volatile int s_stored;

            static void Main()
            {
                {{open}}
                var said = 0;
                while (true)
                {
                    {{(byEvent ? "" : "Take();")}}
                    var stored = s_stored;
                    if (stored != said)
                    {
                        said = stored;
                        Console.WriteLine($"stored {said}");
                    }
                }
            }

            {{(byEvent ? $"[Interrupt(Event.{type})]" : "")}}
            static void Take()
            {
                var length = {{type}}.Read(0, Message);
                {{take}}
            }
        }
        """;
}
