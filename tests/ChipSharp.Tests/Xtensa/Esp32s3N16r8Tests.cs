using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The USB-C ESP32-S3 N16R8 boards (<c>esp32s3-n16r8</c>, not yet tried on a real board): the DevKitC-1's pins and runtime
/// with the clones' CH343P and RGB LED on GPIO 48, 16 MB of flash in the images' header, and the heap in the module's 8
/// MB of octal PSRAM (a "psram" region at 0x3c000000, "link.heap", an 8 MB heap: no key of its own), which leaves SRAM1
/// to the code, the variables and the stack. The runtime's files (esp32s3_psram.c and the header that leaves
/// xtensa_heap.c's chipsharp_heap_memory out, only for a program with objects on such a board), the build's refusals, and
/// a program with 2 MB of arrays kept and 8 MB of garbage in Espressif's QEMU with 8 MB of octal PSRAM (-m 8M, the
/// ssi_psram device octal: it answers the PSRAM's commands on SPI1's CS1 and the MMU's PSRAM entries map it), booted by
/// the ROM from a 16 MB flash or behind ESP-IDF's two bootloaders; without PSRAM, or with too little, the bring-up's fatal
/// errors. QEMU maps the PSRAM whatever the data cache's state, so SPI0's commands, the MMU's entries and the cache's
/// registers are checked in its memory trace against ESP-IDF's driver.
/// </summary>
public sealed partial class Esp32s3N16r8Tests(ITestOutputHelper output) : IDisposable
{
    private const string Target = "esp32s3-n16r8";

    private const string DevKitC = "esp32s3-devkitc";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// 2 MB of arrays, five times the S3's SRAM, checked; then 8 MB more, each round garbage once checked, so the
    /// collector makes room in the 8 MB (the heap's marks take 256 KB of it); then the first 2 MB checked again.
    /// </summary>
    private const string PsramProgram = """
        using System;

        var kept = Fill(0, 32);
        Console.WriteLine("wrong " + Wrong(kept, 0));
        Console.WriteLine("used " + GC.GetTotalMemory(false));
        var bad = 0;
        for (var round = 1; round <= 8; round++)
        {
            bad += Wrong(Fill(round, 16), round);
        }

        Console.WriteLine("rounds wrong " + bad);
        Console.WriteLine("after " + GC.GetTotalMemory(true));
        Console.WriteLine("kept wrong " + Wrong(kept, 0));

        // arrays of 16384 ints (64 KB), each element its own value
        static int[][] Fill(int seed, int count)
        {
            var arrays = new int[count][];
            for (var a = 0; a < arrays.Length; a++)
            {
                arrays[a] = new int[16384];
                for (var i = 0; i < arrays[a].Length; i++)
                {
                    arrays[a][i] = seed * 7 + a * 100_000 + i;
                }
            }

            return arrays;
        }

        static int Wrong(int[][] arrays, int seed)
        {
            var wrong = 0;
            for (var a = 0; a < arrays.Length; a++)
            {
                for (var i = 0; i < arrays[a].Length; i++)
                {
                    if (arrays[a][i] != seed * 7 + a * 100_000 + i)
                    {
                        wrong++;
                    }
                }
            }

            return wrong;
        }
        """;

