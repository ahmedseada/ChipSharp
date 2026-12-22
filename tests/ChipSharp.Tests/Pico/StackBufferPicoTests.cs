using System.Text;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The stack-buffers wave on the simulated Pico (rp2040js), built as chipsharp build builds it: I2c.Write and Spi.Write
/// take their bytes as params (I2c.Write(bus, address, params ReadOnlySpan&lt;byte&gt;), Spi.Write(bus, params
/// ReadOnlySpan&lt;byte&gt;)), a Bytes16 too, seen on the simulated FRAM's bus; inline arrays of strings and a span of
/// objects keep what they hold through the collector, the heap checked after each collection (--verify-heap).
/// </summary>
public sealed class StackBufferPicoTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [SimulatorFact]
    public async Task I2c_Write_and_Spi_Write_take_their_bytes_as_params_and_a_Bytes16_as_a_span()
    {
        var result = StackBufferPrograms.Build("""
            using System;
            using ChipSharp.Hardware;

            static class Program
            {
                static byte Seed = 77;

                static void Main()
                {
                    byte count = Seed;
                    Bytes16 reply = default;
                    reply[0] = 1;
                    reply[15] = count;
                    I2c.Open(0, 4, 5, 100_000);
                    Console.WriteLine(I2c.Write(0, 60, 1, count));
                    Console.WriteLine(I2c.Write(0, 60, reply[..2]));
                    Spi.Open(0, 18, 19, 16, 1_000_000, 0);
                    Spi.Write(0, 2, count, 4);
                    Console.WriteLine("done");
                }
            }
            """, "Params", "pico", Path.Combine(_scratch, "Params"));

        var run = await Rp2040Simulator.RunAsync(result.OutputPath, 300, "--i2c", "0:0x3c=mb85rc04");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\nTrue\r\ndone\r\n", Encoding.ASCII.GetString(run.Uart0));
        Assert.Contains("I2C0 0x3c write 01 4d", run.Output, StringComparison.Ordinal);
        Assert.Contains("I2C0 0x3c write 01 00", run.Output, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task Inline_arrays_of_strings_and_a_span_of_objects_keep_them_through_the_collector_with_the_heap_verified()
    {
        var result = StackBufferPrograms.Build(StackBufferPrograms.Objects, "Objects", "pico", Path.Combine(_scratch, "Objects"),
            verifyHeap: true);

        var run = await Rp2040Simulator.RunAsync(result.OutputPath, 10_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(StackBufferPrograms.ObjectsPrinted, Encoding.ASCII.GetString(run.Uart0));
    }
}
