using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp8266;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// ChipSharp.Hardware.Storage on the D1 Mini (esp8266_storage.c), built as chipsharp build builds it and run in chipsim's
/// esp8266, whose ROM functions (SPIRead, SPIWrite, SPIEraseSector, SPI_read_status, Cache_Read_Disable and _Enable) work
/// as the ROM's code does: through the flash chip's struct that the pointer at 0x3FFFC714 points to, with the cache off. The
/// area is the flash after the code to the end of the 4 MB, as the build reports it; a program's heap object over the
/// ROM's pointer comes back as it was; the interrupts wait while a sector is erased (the timer event's ticks stop for
/// 45 ms), and no handler runs with the cache off; Settings keeps its values from one run to the next (the flash of the
/// first run is the second's), and so does chipsim's --flash-file. Not checked against a real board: none has been tried.
/// </summary>
public sealed class Esp8266StorageTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void The_area_is_the_flash_after_the_code_to_the_end_of_the_4_MB_as_the_build_reports_it()
    {
        var build = Build("Area", """
            var last = Storage.Size - Storage.EraseSize;
            Span<byte> bytes = stackalloc byte[5];
            Storage.Erase(last, Storage.EraseSize);
            "hello"u8.CopyTo(bytes);
            Storage.Write(last + 3, bytes);
            Console.WriteLine("size " + Storage.Size + ", erase " + Storage.EraseSize + ", write " + Storage.WriteSize);
            """);

        Esp8266Chip? chip = null;
        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = build.OutputPath, Milliseconds = 500 },
            setUp: c => chip = (Esp8266Chip)c);

        // the image from offset 0, its code at 0x10000 in it: the area from the next 4 KB sector to 4 MB
        var start = (new FileInfo(build.OutputPath).Length + 4095) / 4096 * 4096;
        Assert.Equal(0, run.ExitCode);
        Assert.Equal($"size {0x400000 - start}, erase 4096, write 1\r\n", Encoding.UTF8.GetString(run.Serial));
        Assert.Equal(string.Create(CultureInfo.InvariantCulture,
            $"storage {(0x400000 - start) / 1024} KB: SPI flash 0x{start:x}-0x3fffff, erased 4096 bytes at a time"), build.Storage!.Text);
        Assert.Equal("hello"u8.ToArray(), chip!.Flash.AsSpan(0x400000 - 4096 + 3, 5).ToArray());
        Assert.True(chip.CacheOn);
    }

    [XtensaFact]
    public void A_heap_object_over_the_ROMs_flashchip_pointer_is_written_read_back_and_comes_back_as_it_was()
    {
        // 52000 bytes: most of the 56 KB heap (0x3FFF0000-0x3FFFE000), so over 0x3FFFC714
        var build = Build("OverRomData", """
            var big = new byte[52000];
            for (var i = 0; i < big.Length; i++)
            {
                big[i] = (byte)(i * 7 + 3);
            }

            var units = (big.Length + Storage.EraseSize - 1) / Storage.EraseSize * Storage.EraseSize;
            var start = Storage.Size - units;
            var erased = Storage.Erase(start, units);
            var written = Storage.Write(start, big);
            Span<byte> piece = stackalloc byte[256];
            var same = 0;
            for (var at = 0; at < big.Length; at += piece.Length)
            {
                var part = piece[..Math.Min(piece.Length, big.Length - at)];
                Storage.Read(start + at, part);
                for (var i = 0; i < part.Length; i++)
                {
                    same += part[i] == big[at + i] ? 1 : 0;
                }
            }

            var intact = 0;
            for (var i = 0; i < big.Length; i++)
            {
                intact += big[i] == (byte)(i * 7 + 3) ? 1 : 0;
            }

            Console.WriteLine(erased ? "erased" : "not erased");
            Console.WriteLine(written ? "written" : "not written");
            Console.WriteLine(same);
            Console.WriteLine(intact);
            """);

        Esp8266Chip? chip = null;
        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = build.OutputPath, Milliseconds = 2000 },
            setUp: c => chip = (Esp8266Chip)c);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("erased\r\nwritten\r\n52000\r\n52000\r\n", Encoding.UTF8.GetString(run.Serial));
        // the array's bytes are at 0x3FFFC714 (each 7 more than the one before), as the program left them
        var at = (int)(Esp8266Chip.FlashChipPointer - 0x3FFE8000);
        for (var i = at - 8; i < at + 8; i++)
        {
            Assert.Equal((byte)(chip!.Ram[i] + 7), chip.Ram[i + 1]);
        }
    }

    [XtensaFact]
    public void The_interrupts_wait_while_a_sector_is_erased_and_no_handler_runs_with_the_cache_off()
    {
        var build = Build("Stall", """
            Pin.Output(12);
            Timing.EveryMicroseconds(1000);
            Timing.DelayMilliseconds(10);
            var last = Storage.Size - Storage.EraseSize;
            var erased = Storage.Erase(last, Storage.EraseSize);
            Timing.DelayMilliseconds(10);
            Timing.Stop();
            Console.WriteLine(erased ? "erased" : "not erased");

            partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(12);
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = build.OutputPath, Milliseconds = 500 });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("erased\r\n", Encoding.UTF8.GetString(run.Serial));
        var ticks = run.Pins.Where(p => p.Pin == "GPIO12").Select(p => p.Milliseconds).Skip(1).ToList();
        var gaps = ticks.Zip(ticks.Skip(1), (a, b) => b - a).ToList();
        // a tick every millisecond, but one gap of the erase's 45 ms (the ROM's SPIEraseSector with the interrupts masked)
        Assert.InRange(gaps.Max(), Esp8266Chip.SectorEraseMilliseconds, Esp8266Chip.SectorEraseMilliseconds + 1.5);
        Assert.Equal(1, gaps.Count(gap => gap > 2));
    }

    [XtensaFact]
    public void Settings_keeps_its_values_from_one_run_to_the_next()
    {
        var build = Build("Settings", """
            using ChipSharp.Components;

            var boots = Settings.GetInt(1) + 1;
            Settings.SetInt(1, boots);
            Span<byte> name = stackalloc byte[16];
            var had = Settings.Get(2, name);
            Settings.Set(2, "kitchen"u8);
            var length = Settings.Get(2, name);
            Settings.Set(3, "gone"u8);
            var removed = Settings.Remove(3);
            Console.WriteLine("boots " + boots + ", name " + had + " then " + length + ", removed " + removed + ", " + Settings.Get(3, name));
            """, components: true);

        Esp8266Chip? chip = null;
        var first = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = build.OutputPath, Milliseconds = 2000 },
            setUp: c => chip = (Esp8266Chip)c);
        Assert.Equal(0, first.ExitCode);
        Assert.Equal("boots 1, name -1 then 7, removed True, -1\r\n", Encoding.UTF8.GetString(first.Serial));

        // the flash as the first run left it, image and all, booted again
        var again = Path.Combine(_scratch, "SettingsAgain.bin");
        File.WriteAllBytes(again, chip!.Flash);
        var second = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = again, Milliseconds = 2000 });
        Assert.Equal(0, second.ExitCode);
        Assert.Equal("boots 2, name 7 then 7, removed True, -1\r\n", Encoding.UTF8.GetString(second.Serial));
    }

    /// <summary>
    /// chipsim's --flash-file (<see cref="SimulationOptions.FlashFile"/>) on the ESP8266: the first run, with no file yet,
    /// writes the module's 4 MB to it; the next run on it finds what Settings kept (boot 1, then boot 2). Another program
    /// on the same file runs its own code, the image's bytes taken from the image as chipsharp flash writes them over the
    /// flash, and finds the count too.
    /// </summary>
    [XtensaFact]
    public void A_flash_file_keeps_the_flash_from_one_run_to_the_next_with_the_image_written_over_it()
    {
        var boots = Build("Boots", """
            using ChipSharp.Components;

            var boots = Settings.GetInt(1) + 1;
            Settings.SetInt(1, boots);
            Console.WriteLine("boot " + boots);
            """, components: true);
        var kept = Path.Combine(_scratch, "boots.bin");

        Assert.Equal("boot 1\r\n", Run(boots.OutputPath));
        Assert.Equal(Esp8266Chip.FlashBytes, new FileInfo(kept).Length);
        Assert.Equal("boot 2\r\n", Run(boots.OutputPath));

        var other = Build("Other", """
            using ChipSharp.Components;

            var boots = Settings.GetInt(1) + 1;
            Settings.SetInt(1, boots);
            Console.WriteLine("another program, boot " + boots);
            """, components: true);
        Assert.Equal("another program, boot 3\r\n", Run(other.OutputPath));

        string Run(string image)
        {
            var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = image, Milliseconds = 500, FlashFile = kept });
            Assert.Equal(0, run.ExitCode);
            return Encoding.UTF8.GetString(run.Serial);
        }
    }

    private BuildResult Build(string name, string statements, bool components = false)
    {
        var source = "using System;\nusing ChipSharp.Hardware;\n" + (components ? "" : "\n") + statements;
        var dll = Path.Combine(_scratch, name + ".dll");
        Directory.CreateDirectory(_scratch);
        string[] references = components
            ? [typeof(ChipSharp.Hardware.Pin).Assembly.Location, typeof(ChipSharp.Components.Settings).Assembly.Location]
            : [typeof(ChipSharp.Hardware.Pin).Assembly.Location];
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], references, name));
        if (components)
        {
            // the build reads ChipSharp.Components beside the program, as it is in a project's output
            File.Copy(references[1], Path.Combine(_scratch, Path.GetFileName(references[1])), overwrite: true);
        }

        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "d1-mini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
        });
    }
}