    [Fact]
    public void The_board_is_the_DevKitC_1s_with_16_MB_of_flash_the_CH343P_and_the_RGB_LED_on_GPIO_48()
    {
        var board = XtensaBuild.Board(Target);
        var devkitc = XtensaBuild.Board(DevKitC);

        Assert.Equal([Target, DevKitC, "esp32s3", "xtensa"], board.InheritanceChain);
        // the DevKitC-1's flasher, ChipSharp's own ROM loader client (esp-rom)
        Assert.Equal(("esp32s3", "esp", "esp-rom"), (board.Runtime, board.Image, board.Flasher));
        Assert.Equal(("16MB", "8MB"), (board.Setting("esp.flashSize"), devkitc.Setting("esp.flashSize")));
        Assert.Equal("40000000", board.Setting("clockHz"));
        Assert.Equal("48", board.Pins["RGB_LED"]);

        // the DevKitC-1's pins (GPIO 26-37 the flash's and the PSRAM's, 19-20 USB, 43-44 UART0: none a program's), buses,
        // capabilities but the heap, and esptool's settings; but its own USB-C ports, "USB" and "COM", for flash's messages
        foreach (var key in new[] { "pinFunctions", "i2c", "spi" })
        {
            Assert.Equal(devkitc.Settings[key]!.ToJsonString(), board.Settings[key]!.ToJsonString());
        }

        Assert.All(new[] { "esptool.chip", "esptool.offset", "esptool.baud" }, key => Assert.Equal(devkitc.Setting(key), board.Setting(key)));
        Assert.Equal(("USB-C", "USB", "COM"), (board.Setting("esptool.connector"), board.Settings["esptool"]!["ports"]![0]!["label"]!
            .GetValue<string>(), board.Settings["esptool"]!["ports"]![1]!["label"]!.GetValue<string>()));

        Assert.Equal(devkitc.Capabilities.Where(c => c.Key != "heap").ToHashSet(), board.Capabilities.Where(c => c.Key != "heap").ToHashSet());

        // chipsharp setup: the COM port's CH343P alone, no tool to flash (esp-rom is ChipSharp's own), esptool the
        // DevKitC-1's fallback (--with-fallback)
        var tools = TargetTools.Read(board);
        Assert.Empty(tools.Flash);
        Assert.Equal(["esptool"], tools.Fallback);
        Assert.Equal([("1A86", "55D3")], tools.Drivers.Select(hint => DriverCheck.UsbIds(hint).Single()));
    }

