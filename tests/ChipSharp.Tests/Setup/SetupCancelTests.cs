using System.Diagnostics;
using ChipSharp.Setup;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup stopped by Ctrl+C (small fixes 2, f3011d51): the CLI cancels the install's token, and what it then says
/// ("stopped: ... the tools it installed stay, and what was half done is deleted") rests on the installer: a cancel
/// mid-download ends in an OperationCanceledException with the tool's lock let go (another run installs it at once,
/// without waiting) and its work folder deleted, nothing of the tool left; a cancel while a Python's packages install
/// deletes the half-installed Python too; and pip, which runs without a console of its own and so never sees Ctrl+C, is
/// killed with what it started (before, it went on while the installer deleted the Python it ran from). The CLI's own
/// Ctrl+C (its "stopped:" line and exit code 130) needs a real console's Ctrl+C, which a test cannot send to it.
/// </summary>
public sealed class SetupCancelTests : IDisposable
{
    private readonly SetupScratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public async Task A_cancel_mid_download_lets_go_of_the_lock_and_deletes_the_work_folder_and_the_next_run_installs_at_once()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var held = new HeldDownload(_scratch.Source);
        using var cancel = new CancellationTokenSource();
        var installer = new ToolInstaller(_scratch.Root, manifest, held);

        var running = installer.InstallAsync(manifest["tool"], cancel.Token);
        await held.Opening.Task.WaitAsync(TimeSpan.FromSeconds(30));   // the download under way, the lock held
        Assert.True(Directory.Exists(Path.Combine(_scratch.Root, ToolInstaller.WorkFolder, "tool-1.0")));
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, ToolInstaller.WorkFolder)));   // lock and work folder gone
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, "tool-1.0")));
        Assert.Null(installer.Installed(manifest["tool"]));

        // the next run takes the lock at once: it neither waits for another run nor finds anything half done
        List<string> lines = [];
        var installed = await _scratch.Installer(manifest, lines).InstallAsync(manifest["tool"]).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("the tool", File.ReadAllText(installed.Program));
        Assert.DoesNotContain(lines, line => line.Contains("another chipsharp setup", StringComparison.Ordinal) ||
            line.Contains("stopped chipsharp setup", StringComparison.Ordinal));
        Assert.StartsWith("tool 1.0: downloading https://downloads.test/tool.zip", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancel_while_a_Pythons_packages_install_deletes_the_half_installed_Python()
    {
        Directory.CreateDirectory(_scratch.Folder);
        File.WriteAllText(Path.Combine(_scratch.Folder, "python-packages.txt"), "click==8.4.2 --hash=sha256:" + new string('0', 64) + "\n");
        var python = SetupScratch.Tool("Python", "3.12.16-1", "python.exe",
            _scratch.Download(_scratch.Zip("python.zip", ("python/python.exe", "python")), "zip", "python"));
        python["packages"] = "python-packages.txt";
        python["packagesSize"] = 1000;
        var manifest = _scratch.Manifest(("python", python));
        var packages = new HeldPackages();
        using var cancel = new CancellationTokenSource();
        var installer = new ToolInstaller(_scratch.Root, manifest, _scratch.Source) { Packages = packages };

        var running = installer.InstallAsync(manifest["python"], cancel.Token);
        await packages.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(File.Exists(Path.Combine(_scratch.Root, "python-3.12.16-1", "python.exe")));   // moved in, not installed yet
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, "python-3.12.16-1")));
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, ToolInstaller.WorkFolder)));
        Assert.Null(installer.Installed(manifest["python"]));
    }

    [Fact]
    public async Task Pip_is_killed_with_what_it_started_when_the_install_is_cancelled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // the stand-in for pip's Python is a batch file
        }

        // a "Python" that never ends: it writes a line to its heartbeat file each half second, through a child (ping)
        var folder = Path.Combine(_scratch.Folder, "pip");
        Directory.CreateDirectory(folder);
        var beats = Path.Combine(folder, "beats.txt");
        var python = Path.Combine(folder, "python.cmd");
        File.WriteAllText(python, string.Join("\r\n", "@echo off", ":again", $"echo beat>>\"{beats}\"",
            "ping -n 2 -w 500 127.0.0.1 >nul", "goto again", ""));
        var list = Path.Combine(folder, "packages.txt");
        File.WriteAllText(list, "click==8.4.2 --hash=sha256:" + new string('0', 64) + "\n");
        using var cancel = new CancellationTokenSource();

        var running = new PipPackages().InstallAsync(python, list, cancel.Token);
        await WaitFor(() => File.Exists(beats) && Beats(beats) >= 2);
        var stopwatch = Stopwatch.StartNew();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"the cancel took {stopwatch.Elapsed}");

        // nothing beats on: the batch file and its child are gone, and its folder can go
        var after = Beats(beats);
        await Task.Delay(3_000);
        Assert.Equal(after, Beats(beats));
        Directory.Delete(folder, recursive: true);
    }

    private static int Beats(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(50);
        }
    }

    /// <summary>The scratch's downloads, held open until the token is cancelled (a slow download's); its start signalled.</summary>
    private sealed class HeldDownload(FakeDownloads files) : IDownloadSource
    {
        public TaskCompletionSource Opening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken)
        {
            var (content, length) = await files.OpenAsync(url, cancellationToken);
            await using (content)
            {
                Opening.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return (content, length);
            }
        }
    }

    /// <summary>A package installer that waits until it is cancelled, its start signalled.</summary>
    private sealed class HeldPackages : IPackageInstaller
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task InstallAsync(string python, string list, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }
}
