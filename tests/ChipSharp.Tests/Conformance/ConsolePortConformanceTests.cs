// a ChipTheory's cases, one per chip, are its discoverer's (ChipTheoryDiscoverer), not a data attribute's
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The conformance suite's ChipSharp.Hardware.ConsolePort: the console's own port as raw bytes, every value both ways as
/// it is (0x00, "\n", "\r" and 0xFF among them, in a burst at the line's full speed), and a program that owns the port
/// gets none of the runtime's text there: a failure after Open (the code's own, or a peripheral's) adds no byte.
/// </summary>
public sealed class ConsolePortConformanceTests : ConformanceTests
{
    /// <summary>Every byte value once, then the ones a text path would change, again and again: 300 bytes.</summary>
    internal static readonly byte[] Bytes =
        [.. Enumerable.Range(0, 256).Select(i => (byte)i), .. Enumerable.Repeat<byte[]>([0x0d, 0x0a, 0x00, 0xff], 11).SelectMany(b => b)];

    // an echo reads what arrives: the chips whose console reads too (not the Padauk chips', which only sends)
    [ChipTheory("console", "consoleInput")]
    public async Task ConsolePort_echoes_every_byte_value_as_it_is(string target)
    {
        var chip = ChipSimulators.Get(target);

        var run = await RunAsync(chip, "ConsolePortEcho", $$"""
            ConsolePort.Open();
            ConsolePort.Write(Program.Ready);
            Span<byte> buffer = stackalloc byte[8];
            var total = 0;
            while (total < {{Bytes.Length}})
            {
                var count = ConsolePort.Read(buffer);
                ConsolePort.Write(buffer[..count]);
                total += count;
            }

            ConsolePort.Flush();
            """, new ChipStimulus(300) { Sends = Burst(chip.ConsolePort, 20) },
            "    static ReadOnlySpan<byte> Ready => [(byte)'o', (byte)'k'];");

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        Assert.Equal([(byte)'o', (byte)'k', .. Bytes], run.SerialOf(chip.ConsolePort));
    }

    /// <summary>
    /// <see cref="Bytes"/> sent to <paramref name="port"/> from <paramref name="at"/> milliseconds on, at about 115200
    /// baud's pace: 8-byte pieces, each at its own time, 8 bytes of 11 bits apart (a byte's 10 and a bit's gap, so that
    /// a piece never starts before the one before has gone, whatever the rounding of the times). A simulator that paces
    /// a send at the line's speed (chipsim, the JavaScript ones) sends each piece's bytes back to back, and one that puts
    /// a send's bytes in at once (Renode) gets them at about the line's speed too, as a UART would.
    /// </summary>
    internal static IReadOnlyList<ChipSend> Burst(int port, double at) =>
    [
        .. Bytes.Chunk(8).Select((piece, i) => new ChipSend(port, piece, at + i * 8 * 11 * 1000.0 / 115200)),
    ];

    [ChipTheory("console")]
    public async Task A_failure_after_ConsolePort_Open_writes_nothing_on_the_port(string target)
    {
        var chip = ChipSimulators.Get(target);

        var run = await RunAsync(chip, "ConsolePortFailure", """
            ConsolePort.Open();
            ConsolePort.Write(Program.Ready);
            ConsolePort.Flush();
            var values = new int[2];
            values[Program.Index] = 1;
            ConsolePort.WriteByte(0);
            """, new ChipStimulus(200),
            "    static ReadOnlySpan<byte> Ready => [(byte)'o', (byte)'k'];\n    static int Index = 2;");

        Assert.True(run.Stop == ChipStop.Failed, run.ToString());
        Assert.Equal("ok"u8.ToArray(), run.SerialOf(chip.ConsolePort));
    }

    [ChipTheory("console", "uart")]
    public async Task A_peripherals_failure_after_ConsolePort_Open_writes_nothing_on_the_port(string target)
    {
        var chip = ChipSimulators.Get(target);

        var run = await RunAsync(chip, "ConsolePortUartFailure", """
            ConsolePort.Open();
            ConsolePort.Write(Program.Ready);
            ConsolePort.Flush();
            Uart.Open(Program.Port, UartTx, UartRx, 9600);
            ConsolePort.WriteByte(0);
            """, new ChipStimulus(200),
            "    static ReadOnlySpan<byte> Ready => [(byte)'o', (byte)'k'];\n    static int Port = 7;");

        Assert.True(run.Stop == ChipStop.Failed, run.ToString());
        Assert.Equal("ok"u8.ToArray(), run.SerialOf(chip.ConsolePort));
    }
}