    [Fact]
    public void The_heap_is_the_modules_8_MB_of_octal_PSRAM_and_SRAM1_keeps_the_code_the_variables_and_the_stack()
    {
        var board = XtensaBuild.Board(Target);
        var devkitc = XtensaBuild.Board(DevKitC);

        // the DevKitC's "psram" (16 MB, MMU entries 0-255, which its heap takes only when an R8 or R16 module's PSRAM
        // answers: OptionalPsramTests) made the module's 8 MB, and the flash's windows of a program too big for SRAM1 after
        // the PSRAM's 128 pages of the MMU (link.flash), not after the DevKitC's 256
        Assert.Equal(new MemoryRegion(0x3C00_0000, 0x80_0000), board.Memory["psram"]);
        Assert.Equal(new MemoryRegion(0x3C00_0000, 0x100_0000), devkitc.Memory["psram"]);
        Assert.Equal(devkitc.Memory.Where(region => region.Key is not ("psram" or "irom" or "drom"))
            .Append(new("psram", new MemoryRegion(0x3C00_0000, 0x80_0000)))
            .Append(new("irom", new MemoryRegion(0x4280_0020, 0x17F_FFE0)))
            .Append(new("drom", new MemoryRegion(0x3C80_0020, 0x17F_FFE0))).ToHashSet(), board.Memory.ToHashSet());
        // the board's "link.heap" takes the place of the DevKitC's list (SRAM1's 256 KB, the ROM's boot stacks and half of
        // SRAM2: 309 KB, then the PSRAM if found): the heap is the PSRAM alone, which the board must have
        Assert.Equal("psram", board.Setting("link.heap"));
        Assert.Equal(["psram"], board.HeapRegions);
        Assert.Equal(["dram", "romstack", "sram2", "psram"], devkitc.HeapRegions);
        Assert.Equal((8UL << 20, (309UL << 10) + (16UL << 20)), (board.HeapSize, devkitc.HeapSize));
        Assert.True(Esp32s3Runtime.HeapInPsram(board));
        Assert.False(Esp32s3Runtime.HeapInPsram(devkitc));
        Assert.Null(Esp32s3Runtime.OptionalPsram(board));
        Assert.Equal(3, Esp32s3Runtime.OptionalPsram(devkitc));

        // the heap the first 8 MB of the window; SRAM1's 389.75 KB the code's, the variables' and the stack's 16 KB, with no
        // heap between them: 373.75 KB for the code, the constants and the variables, 117.75 KB on the DevKitC
        var script = LinkerScript.Write(board, ChipSettings.Read(board));
        var plain = LinkerScript.Write(devkitc, ChipSettings.Read(devkitc));
        output.WriteLine(script);
        Assert.Contains("heap (rw) : ORIGIN = 0x3c000000, LENGTH = 0x800000", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3fc88000, LENGTH = 0x5d700", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3fce5700, LENGTH = 0x4000", script);
        Assert.Contains("__chipsharp_heap_start = ORIGIN(heap);", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3fc88000, LENGTH = 0x1d700", plain);
        Assert.Contains("heap (rw) : ORIGIN = 0x3fca5700, LENGTH = 0x40000", plain);
        Assert.DoesNotContain("heap1", script);
        Assert.Contains("heap1 (rw) : ORIGIN = 0x3fce9700, LENGTH = 0x5400", plain);
    }

    [Fact]
    public void Check_leaves_a_program_the_DevKitC_1s_pins_and_refuses_the_flashs_and_the_PSRAMs_naming_them()
    {
        var allowed = Check("""
            using ChipSharp.Hardware;

            Pin.Output(48);
            Pin.Output(38);
            Pin.Input(0, Pull.Up);
            Pin.Watch(0);
            Pwm.Output(21, 5000);
            Adc.Input(1);
            Uart.Open(1, 17, 18, 115200);

            [Interrupt(Event.Pin)]
            static void Pressed() => Pin.Toggle(48);
            """);
        Assert.True(allowed.IsSupported, Lines(allowed));

        var problems = Lines(Check("""
            using ChipSharp.Hardware;

            Pin.Output(26);
            Pin.Output(30);
            Pin.Input(33);
            Pin.Output(35);
            Pin.Output(37);
            Pin.Output(19);
            Pin.Output(43);
            """));
        output.WriteLine(problems);
        // the board's "pinUses" give each refusal its reason
        Assert.Contains($"GPIO 26 cannot be a pin a program uses on the target '{Target}'. GPIO 26 is the octal PSRAM's CS. " +
            "A pin a program uses can be GPIO 0 to 18, 21, 38 to 42 or 45 to 48.", problems);
        Assert.Contains("GPIO 30 is the module's SPI flash (its CLK).", problems);
        Assert.Contains("GPIO 33 is the octal PSRAM's IO4.", problems);
        Assert.Contains("GPIO 35 is the octal PSRAM's IO6.", problems);
        Assert.Contains("GPIO 37 is the octal PSRAM's DQS.", problems);
        Assert.Contains("GPIO 19 is the USB D- of the port marked USB (the chip's USB Serial/JTAG).", problems);
        Assert.Contains("GPIO 43 is UART0's TX, to the CH343P on the port marked COM: the console's.", problems);
        Assert.Equal(7, problems.Split('\n').Length);
    }

    [Fact]
    public void Only_a_program_with_objects_on_a_board_whose_heap_is_in_PSRAM_has_the_PSRAMs_bring_up()
    {
        static List<string> Files(TargetDescription target) =>
            [.. new Esp32s3Runtime().Startup(target).Files.Select(file => file.FileName)];

        var board = XtensaBuild.Board(Target);
        Assert.Contains(Esp32s3Runtime.PsramFileName, Files(board));
        Assert.Contains(XtensaRuntime.HeapMemoryHeaderFileName, Files(board));
        Assert.Contains(XtensaRuntime.HeapChipFileName, Files(board));
        Assert.DoesNotContain(XtensaRuntime.HeapOptionalHeaderFileName, Files(board));
        foreach (var other in new[] { board.WithoutHeap(), XtensaBuild.Board(DevKitC).WithoutHeap() })
        {
            Assert.DoesNotContain(Esp32s3Runtime.PsramFileName, Files(other));
            Assert.DoesNotContain(XtensaRuntime.HeapMemoryHeaderFileName, Files(other));
        }

        // the board's file and the DevKitC's give the runtime the same files but the header (the DevKitC's PSRAM, which its
        // modules may not have, is the heap's optional region: OptionalPsramTests), so a program without objects builds as on
        // the DevKitC, but for the image's flash size
        Assert.Equal([.. Files(XtensaBuild.Board(DevKitC)).Where(file => file != XtensaRuntime.HeapOptionalHeaderFileName)],
            [.. Files(board).Where(file => file != XtensaRuntime.HeapMemoryHeaderFileName)]);
        Assert.Equal(Files(XtensaBuild.Board(DevKitC).WithoutHeap()), Files(board.WithoutHeap()));
        Assert.Contains("void chipsharp_heap_memory(char **start, char **end)",
            Esp32s3Runtime.Source(Esp32s3Runtime.PsramFileName).Content);
    }

    [Fact]
    public void A_heap_region_outside_the_data_caches_window_too_large_or_not_whole_pages_is_a_build_error()
    {
        const string Region = "\"psram\": { \"origin\": \"0x3C000000\", \"size\": \"0x800000\" }";

        var elsewhere = Edited("elsewhere", Region, Region.Replace("0x3C000000", "0x3C010000", StringComparison.Ordinal));
        var error = Assert.Throws<ChipSharpException>(() => new Esp32s3Runtime().Startup(elsewhere));
        Assert.Contains("'link.heap' is \"psram\", at 0x3c010000", error.Message);
        Assert.Contains("in the window the data cache maps at 0x3c000000", error.Message);

        var large = Edited("large", Region, Region.Replace("0x800000", "0x4000000", StringComparison.Ordinal));
        error = Assert.Throws<ChipSharpException>(() => new Esp32s3Runtime().Startup(large));
        Assert.Contains("32 MB at most", error.Message);

        var pages = Edited("pages", Region, Region.Replace("0x800000", "0x808000", StringComparison.Ordinal));
        error = Assert.Throws<ChipSharpException>(() => new Esp32s3Runtime().Startup(pages));
        Assert.Contains("whole 64 KB pages of the MMU", error.Message);
    }

    /// <summary>
    /// The program built as chipsharp build builds it: the heap's symbols at the ends of the window's first 8 MB, the
    /// PSRAM's file linked in (its messages in the image), the build's report of the heap in psram, and both images'
    /// headers saying 16 MB of flash (the DevKitC's 8 MB).
    /// </summary>
    [XtensaFact]
    public void A_program_with_objects_has_its_heap_in_the_PSRAM_and_both_images_say_16_MB_of_flash()
    {
        var board = Build(PsramProgram, "Psram", Target);
        var devkitc = Build(PsramProgram, "Psram", DevKitC);

        var elf = ElfFile.Read(board.Elf);
        Assert.Equal(0x3C00_0000u, elf.Symbols["__chipsharp_heap_start"]);
        Assert.Equal(0x3C80_0000u, elf.Symbols["__chipsharp_heap_end"]);
        Assert.Contains("chipsharp_heap_memory", elf.Symbols.Keys);
        Assert.Contains("the PSRAM did not answer", Encoding.ASCII.GetString(File.ReadAllBytes(board.Rom)));
        Assert.DoesNotContain("the PSRAM did not answer", Encoding.ASCII.GetString(File.ReadAllBytes(devkitc.Rom)));
        Assert.Equal(8UL << 20, board.Memory.Heap);
        Assert.Equal(new RegionUse("psram", 0, 8UL << 20), board.Memory.HeapRegion);
        Assert.Contains("heap 8192 KB in psram (8192 KB)", board.Memory.Text);
        Assert.Contains("(stack 16 KB reserved), heap 8192 KB in psram", board.Memory.Text);
        output.WriteLine($"{Target}: {board.Memory.Text}\n{DevKitC}: {devkitc.Memory.Text}");

        // the header's byte 3: the flash's size in its high nibble (esptool's 16MB 0x40, 8MB 0x30), 80 MHz (0xf) below it
        foreach (var (image, size) in new[] { (board.Rom, 0x40), (board.App, 0x40), (devkitc.Rom, 0x30), (devkitc.App, 0x30) })
        {
            Assert.Equal(size | 0x0f, File.ReadAllBytes(image)[3]);
        }
    }

    /// <summary>
    /// The program's ROM-direct image booted by the ROM from the board's 16 MB of flash in QEMU with 8 MB of octal PSRAM, or
    /// its app behind ESP-IDF's two bootloaders (which map the flash at the window's start: the bring-up remaps it and
    /// empties the cache): the 2 MB and the 8 MB after them come back as written, and the collector frees the garbage. In
    /// the ROM's run, QEMU's memory trace has the bring-up's writes: SPI1's commands to the PSRAM (0x4040, 0xC0C0, 0x8080,
    /// 0x0000, in USER2's value); SPI0's PSRAM clock (the crystal over 2), commands (0x0000 and 0x8080, 16 bits), phases
    /// (32-bit address, 18 and 8 dummy half-clocks, octal) and DDR; GPIO26 on SPICS1; the MMU's entries 0-127 the
    /// PSRAM's pages 0-127; core 0's data bus on and the data cache on.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData("rom")]
    [InlineData("espflash-4.7.0")]
    [InlineData("arduino-esp32-3.3.13")]
    public async Task The_heap_in_8_MB_of_octal_PSRAM_keeps_2_MB_of_arrays_and_collects_8_MB_of_garbage_in_QEMU(string route)
    {
        if (route != "rom" && XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var program = Build(PsramProgram, "Psram", Target);
        var folder = Path.Combine(_scratch, "qemu-" + route);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32s3,
            Flash = route == "rom" ? Flash16(program.Rom, null) : Flash16(program.App, IdfBootloader.Named(route)),
            Symbols = program.Elf,
            PsramMegabytes = 8,
            PsramOctal = true,
            Milliseconds = 60_000,
            Folder = folder,
            Trace = route == "rom" ? ["memory_region_ops_write"] : [],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = run.Text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        Assert.True(lines.Length == 5, run.ToString());
        Assert.Equal("wrong 0", lines[0]);
        var used = long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture);
        Assert.InRange(used, 2L << 20, (2L << 20) + 4096);
        Assert.Equal("rounds wrong 0", lines[2]);
        // the 2 MB alive, the rounds' garbage freed (the stack is scanned conservatively: a word left of the last round may
        // keep that one alive)
        var after = long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture);
        Assert.InRange(after, 2L << 20, (3L << 20) + 8192);
        Assert.Equal("kept wrong 0", lines[4]);
        output.WriteLine($"{route}: {string.Join(" | ", lines)}; {run.Instructions} instructions, {run.Milliseconds:F0} ms");
        if (route != "rom")
        {
            if (IdfBootloader.Named(route).LogsInfo)
            {
                Assert.Contains("boot: Loaded app from partition at offset 0x10000", Encoding.UTF8.GetString(run.Boot),
                    StringComparison.Ordinal);
            }

            return;
        }

        var writes = Writes(folder);
        bool Wrote(uint address, uint value) => writes.Contains((address, value));
        uint Last(uint address) => writes.Last(write => write.Address == address).Value;
        foreach (var command in new uint[] { 0x4040, 0xc0c0, 0x8080, 0x0000 })
        {
            Assert.True(Wrote(0x60002020, 0xf000_0000 | command), $"SPI1_USER2: 16 bits, 0x{command:x4}");
        }

        Assert.Equal(0x0001_0001u, Last(0x60003050));             // SPI0_SRAM_CLK: N 1, H 0, L 1, the crystal over 2
        Assert.Equal(0xf000_0000u, Last(0x60003048));             // SPI0_SRAM_DRD_CMD: 16 bits, 0x0000
        Assert.Equal(0xf000_8080u, Last(0x6000304c));             // SPI0_SRAM_DWR_CMD: 16 bits, 0x8080
        Assert.Equal(0x01f7_c479u, Last(0x60003040));             // SPI0_CACHE_SCTRL: the phases (esp32s3_psram.c's step 6)
        Assert.Equal(0x007c_0000u, Last(0x60003044) & 0x007c_0000u); // SPI0_SRAM_CMD: octal, the dummy driven
        Assert.Equal(0x3u, Last(0x600030e4) & 0xfu);              // SPI0_SPI_SMEM_DDR: DDR, variable dummy, no swap
        Assert.Equal(0x0400_018fu, Last(0x600030dc));             // SPI0_SPI_SMEM_AC: CS setup 3, hold 3, high 2
        Assert.Equal(0xc00u, Last(0x6000906c) & 0x7c00u);         // IO_MUX GPIO26: SPICS1 (function 0), drive 3
        for (uint page = 0; page < 128; page++)
        {
            Assert.True(Wrote(0x600c5000 + 4 * page, 0x8000 | page), $"MMU entry {page}");
        }

        Assert.Equal(0u, Last(0x600c4004) & 3u);                  // EXTMEM_DCACHE_CTRL1: the data buses on
        Assert.Equal(1u, Last(0x600c4000) & 1u);                  // EXTMEM_DCACHE_CTRL: the data cache on
    }

