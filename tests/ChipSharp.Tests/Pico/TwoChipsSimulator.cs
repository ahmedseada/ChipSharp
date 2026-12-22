using System.Globalization;
using System.Reflection;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Rp2;
using Xunit.Sdk;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Runs two programs at once, wired together, in chipsim's two chips (`chipsim two-chips`: tools/rp2040-sim/two-chips.mjs
/// in C#, Rp2/TwoChips.cs), in this process: a .uf2 on an RP2040 or an RP2350 (by its UF2 family), a .hex on an Uno.
/// chipsim takes two-chips.mjs's options and prints its lines, and the recorded runs of tests/scenarios/two-chips print the
/// same in both (docs/contributing/chipsim-rp2.md). No Node.js; an RP2350 boots through Raspberry Pi's boot ROM
/// (<see cref="MissingRp2350BootRom"/>).
/// </summary>
internal static class TwoChipsSimulator
{
    /// <summary>
    /// Runs the controller's and the device's images for at most <paramref name="milliseconds"/> of simulated time, with
    /// more of two-chips.mjs's options after that (e.g. "--i2c", "0=0"): the exit code, and standard output then standard
    /// error, each line ending in \n.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string controller, string device, int milliseconds,
        params string[] options)
    {
        string[] arguments =
        [
            "two-chips", controller, device, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), .. options,
        ];

        // chipsim's two-chips command, as `chipsim two-chips` runs it; its lines end in \n, as Node writes two-chips.mjs's,
        // on every system
        var run = Task.Run(() =>
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            using var errors = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
            var exitCode = Simulation.Command(arguments, output, errors);
            return (ExitCode: exitCode, Output: output.ToString() + errors.ToString());
        });
        (int ExitCode, string Output) result;
        try
        {
            result = await run.WaitAsync(TimeSpan.FromMinutes(5));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("chipsim two-chips ran for more than 5 minutes.");
        }

        return (result.ExitCode, result.Output.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// Null when chipsim can boot an RP2350: its boot ROM is where chipsim looks for it (Rp2350BootRom: the file
    /// CHIPSHARP_RP2350_BOOTROM names, else setup's tool rp2350-bootrom in the tools folder) and is that file, by its
    /// SHA-256; otherwise why not.
    /// </summary>
    public static readonly Lazy<string?> MissingRp2350BootRom = new(() =>
        Rp2350BootRom.Load(Environment.GetEnvironmentVariable, out var error) is null
            ? $"An RP2350 in the pair needs its boot ROM: setup's tool {Rp2350BootRom.ToolId} or {Rp2350BootRom.Variable}. " +
              error
            : null);
}

/// <summary>
/// A theory's row, as InlineData, for a pair with an RP2350 in it: skipped, with the reason, when chipsim cannot boot
/// the RP2350 (<see cref="TwoChipsSimulator.MissingRp2350BootRom"/>).
/// </summary>
[DataDiscoverer("Xunit.Sdk.DataDiscoverer", "xunit.core")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class Rp2350InlineDataAttribute : DataAttribute
{
    private readonly object[] _data;

    public Rp2350InlineDataAttribute(params object[] data)
    {
        _data = data;
        if (TwoChipsSimulator.MissingRp2350BootRom.Value is { } reason)
        {
            Skip = reason;
        }
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}
