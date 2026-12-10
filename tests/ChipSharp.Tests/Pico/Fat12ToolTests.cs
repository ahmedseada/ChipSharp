using System.Diagnostics;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// What Format made and Fat wrote, checked by tools that are not its own, as <see cref="FatToolTests"/> checks the
/// images Fat changed: a volume formatted by Fat (FAT12 of 8 KB to 2 MB, FAT16 of 4 MB) with files written in pieces
/// across clusters, a log appended to in a directory, a file cut and one deleted goes through FatImages/check-image.sh:
/// fatimg.py's own parser and structural check, fsck.fat 4.2 (-n), mtools 4.0.50, pyfatfs 1.1.0 and 7-Zip 26.06, three
/// of whose trees must be the tree the test wrote. And a FAT12 volume mkfs.fat made (two FATs, 224 root entries, the
/// shape of a 1.44 MB floppy) with files mtools put there, which Fat reads to the byte and writes to, the tools then
/// finding it whole. Skipped, with the reason, where the tools are not installed.
/// </summary>
public sealed class Fat12ToolTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [FatToolsTheory]
    [InlineData(16)]                // 8 KB: 13 clusters
    [InlineData(64)]                // 32 KB: 61
    [InlineData(1024)]              // 512 KB: 1012, the FAT across three blocks
    [InlineData(4096)]              // 2 MB: 4051, FAT12's largest of a block a cluster
    [InlineData(8192)]              // 4 MB: FAT16
    public void A_volume_Format_made_and_Fat_wrote_passes_fsck_fat_and_mtools_7zip_and_pyfatfs_read_its_tree(int blocks)
    {
        string expected = Path.Combine(_scratch, "expected");
        Directory.CreateDirectory(expected);
        var device = new FatImageDevice(new byte[blocks * 512]);
        var disk = new Fat<FatImageDevice>(device, new byte[512]) { Time = Fat.Stamp(2026, 12, 10, 12, 34, 56) };
        Assert.True(disk.Format(), disk.Error.ToString());
        uint cluster = disk.ClusterBytes;

        // a file of a third of the volume, written in pieces of 300 bytes
        var data = FatImageTests.Pattern((int)(disk.Clusters / 3 * cluster + 77), 11);
        Write(ref disk, "BIG.BIN", data);
        File.WriteAllBytes(Path.Combine(expected, "BIG.BIN"), data);

        // a log in a directory, appended to line by line, flushed now and then, past a cluster
        Assert.True(disk.CreateDirectory("DATA"));
        Directory.CreateDirectory(Path.Combine(expected, "DATA"));
        var lines = new StringBuilder();
        for (int line = 1; line <= 45; line++)
        {
            Assert.True(disk.Append("DATA/LOG.TXT", out var log), disk.Error.ToString());
            string text = $"log line {line}\r\n";
            lines.Append(text);
            Assert.Equal(text.Length, disk.Write(ref log, Encoding.ASCII.GetBytes(text)));
            Assert.True(disk.Close(ref log));
        }

        File.WriteAllText(Path.Combine(expected, "DATA", "LOG.TXT"), lines.ToString(), Encoding.ASCII);

        // a file written, then cut and written again; one written and deleted; an empty one
        Write(ref disk, "CUT.BIN", FatImageTests.Pattern((int)cluster + 1, 3));
        Write(ref disk, "CUT.BIN", FatImageTests.Pattern(10, 4));
        File.WriteAllBytes(Path.Combine(expected, "CUT.BIN"), FatImageTests.Pattern(10, 4));
        Write(ref disk, "TEMP.BIN", FatImageTests.Pattern(2 * (int)cluster, 5));
        Assert.True(disk.Delete("TEMP.BIN"));
        Assert.True(disk.Create("EMPTY.TXT", out var empty));
        Assert.True(disk.Close(ref empty));
        File.WriteAllBytes(Path.Combine(expected, "EMPTY.TXT"), []);

        Check(device, expected);
    }

    [FatToolsFact]
    public void A_FAT12_volume_mkfs_fat_made_with_files_mtools_put_there_reads_to_the_byte_and_takes_writes()
    {
        // a 1.44 MB floppy's shape: 2 FATs of 9 blocks, 224 root entries, 2847 clusters of a block
        string image = Path.Combine(_scratch, "floppy.img");
        string content = Path.Combine(_scratch, "content");
        Directory.CreateDirectory(Path.Combine(content, "SUB"));
        var files = new Dictionary<string, byte[]>
        {
            ["HELLO.TXT"] = "Hello, FAT12!\r\n"u8.ToArray(),
            ["SPAN.BIN"] = FatImageTests.Pattern(400 * 512 + 3, 1),       // clusters 2 to 402: across entry 341
            ["SUB/MORE.BIN"] = FatImageTests.Pattern(350 * 512, 2),       // and 682
            ["SUB/ONE.TXT"] = "1"u8.ToArray(),
        };
        foreach (var (path, bytes) in files)
        {
            File.WriteAllBytes(Path.Combine(content, path), bytes);
        }

        Assert.True(0 == Tool(Path.Combine(FatTools.Folder, "dosfstools", "usr", "bin", "mkfs.fat.exe"),
            $"-C -F 12 -S 512 -s 1 -f 2 -r 224 -n FLOPPY --invariant -i C5A71201 \"{image}\" 1440", out string made), made);
        string mtools = Path.Combine(FatTools.Folder, "mtools", "bin");
        Assert.True(0 == Tool(Path.Combine(mtools, "mmd.exe"), $"-i \"{image}\" ::/SUB", out string text), text);
        foreach (string path in files.Keys)
        {
            Assert.True(0 == Tool(Path.Combine(mtools, "mcopy.exe"),
                $"-i \"{image}\" \"{Path.Combine(content, path)}\" ::/{path}", out text), text);
        }

        var device = new FatImageDevice(File.ReadAllBytes(image));
        var disk = new Fat<FatImageDevice>(device, new byte[512]);
        Assert.True(disk.Mount(), disk.Error.ToString());
        Assert.Equal((FatType.Fat12, 2847u, 512u), (disk.Type, disk.Clusters, disk.ClusterBytes));
        foreach (var (path, bytes) in files)
        {
            Assert.Equal(bytes, FatImageTests.ReadAll(ref disk, path, 1000));
        }

        Assert.Equal((uint)FatImageTests.Whole(device).FreeClusters(), disk.FreeClusters());
        Assert.Equal(0, device.Counts.Writes);

        // writes: a line added, a file new, one deleted: both FATs kept the same
        Assert.True(disk.Append("HELLO.TXT", out var hello));
        Assert.Equal(6, disk.Write(ref hello, "again\n"u8));
        Assert.True(disk.Close(ref hello));
        Write(ref disk, "SUB/NEW.BIN", FatImageTests.Pattern(5000, 7));
        Assert.True(disk.Delete("SPAN.BIN"));
        File.AppendAllText(Path.Combine(content, "HELLO.TXT"), "again\n");
        File.WriteAllBytes(Path.Combine(content, "SUB", "NEW.BIN"), FatImageTests.Pattern(5000, 7));
        File.Delete(Path.Combine(content, "SPAN.BIN"));

        Check(device, content);
    }

    /// <summary>Creates (or cuts) <paramref name="path"/> and writes <paramref name="data"/> to it in pieces of 300 bytes.</summary>
    private static void Write(ref Fat<FatImageDevice> disk, string path, byte[] data)
    {
        Assert.True(disk.Create(path, out var file), $"{path}: {disk.Error}");
        for (int at = 0; at < data.Length; at += 300)
        {
            int piece = Math.Min(300, data.Length - at);
            Assert.Equal(piece, disk.Write(ref file, data.AsSpan(at, piece)));
        }

        Assert.True(disk.Close(ref file), $"{path}: {disk.Error}");
    }

    /// <summary>The device's image whole by FatImageView, then through check-image.sh against <paramref name="expected"/>.</summary>
    private void Check(FatImageDevice device, string expected)
    {
        FatImageTests.Whole(device);
        string after = Path.Combine(_scratch, "after.img");
        File.WriteAllBytes(after, device.Image);
        int exit = Tool(FatTools.Bash, $"\"{Slashed(Path.Combine(FatImageDevice.Folder, "check-image.sh"))}\" " +
            $"\"{Slashed(after)}\" \"{Slashed(expected)}\"", out string text);
        output.WriteLine(text);
        Assert.True(exit == 0 && text.Contains("CHECK-IMAGE: PASS", StringComparison.Ordinal), text);
        Assert.Contains("CLEAN", text, StringComparison.Ordinal);
        Assert.Equal(3, text.Split("MATCH").Length - 1);
    }

    private static string Slashed(string path) => path.Replace('\\', '/');

    private int Tool(string program, string arguments, out string text)
    {
        Directory.CreateDirectory(_scratch);
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _scratch,
        };
        start.Environment["FAT_TOOLS"] = Slashed(FatTools.Folder);
        start.Environment["MTOOLS_SKIP_CHECK"] = "1";
        start.Environment["MSYS_NO_PATHCONV"] = "1";
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        text = process.StandardOutput.ReadToEnd() + errors.Result;
        process.WaitForExit();
        return process.ExitCode;
    }
}

/// <summary>A test that runs the FAT tools; skipped, with the reason, where they are not installed.</summary>
public sealed class FatToolsFactAttribute : FactAttribute
{
    public FatToolsFactAttribute()
    {
        if (FatTools.Missing.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
