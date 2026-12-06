using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Setup;

/// <summary>A test that downloads from the internet: skipped unless CHIPSHARP_SETUP_ONLINE is 1.</summary>
public sealed class SetupOnlineFactAttribute : FactAttribute
{
    public const string Variable = "CHIPSHARP_SETUP_ONLINE";

    public SetupOnlineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"It downloads probe-rs (11 MB) from GitHub: set {Variable}=1 to run it.";
        }
    }
}

/// <summary>
/// The real thing, once, when asked for (CHIPSHARP_SETUP_ONLINE=1): probe-rs 0.32.0 downloaded over https from its
/// release, its published SHA-256 checked, unpacked into a temporary tools folder and run (probe-rs --version).
/// </summary>
public sealed class SetupOnlineTests : IDisposable
{
    /// <summary>probe-rs 0.32.0 as setup/tools.json has it (the release's .sha256 file gives the hash).</summary>
    private const string ProbeRs = """
        { "tools": { "probe-rs": { "name": "probe-rs", "version": "0.32.0", "exe": "probe-rs.exe", "env": "CHIPSHARP_PROBE_RS",
          "windows-x64": {
            "url": "https://github.com/probe-rs/probe-rs/releases/download/v0.32.0/probe-rs-tools-x86_64-pc-windows-msvc.zip",
            "sha256": "56fc0564cc23d604b27dc2d57606194159c49f951999f3e47bd2cbffcba64103", "hashSource": "published",
            "archive": "zip", "root": "", "size": 11502414 } } } }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"), "tools");

    public void Dispose() => Support.Scratch.Delete(Path.GetDirectoryName(_root)!);

    [SetupOnlineFact]
    public async Task Probe_rs_is_downloaded_checked_unpacked_and_runs()
    {
        var shipped = Path.Combine(Repository.Root, ToolManifest.RelativePath);
        var manifest = File.Exists(shipped) ? ToolManifest.Load(shipped) : ToolManifest.Parse(ProbeRs, "probe-rs", ToolManifest.Platform);
        var lines = new List<string>();
        using var source = new HttpsDownloadSource();

        var installed = await new ToolInstaller(_root, manifest, source) { Line = lines.Add }.InstallAsync(manifest["probe-rs"]);

        Assert.Equal(Path.Combine(_root, "probe-rs-0.32.0", "probe-rs.exe"), installed.Program);
        Assert.Equal("56fc0564cc23d604b27dc2d57606194159c49f951999f3e47bd2cbffcba64103", installed.Sha256);
        Assert.Equal(installed, InstalledTools.FindIn(_root, "probe-rs"));
        var start = new ProcessStartInfo(installed.Program, "--version") { RedirectStandardOutput = true, UseShellExecute = false };
        using var process = Process.Start(start)!;
        var version = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.StartsWith("probe-rs 0.32.0", version, StringComparison.Ordinal);
        Assert.Equal(3, lines.Count);
    }
}
