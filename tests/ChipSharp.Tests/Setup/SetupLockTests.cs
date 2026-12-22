using ChipSharp.Abstractions;
using ChipSharp.Setup;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// chipsharp setup runs at once on one tools folder (F1 (a)) and the per-tool work folder (W6d): one run holds a tool's
/// lock, &lt;root&gt;\.setup\&lt;id&gt;-&lt;version&gt;.lock, from its download to its installed.json, while another waits
/// and then finds it installed, or installs it itself when the first failed; a lock file nobody holds does not block; a
/// tools folder that cannot be written is an error that says what to do; a tool being replaced loses its installed.json
/// first; and what a stopped run left in &lt;root&gt;\.setup\&lt;id&gt;-&lt;version&gt; is taken when whole and cleared when
/// not. Two installers in one process stand for two chipsharp setup runs (the lock is a file opened for this process alone,
/// as for any other), on downloads served from this computer, one held back until the test lets it go.
/// </summary>
public sealed class SetupLockTests : IDisposable
{
    private readonly SetupScratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public async Task Two_runs_on_one_folder_download_once_and_both_succeed_the_second_saying_it_waited()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var source = new HeldDownloads(_scratch.Source);
        List<string> first = [], second = [];
        var one = new ToolInstaller(_scratch.Root, manifest, source) { Line = Locked(first) };
        var two = new ToolInstaller(_scratch.Root, manifest, source) { Line = Locked(second) };

        var running = one.InstallAsync(manifest["tool"]);
        await source.Opening.Task.WaitAsync(TimeSpan.FromSeconds(30));   // the first run holds the lock, mid-download
        var waiting = two.InstallAsync(manifest["tool"]);
        await WaitFor(() => Snapshot(second).Count > 0);
        source.Release.SetResult();
        var (a, b) = (await running, await waiting);

