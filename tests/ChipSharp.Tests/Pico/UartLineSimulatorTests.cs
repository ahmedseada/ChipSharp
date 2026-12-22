using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The serial line control (the UART extensions) in rp2040js with tools/rp2040-sim's uart-line.mjs, which watches the
/// PL011's registers and, with --uart-timing, times the bytes as the PL011 sends them: a DMX512 frame's break of at least
/// 176 µs and its 8N2 bytes; a Modbus RTU request at 8E1 with the driver-enable pin high from before the first start bit
/// to the last stop bit; breaks received kept in order with the bytes around them. Never on a real board.
/// </summary>
public sealed partial class UartLineSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task A_DMX_frame_is_a_break_of_at_least_176_us_then_its_bytes_at_8N2()
    {
        const string Source = """
            using ChipSharp.Hardware;

            Uart.Open(1, 4, 5, 250_000, UartParity.None, 8, UartStopBits.Two);
            Timing.DelayMilliseconds(2);
            Uart.SendBreak(1, 176, 12);
            Uart.Write(1, 0, 10, 20, 30);
            Uart.WaitSent(1);
            System.Console.WriteLine($"sent {Uart.Sending(1)}");
            while (true)
            {
            }
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "Dmx", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 20, "--uart-timing");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("UART1 format 8N2", run.Output);
        var low = double.Parse(BreakEnded().Match(run.Output).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(low, 176, 190);
        Assert.Matches(@"UART1 sent 4 bytes: 00 0a 14 1e, the last stop bit at [0-9.]+ ms", run.Output);
        Assert.Equal("sent False\r\n", Encoding.ASCII.GetString(run.Uart0));
    }

    [SimulatorFact]
    public async Task A_Modbus_request_at_8E1_has_its_driver_enable_pin_high_until_the_last_stop_bit()
    {
        const string Source = """
            using ChipSharp.Hardware;

            Uart.Open(1, 4, 5, 19_200, UartParity.Even, 8, UartStopBits.One);
            Uart.DriverEnable(1, 6);
            Timing.DelayMilliseconds(2);
            Uart.Write(1, 1, 3, 0, 0, 0, 2, 196, 11);
            Uart.WaitSent(1);
            System.Console.WriteLine("request sent");
            while (true)
            {
            }
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "Modbus", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 20, "--uart-timing");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("UART1 format 8E1", run.Output);
        var sent = Sent().Match(run.Output);
        Assert.True(sent.Success, run.Output);
        Assert.Equal("01 03 00 00 00 02 c4 0b", sent.Groups[1].Value);
        var lastStop = double.Parse(sent.Groups[2].Value, CultureInfo.InvariantCulture);
        var pin = run.Pins.Where(change => change.Pin == 6 && change.Milliseconds > 1).ToList();
        var high = Assert.Single(pin, change => change.State == "high");
        var fall = Assert.Single(pin, change => change.State == "low");
        // 8 bytes of 11 bits at 19200 baud: 4.58 ms on the line; the pin high before them and low within a bit after
        Assert.InRange(lastStop - high.Milliseconds, 4.5, 4.8);
        Assert.InRange(fall.Milliseconds - lastStop, -0.001, 0.06);
        Assert.Equal("request sent\r\n", Encoding.ASCII.GetString(run.Uart0));
    }

    [SimulatorFact]
    public async Task A_break_received_comes_in_order_between_the_bytes_around_it()
    {
        const string Source = """
            using ChipSharp.Hardware;

            Uart.Open(1, 4, 5, 9600);
            var seen = 0;
            while (seen < 5)
            {
                if (Uart.BreakReceived(1))
                {
                    System.Console.WriteLine("break");
                    seen++;
                }

                var value = Uart.ReadByte(1);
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
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "Breaks", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 60, "--send", "1=AB@10ms", "--break", "1@20ms", "--send", "1=CD@30ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["A", "B", "break", "C", "D", "done"],
            Encoding.ASCII.GetString(run.Uart0).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [GeneratedRegex(@"UART1 break ended, ([0-9.]+) us low")]
    private static partial Regex BreakEnded();

    [GeneratedRegex(@"UART1 sent 8 bytes: ([0-9a-f ]+), the last stop bit at ([0-9.]+) ms")]
    private static partial Regex Sent();
}
