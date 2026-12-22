using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Wi-Fi wave 2's piece E3, what needs no tool: a program that uses Wifi on the ESP32-S3 and ESP32 boards has Storage
/// (with Settings and StorageBlocks, on the partition table's data partition "storage" from the end of a 1.5 MB app
/// partition to the end of the flash), ConsolePort, and on the S3 N16R8 and the ESP32-CAM the managed heap in the PSRAM:
/// chipsharp check lets them in (ExternalFlash stays refused, as without Wifi), the partition table and the reports say
/// where they are, and the ESP-IDF target, its glue, components, sdkconfig and header have what they need. The builds and
/// QEMU runs are EspIdfStorageE3QemuTests'.
/// </summary>
public sealed partial class EspIdfStorageE3Tests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>What a Wi-Fi program uses of piece E3, by kind: a statement of each member the coverage list names.</summary>
    private static readonly (string Kind, string Statement)[] KindStatements =
    [
        ("Storage", "Span<byte> b = stackalloc byte[4]; Console.WriteLine(Storage.Size + Storage.EraseSize + Storage.WriteSize); " +
            "Storage.Read(0, b); Storage.Erase(0, Storage.EraseSize); Storage.Write(0, b);"),
        ("Settings", "Console.WriteLine(Settings.SetInt(1, 42) + \" \" + Settings.GetInt(1));"),
        ("StorageBlocks", "var blocks = new StorageBlocks(16); Span<byte> block = stackalloc byte[512]; blocks.ReadBlock(3, block); " +
            "blocks.WriteBlock(3, block); blocks.Flush();"),
        ("ConsolePort", "Span<byte> b = stackalloc byte[8]; ConsolePort.Open(); ConsolePort.Write(b); ConsolePort.WriteByte(65); " +
            "var got = ConsolePort.Read(b); ConsolePort.WriteByte((byte)got); ConsolePort.Flush();"),
        ("heap", "var text = \"\"; for (var i = 0; i < 100; i++) { text = \"churn \" + i; } Console.WriteLine(text);"),
    ];

    /// <summary>
    /// Every kind passes in a Wifi program on every board, where main 3881621 printed "X is not in a program that uses Wifi
    /// on '&lt;board&gt;' yet: ..." for Storage (and the parts that keep data there) and ConsolePort; as without Wifi.
    /// </summary>
    [Fact]
    public void In_a_Wifi_program_Storage_Settings_StorageBlocks_ConsolePort_and_the_heap_pass_on_the_four_boards()
    {
        foreach (var board in (string[])["esp32s3-devkitc", "esp32s3-n16r8", "esp32-devkitc", "esp32-cam"])
        {
            foreach (var (kind, statement) in KindStatements)
            {
                var console = kind == "ConsolePort" ? "" : "Console.WriteLine(\"start\");";
                var wifi = WholeProgramPass.Check(Load(Program(console + statement + " Wifi.Connect(\"MyNetwork\", \"password\");")),
                    Shipped.Load(board));
                var freestanding = WholeProgramPass.Check(Load(Program(console + statement)), Shipped.Load(board));

                Assert.True(wifi.IsSupported, $"{kind} with Wifi on {board}: {wifi.Summary}");
                Assert.DoesNotContain(wifi.Groups, group => group.Line.Contains("is not in a program that uses Wifi",
                    StringComparison.Ordinal));
                Assert.True(freestanding.IsSupported, $"{kind} without Wifi on {board}: {freestanding.Summary}");
            }
        }
    }

    /// <summary>No ESP board has a flash the chip maps (only the WeAct H743): ExternalFlash keeps the target's own line, as without Wifi.</summary>
    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32-cam")]
    public void In_a_Wifi_program_ExternalFlash_stays_refused_with_the_targets_own_line(string board)
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Wifi.Connect("MyNetwork", "password");
            Console.WriteLine(ExternalFlash.Size);
            """), Shipped.Load(board));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.Matches(new Regex(@"^ChipSharp\.Hardware\.ExternalFlash needs a flash chip the board's microcontroller maps into " +
            $@"memory, and the target '{board}' has none \(no ""externalFlash"": true in its file\): 1 place in the top-level " +
            @"statements \(IL_[0-9a-f]{4}\)\. "), line);
        Assert.EndsWith("Build the program for a board that has one (the WeAct MiniSTM32H743, weact-h743). On any board, the chip's " +
            "own flash keeps data through ChipSharp.Hardware.Storage, and a flash on an SPI bus through ChipSharp.Components' W25q.",
            line);
        Assert.DoesNotContain("not in a program that uses Wifi", line, StringComparison.Ordinal);
    }

    /// <summary>The console and ConsolePort in one program: ConsolePortRules' own refusal, the same with Wifi as without.</summary>
    [Fact]
    public void The_console_beside_ConsolePort_is_refused_with_Wifi_as_without()
    {
        const string Both = "ConsolePort.Open(); ConsolePort.WriteByte(65); Console.WriteLine(\"text\");";
        var target = Shipped.Load("esp32s3-devkitc");

        var wifi = WholeProgramPass.Check(Load(Program(Both + " Wifi.Connect(\"MyNetwork\", \"password\");")), target);
        var freestanding = WholeProgramPass.Check(Load(Program(Both)), target);

        Assert.False(freestanding.IsSupported);
        Assert.False(wifi.IsSupported);
        Assert.Equal(freestanding.Groups.Select(group => group.Line), wifi.Groups.Select(group => group.Line));
    }

    /// <summary>
    /// The partition table of every Wifi program of a board: nvs and phy_init, the app's 1.5 MB, and Storage's partition
    /// "storage" (subtype undefined) from 0x190000 to the end of the flash.
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc", "0x670000")]
    [InlineData("esp32s3-n16r8", "0xe70000")]
    [InlineData("esp32-devkitc", "0x270000")]
    [InlineData("esp32-cam", "0x270000")]
    public void The_partition_table_has_the_app_in_1536_KB_and_Storage_to_the_end_of_the_flash(string board, string storage)
    {
        var idf = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);

        Assert.Equal(
            [
                "nvs,      data, nvs,     0x9000,  0x6000,",
                "phy_init, data, phy,     0xf000,  0x1000,",
                "factory,  app,  factory, 0x10000, 0x180000,",
                $"storage,  data, undefined, 0x190000, {storage},",
            ],
            Lines(EspIdfProject.Partitions(idf)));
        Assert.Equal(0x180000UL, EspIdfProject.AppPartition(idf));
        Assert.Equal(0x180000UL, EspIdfProject.AppPartitionBytes);
        Assert.Equal((0x190000UL, Convert.ToUInt64(storage, 16)), EspIdfProject.StoragePartition(idf));
        Assert.Equal("storage", EspIdfProject.StorageLabel);
    }

    /// <summary>
    /// A smaller flash: 2 MB leaves Storage 448 KB after the app's 1.5 MB; 1 MB has no room for it, so the app takes the
    /// rest of the flash and there is no Storage partition (Storage.Size 0), as before E3.
    /// </summary>
    [Fact]
    public void A_flash_too_small_for_both_gives_the_app_the_rest_and_no_Storage_partition()
    {
        var targets = Path.Combine(_scratch, "targets");
        TargetFiles.WithShipped(targets,
        [
            ("esp32s3-2mb", """{ "inherits": "esp32s3-devkitc", "esp": { "flashSize": "2MB" } }"""),
            ("esp32s3-1mb", """{ "inherits": "esp32s3-devkitc", "esp": { "flashSize": "1MB" } }"""),
        ]);
        var loader = new TargetLoader(targets);
        var two = EspIdfBuild.On(loader.Load("esp32s3-2mb"), [EspIdfBuild.Wifi]);
        var one = EspIdfBuild.On(loader.Load("esp32s3-1mb"), [EspIdfBuild.Wifi]);

        Assert.Equal("storage,  data, undefined, 0x190000, 0x70000,", Lines(EspIdfProject.Partitions(two))[^1]);
        Assert.Equal(0x180000UL, EspIdfProject.AppPartition(two));
        Assert.Equal(
            [
                "nvs,      data, nvs,     0x9000,  0x6000,",
                "phy_init, data, phy,     0xf000,  0x1000,",
                "factory,  app,  factory, 0x10000, 0xf0000,",
            ],
            Lines(EspIdfProject.Partitions(one)));
        Assert.Equal(0xF0000UL, EspIdfProject.AppPartition(one));
        Assert.Null(EspIdfProject.StoragePartition(one));
    }

    /// <summary>The build's line for a Storage program: the partition's addresses, which stay as the program grows.</summary>
    [Theory]
    [InlineData("esp32s3-devkitc", "storage 6592 KB: SPI flash 0x190000-0x7fffff, erased 4096 bytes at a time")]
    [InlineData("esp32s3-n16r8", "storage 14784 KB: SPI flash 0x190000-0xffffff, erased 4096 bytes at a time")]
    [InlineData("esp32-devkitc", "storage 2496 KB: SPI flash 0x190000-0x3fffff, erased 4096 bytes at a time")]
    [InlineData("esp32-cam", "storage 2496 KB: SPI flash 0x190000-0x3fffff, erased 4096 bytes at a time")]
    public void The_storage_line_says_the_partitions_addresses(string board, string text)
    {
        var idf = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);
        Directory.CreateDirectory(_scratch);

        var report = StorageReport.Read(new LinkedBinary(Path.Combine(_scratch, "Program.elf")), idf, null, _scratch, "Program");

        Assert.Equal(text, report!.Text);
    }

    /// <summary>The memory report of a board whose heap is in the PSRAM: the internal RAM has the stack, the heap is apart.</summary>
    [Theory]
    [InlineData("8192 KB", 8UL * 1024 * 1024)]
    [InlineData("4096 KB", 4UL * 1024 * 1024)]
    public void The_memory_report_says_the_managed_heap_is_in_the_PSRAM(string heap, ulong bytes)
    {
        var sizes = new EspIdfSizes(800_000, 0x180000, 400_000, 200_000, 141_107, 358_195);
        var report = new MemoryReport("Program.bin", 800_000, null, null, 16 * 1024) { EspIdf = sizes, HeapInPsram = true, Heap = bytes };
        var internalHeap = report with { HeapInPsram = false, Heap = 64 * 1024 };

        Assert.StartsWith("ESP-IDF app ", report.Text, StringComparison.Ordinal);
        Assert.Contains(" of its 1536 KB partition ", report.Text, StringComparison.Ordinal);
        Assert.EndsWith($"(the program's stack of 16 KB in it), the managed heap in the PSRAM (up to {heap})", report.Text,
            StringComparison.Ordinal);
        Assert.EndsWith("(the managed heap's 64 KB and the program's stack of 16 KB in it)", internalHeap.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The ESP-IDF target of a PSRAM board keeps its heap's size and its PSRAM's window as the heap's region; the DevKitC
    /// boards keep their 64 KB static block, no region; every board has Storage now, and no external flash.
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc", 64UL * 1024, "64K", null)]
    [InlineData("esp32-devkitc", 64UL * 1024, "64K", null)]
    [InlineData("esp32s3-n16r8", 8UL * 1024 * 1024, "8M", "psram")]
    [InlineData("esp32-cam", 4UL * 1024 * 1024, "4M", "psram")]
    public void The_ESP_IDF_target_keeps_a_PSRAM_boards_heap_there_and_every_board_has_Storage(string board, ulong heap,
        string capability, string? region)
    {
        var idf = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);

        Assert.Equal(heap, idf.HeapSize);
        Assert.Equal(capability, idf.Capabilities["heap"]);
        Assert.Equal(capability, idf.Setting("capabilities.heap"));
        if (region is null)
        {
            Assert.Null(idf.Settings["link"]?["heap"]);
            Assert.Empty(idf.HeapRegions);
        }
        else
        {
            Assert.Equal(region, idf.Settings["link"]!["heap"]!.GetValue<string>());
            Assert.Equal([region], idf.HeapRegions);
        }

        Assert.True(idf.HasCapability("storage"));
        Assert.False(idf.HasCapability("externalFlash"));
        Assert.Contains("Storage", HardwareContract.For(idf).Select(function => function.Section));
        Assert.Contains("The console's port", HardwareContract.For(idf).Select(function => function.Section));
    }

    /// <summary>
    /// The glue: after the analog files, Storage's and ConsolePort's, and the PSRAM's on a PSRAM board; the portable files
    /// end with espidf_program.c (what the program's signs change); the components gain esp_partition, and on the S3
    /// esp_hal_usb (ConsolePort's USB Serial/JTAG); the sdkconfig of a PSRAM board its lines (octal and XiP on the N16R8,
    /// none of those on the CAM); the target header says the heap is the PSRAM's only on such a board with a heap.
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    public void The_glue_components_sdkconfig_and_header_have_Storage_ConsolePort_and_the_PSRAM(string board)
    {
        var runtime = new EspIdfXtensaRuntime();
        var idf = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);
        var s3 = board.StartsWith("esp32s3", StringComparison.Ordinal);
        var psram = board is "esp32s3-n16r8" or "esp32-cam";

        var glue = runtime.Glue(idf, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName).ToList();
        var storage = glue.IndexOf(EspIdfXtensaRuntime.StorageFileName);
        Assert.True(storage > 0, string.Join(", ", glue));
        Assert.Equal(EspIdfXtensaRuntime.ConsolePortFileName, glue[storage + 1]);
        Assert.Equal(psram, glue.Contains(EspIdfXtensaRuntime.PsramFileName));
        if (psram)
        {
            Assert.Equal(EspIdfXtensaRuntime.PsramFileName, glue[storage + 2]);
        }

        Assert.Equal(EspIdfXtensaRuntime.ProgramFileName, runtime.Startup(idf).Files[^1].FileName);

        var components = runtime.Components(idf, [EspIdfBuild.Wifi]);
        Assert.Contains("esp_partition", components);
        Assert.Equal(s3, components.Contains("esp_hal_usb"));

        var sdkconfig = runtime.Sdkconfig(idf, [EspIdfBuild.Wifi]);
        Assert.Equal(psram, sdkconfig.Contains("CONFIG_SPIRAM=y"));
        Assert.Equal(psram, sdkconfig.Contains("CONFIG_SPIRAM_USE_CAPS_ALLOC=y"));
        Assert.Equal(board == "esp32s3-n16r8", sdkconfig.Contains("CONFIG_SPIRAM_MODE_OCT=y"));
        Assert.Equal(board == "esp32s3-n16r8", sdkconfig.Contains("CONFIG_SPIRAM_XIP_FROM_PSRAM=y"));

        Assert.Equal(psram, EspIdfXtensaRuntime.TargetHeader(idf).Content.Contains("#define CHIPSHARP_HEAP_PSRAM 1", StringComparison.Ordinal));
        Assert.DoesNotContain("CHIPSHARP_HEAP_PSRAM", EspIdfXtensaRuntime.TargetHeader(EspIdfBuild.On(Shipped.Load(board).WithoutHeap(),
            [EspIdfBuild.Wifi])).Content, StringComparison.Ordinal);
    }

    [Fact]
    public void A_PSRAM_other_than_octal_or_quad_is_an_error_naming_it()
    {
        var targets = Path.Combine(_scratch, "targets");
        TargetFiles.WithShipped(targets, [("esp32s3-opi", """{ "inherits": "esp32s3-n16r8", "espIdf": { "psram": "hex" } }""")]);

        var error = Assert.Throws<ChipSharpException>(() => EspIdfXtensaRuntime.Psram(new TargetLoader(targets).Load("esp32s3-opi")));

        Assert.Equal("Target 'esp32s3-opi': 'espIdf.psram' is \"hex\"; it is one of octal, quad, the board's PSRAM, or absent for a " +
            "board without one.", error.Message);
        Assert.Equal(["octal", "quad"], EspIdfXtensaRuntime.PsramModes);
    }

    /// <summary>The lines of a partitions.csv but its comment.</summary>
    private static List<string> Lines(string csv) =>
        [.. csv.Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#'))];

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware and ChipSharp.Components.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "EspIdfE3");
        return IlAssembly.Load(bytes, "EspIdfE3.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
