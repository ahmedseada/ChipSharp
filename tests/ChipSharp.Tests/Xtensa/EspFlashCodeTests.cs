using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ESP programs too big for the SRAM, which run their code from the flash (src/ChipSharp.Abstractions/
/// CodeInFlashRuntime.cs): the build links them as always first, then with the program's code and constants in the
/// flash's windows when they do not fit; both images then carry them (the app as segments its header counts, which ESP-IDF's
/// bootloader maps; the ROM-direct image after its RAM segments' checksum, as esptool's --ram-only-header writes them,
/// which the runtime's start-up maps). In Espressif's QEMU, which runs the chips' ROMs and maps the flash as the MMU says:
/// from the ROM-direct image and behind both of ESP-IDF's bootloaders. Never a write to a board.
/// </summary>
public sealed class EspFlashCodeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A program of <paramref name="functions"/> functions, each a few lines of arithmetic with constants of its own, called
    /// in a chain, and a table of <paramref name="tableBytes"/> bytes it adds up: <c>Big.Compute()</c> says the table's
    /// length and sum and the chain's result; Main prints it, then "done". The chain starts from a bit of the table's sum,
    /// which the compiler cannot know, so it keeps every function.
    /// </summary>
    internal static string BigProgram(int functions, int tableBytes)
    {
        var text = new StringBuilder("""
            using System;

            public static class Big
            {
                public static void Main()
                {
                    Console.WriteLine(Compute());
                    Console.WriteLine("done");
                }

                public static string Compute()
                {
                    uint sum = 0;
                    for (var i = 0; i < Table.Length; i++)
                    {
                        sum = sum * 31 + Table[i];
                    }

                    var code = F0((int)(sum & 7));
                    return $"table {Table.Length} {sum} code {code}";
                }

            """);
        var random = new Random(1234);
        text.Append("    static readonly byte[] Table = {");
        for (var i = 0; i < tableBytes; i++)
        {
            text.Append(i % 32 == 0 ? "\n        " : " ").Append(random.Next(256).ToString(CultureInfo.InvariantCulture)).Append(',');
        }

        text.Append("\n    };\n");
        for (var i = 0; i < functions; i++)
        {
            int Next() => random.Next(1, 1 << 30);
            var next = i + 1 < functions ? $"F{i + 1}(x)" : "x";
            text.Append(CultureInfo.InvariantCulture, $$"""

                    static int F{{i}}(int x)
                    {
                        x = x * {{Next() | 1}} + {{Next()}};
                        x ^= x >> {{random.Next(1, 31)}};
                        x += {{Next()}};
                        x ^= x << {{random.Next(1, 31)}};
                        x = x * {{Next() | 1}} - {{Next()}};
                        x ^= x >> 13;
                        if ((x & 1) == 0)
                        {
                            x += {{Next()}};
                        }
                        else
                        {
                            x -= {{Next()}};
                        }

                        return {{next}};
                    }

                """);
        }

        return text.Append("}\n").ToString();
    }

    /// <summary>What <see cref="BigProgram"/>'s Compute returns on .NET: what the chip must print.</summary>
    internal static string Expected(string source)
    {
        var bytes = CSharpCompiler.Compile([source], "BigOnDotNet", Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary);
        var context = new AssemblyLoadContext("BigOnDotNet", isCollectible: true);
        try
        {
            using var stream = new MemoryStream(bytes);
            var compute = context.LoadFromStream(stream).GetType("Big")!.GetMethod("Compute", BindingFlags.Public | BindingFlags.Static)!;
            return (string)compute.Invoke(null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>A program as <c>chipsharp build</c> builds it: its .elf, its app (Name.bin), its ROM-direct image, the build's result.</summary>
    internal sealed record FlashBuild(string Elf, string App, string Rom, BuildResult Result);

    /// <summary>
    /// <paramref name="source"/> built for <paramref name="target"/>, from the targets of the tests' folder and, when given,
    /// <paramref name="boards"/> (board files' names and texts) beside them.
    /// </summary>
    internal FlashBuild Build(string source, string name, string target, params (string Name, string Json)[] boards)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var targets = Path.Combine(AppContext.BaseDirectory, "targets");
        if (boards.Length > 0)
        {
            var copy = Path.Combine(_scratch, "targets-" + name);
            foreach (var file in Directory.GetFiles(targets, "*.json", SearchOption.AllDirectories))
            {
                var to = Path.Combine(copy, Path.GetRelativePath(targets, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, overwrite: true);
            }

            foreach (var (boardName, json) in boards)
            {
                File.WriteAllText(Path.Combine(copy, "board", boardName + ".json"), json);
            }

            targets = copy;
        }

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = targets,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });
        return new FlashBuild(Path.ChangeExtension(result.OutputPath, ".elf"), result.OutputPath, result.FlashPath, result);
    }

    /// <summary>The board's flash (<paramref name="megabytes"/>, erased) with ESP-IDF's bootloader at its offset, its partition table and the app at 0x10000.</summary>
    internal string AppFlash(string app, IdfBootloader bootloader, string chip, int megabytes) =>
        AppFlash(_scratch, app, bootloader, chip, megabytes);

    /// <summary>The same flash, its file in <paramref name="folder"/>.</summary>
    internal static string AppFlash(string folder, string app, IdfBootloader bootloader, string chip, int megabytes)
    {
        var flash = new byte[megabytes * 1024 * 1024];
        Array.Fill(flash, (byte)0xff);
        var rom = chip == "esp32" ? EspChip.Esp32.RomBootOffset : EspChip.Esp32s3.RomBootOffset;
        foreach (var (offset, file) in new[] { (rom, bootloader.File(chip)), (0x8000u, XtensaImageTools.PartitionTable), (0x10000u, app) })
        {
            File.ReadAllBytes(file).CopyTo(flash, offset);
        }

        var path = Path.Combine(folder, $"flash-{bootloader.Name}.bin");
        File.WriteAllBytes(path, flash);
        return path;
    }

    /// <summary>
    /// The images of a program in the flash: its code and constants as two segments of the app that ESP-IDF's bootloader's
    /// rules accept, each with its bytes at its address' place in a 64 KB page with the app at 0x10000, and, in the
    /// ROM-direct image, after the checksum of the RAM segments its header counts, at that place with the image at
    /// <paramref name="romOffset"/>.
    /// </summary>
    private static void AssertImages(FlashBuild build, EspChip chip, uint romOffset)
    {
        var elf = ElfFile.Read(build.Elf);
        var (code, constants) = (elf.Symbols["__chipsharp_flash_code_start"], elf.Symbols["__chipsharp_flash_constants_start"]);
        var app = File.ReadAllBytes(build.App);
        Assert.Equal([], EspIdfBootloaderRules.Check(app, chip));
        var appImage = EspImage.Read(app);
        var rom = EspImage.Read(File.ReadAllBytes(build.Rom));
        Assert.Empty(appImage.Hidden);
        Assert.True(rom.DigestAppended);
        Assert.DoesNotContain(rom.Segments, s => chip.IsMapped(s.Address));
        foreach (var address in new[] { code, constants })
        {
            Assert.Single(appImage.Segments, s => s.Address == address && s.Data.Length > 0);
            Assert.Single(rom.Hidden, s => s.Address == address && s.Data.Length > 0);
        }

        void Placed(byte[] bytes, EspImage image, uint offset, IEnumerable<EspSegment> segments)
        {
            var at = (uint)EspImage.NextHeader(image.Segments, hidden: image.Hidden.Count > 0, digest: image.DigestAppended);
            var all = image.Hidden.Count > 0 ? image.Hidden : (IReadOnlyList<EspSegment>)image.Segments;
            at = image.Hidden.Count > 0 ? at : EspImage.HeaderSize + EspImage.ExtendedHeaderSize;
            foreach (var segment in all)
            {
                if (segment.Address == code || segment.Address == constants)
                {
                    Assert.Equal(segment.Address % 0x10000u, (offset + at + EspImage.SegmentHeaderSize) % 0x10000u);
                    Assert.Equal(segment.Data, bytes.AsSpan((int)(at + EspImage.SegmentHeaderSize), segment.Data.Length).ToArray());
                }

                at += EspImage.SegmentHeaderSize + (uint)segment.Data.Length;
            }
        }

        Placed(app, appImage, 0x10000u, appImage.Segments);
        Placed(File.ReadAllBytes(build.Rom), rom, romOffset, rom.Hidden);
    }

    /// <summary>
    /// A board the cases run on: its chip (esptool's name), its QEMU machine (none for the C5, which Espressif's QEMU does
    /// not have), its flash's megabytes, and the board file QEMU's runs build for: the C3's console on UART0; the C6's
    /// flash read in DOUT mode, as Espressif's QEMU gives the ROM's reads in the C6's DIO mode one byte late (the image's
    /// header could not be found: espressif_storage.c says the same).
    /// </summary>
    internal static (string Chip, EspChip Esp, QemuMachine? Machine, int Megabytes, (string Name, string Json)? Qemu) Board(string board) =>
        board switch
        {
            "esp32-devkitc" => ("esp32", EspChip.Esp32, QemuMachine.Esp32, 4, null),
            "esp32-cam" => ("esp32", EspChip.Esp32, QemuMachine.Esp32, 4, null),
            "esp32s3-devkitc" => ("esp32s3", EspChip.Esp32s3, QemuMachine.Esp32s3, 8, null),
            "esp32s3-n16r8" => ("esp32s3", EspChip.Esp32s3, QemuMachine.Esp32s3, 16, null),
            "esp32c3-supermini" => ("esp32c3", EspChip.Esp32c3, QemuMachine.Esp32c3, 4, QemuMachine.Esp32c3.QemuBoard),
            "esp32c6-supermini" => ("esp32c6", EspChip.Esp32c6, QemuMachine.Esp32c6, 4, ("esp32c6-supermini-dout",
                """{ "inherits": "esp32c6-supermini", "esp": { "flashMode": "dout" } }""")),
            "esp32c5-devkitc" => ("esp32c5", EspChip.Esp32c5, null, 8, null),
            _ => throw new ArgumentException($"no board {board}", nameof(board)),
        };

    /// <summary>
    /// The ways a program boots on <paramref name="chip"/>: the ROM-direct image, and the app behind each of ESP-IDF's
    /// bootloaders where the tests have them (the ESP32's and the S3's).
    /// </summary>
    internal static IReadOnlyList<string> Routes(string chip) => chip is "esp32" or "esp32s3"
        ? ["rom", .. IdfBootloader.All.Select(bootloader => bootloader.Name)]
        : ["rom"];

    /// <summary>What the program wrote on its console: UART0, or the C6's USB Serial/JTAG port (QEMU's serial 2).</summary>
    private static string Console(QemuRun run, QemuMachine machine) => Encoding.UTF8.GetString(run.UartOf(machine.ConsoleSerial));

    /// <summary>The board <paramref name="target"/>'s build runs on in QEMU (the C3's with its console on UART0) and the files it needs.</summary>
    private static (string Target, (string Name, string Json)[] Boards) QemuTarget(string target) =>
        Board(target).Qemu is { } qemu ? (qemu.Name, [qemu]) : (target, []);

    [QemuTheory]
    [RunsLong]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    public async Task A_program_too_big_for_its_SRAM_runs_its_code_and_constants_from_the_flash_in_QEMU(string target)
    {
        if (XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        // about 170 KB of code and 64 KB of constants: the ESP32's IRAM has 128 KB, its DRAM 48 KB for the variables and
        // constants; the S3's SRAM1 about 118 KB for all three, the C3's 98 KB, the C6's 161 KB
        var board = Board(target);
        var source = BigProgram(1500, 64_000);
        var (built, boards) = QemuTarget(target);
        var build = Build(source, "Big", built, boards);
        var memory = build.Result.Memory;
        Assert.Equal(2, memory.Flash.Count);
        Assert.True(memory.Flash[0].Used > 128 * 1024, memory.Text);
        Assert.True(memory.Flash[1].Used > 64_000, memory.Text);
        Assert.Contains("code in flash", memory.Text);
        AssertImages(build, board.Esp, board.Esp.RomBootOffset);
        var expected = Expected(source) + "\ndone";

        foreach (var route in Routes(board.Chip))
        {
            var run = await EspQemu.RunAsync(new QemuOptions
            {
                Machine = board.Machine!,
                Flash = route == "rom" ? build.Rom : AppFlash(build.App, IdfBootloader.Named(route), board.Chip, board.Megabytes),
                Symbols = build.Elf,
                Milliseconds = 10_000,
            });

            Assert.True(run.Stop == QemuStop.Finished, $"{route}: {run}");
            Assert.Equal(expected, Console(run, board.Machine!).ReplaceLineEndings("\n").TrimEnd('\n'));
        }
    }

    /// <summary>
    /// The ESP32-C5's images of a program too big for its SRAM (Espressif's QEMU has no C5): its code and constants in the
    /// flash's one window, two segments of the app that ESP-IDF's bootloader's rules accept (exactly two mapped, as its
    /// unpack_load_app asserts), and after the RAM segments' checksum in the ROM-direct image at 0x2000.
    /// </summary>
    [Fact]
    public void ESP32_C5_a_program_too_big_for_its_SRAM_has_its_code_and_constants_in_the_flash_in_both_images()
    {
        if (XtensaBuild.MissingEspClang.Value is { } missing)
        {
            Assert.Fail(missing);
        }

        var build = Build(BigProgram(1500, 64_000), "BigC5", "esp32c5-devkitc");
        Assert.Equal(2, build.Result.Memory.Flash.Count);
        Assert.True(build.Result.Memory.Flash[0].Used > 128 * 1024, build.Result.Memory.Text);
        AssertImages(build, EspChip.Esp32c5, EspChip.Esp32c5.RomBootOffset);
        var elf = ElfFile.Read(build.Elf);
        Assert.Equal(0u, (elf.Symbols["__chipsharp_flash_constants_start"] - 0x20u) % 0x10000u);
        Assert.True(elf.Symbols["__chipsharp_flash_constants_start"] >= elf.Symbols["__chipsharp_flash_code_end"]);
    }

    /// <summary>
    /// A program whose code runs from the flash however small (a board with "link.flash.use" "always"): the timer event
    /// (its [Interrupt] method in the flash), a line read from UART0, Storage's area after the image's flash segments,
    /// written from a table in the flash and read back, and the timer's events while Storage erases (held off, then run).
    /// Its array is on the heap: on the ESP32-CAM and the S3 N16R8 in the PSRAM, which the runtime brings up after the
    /// flash is mapped (the ESP32's SPI0 then at 40 MHz, its flash reads' dummy cycles set again).
    /// </summary>
    internal const string EventsProgram = """
        using System;
        using ChipSharp.Hardware;

        Console.WriteLine("ready");
        var line = Console.ReadLine();
        Console.WriteLine($"got: {line}");
        Timing.EveryMilliseconds(20);
        Timing.DelayMilliseconds(205);
        Timing.Stop();
        Console.WriteLine($"ticks: {Ticks.Count}");

        Console.WriteLine($"size {Storage.Size}");
        var last = Storage.Size - Storage.EraseSize;
        Console.WriteLine($"erase {Storage.Erase(last, Storage.EraseSize)}");
        Console.WriteLine($"write {Storage.Write(last + 3, Ticks.Table)}");
        var back = new byte[Ticks.Table.Length];
        Console.WriteLine($"read {Storage.Read(last + 3, back)}");
        var same = 0;
        for (var i = 0; i < back.Length; i++)
        {
            same += back[i] == Ticks.Table[i] ? 1 : 0;
        }

        Console.WriteLine($"same {same} of {back.Length}");
        Ticks.Count = 0;
        Timing.EveryMilliseconds(1);
        var erased = 0;
        for (var i = 0; i < 4; i++)
        {
            erased += Storage.Erase(last, Storage.EraseSize) ? 1 : 0;
        }

        Timing.DelayMilliseconds(20);
        Timing.Stop();
        Console.WriteLine($"erased {erased}, ticks after {(Ticks.Count >= 20 ? "yes" : "no")}");
        Console.WriteLine("done");

        static class Ticks
        {
            public static volatile int Count;

            public static readonly byte[] Table =
            {
                3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5, 8, 9, 7, 9, 3, 2, 3, 8, 4, 6, 2, 6, 4, 3, 3, 8, 3, 2, 7, 9, 5,
                0, 2, 8, 8, 4, 1, 9, 7, 1, 6, 9, 3, 9, 9, 3, 7, 5, 1, 0, 5, 8, 2, 0, 9, 7, 4, 9, 4, 4, 5, 9, 2,
                255, 254, 253, 128, 127, 64, 63, 32, 31, 16, 15, 8, 7, 4, 3, 2, 1, 0, 17, 34, 51, 68, 85, 102, 119,
            };

            [Interrupt(Event.Timer)]
            static void Tick() => Count++;
        }
        """;

    /// <summary>What <see cref="EventsProgram"/> prints before "size" (the line, ten 20 ms ticks in 205 ms).</summary>
    internal const string EventsStart = "ready\ngot: hello\nticks: 10\n";

    /// <summary>What it prints after its area's size.</summary>
    internal const string EventsEnd = "erase True\nwrite True\nread True\nsame 89 of 89\nerased 4, ticks after yes\ndone";

    [QemuTheory]
    [RunsLong]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32-cam")]
    [InlineData("esp32s3-n16r8")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    public async Task With_its_code_in_the_flash_timer_events_a_read_line_and_Storage_work_in_QEMU(string target)
    {
        if (XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        // the C6's console is its USB Serial/JTAG port, which QEMU's runs only read: the line is given instead
        var board = Board(target);
        var (based, boards) = QemuTarget(target);
        var source = target == "esp32c6-supermini" ? EventsProgram.Replace("Console.ReadLine()", "\"hello\"", StringComparison.Ordinal) : EventsProgram;
        var build = Build(source, "Events", target + "-flash", [.. boards, (target + "-flash", $$"""
            { "inherits": "{{based}}", "link": { "flash": { "use": "always" } } }
            """)]);
        Assert.Equal(2, build.Result.Memory.Flash.Count);
        AssertImages(build, board.Esp, board.Esp.RomBootOffset);

        foreach (var route in Routes(board.Chip))
        {
            var image = route == "rom" ? build.Rom : build.App;
            var start = route == "rom" ? board.Esp.RomBootOffset : 0x10000u;
            var area = (uint)board.Megabytes * 1024 * 1024 - ((start + (uint)new FileInfo(image).Length + 4095u) & ~4095u);
            var run = await EspQemu.RunAsync(new QemuOptions
            {
                Machine = board.Machine!,
                Flash = route == "rom" ? build.Rom : AppFlash(build.App, IdfBootloader.Named(route), board.Chip, board.Megabytes),
                Symbols = build.Elf,
                PsramMegabytes = target switch { "esp32s3-n16r8" => 8, "esp32-cam" => 4, _ => null },
                PsramOctal = target == "esp32s3-n16r8",
                Milliseconds = 10_000,
                Sends = [new QemuSend(0, Encoding.UTF8.GetBytes("hello\n"), 50)],
            });

            Assert.True(run.Stop == QemuStop.Finished, $"{route}: {run}");
            Assert.Equal(EventsStart + $"size {area}\n" + EventsEnd, Console(run, board.Machine!).ReplaceLineEndings("\n").TrimEnd('\n'));
            if (route == "rom")
            {
                Assert.Equal((ulong)area, build.Result.Storage!.Size);
            }
        }
    }

    /// <summary>
    /// The ROM-direct image of a program whose code runs from the flash is what the real esptool's elf2image
    /// --ram-only-header makes of the same .elf (the .elf's hash in the description, as ours puts it; the project name
    /// left out, which esptool does not know): its header and RAM segments byte for byte up to the checksum (but the
    /// hash-appended byte), then the SHA-256 of those bytes, which esptool leaves out, then the same flash segments, each
    /// behind its padding at the same place in a 64 KB page; and esptool's image-info finds it valid.
    /// </summary>
    [XtensaEsptoolTheory]
    [InlineData("esp32", "esp32-devkitc", "40m", "4MB")]
    [InlineData("esp32s3", "esp32s3-devkitc", "80m", "8MB")]
    [InlineData("esp32c3", "esp32c3-supermini", "80m", "4MB")]
    [InlineData("esp32c5", "esp32c5-devkitc", "40m", "8MB")]
    [InlineData("esp32c6", "esp32c6-supermini", "40m", "4MB")]
    public void The_real_esptools_ram_only_header_image_of_a_flash_build_is_its_ROM_direct_image(string chip, string target,
        string frequency, string size)
    {
        var build = Build(EventsProgram, "Esptool", target + "-flash", (target + "-flash", $$"""
            { "inherits": "{{target}}", "link": { "flash": { "use": "always" } } }
            """));
        var reference = Path.Combine(_scratch, "reference.bin");
        var tool = EsptoolTheoryAttribute.Tool!;
        var (exitCode, said) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", chip, "elf2image", "--use-segments",
            "--ram-only-header", "--flash-mode", "dio", "--flash-freq", frequency, "--flash-size", size, "--elf-sha256-offset",
            "0xb0", "-o", reference, build.Elf]);
        Assert.True(exitCode == 0, said);
        var targets = new ChipSharp.Targets.TargetLoader(Path.Combine(_scratch, "targets-Esptool")).Load(target + "-flash");
        var elf = ElfFile.Read(build.Elf);
        var mine = EspImageFormat.Make(elf, targets, build.Elf, null,
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(build.Elf)), app: false).Write();
        var theirs = File.ReadAllBytes(reference);
        var (theirImage, myImage) = (EspImage.Read(theirs), EspImage.Read(mine));
        var ramPart = (int)EspImage.NextHeader(myImage.Segments, hidden: true, digest: false);
        Assert.False(theirImage.DigestAppended);
        Assert.True(myImage.DigestAppended);
        theirs[EspImage.HeaderSize + EspImage.ExtendedHeaderSize - 1] = 1; // esptool's hash-appended byte, ours set
        Assert.Equal(Convert.ToHexString(theirs.AsSpan(0, ramPart)), Convert.ToHexString(mine.AsSpan(0, ramPart)));
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(mine.AsSpan(0, ramPart)), mine.AsSpan(ramPart, EspImage.DigestSize).ToArray());
        string Mapped(EspImage image) => string.Join(" ", image.Hidden.Where(s => s.Address != 0)
            .Select(s => $"{s.Address:x8}+{s.Data.Length}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s.Data))}"));
        Assert.Equal(Mapped(theirImage), Mapped(myImage));
        Assert.Equal(2, myImage.Hidden.Count(s => s.Address != 0));

        var (infoExit, info) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", chip, "image-info", build.Rom]);
        Assert.True(infoExit == 0, info);
        Assert.Contains("(valid)", info);
    }

    [Fact]
    public void A_program_that_fits_in_the_SRAM_has_nothing_in_the_flash()
    {
        if (XtensaBuild.MissingEspClang.Value is { } missing)
        {
            Assert.Fail(missing);
        }

        var build = Build("System.Console.WriteLine(\"small\");", "Small", "esp32-devkitc");
        Assert.Empty(build.Result.Memory.Flash);
        Assert.DoesNotContain("in flash", build.Result.Memory.Text);
        Assert.False(ElfFile.Read(build.Elf).Symbols.ContainsKey("__chipsharp_flash_code_start"));
        Assert.Empty(EspImage.Read(File.ReadAllBytes(build.Rom)).Hidden);
        Assert.True(EspImage.Read(File.ReadAllBytes(build.Rom)).DigestAppended);
    }
}
