using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' ESP-AT modem driver (EspAt, Wifi's four members over a modem) on the simulated Pico (rp2040js),
/// with nothing but what tools/rp2040-sim has: the modem's replies sent to UART1 on a schedule (--send), each a little
/// after the command it answers, and the commands the driver sends, as the simulator prints UART1's lines. No simulator
/// has the modem itself: a reply that does not come is what a modem that is not there gives.
/// </summary>
public sealed partial class EspAtSimulatorTests : IDisposable
{
    /// <summary>
    /// The program: the modem on UART1 (GPIO 4 and 5) at 115200 baud, found at 10 ms (1 s at most), joined to "lab" with a
    /// password that has a quote at 300 ms, its address and state said; a WIFI DISCONNECT from the modem by 1.6 ms;
    /// Disconnect with no network to leave; and a join of a network that is not there at 1.7 s, with why.
    /// </summary>
    private const string Program = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Components;
        using ChipSharp.Hardware;
        using Wifi = ChipSharp.Components.EspAt;

        Uart.Open(1, tx: 4, rx: 5, baud: 115200);
        while (Stopwatch.GetTimestamp() < 10_000)
        {
        }

        Console.WriteLine(EspAt.Open(1, 1_000) ? "open" : "no modem");
        while (Stopwatch.GetTimestamp() < 300_000)
        {
        }

        Console.WriteLine(Wifi.Connect("lab", "se\"cret") ? "connected" : "not connected");
        Console.WriteLine(Wifi.Address);
        Console.WriteLine(Wifi.IsConnected);
        while (Stopwatch.GetTimestamp() < 1_600_000)
        {
        }

        Console.WriteLine(Wifi.IsConnected);
        Wifi.Disconnect();
        while (Stopwatch.GetTimestamp() < 1_700_000)
        {
        }

        Console.WriteLine(Wifi.Connect("none", "x", 5_000) ? "connected" : "not connected");
        Console.WriteLine(EspAt.Reason);
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task The_modem_is_found_joined_gives_its_address_drops_the_network_and_says_why_a_join_failed()
    {
        var program = PicoBuild.Build(Program, "EspAt", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

        // the first AT (10 ms) gets nothing: the modem is still starting; "ready", then the OK to the second (210 ms)
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1_900, Sends(
            (@"\r\nready\r\n", 150), (@"\r\nOK\r\n", 220),
            (@"ATE0\r\r\n\r\nOK\r\n", 230), (@"\r\nOK\r\n", 240), (@"\r\nOK\r\n", 250),
            (@"WIFI CONNECTED\r\n", 800), (@"WIFI GOT IP\r\n", 1_200), (@"\r\nOK\r\n", 1_210),
            (@"+CIFSR:STAIP,""192.168.1.42""\r\n+CIFSR:STAMAC,""de:ad:be:ef:00:01""\r\n\r\nOK\r\n", 1_220),
            (@"WIFI DISCONNECT\r\n", 1_500),
            (@"+CWJAP:3\r\n\r\nFAIL\r\n", 1_750)));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["open", "connected", "192.168.1.42", "True", "False", "not connected", "3"], Console(run));
        Assert.Equal(
            ["AT", "AT", "ATE0", "AT+CWMODE=1", "AT+CWQAP", @"AT+CWJAP=""lab"",""se\""cret""", "AT+CIFSR", @"AT+CWJAP=""none"",""x"""],
            Commands(run).Select(command => command.Text));
        var commands = Commands(run);
        Assert.InRange(commands[0].Milliseconds, 10, 11);
        Assert.InRange(commands[1].Milliseconds, 210, 211);
        Assert.InRange(commands[^1].Milliseconds, 1_700, 1_701);   // Disconnect sent nothing: the modem had left the network
        Assert.Matches(@"UART1 baud 115[0-9]{3}", run.Output);   // the nearest the RP2040's divider makes
    }

    [SimulatorFact]
    public async Task With_no_modem_Open_says_false_after_its_timeout_having_sent_AT_every_200_ms_and_Connect_false_at_once()
    {
        var program = PicoBuild.Build(Program, "EspAtNone", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1_800);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["no modem", "not connected", "0.0.0.0", "False", "False", "not connected", "0"], Console(run));
        var commands = Commands(run);
        Assert.All(commands, command => Assert.Equal("AT", command.Text));
        Assert.Equal(5, commands.Count);                                   // 10, 210, 410, 610 and 810 ms
        Assert.InRange(commands[^1].Milliseconds, 810, 811);
    }

    /// <summary>The --send options of each text to UART1 at its time, in milliseconds (with run.mjs's escapes for CR and LF).</summary>
    private static string[] Sends(params (string Text, int Milliseconds)[] sends) =>
    [
        .. sends.SelectMany(send => new[] { "--send", $"1={send.Text}@{send.Milliseconds.ToString(CultureInfo.InvariantCulture)}ms" }),
    ];

    private static List<string> Console(SimulatorRun run) =>
        [.. Encoding.ASCII.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    /// <summary>The lines the program sent the modem on UART1, with when.</summary>
    private static List<(double Milliseconds, string Text)> Commands(SimulatorRun run) =>
    [
        .. run.Output.Split('\n').Select(line => Uart1Line().Match(line.TrimEnd('\r'))).Where(match => match.Success)
            .Select(match => (double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value)),
    ];

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] UART1: (.*)$")]
    private static partial Regex Uart1Line();
}
