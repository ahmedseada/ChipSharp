using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' Hm10 (a BLE module on a UART) on the simulated Pico (rp2040js), with nothing but what
/// tools/rp2040-sim has: a CC41-A's replies sent to UART1 on a schedule (--send), each a little after the command it
/// answers, and the commands the driver sends, as the simulator prints UART1's lines (it prints a line at each LF, so
/// the CC41-A's commands, which end in CR LF, show; the HM-10's, with no line end, would not). The driver's own code as
/// the chip runs it: Open's search (a bare AT, then its CR LF 300 ms later), the replies read byte by byte from
/// UartPort, the waits through Timing.DelayMilliseconds, the address, and the phone's bytes echoed back.
/// </summary>
public sealed partial class Hm10SimulatorTests : IDisposable
{
    /// <summary>
    /// The program: the module on UART1 (GPIO 4 and 5) at 9600 baud, found from 10 ms (1 s at most), named, its address
    /// read; then what the phone sends echoed until 1 s.
    /// </summary>
    private const string Program = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Uart.Open(1, tx: 4, rx: 5, baud: 9600);
        var ble = new Hm10(port: 1);
        while (Stopwatch.GetTimestamp() < 10_000)
        {
        }

        Console.WriteLine(ble.Open(Hm10Variant.Auto, 1_000) ? "open" : "no module");
        Console.WriteLine((int)ble.Variant);
        Console.WriteLine(ble.Name("ChipSharp") ? "named" : "not named");
        Span<byte> address = stackalloc byte[6];
        Console.WriteLine(ble.Address(address) ? "address" : "no address");
        Console.WriteLine((int)address[1]);
        Console.WriteLine((int)address[5]);
        while (Stopwatch.GetTimestamp() < 1_000_000)
        {
            var c = ble.ReadByte();
            if (c >= 0)
            {
                ble.WriteByte((byte)c);
            }
        }

        Console.WriteLine(ble.IsConnected);
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task A_CC41_is_found_by_AT_and_CR_LF_named_its_address_read_and_the_phones_bytes_echoed()
    {
        var program = PicoBuild.Build(Program, "Hm10", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

        // the bare AT (10 ms) gets nothing; its CR LF (310 ms) the OK at 400 ms; the name's reply at 500, the address's at
        // 600; the phone's line at 700
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1_100, Sends(
            (@"OK\r\n", 400), (@"+NAME=ChipSharp\r\nOK\r\n", 500), (@"+LADDR=00:18:30:EA:06:62\r\nOK\r\n", 600),
            (@"hello\n", 700)));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["open", "2", "named", "address", "24", "98", "False"], Console(run));
        var commands = Commands(run);
        Assert.Equal(["AT", "AT+NAMEChipSharp", "AT+LADDR", "hello"], commands.Select(command => command.Text));
        // when the program wrote each line's LF (the simulator shows a byte as it is written; the replies come at 9600
        // baud, about 1 ms a byte): the CR LF after the 300 ms wait for an answer; the name once the OK had come (404 ms);
        // the address once the name's 21-byte reply had (522 ms); the phone's LF echoed as it came (706 ms)
        Assert.InRange(commands[0].Milliseconds, 309, 330);
        Assert.InRange(commands[1].Milliseconds, 400, 420);
        Assert.InRange(commands[2].Milliseconds, 518, 545);
        Assert.InRange(commands[3].Milliseconds, 700, 720);
        Assert.Matches(@"UART1 baud 9[0-9]{3}", run.Output);
    }

    [SimulatorFact]
    public async Task With_no_module_Open_says_false_after_its_timeout_and_the_commands_send_nothing()
    {
        var program = PicoBuild.Build(Program, "Hm10None", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1_600);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["no module", "0", "not named", "no address", "0", "0", "False"], Console(run));
        var commands = Commands(run);
        Assert.All(commands, command => Assert.Equal("AT", command.Text));
        Assert.Equal(2, commands.Count);                                   // AT ... CR LF at 310 and at 910 ms
        Assert.InRange(commands[^1].Milliseconds, 905, 940);
    }

    /// <summary>The --send options of each text to UART1 at its time, in milliseconds (with run.mjs's escapes for CR and LF).</summary>
    private static string[] Sends(params (string Text, int Milliseconds)[] sends) =>
    [
        .. sends.SelectMany(send => new[] { "--send", $"1={send.Text}@{send.Milliseconds.ToString(CultureInfo.InvariantCulture)}ms" }),
    ];

    private static List<string> Console(SimulatorRun run) =>
        [.. Encoding.ASCII.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    /// <summary>The lines the program sent the module on UART1, with when.</summary>
    private static List<(double Milliseconds, string Text)> Commands(SimulatorRun run) =>
    [
        .. run.Output.Split('\n').Select(line => Uart1Line().Match(line.TrimEnd('\r'))).Where(match => match.Success)
            .Select(match => (double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value)),
    ];

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] UART1: (.*)$")]
    private static partial Regex Uart1Line();
}
