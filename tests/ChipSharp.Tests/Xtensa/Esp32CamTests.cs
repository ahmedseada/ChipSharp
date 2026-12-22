using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The AI-Thinker ESP32-CAM (<c>esp32-cam</c>, not yet tried on a real board): its board file (the ESP32's chip and
/// runtime, the ESP32-CAM-MB's CH340, its two LEDs); what <c>chipsharp check</c> leaves a program there (the headers'
/// GPIO 0-4 and 12-15, and the red LED's 33) and refuses (the module's flash, 6-11; the PSRAM's 16 and 17; the camera's
/// pins, on no header), each refusal naming the pin's use; and its example, esp32cam-blink: built as its README says,
/// run in chipsim's esp32 with the README's command, and booted by the ESP32's own ROM in Espressif's QEMU, whose memory
/// trace shows what the program writes to GPIO 33's registers (QEMU models no GPIO).
/// </summary>
public sealed partial class Esp32CamTests(ITestOutputHelper output) : IDisposable
{
    private const string Target = "esp32-cam";

    private static readonly XtensaExamples Board = XtensaExamples.Esp32Cam;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_board_is_the_ESP32_with_4_MB_of_flash_at_40_MHz_flashed_by_esptool_and_its_two_LEDs()
    {
        var board = XtensaBuild.Board(Target);

        Assert.Equal([Target, "esp32", "xtensa"], board.InheritanceChain);
        Assert.Equal(("esp32", "esp", "esp-rom"), (board.Runtime, board.Image, board.Flasher));   // esptool: --flasher esptool
        Assert.Equal("4MB", board.Setting("esp.flashSize"));
        Assert.Equal("40000000", board.Setting("clockHz"));
        Assert.Equal(("33", "4"), (board.Pins["LED"], board.Pins["FLASH_LED"]));

        // the chip's: the memories, the esptool settings (0x1000), the capabilities; but the heap, which is the board's 4 MB
        var chip = XtensaBuild.Board("esp32-devkitc");
        // of PSRAM and SRAM1, memory regions of their own (Esp32CamTests.Psram.cs), and DRAM, SRAM2's 192 KB for the
        // variables and the stack (the chip's takes SRAM1 too, for its heap; the DevKitC's then a WROVER's PSRAM, when it
        // answers: OptionalPsramTests)
        Assert.Equal(((256UL << 10) + (4UL << 20), 4224UL << 10), (chip.HeapSize, board.HeapSize));
        Assert.Equal(chip.Memory.Where(region => region.Key is not "dram" and not "psram")
            .Append(new("dram", new MemoryRegion(0x3FFB_0000, 0x3_0000)))
            .Append(new("psram", new MemoryRegion(0x3F80_0000, 0x40_0000))).Append(new("sram1", new MemoryRegion(0x3FFE_0000, 0x2_0000)))
            .ToHashSet(), board.Memory.ToHashSet());
        // the chip's capabilities, and the board's OV2640 on its camera connector (CameraBus: "camera")
        Assert.Equal(chip.Capabilities.Where(c => c.Key != "heap").Append(new("camera", "true")).ToHashSet(),
            board.Capabilities.Where(c => c.Key != "heap").ToHashSet());
        Assert.All(new[] { "esptool.chip", "esptool.offset", "esptool.baud" }, key => Assert.Equal(chip.Setting(key), board.Setting(key)));

        // but its buttons and port, the MB's IO0 and the ESP32-CAM's RST, the MB's CH340 (chipsharp flash's messages)
        Assert.Equal(("IO0", "RST", "micro-USB"),
            (board.Setting("esptool.buttons.boot"), board.Setting("esptool.buttons.reset"), board.Setting("esptool.connector")));
    }

    [Fact]
    public void Check_leaves_a_program_the_headers_pins_and_the_LEDs()
    {
        var check = Check("""
            using ChipSharp.Hardware;

            Pin.Output(33);
            Pin.Output(4);
            Pin.Input(0, Pull.Up);
            Pin.Watch(0);
            Pin.Input(12, Pull.Down);
            Pin.Output(15);
            Pwm.Output(4, 5000);
            Pwm.Output(33, 1000);
            Adc.Input(13);
            Adc.Input(14);
            I2c.Open(0, 14, 15, 400_000);
            Spi.Open(0, 14, 13, 12, 40_000_000, 0);
            Uart.Open(1, 2, 4, 115200);
            Uart.Open(0, 1, 3, 115200);

            [Interrupt(Event.Pin)]
            static void Pressed() => Pin.Toggle(33);
            """);

        Assert.True(check.IsSupported, Lines(check));
    }

    [Fact]
    public void Check_refuses_the_flashs_the_PSRAMs_and_the_cameras_pins_naming_their_use()
    {
        var problems = Lines(Check("""
            using ChipSharp.Hardware;

            Pin.Output(6);
            Pin.Output(11);
            Pin.Output(16);
            Pin.Input(17);
            Pin.Output(32);
            Pin.Input(35);
            Pin.Watch(25);
            Pin.Output(37);
            Adc.Input(36);
            Adc.Input(4);
            Adc.Input(12);
            I2c.Open(0, 26, 27, 100_000);
            Uart.Open(1, 33, 3, 9600);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(33);
            """));

        output.WriteLine(problems);
        Assert.Equal(14, problems.Split('\n').Length);   // the pins' problems alone: one a pin, I2C's two
        // the board's "pinUses" give each refusal its reason; the pins keep their numbers ("pinNames" is the board's
        // labels, and it has none of its own)
        const string Pins = "A pin a program uses can be GPIO 0 to 4, 12 to 15 or 33.";
        Assert.Contains($"GPIO 6 cannot be a pin a program uses on the target '{Target}'. GPIO 6 is the module's SPI flash " +
            $"(its CLK). {Pins}", problems);
        Assert.Contains("GPIO 11 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 11 is the module's SPI flash (its CMD).",
            problems);
        Assert.Contains("GPIO 16 is the PSRAM's CS (IO16 on the header): the runtime's, for the heap.", problems);
        Assert.Contains("GPIO 17 is the PSRAM's clock: the runtime's, for the heap.", problems);
        Assert.Contains("GPIO 32 is the camera's power switch (low powers the camera).", problems);
        Assert.Contains("GPIO 35 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 35 is the camera's D7.", problems);
        Assert.Contains("GPIO 25 cannot be watched (the pin event) on the target 'esp32-cam'. GPIO 25 is the camera's VSYNC.",
            problems);
        Assert.Contains("GPIO 37 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 37 is not brought out by the " +
            "ESP32-S module.", problems);
        Assert.Contains("GPIO 36 cannot be an analog input on the target 'esp32-cam'. GPIO 36 is the camera's D4.", problems);
        Assert.Contains("GPIO 4 cannot be an analog input on the target 'esp32-cam'. GPIO 4 is the flash LED's switch (high " +
            "lights it) and the microSD slot's D1.", problems);
        Assert.Contains("GPIO 12 cannot be an analog input on the target 'esp32-cam'. GPIO 12 is the microSD slot's D2 and a " +
            "strapping pin (high at reset: the flash at 1.8 V, which this module's does not start at). An analog input can be " +
            "GPIO 13 or 14.", problems);
        Assert.Contains($"GPIO 26 is not an SDA pin of I2C bus 0 (I2c.Open's sda) on target '{Target}'. GPIO 26 is the " +
            "camera's SIOD. Its SDA pins are GPIO 0 to 4 and 12 to 15.", problems);
        Assert.Contains("GPIO 33 cannot be UART1's TX on the target 'esp32-cam'. GPIO 33 is the red LED (lit when low), on no " +
            "header.", problems);
        Assert.DoesNotMatch(@"\bpins? \d", problems);
    }

    [Fact]
    public void The_example_has_a_README_with_its_commands_a_circuit_of_the_board_alone_and_a_portable_program()
    {
        // and the camera's two (CameraBus): esp32cam-snapshot, esp32cam-i2s-probe; and the SD bus's esp32cam-sd-card
        Assert.Equal(["esp32cam-blink", "esp32cam-i2s-probe", "esp32cam-sd-card", "esp32cam-snapshot"], Board.Examples());
        Board.CheckFolder("esp32cam-blink");

        Assert.Equal([33], XtensaExamples.ReadmePins("esp32cam-blink"));
        Assert.Empty(XtensaExamples.Wires("esp32cam-blink"));
        Assert.Contains("Not yet tried on a real board", XtensaExamples.Readme("esp32cam-blink"), StringComparison.Ordinal);
        Assert.Contains("Not yet tried on a real board", XtensaExamples.Program("esp32cam-blink"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The red LED on GPIO 33 (lit when low): Pin.Output drives the level GPIO_OUT has from start-up, low (the LED on),
    /// the first toggle at once (off), then a change every 500 ms; nothing on the console.
    /// </summary>
    [XtensaExampleFact]
    [RunsLong]
    public async Task The_blink_toggles_the_red_LEDs_GPIO33_every_half_second_in_chipsim()
    {
        var example = await Board.BuildAsync("esp32cam-blink", _scratch, output);

        var run = Board.Run(example, Board.ReadmeOptions(example.Name));

        Assert.Equal(["GPIO33"], run.Pins.Select(pin => pin.Pin).Distinct());
        var led = XtensaExamples.Levels(run, 33);
        Assert.True(led.Select(p => p.State).SequenceEqual(["low", "high", "low", "high", "low"]), $"{example}\n{run}");
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.1);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }

        Assert.Empty(Board.Text(run));
    }

    /// <summary>
    /// The blink built for esp32-cam as chipsharp build builds it, its ROM-direct image (Name.rom.bin) at the ROM's 0x1000
    /// in QEMU's esp32 machine, booted by the chip's own ROM: it starts and runs on to the end of the time. QEMU models no
    /// GPIO (its registers read 0), so what the program writes is what QEMU's memory trace logs: GPIO 33's pad given to
    /// the GPIO with its input on (IO_MUX's 32K_XN), the matrix's simple output and its GPIO_ENABLE1 bit; then each toggle
    /// a write of GPIO_OUT1 (the read gives 0, so each write sets bit 1), and between two toggles one alarm of TIMG0's
    /// timer 0 (8 ticks a microsecond), 500 ms after the one before. The run's limit counts instructions, and a WAITI skips
    /// to the next alarm, so a few simulated milliseconds of instructions take the program through many blinks.
    /// </summary>
    [QemuFact]
    [RunsLong]
    public async Task The_blink_boots_from_the_ROM_in_QEMU_and_toggles_GPIO33_on_an_alarm_every_500_ms()
    {
        var project = ExampleProjects.Project("esp32cam-blink");
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var built = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = Target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, Target),
            KeepIntermediates = true,
        });
        var folder = Path.Combine(_scratch, "qemu");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = built.FlashPath,
            Symbols = Path.ChangeExtension(built.OutputPath, ".elf"),
            IcountShift = 6,   // 64 ns an instruction: the ROM's own waits take long at 4 ns
            Milliseconds = 20,
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Started, run.ToString());
        Assert.True(run.Stop == QemuStop.TimeUp, run.ToString());
        Assert.Contains("entry 0x", System.Text.Encoding.ASCII.GetString(run.Boot), StringComparison.Ordinal);
        Assert.Empty(run.Text);

        var writes = Writes(folder);
        Assert.Contains((0x3ff49020u, (2u << 12) | (1u << 9)), writes);   // IO_MUX GPIO33: MCU_SEL 2 (the GPIO), FUN_IE
        Assert.Contains((0x3ff445b4u, 0x100u), writes);                   // GPIO_FUNC33_OUT_SEL_CFG: the simple output
        Assert.Contains((0x3ff44030u, 1u << 1), writes);                  // GPIO_ENABLE1_W1TS: GPIO 33's bit

        // the toggles (GPIO_OUT1 ^= GPIO 33's bit) and the delays' alarms (T0ALARMLO, then T0ALARMHI): one alarm after
        // each toggle, the first 500 ms after the timer's start-up, each 500 ms (and a few microseconds of the loop) on
        var toggles = 0;
        var alarms = new List<ulong>();
        uint? low = null;
        foreach (var (address, value) in writes)
        {
            switch (address)
            {
                case 0x3ff44010u:
                    Assert.Equal(1u << 1, value);
                    Assert.Equal(toggles, alarms.Count);
                    toggles++;
                    break;
                case 0x3ff5f010u:
                    low = value;
                    break;
                case 0x3ff5f014u when low is { } lowWord:
                    alarms.Add(((ulong)value << 32) | lowWord);
                    low = null;
                    break;
            }
        }

        Assert.True(toggles >= 10, $"{toggles} toggles\n{run}");
        Assert.InRange(alarms[0], 4_000_000UL, 4_008_000UL);
        for (var i = 1; i < alarms.Count; i++)
        {
            Assert.InRange(alarms[i] - alarms[i - 1], 4_000_000UL, 4_000_800UL);
        }

        output.WriteLine($"booted by the ROM: {toggles} toggles, {alarms.Count} alarms 500 ms apart; {run.Instructions} instructions");
    }

    private static AnalysisResult Check(string source)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "CamCheck");
        return XtensaBuild.Check(assembly, "CamCheck", XtensaBuild.Board(Target));
    }

    private static string Lines(AnalysisResult check) =>
        string.Join("\n", check.Groups.SelectMany(group => group.Problems.Select(problem => problem.Line)));

    /// <summary>The register writes QEMU's memory trace logged in the run's folder, in order: the address and the value.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine().Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    [GeneratedRegex(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b")]
    private static partial Regex WriteLine();
}
