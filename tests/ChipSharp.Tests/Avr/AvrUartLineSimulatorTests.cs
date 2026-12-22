using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The serial line control (Uart's frame formats, breaks, WaitSent, the driver-enable pin: docs/hardware/uart.md) on the
/// Uno's USART0 and the Pro Micro's USART1 in avr8js (tools/avr-sim/run.mjs, --chip atmega32u4 for the Pro Micro): a
/// format other than 8N1 printed, bytes timed by its bits with --uart-timing, a break sent as D1's own lines (the pin given
/// back to the port, low, then high) of at least the time asked, the driver-enable pin high from before the first start
/// bit to the last stop bit, and a break put in the receiver (--break) taken by BreakReceived in its place among the
/// bytes. Never on a real board.
/// </summary>
public sealed class AvrUartLineSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private const string Sender = """
        using ChipSharp.Hardware;

        Uart.Open(0, 1, 0, 9600, UartParity.Even, 8, UartStopBits.One);
        Uart.DriverEnable(0, 2);
        Timing.DelayMilliseconds(2);
        Uart.SendBreak(0, 1000, 100);
        Uart.WriteByte(0, 65);
        Uart.WriteByte(0, 66);
        Uart.WaitSent(0);
        while (true)
        {
        }
        """;

    /// <summary>
    /// 8E1 at 9600 baud: 11 bits a byte, 1.146 ms. The break's D1 low for at least 1000 us and high for at least 100
    /// before the first byte; the driver-enable pin (D2) high from before the break to a few microseconds after the
    /// last stop bit (the TXC interrupt).
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_Uno_sends_8E1_a_break_as_D1s_own_lines_and_its_driver_enable_pin_spans_the_bytes()
    {
        var hex = Build("uno", "UnoSender", Sender);

        var run = await AvrSimulator.RunAsync(hex, 20, "--uart-timing");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("USART0 format 8E1", run.After("USART0 format"));
        var d1 = run.Pins.Where(change => change.Pin == "D1" && change.Milliseconds > 1).ToList();
        var low = Assert.Single(d1, change => change.State == "low");
        var high = Assert.Single(d1, change => change.State == "high" && change.Milliseconds > low.Milliseconds);
        Assert.InRange(low.Milliseconds, 2, 2.3);                               // the delay after the start-up and Open
        Assert.InRange((high.Milliseconds - low.Milliseconds) * 1000, 1000, 1020);
        var sent = Sent("USART0").Match(run.Output);
        Assert.True(sent.Success, run.Output);
        Assert.Equal(("2 bytes", "41 42"), (sent.Groups[1].Value, sent.Groups[2].Value));
        var lastStop = double.Parse(sent.Groups[3].Value, CultureInfo.InvariantCulture);
        var firstStart = lastStop - 2 * 11 / 9600.0 * 1000;
        Assert.InRange((firstStart - high.Milliseconds) * 1000, 100, 130);         // the mark, then the bytes at once
        var de = run.Pins.Where(change => change.Pin == "D2" && change.Milliseconds > 1).ToList();
        var deHigh = Assert.Single(de, change => change.State == "high");
        var deLow = Assert.Single(de, change => change.State == "low");
        Assert.True(deHigh.Milliseconds <= low.Milliseconds, run.Output);           // high through the break and its mark
        Assert.InRange((deLow.Milliseconds - lastStop) * 1000, 0, 30);
    }

    private const string Receiver = """
        using ChipSharp.Hardware;

        Uart.Open(0, 1, 0, 9600);
        var seen = 0;
        while (seen < 5)
        {
            if (Uart.BreakReceived(0))
            {
                System.Console.WriteLine("break");
                seen++;
            }

            var value = Uart.ReadByte(0);
            if (value >= 0)
            {
                System.Console.WriteLine((char)value);
                seen++;
            }
        }

        System.Console.WriteLine("done");
        while (true)
        {
        }
        """;

    [AvrSimulatorFact]
    public async Task The_Uno_takes_a_break_received_in_order_between_the_bytes_around_it()
    {
        var hex = Build("uno", "UnoReceiver", Receiver);

        var run = await AvrSimulator.RunAsync(hex, 80, "--send", "AB@10ms", "--break", "@30ms", "--send", "CD@50ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["input: USART0 break"], run.After("input: USART0 break"));
        Assert.Equal(["A", "B", "break", "C", "D", "done"], run.Usart0Lines);
    }

    /// <summary>
    /// The Pro Micro's Uart port 0 is USART1 on D1 and D0 (its console the USB port): 8O2 at 19200 baud, 12 bits a byte,
    /// its break as D1's lines; a break put in USART1's receiver comes between the bytes, said on the USB console.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_Pro_Micros_USART1_sends_8O2_and_a_break_and_takes_one_in_order()
    {
        var sender = Build("promicro", "ProMicroSender", """
            using ChipSharp.Hardware;

            Uart.Open(0, 1, 0, 19200, UartParity.Odd, 8, UartStopBits.Two);
            Timing.DelayMilliseconds(2);
            Uart.SendBreak(0, 700, 60);
            Uart.WriteByte(0, 85);
            Uart.WaitSent(0);
            while (true)
            {
            }
            """);
        var receiver = Build("promicro", "ProMicroReceiver", Receiver.Replace("9600", "19200", StringComparison.Ordinal));

        var sent = await ProMicroSimulatorTests.RunAsync(sender, 20, "--uart-timing");
        var received = await ProMicroSimulatorTests.RunAsync(receiver, 400, "--send", "AB@200ms", "--break", "@220ms", "--send",
            "CD@240ms");

        Assert.True(sent.ExitCode == 0, sent.ToString());
        Assert.Contains("USART1 format 8O2", sent.After("USART1 format"));
        var d1 = sent.Pins.Where(change => change.Pin == "D1" && change.Milliseconds > 1).ToList();
        var low = Assert.Single(d1, change => change.State == "low");
        var high = Assert.Single(d1, change => change.State == "high" && change.Milliseconds > low.Milliseconds);
        Assert.InRange((high.Milliseconds - low.Milliseconds) * 1000, 700, 720);
        var bytes = Sent("USART1").Match(sent.Output);
        Assert.True(bytes.Success, sent.Output);
        Assert.Equal(("1 byte", "55"), (bytes.Groups[1].Value, bytes.Groups[2].Value));
        var firstStart = double.Parse(bytes.Groups[3].Value, CultureInfo.InvariantCulture) - 12 / 19200.0 * 1000;
        Assert.InRange((firstStart - high.Milliseconds) * 1000, 60, 80);

        Assert.True(received.ExitCode == 0, received.ToString());
        Assert.Equal(["input: USART1 break"], received.After("input: USART1 break"));
        Assert.Equal(["A", "B", "break", "C", "D", "done"], ProMicroSimulatorTests.ConsoleLines(received));
        Assert.Empty(received.After("USB error"));
    }

    /// <summary>The C# program <paramref name="source"/> built for <paramref name="board"/> as chipsharp build builds it: the .hex.</summary>
    private string Build(string board, string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }

    /// <summary>--uart-timing's line for a run of bytes: how many, the first 16 in hex, the last stop bit's time.</summary>
    private static Regex Sent(string usart) =>
        new($@"{usart} sent (\d+ bytes?): ([0-9a-f ]+), the last stop bit at ([0-9.]+) ms");
}
