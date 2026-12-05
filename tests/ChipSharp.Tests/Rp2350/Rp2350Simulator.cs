using System.Diagnostics;
using System.Globalization;
using ChipSharp.Tests.Pico;
using Xunit.Sdk;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// A test that builds a program for the RP2350-Zero and runs it in rp2350js (tools/rp2350-sim). It is skipped, with the
/// reason, when LLVM, Node.js or the simulator (its packages and rp2350js's bundle, which npm ci makes) is missing.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class Rp2350SimulatorFactAttribute : FactAttribute
{
    public Rp2350SimulatorFactAttribute()
    {
        if (Rp2350Tools.MissingSimulator.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Where the RP2350's simulator is, and why a test cannot run when something is missing.</summary>
internal static class Rp2350Tools
{
    /// <summary>tools/rp2350-sim: run.mjs, and the bundle of rp2350js its setup makes.</summary>
    public static string Simulator => Path.Combine(Repository.Root, "tools", "rp2350-sim");

    /// <summary>The commit of rp2350js the setup pins (tools/rp2350-sim/setup.mjs), which the bundle is made of.</summary>
    public const string Commit = "b0d4cd4494bf80ee5497934113276da66e73f954";

    /// <summary>Null when the simulator can run; otherwise why not.</summary>
    public static readonly Lazy<string?> MissingSimulator = new(() =>
    {
        if (PicoTools.MissingLlvm.Value is { } llvm)
        {
            return llvm;
        }

        if (PicoTools.Node is null)
        {
            return "Node.js (node) is not on the PATH; the rp2350js simulator runs on it. Install Node.js 18 or later.";
        }

        var made = Path.Combine(Simulator, "dist", "COMMIT");
        return File.Exists(Path.Combine(Simulator, "dist", "rp2350js.mjs")) && File.Exists(made)
            && File.ReadAllText(made).Trim() == Commit
            ? null
            : $"The RP2350's simulator is not set up: run 'npm ci' in '{Simulator}' once (it fetches rp2350js {Commit[..7]} " +
              "with git and bundles it).";
    });
}

/// <summary>Runs a .uf2 for the RP2350-Zero in rp2350js through tools/rp2350-sim/run.mjs.</summary>
internal static class Rp2350Simulator
{
    /// <summary>
    /// Runs <paramref name="uf2"/> for at most <paramref name="milliseconds"/> of simulated time, with more of run.mjs's
    /// options after that (e.g. "--input", "14=low@20ms"); what it printed, in the Pico simulator's words.
    /// </summary>
    public static async Task<SimulatorRun> RunAsync(string uf2, int milliseconds, params string[] options)
    {
        var uart = Path.ChangeExtension(uf2, ".uart0.bin");
        var start = new ProcessStartInfo(PicoTools.Node ?? "node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        string[] arguments =
        [
            Path.Combine(Rp2350Tools.Simulator, "run.mjs"), uf2,
            "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--uart0", uart, .. options,
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("node did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The simulator ran '{uf2}' for more than 5 minutes.");
        }

        return new SimulatorRun(process.ExitCode, await output, await errors,
            File.Exists(uart) ? await File.ReadAllBytesAsync(uart) : []);
    }
}
