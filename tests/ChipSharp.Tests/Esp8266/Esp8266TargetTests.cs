using ChipSharp.Abstractions;
using ChipSharp.Runtime.Esp8266;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The ESP8266's target files (targets/chip/esp8266.json, targets/board/d1-mini.json) as ChipSharp reads them: the
/// LX106's capabilities (no DIV32, no FPU, aligned access only), its memory (IRAM, DRAM, the flash through the cache), the
/// link's regions with the code that runs from IRAM before the cache is on ("link.ramCode"), the image and flasher, the
/// one clock the runtime runs at; and what chipsharp check refuses on the D1 Mini: its analog input (saying why), a
/// pull-down, the module's flash pins, a watch of GPIO16. Nothing here needs a tool.
/// </summary>
public sealed class Esp8266TargetTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_D1_Mini_is_an_ESP8266_on_the_Xtensa_architecture_with_the_call0_runtime_and_the_LX106s_capabilities()
    {
        var board = Targets.Load("d1-mini");

        Assert.Equal(["d1-mini", "esp8266", "xtensa"], board.InheritanceChain);
        Assert.True(board.IsComplete);
        Assert.Equal(("esp8266", "esp8266", "llvm", "xtensa-esp-unknown-elf"), (board.Runtime, board.Cpu, board.Backend, board.Triple));
        Assert.Equal(("esp8266", "esptool", "52000000"), (board.Setting("image"), board.Setting("flasher"), board.Setting("clockHz")));
        Assert.False(board.HasCapability("hwDivide"));
        Assert.False(board.HasCapability("fpu"));
        Assert.False(board.HasCapability("unalignedAccess"));
        Assert.False(board.HasCapability("pullDown"));
        Assert.False(board.HasCapability("wifi"));
        Assert.True(board.HasConsole);
        Assert.Equal(56UL << 10, board.HeapSize);
        Assert.Equal(("1", "0", "8", "true", "true"), (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"],
            board.Capabilities["i2c"], board.Capabilities["spi"]));
        Assert.Contains("libphy.a", board.Setting("adcRefused"));
        Assert.Equal(("15", "0x00003fff"), (board.Setting("vectors"), board.Setting("xtensa.level1Interrupts")));
        Assert.Equal(("10", "11", "12"), (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"),
            board.Setting("interrupts.uart.irq")));
        Assert.Contains("-fintegrated-as", Assert.IsType<System.Text.Json.Nodes.JsonArray>(
            ((System.Text.Json.Nodes.JsonObject)board.Settings["clang"]!)["flags"]).Select(f => f!.ToString()));
    }

    [Fact]
    public void The_ESP8266s_memory_is_IRAM_DRAM_and_the_flash_the_cache_maps_from_offset_0x10000()
    {
        var board = Targets.Load("d1-mini");

        Assert.Equal(new MemoryRegion(0x40100000, 0x8000), board.Memory["iram"]);
        Assert.Equal(new MemoryRegion(0x3FFE8000, 0x18000), board.Memory["dram"]);
        Assert.Equal(new MemoryRegion(0x40210000, 0xF0000), board.Memory["irom"]);
        Assert.Equal(("irom", "dram", "iram", "dram", "dram"), (board.Setting("link.code"), board.Setting("link.data"),
            board.Setting("link.ramCode"), board.Setting("link.constants"), board.Setting("link.dataLoad")));
        Assert.Equal(("esp8266", "0x0", "460800"), (board.Setting("esptool.chip"), board.Setting("esptool.offset"),
            board.Setting("esptool.baud")));
        Assert.Equal(("dio", "40m", "4MB"), (board.Setting("esp8266.flashMode"), board.Setting("esp8266.flashFreq"),
            board.Setting("esp8266.flashSize")));
    }

    [Fact]
    public void The_linker_script_puts_the_vectors_and_the_iram_code_in_IRAM_and_the_rest_in_the_flash()
    {
        var board = Targets.Load("d1-mini");
        var settings = ChipSettings.Read(board);
        var script = LinkerScript.Write(board, settings);

        Assert.Equal("iram", settings.RamCode?.Name);
        Assert.Contains("iram (rx) : ORIGIN = 0x40100000, LENGTH = 0x8000", script);
        Assert.Contains("irom (rx) : ORIGIN = 0x40210000, LENGTH = 0xf0000", script);
        Assert.Contains("  .vectors : ALIGN(0x400)\n  {\n    KEEP(*(.vectors))\n  } > iram", script);
        Assert.Contains("*(.iram.literal .iram.literal.* .iram.text.literal .iram.text.literal.* .iram.text .iram.text.*)", script);
        Assert.Contains("    *(.literal .literal.* .text .text.*)", script);
        Assert.Contains("  } > irom", script);
        Assert.Contains(".rodata : ALIGN(4)", script);
        // the other chips' scripts have no ramCode region: their vectors stay in their code region
        var esp32 = Targets.Load("esp32-devkitc");
        var esp32Script = LinkerScript.Write(esp32, ChipSettings.Read(esp32));
        Assert.DoesNotContain(".iram.text", esp32Script);
        Assert.Contains("    KEEP(*(.vectors))\n  } > iram", esp32Script);
    }

    [Fact]
    public void A_ramCode_region_must_be_one_of_its_own()
    {
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        File.WriteAllText(Path.Combine(targets, "board", "same.json"),
            """{ "name": "same", "inherits": "d1-mini", "link": { "ramCode": "dram" } }""");
        var error = Assert.Throws<ChipSharpException>(() => ChipSettings.Read(new TargetLoader(targets).Load("same")));

        Assert.Contains("'link.ramCode' is \"dram\"", error.Message);
    }

    [Fact]
    public void The_runtime_runs_at_the_52_MHz_the_ROM_leaves_and_refuses_another_clock()
    {
        var board = Targets.Load("d1-mini");
        Esp8266Runtime.CheckClock(board);

        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, File.ReadAllText(file).Replace("\"clockHz\": 52000000", "\"clockHz\": 80000000", StringComparison.Ordinal));
        }

        var error = Assert.Throws<ChipSharpException>(() => Esp8266Runtime.CheckClock(new TargetLoader(targets).Load("d1-mini")));

        Assert.Contains("'clockHz' is \"80000000\"; the esp8266 runtime runs the CPU at 52000000", error.Message);
        Assert.Contains("closed PLL calibration", error.Message);
    }

    [Fact]
    public void Check_refuses_the_analog_input_saying_why_a_pull_down_the_flash_pins_and_a_watch_of_GPIO16()
    {
        var adc = Problems("""
            using ChipSharp.Hardware;

            Adc.Input(17);
            var value = Adc.Read(17);
            """);
        Assert.True(adc.Contains("ChipSharp.Hardware.Adc needs analog inputs (an ADC), and the target 'd1-mini' has none " +
            "ChipSharp can read: the ESP8266's ADC (A0) is read only through Espressif's closed PHY library"), adc);

        var pins = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(6);
            Pin.Input(11);
            Pin.Input(4, Pull.Down);
            Pin.Watch(16);

            [Interrupt(Event.Pin)]
            static void Changed() { }
            """);
        Assert.True(pins.Contains("6 cannot be a pin a program uses"), pins);
        Assert.True(pins.Contains("11 cannot be a pin a program uses"), pins);
        Assert.True(pins.Contains("Pull.Down"), pins);
        Assert.True(pins.Contains("pin 16 (D0) cannot be watched"), pins);

        var free = Problems("""
            using ChipSharp.Hardware;

            Pin.Output(2);
            Pin.Output(16);
            Pin.Input(14, Pull.Up);
            Pin.WatchFalling(0);
            I2c.Open(0, 4, 5, 100000);
            Spi.Open(0, 14, 13, 12, 1000000, 0);
            Uart.Open(0, 1, 3, 115200);
            Pwm.Output(15, 1000);

            [Interrupt(Event.Pin)]
            static void Pressed() => Pin.Toggle(2);
            """);
        Assert.Equal("", free);
    }

    private static string Problems(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");
        var check = XtensaBuild.Check(assembly, "Refused", Targets.Load("d1-mini"));
        return string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));
    }
}
