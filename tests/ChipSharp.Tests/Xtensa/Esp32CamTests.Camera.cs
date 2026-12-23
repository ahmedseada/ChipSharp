using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-CAM's camera bus (C1: I2S0 in its camera mode, esp32_camera.h and esp32_camera_frame.h): the runtime's files
/// (the PLL's start shared with I2S, the camera's two files for a program that uses CameraBus alone); the frame's C code,
/// which touches no register, run on the PC over made-up DMA words (each result, VSYNC's timeout, lost samples, a frame too
/// big, a stray word); the 64 KB of internal RAM a camera program keeps for a frame; the two examples built as their READMEs
/// say, at their sizes; and a chip with no camera in Espressif's QEMU, which has no I2S: Open gives XCLK's 20 MHz and
/// Capture NoFrame after its timeout, no hang.
/// </summary>
public sealed partial class Esp32CamTests
{
    private const string CameraProgram = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Frame = new byte[256];

            static void Main()
            {
                var hertz = CameraBus.Open(0, 22, 25, 23, 5, 18, 19, 21, 36, 39, 34, 35, 20_000_000);
                var result = CameraBus.Capture(Frame, out var length, 50);
                Console.WriteLine(hertz);
                Console.WriteLine((int)result);
                Console.WriteLine(length);
                CameraBus.Close();
            }
        }
        """;

    private const string NoCameraProgram = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Frame = new byte[256];

            static void Main()
            {
                Frame[0] = (byte)Environment.TickCount;
                Console.WriteLine(20_000_000);
                Console.WriteLine(Frame[0]);
                Console.WriteLine(Frame.Length);
            }
        }
        """;

    [Fact]
    public void A_camera_program_gets_the_camera_bus_and_its_frame_file_and_every_program_the_PLL_I2S_shares()
    {
        var runtime = new Esp32Runtime();
        var target = new ChipSharp.Targets.TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(Target);

        Assert.Equal([Esp32Runtime.CameraBusFileName, Esp32Runtime.CameraFrameFileName],
            runtime.CameraBus(target).Files.Select(file => file.FileName));
        var startup = runtime.Startup(target).Files.Select(file => file.FileName).ToList();
        Assert.Equal(startup.IndexOf(Esp32Runtime.I2sFileName) - 1, startup.IndexOf(Esp32Runtime.PllFileName));
        Assert.DoesNotContain(Esp32Runtime.CameraBusFileName, startup);
        // the frame's file has no register of the chip: it runs on a PC too
        var frame = runtime.CameraBus(target).Files.Single(file => file.FileName == Esp32Runtime.CameraFrameFileName).Content;
        Assert.DoesNotContain("REG", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("0x3ff", frame, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// esp32_camera_frame.h built for the PC with clang and run over words as the I2S's DMA leaves them (each byte in 16
    /// bits: the earlier in the word's upper half, an empty word 0xFFFFFFFF): what each way the receiving ended gives, the
    /// bytes unpacked and the length, a frame bigger than the buffer or the words, and a word written after the frame's end.
    /// </summary>
    [HostFact]
    public async Task The_frames_C_code_finds_each_result_unpacks_the_bytes_and_never_gives_a_lost_frame_as_good()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "frame")).FullName;
        var target = new ChipSharp.Targets.TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(Target);
        var header = new Esp32Runtime().CameraBus(target).Files.Single(file => file.FileName == Esp32Runtime.CameraFrameFileName);
        await File.WriteAllTextAsync(Path.Combine(folder, header.FileName), header.Content);
        await File.WriteAllTextAsync(Path.Combine(folder, "runtime.c"), LlvmTools.Runtime);
        await File.WriteAllTextAsync(Path.Combine(folder, "frame.c"), """
            #include <stdint.h>
            #include "esp32_camera_frame.h"

            void ChipSharp_Runtime_WriteLineInt64(long long value);

            static uint32_t words[8];
            static unsigned char to[16];

            static void take(unsigned int ended, unsigned int room)
            {
                int length = -1;
                for (int i = 0; i < 16; i++) to[i] = 0xEE;
                int result = camera_frame_take(ended, words, 8, to, room, &length);
                long long high = 0, low = 0;
                for (int i = 0; i < 4; i++) high = high * 256 + to[i];
                for (int i = 4; i < 8; i++) low = low * 256 + to[i];
                ChipSharp_Runtime_WriteLineInt64(result * 1000 + length);
                ChipSharp_Runtime_WriteLineInt64(high);
                ChipSharp_Runtime_WriteLineInt64(low);
            }

            int chipsharp_entry(void)
            {
                camera_frame_clear(words, 8);
                take(CAMERA_ENDED_VSYNC, 16);                   /* nothing came: no data */
                words[0] = 0x00110022u;
                words[1] = 0x00330044u;
                words[2] = 0x00550066u;
                take(CAMERA_ENDED_VSYNC, 16);                   /* 3 words: 6 bytes, done */
                take(CAMERA_ENDED_VSYNC, 5);                    /* a buffer of 5: too big, its first 5 bytes */
                take(CAMERA_ENDED_TIMEOUT, 16);                 /* VSYNC never changed: no frame */
                take(CAMERA_ENDED_OVERRUN, 16);                 /* the FIFO was full: lost, the buffer left alone */
                take(CAMERA_ENDED_ERROR, 16);                   /* the DMA's descriptor: the controller */
                take(CAMERA_ENDED_FULL, 16);                    /* out of blocks: too big */
                words[5] = 0x00770088u;
                take(CAMERA_ENDED_VSYNC, 16);                   /* a word after a gap: the controller's, never a frame */
                camera_frame_clear(words, 8);
                for (int i = 0; i < 8; i++) words[i] = 0x00010002u;
                take(CAMERA_ENDED_VSYNC, 16);                   /* every word written: the end and more look alike */
                ChipSharp_Runtime_WriteLineInt64(camera_frame_words(words, 8));
                return 0;
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(folder, "kernel32.def"),
            "LIBRARY kernel32.dll\nEXPORTS\n    GetStdHandle\n    WriteFile\n    ExitProcess\n");
        var dlltool = await LlvmTools.RunAsync(LlvmTools.Tool("llvm-dlltool"), ["-d", "kernel32.def", "-l", "kernel32.lib", "-m",
            "i386:x86-64"], folder);
        Assert.True(dlltool.ExitCode == 0, dlltool.ToString());
        await LlvmTools.ClangAsync(folder, "--target=x86_64-pc-windows-msvc", "-O2", "-ffreestanding", "-nostdlib", "-fuse-ld=lld",
            "-Wall", "-Werror", "runtime.c", "frame.c", "kernel32.lib", "-o", "frame.exe", "-Wl,-entry:chipsharp_start",
            "-Wl,-subsystem:console");

        var run = await LlvmTools.RunAsync(Path.Combine(folder, "frame.exe"), [], folder);

        Assert.Equal(0, run.ExitCode);
        // the first 8 bytes put in the buffer, as two numbers of 4 bytes each; 0xEE where nothing was put
        long[] Bytes(params int[] bytes)
        {
            var all = bytes.Concat(Enumerable.Repeat(0xEE, 8 - bytes.Length)).ToArray();
            return [all[..4].Aggregate(0L, (sum, b) => sum * 256 + b), all[4..].Aggregate(0L, (sum, b) => sum * 256 + b)];
        }

        long[] expected =
        [
            2000, .. Bytes(),                                   // NoData, the buffer untouched
            6, .. Bytes(0x11, 0x22, 0x33, 0x44, 0x55, 0x66),    // Done: each word's two bytes, the earlier in its upper half
            3006, .. Bytes(0x11, 0x22, 0x33, 0x44, 0x55),       // TooBig: 5 bytes put, 6 came
            1000, .. Bytes(),                                   // NoFrame
            4000, .. Bytes(),                                   // Overrun
            5000, .. Bytes(),                                   // Controller
            3006, .. Bytes(0x11, 0x22, 0x33, 0x44, 0x55, 0x66), // TooBig: the DMA ran out of blocks
            5000, .. Bytes(),                                   // Controller: a word after the gap
            3016, .. Bytes(1, 2, 1, 2, 1, 2, 1, 2),             // TooBig: every word written
            8,
        ];
        Assert.Equal(expected, run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => long.Parse(line.Trim(), CultureInfo.InvariantCulture)));
    }

    /// <summary>A program that uses CameraBus keeps 64 KB of internal RAM for a frame (2 bytes for each of 32,768), and its descriptors.</summary>
    [XtensaFact]
    public void A_camera_program_keeps_64_KB_of_internal_RAM_for_a_frame_on_its_way_in()
    {
        var camera = Build(CameraProgram, "Camera", Target);
        var plain = Build(NoCameraProgram, "Plain", Target);

        var elf = ElfFile.Read(camera.Elf);
        Assert.Contains("camera_words", elf.Symbols.Keys);
        Assert.DoesNotContain("camera_words", ElfFile.Read(plain.Elf).Symbols.Keys);
        var more = (long)camera.Memory.Data!.Used - (long)plain.Memory.Data!.Used;
        output.WriteLine($"camera: {camera.Memory.Text}\nplain: {plain.Memory.Text}\n{more} bytes more DRAM");
        Assert.InRange(more, 64 * 1024, 66 * 1024);   // docs/hardware/camera-bus.md: 64.4 KB
    }

    /// <summary>
    /// The two examples built as their READMEs say, for the ESP32-CAM: their IRAM and DRAM near the READMEs' numbers (the
    /// snapshot 24.3 KB and 69.5 KB, 64 KB of it the camera's; the probe 12.0 KB and 23.6 KB).
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_camera_examples_build_for_the_ESP32_CAM_at_their_READMEs_sizes()
    {
        foreach (var (example, iram, dram) in (ValueTuple<string, double, double>[])[("esp32cam-snapshot", 24.3, 69.5),
                     ("esp32cam-i2s-probe", 12.0, 23.6)])
        {
            // built as the README says (dotnet build, then chipsharp build -t esp32-cam); the memory line is the third
            var folder = Path.Combine(_scratch, example);
            var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), folder);
            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Target, "-o", Path.Combine(folder, Target));
            Assert.True(exitCode == 0, error);
            var memory = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                .Single(line => line.StartsWith("iram ", StringComparison.Ordinal));
            output.WriteLine($"{example}: {memory}");
            var sizes = Regex.Match(memory, @"^iram (?<iram>[\d.]+) KB of 128 KB \([\d.]+%\), dram (?<dram>[\d.]+) KB of 192 KB");
            Assert.True(sizes.Success, memory);
            Assert.InRange(double.Parse(sizes.Groups["iram"].Value, CultureInfo.InvariantCulture), iram * 0.85, iram * 1.15);
            Assert.InRange(double.Parse(sizes.Groups["dram"].Value, CultureInfo.InvariantCulture), dram * 0.9, dram * 1.1);
            Assert.Contains("Not yet tried on a real board", XtensaExamples.Readme(example), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Espressif's QEMU has no I2S and no camera: the program starts the PLL and the bus, Open gives XCLK's rate (160 MHz over
    /// 8), Capture waits its 50 ms for VSYNC and says NoFrame (1) with no bytes, and the program runs to its end.
    /// </summary>
    [QemuFact]
    [RunsLong]
    public async Task With_no_camera_in_QEMU_Open_gives_20_MHz_and_Capture_NoFrame_after_its_timeout()
    {
        var program = Build(CameraProgram, "Camera", Target);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = program.Rom,
            Symbols = program.Elf,
            IcountShift = 6,
            Milliseconds = 5000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("20000000\r\n1\r\n0\r\n", run.Text);
    }
}
