using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;

namespace ChipSharp.Tests.Pico;

/// <summary>A pin change the simulator saw: when (simulated milliseconds), which pin, and its new state (low, high, input, ...).</summary>
internal sealed record PinChange(double Milliseconds, int Pin, string State);

/// <summary>What one run of chipsim's RP2040 or RP2350 (run.mjs's options and lines) printed, and the bytes the program wrote to UART0.</summary>
internal sealed partial record SimulatorRun(int ExitCode, string Output, string Errors, byte[] Uart0)
{
    /// <summary>Every GPIO change, in order.</summary>
    public IReadOnlyList<PinChange> Pins =>
    [
        .. Output.Split('\n').Select(line => PinLine().Match(line.TrimEnd('\r'))).Where(m => m.Success).Select(m =>
            new PinChange(
                double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                m.Groups[3].Value)),
    ];

    /// <summary>The baud rates the program set on UART0, in order.</summary>
    public IReadOnlyList<int> Uart0BaudRates =>
    [
        .. Output.Split('\n').Select(line => BaudLine().Match(line.TrimEnd('\r'))).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)),
    ];

    /// <summary>The last line: why the run stopped.</summary>
    public string Stopped => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.TrimEnd('\r') ?? "";

    public override string ToString() => $"exit code {ExitCode}\n{Output}\n{Errors}";

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] GPIO(\d+) (.+)$")]
    private static partial Regex PinLine();

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] UART0 baud (\d+)$")]
    private static partial Regex BaudLine();
}

/// <summary>
/// Runs a .uf2 in chipsim's RP2040 (the port of rp2040js), in this process: chipsim takes tools/rp2040-sim/run.mjs's
/// options and prints its lines, and the recorded runs of tests/scenarios/rp2040 print the same in both
/// (docs/contributing/chipsim-rp2.md). No Node.js.
/// </summary>
internal static class Rp2040Simulator
{
    /// <summary>
    /// Runs <paramref name="uf2"/> for at most <paramref name="milliseconds"/> of simulated time, with more of
    /// run.mjs's options after that (e.g. "--input", "3=high").
    /// </summary>
    public static async Task<SimulatorRun> RunAsync(string uf2, int milliseconds, params string[] options)
    {
        var uart = Path.ChangeExtension(uf2, ".uart0.bin");
        string[] arguments =
        [
            "rp2040", uf2, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--uart0", uart, .. options,
        ];
        var result = await ChipsimRun.RunAsync(arguments, uf2, TimeSpan.FromMinutes(3));
        return new SimulatorRun(result.ExitCode, result.Output, result.Errors,
            File.Exists(uart) ? await File.ReadAllBytesAsync(uart) : []);
    }
}

/// <summary>chipsim's command line, run in this process as the RP2 simulators' helpers run it.</summary>
internal static class ChipsimRun
{
    /// <summary>
    /// Runs chipsim's <paramref name="arguments"/> (the chip's command first: rp2040, rp2350, two-chips) on a worker thread,
    /// its lines ending in \n as Node writes the .mjs's, on every system; a run longer than <paramref name="limit"/> is a
    /// <see cref="TimeoutException"/> naming <paramref name="image"/>.
    /// </summary>
    public static async Task<(int ExitCode, string Output, string Errors)> RunAsync(string[] arguments, string image,
        TimeSpan limit)
    {
        var run = Task.Run(() =>
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            using var errors = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            var exitCode = Simulation.Command(arguments, output, errors);
            return (exitCode, output.ToString(), errors.ToString());
        });
        try
        {
            return await run.WaitAsync(limit);
        }
        catch (TimeoutException) when (!run.IsCompleted)
        {
            throw new TimeoutException(
                $"The simulator ran '{image}' for more than {limit.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes.");
        }
    }
}
