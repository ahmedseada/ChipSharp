using System.Diagnostics;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// What Fat wrote, checked by tools that are not its own: an image it changed (new files in pieces, an append past
/// clusters, a cut, directories in directories, deletes with a long name, the root grown) goes through
/// FatImages/check-image.sh, which runs fatimg.py's own parser and structural check, fsck.fat 4.2 (-n), mtools 4.0.50,
/// pyfatfs 1.1.0 and 7-Zip 26.06 over it, and compares the tree three of them read with the tree it should hold: the
/// image's tree before, as 7-Zip extracts it, with the same changes made on the PC. Skipped, with the reason, where the
/// tools are not installed (FatImages/make-images.sh's list; D:\Tools, or the folder CHIPSHARP_FAT_TOOLS names).
/// </summary>
public sealed class FatToolTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [FatToolsTheory]
    [InlineData("fat16-super.img")]
    [InlineData("fat16-mbr.img")]
    [InlineData("fat16-mformat.img")]
    [InlineData("fat32-mbr.img")]
    [InlineData("fat32-frag.img")]
    [InlineData("fat32-fsinfo-bad.img")]
    [InlineData("fat12-floppy.img")]
    [InlineData("fat12-frag.img")]
    public void An_image_Fat_wrote_passes_fsck_fat_and_mtools_7zip_and_pyfatfs_read_the_tree_it_should_hold(string name)
    {
        Directory.CreateDirectory(_scratch);
        var device = FatImageDevice.Of(name);
        string before = Path.Combine(_scratch, "before.img");
        File.WriteAllBytes(before, device.Image);
        string expected = Path.Combine(_scratch, "expected");
        Run(FatTools.SevenZip, $"x -y \"-o{expected}\" \"{before}\"", out _);

        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount());
        disk.Time = Fat.Stamp(2026, 11, 29, 12, 34, 56);
        uint cluster = disk.ClusterBytes;

        // a new file, written in pieces
        var data = FatImageTests.Pattern((int)(3 * cluster + 77), 11);
        Assert.True(disk.Create("NEW.BIN", out var file));
        for (int at = 0; at < data.Length; at += 300)
        {
            int piece = Math.Min(300, data.Length - at);
            Assert.Equal(piece, disk.Write(ref file, data.AsSpan(at, piece)));
        }

        Assert.True(disk.Close(ref file));
        File.WriteAllBytes(Path.Combine(expected, "NEW.BIN"), data);

        // lines added to a log in a subdirectory, flushed now and then, past a cluster or more
        Assert.True(disk.Append("DATA/LOGS/LOG1.TXT", out var log));
        var lines = new StringBuilder();
        for (int line = 21; line <= 200; line++)
        {
            string entry = $"log line {line}\r\n";
            lines.Append(entry);
            Assert.Equal(entry.Length, disk.Write(ref log, Encoding.ASCII.GetBytes(entry)));
            if (line % 50 == 0)
            {
                Assert.True(disk.Flush(ref log));
            }
        }

        Assert.True(disk.Close(ref log));
        File.AppendAllText(Path.Combine(expected, "DATA", "LOGS", "LOG1.TXT"), lines.ToString(), Encoding.ASCII);

        // a file cut and written again, two deleted (one with a long name, one empty)
        Assert.True(disk.Create("PATTERN.BIN", out var cut));
        Assert.Equal(100, disk.Write(ref cut, FatImageTests.Pattern(100, 9)));
        Assert.True(disk.Close(ref cut));
        File.WriteAllBytes(Path.Combine(expected, "PATTERN.BIN"), FatImageTests.Pattern(100, 9));
        Assert.True(disk.Delete("LONGFI~1.TXT"));
        File.Delete(Path.Combine(expected, "Long file name.txt"));
        Assert.True(disk.Delete("EMPTY.TXT"));
        File.Delete(Path.Combine(expected, "EMPTY.TXT"));

        // directories in directories, a file in the deepest, an empty one
        Assert.True(disk.CreateDirectory("NEWDIR"));
        Assert.True(disk.CreateDirectory("NEWDIR/SUB"));
        Assert.True(disk.CreateDirectory("DATA/EMPTY"));
        Assert.True(disk.Create("NEWDIR/SUB/IN.TXT", out var inside));
        Assert.Equal(6, disk.Write(ref inside, "inside"u8));
        Assert.True(disk.Close(ref inside));
        Directory.CreateDirectory(Path.Combine(expected, "NEWDIR", "SUB"));
        Directory.CreateDirectory(Path.Combine(expected, "DATA", "EMPTY"));
        File.WriteAllText(Path.Combine(expected, "NEWDIR", "SUB", "IN.TXT"), "inside");

        // enough files for FAT32's root to grow by a cluster or more
        for (int i = 0; i < 30; i++)
        {
            Assert.True(disk.Create($"R{i:D2}.TXT", out var small), $"{i}: {disk.Error}");
            Assert.Equal(3, disk.Write(ref small, Encoding.ASCII.GetBytes($"{i:D3}")));
            Assert.True(disk.Close(ref small));
            File.WriteAllText(Path.Combine(expected, $"R{i:D2}.TXT"), $"{i:D3}");
        }

        FatImageTests.Whole(device);
        string after = Path.Combine(_scratch, "after.img");
        File.WriteAllBytes(after, device.Image);
        int exit = Run(FatTools.Bash, $"\"{Slashed(Path.Combine(FatImageDevice.Folder, "check-image.sh"))}\" " +
            $"\"{Slashed(after)}\" \"{Slashed(expected)}\"", out string text);
        output.WriteLine(text);
        Assert.True(exit == 0 && text.Contains("CHECK-IMAGE: PASS", StringComparison.Ordinal), text);
        Assert.Contains("CLEAN", text, StringComparison.Ordinal);
        Assert.Equal(3, text.Split("MATCH").Length - 1);
    }

    private static string Slashed(string path) => path.Replace('\\', '/');

    private int Run(string program, string arguments, out string text)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _scratch,
        };
        start.Environment["FAT_TOOLS"] = Slashed(FatTools.Folder);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        text = process.StandardOutput.ReadToEnd() + errors.Result;
        process.WaitForExit();
        return process.ExitCode;
    }
}

