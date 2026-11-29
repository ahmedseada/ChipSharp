using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32's runtime (src/ChipSharp.Runtime.Esp32) as <c>chipsharp build</c> and <c>chipsharp check</c> take it for
/// esp32-devkitc: the pins the board keeps refused before the program runs, the one CPU clock the runtime runs at, what a
/// program links (only what it uses), and the RTC pads' pulls in chipsim's esp32, which models them as the chip has them
/// (RTCIO's RUE and RDE; IO_MUX's FUN_WPU and FUN_WPD do nothing there: ESP32 errata GPIO-3.6). The runtime's runs are
/// the conformance suite's esp32-devkitc cases (chipsim) and <see cref="Qemu.Esp32RuntimeQemuTests"/> (QEMU).
/// </summary>
public sealed class Esp32RuntimeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Check_refuses_the_modules_flash_pins_and_takes_the_others_the_chip_has()
    {
        static string Problems(string source)
        {
            var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
            var check = XtensaBuild.Check(assembly, "Refused", XtensaBuild.Board("esp32-devkitc"));
            return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
        }

        var flash = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(6);
            Pin.Write(11, true);
            Pin.Watch(9);
            Pin.Output(20);
            Pin.Input(37);
            Pin.Watch(38);
            """);
        Assert.True(flash.Contains("6 cannot be a pin a program uses"), flash);
        Assert.True(flash.Contains("11 cannot be a pin a program uses"), flash);
        Assert.True(flash.Contains("9 cannot be watched"), flash);
        Assert.True(flash.Contains("20 cannot be a pin a program uses"), flash);
        // GPIO37 and GPIO38 are the chip's, but neither the WROOM-32 nor the DevKitC's headers bring them out
        Assert.True(flash.Contains("37 cannot be a pin a program uses"), flash);
        Assert.True(flash.Contains("38 cannot be watched"), flash);

        var free = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(5);
            Pin.Output(32);
            Pin.Input(39);
            Pin.Input(0, Pull.Up);
            Pin.Input(12, Pull.Down);
            Pin.WatchFalling(33);

            [Interrupt(Event.Pin)]
            static void Pressed() => Pin.Toggle(5);
            """);
        Assert.Equal("", free);
    }

    [XtensaFact]
    public void A_clockHz_other_than_the_crystals_40_MHz_is_a_build_error()
    {
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, File.ReadAllText(file).Replace("\"clockHz\": 40000000", "\"clockHz\": 240000000", StringComparison.Ordinal));
        }

        var target = XtensaBuild.Board("esp32-devkitc");
        var fast = new TargetLoader(targets).Load("esp32-devkitc");

        var error = Assert.Throws<ChipSharpException>(() => new Runtime.Esp32.Esp32Runtime().Startup(fast));

        Assert.Contains("'clockHz' is \"240000000\"; the esp32 runtime runs the CPU at 40000000", error.Message);
        new Runtime.Esp32.Esp32Runtime().Startup(target);
    }

    /// <summary>A blink, a button on the pin event, the console both ways, and objects: the four kinds of program.</summary>
    public static TheoryData<string, string> Programs => new()
    {
        { "Blink", "Pin.Output(25);\nwhile (true)\n{\n    Pin.Toggle(25);\n    Timing.DelayMilliseconds(500);\n}" },
        { "Button", "Pin.Output(25);\nPin.Input(33, Pull.Up);\nPin.WatchFalling(33);\nwhile (true)\n{\n    Timing.DelayMilliseconds(1000);\n}\n" +
            "[Interrupt(Event.Pin)]\nstatic void Pressed() => Pin.Toggle(25);" },
        { "Echo", "Console.WriteLine(\"Name?\");\nConsole.WriteLine(Console.ReadLine());" },
    };

    [XtensaTheory]
    [MemberData(nameof(Programs))]
    public void A_program_links_only_the_runtime_it_uses(string name, string statements)
    {
        var source = "using System;\nusing ChipSharp.Hardware;\n\n" + statements;
        var dll = Path.Combine(_scratch, name + ".dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            KeepIntermediates = true,
        });
        var symbols = ElfFile.Read(Path.Combine(_scratch, name, name + ".elf")).Symbols.Keys.ToHashSet(StringComparer.Ordinal);

        // always: the start-up with the clock switch, the runtime's own interrupt handlers the dispatch names (the delays'
        // alarm, UART0's input, and for the pins' changes a call through a pointer: the handler itself only in a program
        // that watches a pin), the halt that sends what UART0 holds
        Assert.Contains("chipsharp_chip_init", symbols);
        Assert.Contains("chipsharp_isr_irq2", symbols);
        Assert.Contains("chipsharp_isr_irq9", symbols);
        Assert.Equal(name == "Button", symbols.Contains("pins_changed"));
        Assert.Contains("chipsharp_before_halt", symbols);
        // what the program calls, and nothing it does not: no heap without objects, no console reading without
        // Console.Read, no pull without Pull, no timer event without Timing.Every
        Assert.Equal(name == "Echo", symbols.Contains("ChipSharp_Runtime_ConsoleRead"));
        Assert.Equal(name == "Echo", symbols.Contains("chipsharp_heap_memory"));
        Assert.Equal(name == "Button", symbols.Contains("ChipSharp_Runtime_PinInputPull"));
        Assert.Equal(name == "Button", symbols.Contains("ChipSharp_Runtime_PinWatchFalling"));
        Assert.Equal(name != "Echo", symbols.Contains("ChipSharp_Runtime_PinOutput"));
        Assert.DoesNotContain("ChipSharp_Runtime_TimerEveryMilliseconds", symbols);
        Assert.Equal(name == "Echo", result.Memory.Heap > 0);
    }

    [XtensaFact]
    public void In_chipsim_an_RTC_pads_pulls_are_RTCIOs_and_IO_MUXs_pull_works_on_the_other_pads()
    {
        // GPIO33 (32K_XN) is an RTC pad: IO_MUX's FUN_WPU (bit 8 of 0x3ff49020) does nothing there, RTCIO XTAL_32K_PAD's
        // X32N_RUE (bit 27 of 0x3ff4848c) pulls it up, and its MUX_SEL (bit 18) gives the pad to the RTC: the GPIO reads 0.
        // GPIO5 is not: IO_MUX's FUN_WPU (0x3ff4906c) pulls it up.
        const string source = """
            using System;
            using ChipSharp.Hardware;

            Pin.Input(33);
            Registers.Write(0x3ff49020, Registers.Read(0x3ff49020) | (1u << 8));
            Console.WriteLine(Pin.Read(33));
            Registers.Write(0x3ff4848c, Registers.Read(0x3ff4848c) | (1u << 27));
            Console.WriteLine(Pin.Read(33));
            Registers.Write(0x3ff4848c, Registers.Read(0x3ff4848c) | (1u << 18));
            Console.WriteLine(Pin.Read(33));
            Pin.Input(5);
            Registers.Write(0x3ff4906c, Registers.Read(0x3ff4906c) | (1u << 8));
            Console.WriteLine(Pin.Read(5));
            """;
        var program = XtensaBuild.Build(source, "RtcPulls", _scratch, XtensaBuild.Board("esp32-devkitc"));

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32", Image = program.Elf, Milliseconds = 50 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\nTrue\r\nFalse\r\nTrue\r\n", System.Text.Encoding.UTF8.GetString(run.SerialOf("UART0")));
        Assert.IsType<EspXtensaChip>(run.Chip);
    }
}