        var folder = Path.Combine(_scratch.Root, "tool-1.0");
        Assert.Equal(a, b);
        Assert.Equal(folder, a.Folder);
        Assert.Single(_scratch.Source.Opened);   // one download
        Assert.Equal(["tool 1.0: another chipsharp setup is installing it; waiting for it to finish",
            $"tool 1.0: installed in {folder} by another chipsharp setup"], second);
        Assert.Equal($"tool 1.0: installed in {folder}", first[^1]);
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, ToolInstaller.WorkFolder)));   // lock and work folder gone
    }

    [Fact]
    public async Task When_the_first_run_fails_its_SHA_256_the_waiting_one_installs_the_tool_itself()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var source = new HeldDownloads(_scratch.Source) { SpoilFirst = true };
        List<string> second = [];
        var one = new ToolInstaller(_scratch.Root, manifest, source);
        var two = new ToolInstaller(_scratch.Root, manifest, source) { Line = Locked(second) };

        var failing = one.InstallAsync(manifest["tool"]);
        await source.Opening.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var waiting = two.InstallAsync(manifest["tool"]);
        await WaitFor(() => Snapshot(second).Count > 0);
        source.Release.SetResult();

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => failing);
        Assert.Contains("SHA-256", error.Message, StringComparison.Ordinal);
        var installed = await waiting;
        Assert.Equal(Path.Combine(_scratch.Root, "tool-1.0"), installed.Folder);
        Assert.Equal("the tool", File.ReadAllText(installed.Program));
        Assert.Equal(2, _scratch.Source.Opened.Count);   // the second run downloaded it again
        Assert.Equal("tool 1.0: another chipsharp setup is installing it; waiting for it to finish", second[0]);
        Assert.Contains("tool 1.0: downloading https://downloads.test/tool.zip", second[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lock_file_nobody_holds_does_not_block_and_goes_with_the_work_folder()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var setup = Path.Combine(_scratch.Root, ToolInstaller.WorkFolder);
        Directory.CreateDirectory(setup);
        File.WriteAllText(Path.Combine(setup, "tool-1.0.lock"), "");   // left by a run that was killed
        List<string> lines = [];

        var installed = await _scratch.Installer(manifest, lines).InstallAsync(manifest["tool"]);

        Assert.Equal(Path.Combine(_scratch.Root, "tool-1.0"), installed.Folder);
        Assert.DoesNotContain(lines, line => line.Contains("waiting", StringComparison.Ordinal));
        Assert.False(Directory.Exists(setup));
    }

    [Fact]
    public async Task A_tools_folder_that_cannot_be_written_is_an_error_that_says_what_to_do()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        // the tools folder's path goes through a file: no folder can be made there
        var file = Path.Combine(_scratch.Folder, "a-file");
        File.WriteAllText(file, "");
        var root = Path.Combine(file, "tools");

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            new ToolInstaller(root, manifest, _scratch.Source).InstallAsync(manifest["tool"]));

        Assert.StartsWith($"A tool (tool 1.0) cannot be installed: the tools folder {root} cannot be written (", error.Message,
            StringComparison.Ordinal);
        Assert.EndsWith("). Give another folder with --tools-dir, or set CHIPSHARP_TOOLS.", error.Message, StringComparison.Ordinal);
        Assert.Empty(_scratch.Source.Opened);
    }

    [Fact]
    public async Task A_tool_being_replaced_loses_its_installed_json_first_so_a_half_deleted_copy_never_counts()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the new tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        // the list's version installed from another download (its SHA-256 is 0...0): replaced
        SetupScratch.Installed(_scratch.Root, "tool", "1.0", "tool.exe");
        var folder = Path.Combine(_scratch.Root, "tool-1.0");
        var installer = _scratch.Installer(manifest, []);
        Assert.Null(installer.Installed(manifest["tool"]));

        // a file of the old copy held open (a program still running): the folder cannot go
        var held = Path.Combine(folder, "running.dll");
        File.WriteAllText(held, "");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => installer.InstallAsync(manifest["tool"]));

            Assert.False(File.Exists(Path.Combine(folder, InstalledTools.InfoFile)));   // gone first
            Assert.True(File.Exists(held));
            Assert.Null(installer.Installed(manifest["tool"]));
            Assert.Null(InstalledTools.FindIn(_scratch.Root, "tool"));
        }

        // let go, the next run replaces it
        var installed = await installer.InstallAsync(manifest["tool"]);
        Assert.Equal("the new tool", File.ReadAllText(installed.Program));
        Assert.False(File.Exists(held));
    }

    [Fact]
    public async Task A_stopped_runs_whole_download_in_the_tools_work_folder_is_taken_and_not_downloaded_again()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var work = Path.Combine(_scratch.Root, ToolInstaller.WorkFolder, "tool-1.0");
        Directory.CreateDirectory(Path.Combine(work, "unpacked0"));
        File.Copy(zip, Path.Combine(work, "download0.zip"));
        File.WriteAllText(Path.Combine(work, "unpacked0", "half.txt"), "");
        List<string> lines = [];

        var installed = await _scratch.Installer(manifest, lines).InstallAsync(manifest["tool"]);

        Assert.Equal("the tool", File.ReadAllText(installed.Program));
        Assert.Empty(_scratch.Source.Opened);
        Assert.Equal("tool 1.0: taking the download of https://downloads.test/tool.zip a stopped chipsharp setup left (its size " +
            "and SHA-256 checked)", lines[0]);
        Assert.Equal(["installed.json", "tool.exe"], SetupScratch.Files(installed.Folder));   // nothing of the half unpacking
        Assert.False(Directory.Exists(Path.Combine(_scratch.Root, ToolInstaller.WorkFolder)));
    }

    [Fact]
    public async Task A_stopped_runs_half_download_is_cleared_and_the_tool_downloaded_whole()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var work = Path.Combine(_scratch.Root, ToolInstaller.WorkFolder, "tool-1.0");
        Directory.CreateDirectory(work);
        var bytes = File.ReadAllBytes(zip);
        File.WriteAllBytes(Path.Combine(work, "download0.zip"), bytes[..(bytes.Length / 2)]);
        List<string> lines = [];

        var installed = await _scratch.Installer(manifest, lines).InstallAsync(manifest["tool"]);

        Assert.Equal("the tool", File.ReadAllText(installed.Program));
        Assert.Single(_scratch.Source.Opened);
        Assert.Equal($"tool 1.0: cleared what a stopped chipsharp setup left in {work}", lines[0]);
        Assert.StartsWith("tool 1.0: downloading https://downloads.test/tool.zip", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_tools_work_folder_goes_when_no_run_holds_its_lock_and_stays_while_one_does()
    {
        var zip = _scratch.Zip("tool.zip", ("tool.exe", "the tool"));
        var manifest = _scratch.Manifest(("tool", SetupScratch.Tool("A tool", "1.0", "tool.exe", _scratch.Download(zip, "zip"))));
        var setup = Path.Combine(_scratch.Root, ToolInstaller.WorkFolder);
        var free = Path.Combine(setup, "other-2.0");
        var busy = Path.Combine(setup, "busy-3.0");
        var older = Path.Combine(setup, "abcdefgh.xyz");    // an older ChipSharp's random name, not written for two hours
        var recent = Path.Combine(setup, "ijklmnop.qrs");   // and one written just now
        foreach (var folder in new[] { free, busy, older, recent })
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "left.txt"), "");
        }

        var twoHoursAgo = DateTime.UtcNow.AddHours(-2);
        File.SetLastWriteTimeUtc(Path.Combine(older, "left.txt"), twoHoursAgo);
        Directory.SetLastWriteTimeUtc(older, twoHoursAgo);
        using (new FileStream(Path.Combine(setup, "busy-3.0.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            await _scratch.Installer(manifest, []).InstallAsync(manifest["tool"]);

            Assert.False(Directory.Exists(free));
            Assert.True(Directory.Exists(busy));
            Assert.False(Directory.Exists(older));
            Assert.True(Directory.Exists(recent));
        }
    }

    // ---- helpers ----

    private static Action<string> Locked(List<string> lines) => line =>
    {
        lock (lines)
        {
            lines.Add(line);
        }
    };

    private static List<string> Snapshot(List<string> lines)
    {
        lock (lines)
        {
            return [.. lines];
        }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(20);
        }
    }

    /// <summary>
    /// The scratch's downloads, the first held back: its opening is signalled (<see cref="Opening"/>) and its bytes come
    /// only once <see cref="Release"/> is set, as a slow download's; with <see cref="SpoilFirst"/> they are not the file's.
    /// </summary>
    private sealed class HeldDownloads(FakeDownloads files) : IDownloadSource
    {
        private int _opened;

        public TaskCompletionSource Opening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool SpoilFirst { get; init; }

        public async Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken)
        {
            var (content, length) = await files.OpenAsync(url, cancellationToken);
            if (Interlocked.Increment(ref _opened) != 1)
            {
                return (content, length);
            }

            Opening.SetResult();
            await Release.Task.WaitAsync(cancellationToken);
            if (!SpoilFirst)
            {
                return (content, length);
            }

            var bytes = new byte[length!.Value];
            await content.DisposeAsync();
            return (new MemoryStream(bytes), bytes.Length);   // as long, but not the file: its SHA-256 differs
        }
    }
}