/// <summary>Where the FAT tools are (D:\Tools, or the folder CHIPSHARP_FAT_TOOLS names), and why a test cannot use them.</summary>
internal static class FatTools
{
    public static string Folder { get; } = Environment.GetEnvironmentVariable("CHIPSHARP_FAT_TOOLS") is { Length: > 0 } folder
        ? folder
        : @"D:\Tools";

    public static string SevenZip => Path.Combine(Folder, "7zip", "7z.exe");

    /// <summary>Git's bash, which check-image.sh runs in (CHIPSHARP_BASH, or Git for Windows' own).</summary>
    public static string Bash { get; } = Environment.GetEnvironmentVariable("CHIPSHARP_BASH") is { Length: > 0 } bash
        ? bash
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");

    /// <summary>Null when every tool is there; otherwise why not.</summary>
    public static readonly Lazy<string?> Missing = new(() =>
    {
        string[] tools =
        [
            Path.Combine(Folder, "dosfstools", "usr", "bin", "fsck.fat.exe"), Path.Combine(Folder, "mtools", "bin", "mcopy.exe"),
            SevenZip, Path.Combine(Folder, "pyfatfs", "Scripts", "python.exe"), Bash,
        ];
        return tools.FirstOrDefault(tool => !File.Exists(tool)) is { } missing
            ? $"{missing} is not there: the FAT tools (fsck.fat, mtools, 7-Zip, pyfatfs; FatImages/make-images.sh and " +
              "check-image.sh) go in D:\\Tools or the folder CHIPSHARP_FAT_TOOLS names, and Git's bash in CHIPSHARP_BASH."
            : null;
    });
}

/// <summary>A test that runs the FAT tools; skipped, with the reason, where they are not installed.</summary>
public sealed class FatToolsTheoryAttribute : TheoryAttribute
{
    public FatToolsTheoryAttribute()
    {
        if (FatTools.Missing.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