    /// <summary>
    /// Without PSRAM (QEMU without -m: nothing answers on CS1) the bring-up stops the program, saying so; with 4 MB of
    /// octal PSRAM, less than the board's heap, it says the heap needs more.
    /// </summary>
    [QemuFact]
    [RunsLong]
    public async Task Without_its_PSRAM_or_with_too_little_the_program_stops_with_a_fatal_error_saying_so()
    {
        var program = Build(PsramProgram, "Psram", Target);
        var flash = Flash16(program.Rom, null);

        var runs = await Task.WhenAll(new int?[] { null, 4 }.Select(megabytes => EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32s3,
            Flash = flash,
            Symbols = program.Elf,
            PsramMegabytes = megabytes,
            PsramOctal = megabytes is not null,
            Milliseconds = 2000,
        })));

        Assert.True(runs[0].Stop == QemuStop.Failed, runs[0].ToString());
        Assert.Equal("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: a word written to it read " +
            "back 0x00000000. Is there an octal PSRAM on CS1 (GPIO26), as in an ESP32-S3R8 or a module whose name ends in " +
            "R8?\r\n", runs[0].Text);
        Assert.True(runs[1].Stop == QemuStop.Failed, runs[1].ToString());
        Assert.Equal("Fatal error. The board's heap needs more PSRAM than there is: the PSRAM has 4 MB.\r\n", runs[1].Text);
    }

    /// <summary>A program built as <c>chipsharp build</c> builds it: its .elf, its app (Name.bin), its ROM-direct image, the memory report.</summary>
    private sealed record PsramBuild(string Elf, string App, string Rom, MemoryReport Memory);

    private PsramBuild Build(string source, string name, string target)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, target),
            KeepIntermediates = true,
        });
        return new PsramBuild(Path.ChangeExtension(result.OutputPath, ".elf"), result.OutputPath, result.FlashPath!, result.Memory);
    }

    /// <summary>
    /// The board's 16 MB of flash (erased): the ROM-direct image at 0x0, or ESP-IDF's <paramref name="bootloader"/> at 0x0,
    /// its partition table at 0x8000 and the app at 0x10000.
    /// </summary>
    private string Flash16(string image, IdfBootloader? bootloader)
    {
        var flash = new byte[16 * 1024 * 1024];
        Array.Fill(flash, (byte)0xff);
        var parts = bootloader is null
            ? new[] { (0x0u, image) }
            : [(0x0u, bootloader.File("esp32s3")), (0x8000u, XtensaImageTools.PartitionTable), (0x10000u, image)];
        foreach (var (offset, file) in parts)
        {
            File.ReadAllBytes(file).CopyTo(flash, offset);
        }

        var path = Path.Combine(_scratch, "flash-" + (bootloader?.Name ?? "rom") + ".bin");
        File.WriteAllBytes(path, flash);
        return path;
    }

    private static AnalysisResult Check(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "N16r8Check");
        return XtensaBuild.Check(assembly, "N16r8Check", XtensaBuild.Board(Target));
    }

    private static string Lines(AnalysisResult check) =>
        string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));

    /// <summary>The board's targets, copied, with its file's <paramref name="from"/> made <paramref name="to"/>.</summary>
    private TargetDescription Edited(string name, string from, string to)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets-" + name);
        foreach (var file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            var text = File.ReadAllText(file);
            if (Path.GetFileNameWithoutExtension(file) == Target)
            {
                Assert.Contains(from, text);
                text = text.Replace(from, to, StringComparison.Ordinal);
            }

            File.WriteAllText(copy, text);
        }

        return new TargetLoader(targets).Load(Target);
    }

    /// <summary>The register writes QEMU's memory trace logged in the run's folder, in order: the address and the value.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine().Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    [GeneratedRegex(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b")]
    private static partial Regex WriteLine();
}
