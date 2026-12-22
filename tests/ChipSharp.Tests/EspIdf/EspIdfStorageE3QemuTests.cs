using ChipSharp.Build;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Wi-Fi wave 2's piece E3 built and booted in Espressif's QEMU with the network over its OpenCores Ethernet card: a
/// Wi-Fi program's Storage, Settings and StorageBlocks on the partition "storage" keep their bytes across a restart (two
/// runs on one flash file) on the ESP32-S3-DevKitC-1; on the S3 N16R8 the managed heap is a block of its octal PSRAM
/// (some 7.5 MB, more than the internal RAM has), and Storage takes the program's bytes from objects there. What needs no
/// tool is EspIdfStorageE3Tests'.
/// </summary>
public sealed class EspIdfStorageE3QemuTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>E3's StoreProbe: Storage's area and checks, a write of 300 bytes across a sector, Settings, StorageBlocks.</summary>
    private const string StoreProbe = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 3000) + " " + Wifi.Address);
        Console.WriteLine("size " + Storage.Size + " erase " + Storage.EraseSize + " write " + Storage.WriteSize);
        Span<byte> head = stackalloc byte[8];
        Console.WriteLine("read " + Storage.Read(0, head));
        var runs = head[0] == Storage.Erased ? 1 : head[0] + 1;
        Console.WriteLine("erase " + Storage.Erase(0, Storage.EraseSize));
        head[0] = (byte)runs;
        head[1] = 90;
        Console.WriteLine("write " + Storage.Write(0, head) + " run " + runs);
        Span<byte> again = stackalloc byte[8];
        Storage.Read(0, again);
        Console.WriteLine("back " + again[0] + " " + again[1] + " " + again[2]);
        Console.WriteLine("rewrite " + Storage.Write(0, head)); // not erased: false
        var odd = new byte[300];
        for (var i = 0; i < odd.Length; i++) odd[i] = (byte)(i * 7);
        Console.WriteLine("erase2 " + Storage.Erase(4096, 8192));
        Console.WriteLine("write300 " + Storage.Write(4096 + 250, odd));
        var back = new byte[300];
        Storage.Read(4096 + 250, back);
        var same = true;
        for (var i = 0; i < odd.Length; i++) same &= back[i] == odd[i];
        Console.WriteLine("same300 " + same);
        const int Boots = 1;
        var boots = Settings.GetInt(Boots) + 1;
        Console.WriteLine("settings " + Settings.SetInt(Boots, boots) + " boots " + boots + " got " + Settings.GetInt(Boots));
        var blocks = new StorageBlocks(16);
        Span<byte> block = stackalloc byte[512];
        blocks.ReadBlock(3, block);
        var stamp = block[0] == Storage.Erased || block[0] == 0 ? 1 : block[0] + 1;
        block.Fill((byte)stamp);
        Console.WriteLine("blocks " + blocks.BlockCount + " write " + blocks.WriteBlock(3, block) + " flush " + blocks.Flush() + " stamp " + stamp);
        blocks.ReadBlock(3, block);
        Console.WriteLine("block3 " + block[0] + " " + block[511]);
        Console.WriteLine("done");
        """;

    /// <summary>
    /// Two runs of the StoreProbe on one flash file: the first finds the area erased (6592 KB of it, erased a sector at a
    /// time, written a byte at a time), writes run 1, the boot count 1 and block stamp 1; the second, from the flash the
    /// first left, reads them and writes 2 of each. The bytes are where the partition table says: the run count at
    /// 0x190000, Settings' unit ("CSet") at the area's end, 0x7FE000.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public async Task Storage_Settings_and_StorageBlocks_keep_their_bytes_across_a_restart_in_a_Wifi_program()
    {
        var build = EspIdfTestBuild.Build(StoreProbe, Path.Combine(_scratch, "store"), "openeth", "StoreProbe",
            libraries: [PicoBuild.ComponentsAssembly]);
        var (one, two, flash) = await RunTwiceAsync(EspIdfTestBuild.Options(build));

        Assert.True(one.Stop == QemuStop.Finished, one.ToString());
        Assert.True(two.Stop == QemuStop.Finished, two.ToString());
        Assert.Equal(
            [
                "wifi True 10.0.2.15", "size 6750208 erase 4096 write 1", "read True", "erase True", "write True run 1", "back 1 90 255",
                "rewrite False", "erase2 True", "write300 True", "same300 True", "settings True boots 1 got 1",
                "blocks 16 write True flush True stamp 1", "block3 1 1", "done",
            ],
            Program(one));
        Assert.Equal(
            [
                "wifi True 10.0.2.15", "size 6750208 erase 4096 write 1", "read True", "erase True", "write True run 2", "back 2 90 255",
                "rewrite False", "erase2 True", "write300 True", "same300 True", "settings True boots 2 got 2",
                "blocks 16 write True flush True stamp 2", "block3 2 2", "done",
            ],
            Program(two));

        Assert.Equal(8 * 1024 * 1024, flash.Length);
        Assert.Equal([2, 90], flash[0x190000..0x190002]);
        Assert.Equal("CSet"u8.ToArray(), flash[0x7FE000..0x7FE004]);
    }

    /// <summary>The same on the ESP32-DevKitC (QEMU's esp32 machine, 4 MB of flash): 2496 KB of Storage, Settings at 0x3FE000.</summary>
    [EspIdfFact]
    [RunsLong]
    public async Task On_the_ESP32_Storage_Settings_and_StorageBlocks_keep_their_bytes_across_a_restart_in_a_Wifi_program()
    {
        var build = EspIdfEsp32.Build(StoreProbe, Path.Combine(_scratch, "store32"), EspIdfEsp32.DevKitC, "openeth", "StoreProbe",
            [PicoBuild.ComponentsAssembly]);
        var (one, two, flash) = await RunTwiceAsync(EspIdfEsp32.Options(build));

        Assert.True(one.Stop == QemuStop.Finished, one.ToString());
        Assert.True(two.Stop == QemuStop.Finished, two.ToString());
        Assert.Equal(["wifi True 10.0.2.15", "size 2555904 erase 4096 write 1", "read True", "erase True", "write True run 1"],
            Program(one).Take(5));
        Assert.Contains("settings True boots 1 got 1", Program(one));
        Assert.Equal(["wifi True 10.0.2.15", "size 2555904 erase 4096 write 1", "read True", "erase True", "write True run 2",
            "back 2 90 255"], Program(two).Take(6));
        Assert.Contains("settings True boots 2 got 2", Program(two));
        Assert.Contains("block3 2 2", Program(two));
        Assert.Equal(4 * 1024 * 1024, flash.Length);
        Assert.Equal([2, 90], flash[0x190000..0x190002]);
        Assert.Equal("CSet"u8.ToArray(), flash[0x3FE000..0x3FE004]);
    }

    /// <summary>Two runs of <paramref name="options"/>, the second on the flash file the first left: both runs and that flash.</summary>
    private async Task<(QemuRun One, QemuRun Two, byte[] Flash)> RunTwiceAsync(QemuOptions options)
    {
        var first = Path.Combine(_scratch, "run1-" + Guid.NewGuid().ToString("N"));
        var second = Path.Combine(_scratch, "run2-" + Guid.NewGuid().ToString("N"));
        var one = await EspQemu.RunAsync(options with { Folder = first });
        output.WriteLine(one.ToString());
        var two = await EspQemu.RunAsync(options with { Flash = Path.Combine(first, "flash.bin"), Folder = second });
        output.WriteLine(two.ToString());
        return (one, two, File.ReadAllBytes(Path.Combine(second, "flash.bin")));
    }

    /// <summary>
    /// On the S3 N16R8 (its 16 MB of flash, its 8 MB octal PSRAM: QEMU's -m 8M with the octal flag) the heap is a block of
    /// the PSRAM, some 7.5 MB, so the program keeps 4 MB of objects that no internal RAM holds; Storage writes and reads
    /// the program's bytes from such objects, on the board's 14784 KB partition.
    /// </summary>
    [EspIdfFact]
    [RunsLong]
    public async Task On_the_S3_N16R8_the_heap_is_in_the_PSRAM_and_Storage_takes_bytes_from_objects_there()
    {
        const string Board = "esp32s3-n16r8-openeth";
        var folder = Path.Combine(_scratch, "n16r8");
        var targets = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            (Board, """{ "inherits": "esp32s3-n16r8", "capabilities": { "wifi": true }, "espIdf": { "network": "openeth" } }"""));
        var dll = Path.Combine(folder, "PsramHeap.dll");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using System;
            using System.Collections.Generic;
            using ChipSharp.Hardware;

            Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 3000));
            Console.WriteLine("heap " + Memory.HeapSize + " size " + Storage.Size);
            var keep = new List<byte[]>();
            var data = new byte[5000];
            var back = new byte[5000];
            keep.Add(data);
            keep.Add(back);
            for (var i = 0; i < data.Length; i++) data[i] = (byte)(i * 13 + 7);
            var offset = 3 * Storage.EraseSize;
            Console.WriteLine("erase " + Storage.Erase(offset, 2 * Storage.EraseSize));
            Console.WriteLine("write " + Storage.Write(offset + 100, data));
            Console.WriteLine("read " + Storage.Read(offset + 100, back));
            var same = true;
            for (var i = 0; i < data.Length; i++) same &= back[i] == data[i];
            Console.WriteLine("same " + same);
            for (var i = 0; i < 256; i++)
            {
                var block = new byte[16 * 1024];
                block[0] = 1;
                keep.Add(block);
            }

            Console.WriteLine("kept " + (keep.Count - 2) * 16 + " KB");
            Console.WriteLine("done");
            """], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "PsramHeap"));
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = Board,
            TargetsFolder = targets,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });
        output.WriteLine(build.Memory.ToString());

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build) with { PsramMegabytes = 8, PsramOctal = true });
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = Program(run);
        Assert.Equal("wifi True", lines[0]);
        var heap = lines[1].Split(' ');
        Assert.Equal(("heap", "size", "15138816"), (heap[0], heap[2], heap[3]));
        Assert.InRange(long.Parse(heap[1], System.Globalization.CultureInfo.InvariantCulture), 7L * 1024 * 1024, 8L * 1024 * 1024);
        Assert.Equal(["erase True", "write True", "read True", "same True", "kept 4096 KB", "done"], lines[2..]);
        Assert.EndsWith("the managed heap in the PSRAM (up to 8192 KB)", build.Memory.Text, StringComparison.Ordinal);
    }

    /// <summary>The program's lines (from its first, "wifi ..."), without ESP-IDF's own log lines.</summary>
    private static List<string> Program(QemuRun run)
    {
        var all = System.Text.Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("wifi ", StringComparison.Ordinal);
        Assert.True(start >= 0, $"the program's first line is not on UART0:\n{run}");
        return [.. all[start..].Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(line, @"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) "))];
    }
}
