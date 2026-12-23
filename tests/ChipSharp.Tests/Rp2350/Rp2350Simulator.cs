using System.Globalization;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Tests.Pico;
using Xunit.Sdk;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// A test that builds a program for the RP2350-Zero and runs it in chipsim's RP2350 (<see cref="Rp2350Simulator"/>),
/// which is built with the tests. It is skipped, with the reason, when LLVM or the RP2350's boot ROM (setup's tool
/// rp2350-bootrom or the file CHIPSHARP_RP2350_BOOTROM names) is missing.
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

/// <summary>
/// A test that runs a program on chipsim's RP2350 without building one (a recorded run): skipped, with the reason, when
/// the RP2350's boot ROM is missing.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class Rp2350BootRomTheoryAttribute : TheoryAttribute
{
    public Rp2350BootRomTheoryAttribute()
    {
        if (Rp2350Tools.MissingBootRom.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>What chipsim's RP2350 needs, and why a test cannot run when something is missing.</summary>
internal static class Rp2350Tools
{
    /// <summary>
    /// Null when chipsim's RP2350 finds Raspberry Pi's boot ROM, which ChipSharp does not include; otherwise why not:
    /// decided by chipsim's own lookup (<see cref="Rp2350BootRom.Load"/>, with its SHA-256 check), from this process's
    /// environment, as chipsim rp2350 reads it.
    /// </summary>
    public static readonly Lazy<string?> MissingBootRom = new(() =>
        Rp2350BootRom.Load(Environment.GetEnvironmentVariable, out var error) is not null
            ? null
            : $"The RP2350 needs its boot ROM: setup's tool {Rp2350BootRom.ToolId} or {Rp2350BootRom.Variable}. {error}");

    /// <summary>
    /// Null when the simulator can run; otherwise why not. chipsim, which runs the RP2350, is built with the tests, so
    /// LLVM, which builds the programs, and the boot ROM can be missing.
    /// </summary>
    public static readonly Lazy<string?> MissingSimulator = new(() => PicoTools.MissingLlvm.Value ?? MissingBootRom.Value);
}

/// <summary>
/// Runs a .uf2 for the RP2350-Zero in chipsim's RP2350 (the port of rp2350js, booted by Raspberry Pi's boot ROM), in this
/// process: chipsim takes tools/rp2350-sim/run.mjs's options and prints its lines, and the recorded runs of
/// tests/scenarios/rp2350 print the same in both (docs/contributing/chipsim-rp2.md). No Node.js.
/// </summary>
internal static class Rp2350Simulator
{
    /// <summary>
    /// Runs <paramref name="uf2"/> for at most <paramref name="milliseconds"/> of simulated time, with more of run.mjs's
    /// options after that (e.g. "--input", "14=low@20ms"); what it printed, in the Pico simulator's words.
    /// </summary>
    public static async Task<SimulatorRun> RunAsync(string uf2, int milliseconds, params string[] options)
    {
        var uart = Path.ChangeExtension(uf2, ".uart0.bin");
        string[] arguments =
        [
            "rp2350", uf2, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--uart0", uart, .. options,
        ];
        var result = await ChipsimRun.RunAsync(arguments, uf2, TimeSpan.FromMinutes(5));
        return new SimulatorRun(result.ExitCode, result.Output, result.Errors,
            File.Exists(uart) ? await File.ReadAllBytesAsync(uart) : []);
    }
}
