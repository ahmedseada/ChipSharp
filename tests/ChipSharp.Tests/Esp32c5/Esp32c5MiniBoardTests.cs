using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Image.Esp;
using ChipSharp.Setup;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c5;

/// <summary>
/// The ESP32-C5 Mini (<c>esp32c5-mini</c>; not yet tried on a real board): the ESP32-C5HF4 on NiceMCU's small board, the
/// chip's file with 4 MB of flash, one USB-C port (the chip's own USB Serial/JTAG, so no driver), the red LED on GPIO 23
/// (lit when low) and BOOT on GPIO 28. What <c>chipsharp check</c> leaves a program there (GPIO 0-12 and 15, the
/// headers', and 23 and 28) and refuses (USB, the pins the board does not bring out), the image's flash size, esptool's
/// settings, and a program that blinks the board's LED, built for it and run in chipsim's esp32c5; the Mini's own example
/// (examples/esp32c5mini-blink) as its README builds and runs it, and the esp32c5-* examples whose READMEs have a section
/// for the Mini built for it as the sections say.
/// </summary>
public sealed partial class Esp32c5MiniBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static TargetDescription Board => Shipped.Load("esp32c5-mini");

    [Fact]
    public void The_board_is_the_chip_with_4_MB_of_flash_one_USB_port_its_LED_on_GPIO_23_and_BOOT_on_GPIO_28()
    {
        var board = Board;
        var tools = TargetTools.Read(board);

        Assert.Equal(["esp32c5-mini", "esp32c5", "riscv32"], board.InheritanceChain);
        Assert.Equal(("esp", "esp-rom", "4MB", "48000000"),
            (board.Image, board.Flasher, board.Setting("esp.flashSize"), board.Setting("clockHz")));
        Assert.Equal(("23", "28"), (board.Pins["LED"], board.Pins["BOOT"]));
        Assert.Empty(tools.Flash);                    // esp-rom, ChipSharp's own
        Assert.Equal(["esptool"], tools.Fallback);    // for --flasher esptool
        Assert.Empty(tools.Drivers);
        // esptool as for every ESP32-C5: its chip, and the image at 0x2000, where the ROM looks for it
        Assert.Equal(new EsptoolSettings("esp32c5", "0x2000", 460800), EsptoolSettings.Read(board));
    }

    [Fact]
    public void The_header_pins_the_LED_and_BOOT_are_allowed()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Output(23);
            Pin.Input(28, Pull.Up);
            Pin.Input(15, Pull.Up);
            Pin.Input(0, Pull.Down);
            Pin.Output(7);
            Adc.Input(1);
            Adc.Input(6);
            Pwm.Output(10, 50);
            I2c.Open(0, 4, 5, 100_000);
            Spi.Open(0, 8, 9, 2, 1_000_000, 0);
            Uart.Open(0, 11, 12, 115200);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Allowed");

        var check = Esp32c5Build.Check(assembly, "Allowed", Board);

        Assert.True(check.IsSupported, string.Join("\n", check.Groups.SelectMany(g => g.Problems.Select(p => p.Line))));
    }

    [Fact]
    public void USB_and_the_pins_the_board_does_not_bring_out_are_refused()
    {
        var assembly = CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Output(13);
            Pin.Output(14);
            Pin.Output(16);
            Pin.Output(22);
            Pin.Output(24);
            Pin.Watch(27);
            Pwm.Output(25, 50);
            I2c.Open(0, 26, 5, 100_000);
            Adc.Input(7);
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Refused");

        var check = Esp32c5Build.Check(assembly, "Refused", Board);
        var problems = string.Join("\n", check.Groups.SelectMany(g => g.Problems.Select(p => p.Line)));

        Assert.False(check.IsSupported);
        foreach (var pin in new[] { 13, 14, 16, 22, 24 })
        {
            Assert.Contains($"{pin.ToString(CultureInfo.InvariantCulture)} cannot be a pin a program uses on the target 'esp32c5-mini'",
                problems);
        }

        Assert.Contains("27 cannot be watched", problems);
        Assert.Contains("25 cannot be a PWM output", problems);
        Assert.Contains("GPIO 26 is not an SDA pin", problems);
        Assert.Contains("GPIO 7 cannot be an analog input", problems);
    }

    [Fact]
    public void The_image_says_4_MB_of_flash()
    {
        var elf = EspImageTests.Elf(0x40800000, (0x40800000, [1, 2, 3, 4]));

        var bytes = EspImageFormat.Make(elf, Board, "known.elf").Write();

        // magic, 1 segment, SPI mode dio (2), 4 MB at 40 MHz (0x20 | 0x0); the devkit's is 8 MB (0x30)
        Assert.Equal([0xE9, 1, 0x02, 0x20], bytes[..4]);
    }

    /// <summary>
    /// A blink of the board's own LED (GPIO 23, lit when low), built as <c>chipsharp build -t esp32c5-mini</c> builds it and
    /// run in chipsim's esp32c5 from the ROM-direct image: GPIO 23 changes every 500 ms.
    /// </summary>
    [PicoFact]
    public async Task A_blink_of_the_boards_LED_on_GPIO_23_runs_in_chipsim()
    {
        var dll = Path.Combine(_scratch, "MiniBlink.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            const int Led = 23;  // the ESP32-C5 Mini's red LED, lit when low
            Pin.Output(Led);
            while (true)
            {
                Pin.Toggle(Led);
                Timing.DelayMilliseconds(500);
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "MiniBlink"));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "esp32c5-mini", "-o",
            Path.Combine(_scratch, "esp32c5-mini"));

        Assert.True(exitCode == 0, error);
        var rom = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[1];
        Assert.Equal("MiniBlink.rom.bin", Path.GetFileName(rom));
        Assert.Equal(0x20, File.ReadAllBytes(rom)[3] & 0xF0);
        var run = Simulation.Run(SimulationOptions.Parse("esp32c5", [rom, "--ms", "1600"]));
        Assert.True(run.ExitCode == 0, run.ToString());
        var led = run.Pins.Where(p => p is { Pin: "GPIO23", State: "low" or "high" }).ToList();
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }
    }

    /// <summary>The Mini's own example, which blinks its red LED (GPIO 23): nothing to wire.</summary>
    private const string MiniExample = "esp32c5mini-blink";

    /// <summary>
    /// The freestanding esp32c5-* examples whose README has a section for the Mini ("## On the ESP32-C5 Mini"): the same
    /// program built with -t esp32c5-mini. The ESP-IDF ones' sections (wifi, web-get, ble-serial) give no size yet: their
    /// Mini build has not been run (no riscv32-esp-elf where they were written).
    /// </summary>
    private static readonly string[] Sectioned =
    [
        "esp32c5-adc-pwm", "esp32c5-blink", "esp32c5-button", "esp32c5-lcd-clock", "esp32c5-serial", "esp32c5-servo",
        "esp32c5-spi-shift-register", "esp32c5-storage", "esp32c5-timer-blink",
    ];

    public static TheoryData<string> SectionedExamples => [.. Sectioned];

    /// <summary>
    /// esp32c5mini-blink as its README builds and runs it: <c>chipsharp build -t esp32c5-mini</c> (the build's memory line
    /// the README quotes, the image's header 4 MB of flash), then the README's chipsim command (which the program's header
    /// gives too): GPIO 23 low and at once high, then a change every 500 ms.
    /// </summary>
    [PicoFact]
    public async Task The_Minis_blink_example_builds_for_the_Mini_and_blinks_GPIO_23_every_half_second_in_chipsim()
    {
        var (rom, memory, _) = await BuildForTheMiniAsync(MiniExample);
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, MiniExample, "README.md"));
        var command = readme.Split('\n').Select(line => line.Trim())
            .Single(line => line.StartsWith("chipsim esp32c5 chipsharp-output", StringComparison.Ordinal));
        Assert.Contains(command, File.ReadAllText(Path.Combine(Repository.Examples, MiniExample, "Program.cs")), StringComparison.Ordinal);
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(@"chipsharp-output\esp32c5-mini\Esp32c5MiniBlink.rom.bin", words[2]);

        var run = Simulation.Run(SimulationOptions.Parse("esp32c5", [rom, .. words[3..]]));

        Assert.Contains($"`{memory}`", readme, StringComparison.Ordinal);
        Assert.Equal(0x20, File.ReadAllBytes(rom)[3] & 0xF0);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Empty(run.SerialOf("USB"));
        var led = run.Pins.Where(p => p is { Pin: "GPIO23", State: "low" or "high" }).ToList();
        Assert.Equal(["low", "high", "low", "high", "low"], led.Select(p => p.State));
        Assert.InRange(led[0].Milliseconds, 0, 0.1);
        Assert.InRange(led[1].Milliseconds - led[0].Milliseconds, 0, 0.01);
        for (var i = 2; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.2);
        }
    }

    /// <summary>
    /// esp32c5mini-blink's folder: a README with the build and flash commands for the Mini and its "not yet tried" warning,
    /// a program of the portable API alone, and a Wokwi circuit on the C5 board Wokwi has (it has no Mini) with a red LED as
    /// the Mini's is wired: its anode on 3V3, its cathode on GPIO 23, lit when the pin is low.
    /// </summary>
    [Fact]
    public void The_Minis_blink_example_has_its_README_a_program_of_the_portable_API_and_a_circuit_of_the_LED_on_GPIO_23()
    {
        var folder = Path.Combine(Repository.Examples, MiniExample);
        Assert.Equal([MiniExample], Directory.GetDirectories(Repository.Examples, "esp32c5mini-*").Select(path => Path.GetFileName(path)));
        var readme = File.ReadAllText(Path.Combine(folder, "README.md"));
        foreach (var text in new[]
        {
            @"chipsharp build bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini",
            @"chipsharp flash bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini",
            "**Not yet tried on a real board.**", "not been tried in Wokwi", "`board-esp32-c5-devkitc-1`",
        })
        {
            Assert.Contains(text, readme, StringComparison.Ordinal);
        }

        var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);
        Assert.Contains("const int Led = 23;", program, StringComparison.Ordinal);
        Assert.Equal(["ChipSharp.Hardware"], ProjectReference().Matches(File.ReadAllText(ExampleProjects.Project(MiniExample)))
            .Select(match => match.Groups["name"].Value));

        var diagram = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "diagram.json")))!.AsObject();
        Assert.Equal("board-esp32-c5-devkitc-1", (string?)diagram["parts"]![0]!["type"]);
        var led = Assert.Single(diagram["parts"]!.AsArray(), part => (string?)part!["type"] == "wokwi-led")!;
        Assert.Equal("23", (string?)led["attrs"]!["label"]);
        var wires = diagram["connections"]!.AsArray().Select(wire => ((string)wire![0]!, (string)wire[1]!)).ToList();
        Assert.Equal([("esp:3V3", "led:A"), ("led:C", "esp:23")], wires);
    }

    /// <summary>
    /// The esp32c5-* READMEs that have a section for the Mini: the nine freestanding examples (<see cref="Sectioned"/>)
    /// and the three ESP-IDF ones; each section builds and flashes the example with -t esp32c5-mini.
    /// </summary>
    [Fact]
    public void Each_C5_example_whose_README_has_a_Mini_section_builds_and_flashes_it_for_the_Mini()
    {
        var sectioned = Directory.GetDirectories(Repository.Examples, "esp32c5-*").Select(folder => Path.GetFileName(folder)!)
            .Where(example => MiniSection(example) is not null).Order(StringComparer.Ordinal).ToList();

        string[] expected =
        [
            .. Sectioned,
            .. ChipSharp.Tests.EspIdf.EspIdfRiscvExampleTests.Examples.Where(example => example.StartsWith("esp32c5-", StringComparison.Ordinal)),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), sectioned);
        foreach (var example in sectioned)
        {
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t esp32c5-mini", MiniSection(example), StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t esp32c5-mini", MiniSection(example), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Each freestanding esp32c5-* example with a Mini section builds for the Mini as the section says: the memory line it
    /// quotes (the same as the DevKitC-1's), Storage's line with the area ending at the Mini's 4 MB for the storage example,
    /// and an image whose header says 4 MB.
    /// </summary>
    [PicoTheory]
    [RunsLong]
    [MemberData(nameof(SectionedExamples))]
    public async Task Each_sectioned_C5_example_builds_for_the_Mini_as_its_section_says(string example)
    {
        var (rom, memory, storage) = await BuildForTheMiniAsync(example);

        var section = MiniSection(example)!;
        Assert.Contains($"`{memory}`", section, StringComparison.Ordinal);
        Assert.Equal(example == "esp32c5-storage", storage is not null);
        if (storage is not null)
        {
            Assert.Equal("storage 4076 KB: SPI flash 0x5000-0x3fffff, erased 4096 bytes at a time", storage);
            Assert.Contains($"`{storage}`", section, StringComparison.Ordinal);
        }

        Assert.Equal(0x20, File.ReadAllBytes(rom)[3] & 0xF0);
    }

    /// <summary>The README's section for the Mini ("## On the ESP32-C5 Mini" to the next heading); null when it has none.</summary>
    private static string? MiniSection(string example)
    {
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md")).ReplaceLineEndings("\n");
        var start = readme.IndexOf("\n## On the ESP32-C5 Mini\n", StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? readme[start..] : readme[start..end];
    }

    /// <summary>
    /// examples/<paramref name="example"/> built as a README builds it for the Mini: dotnet build, then
    /// <c>chipsharp build -t esp32c5-mini</c>: the freestanding build at 48 MHz, Name.bin and Name.rom.bin, the memory line,
    /// Storage's line for a program that uses it, and the line that says which image is which (the ROM-direct one at
    /// 0x2000, as on every ESP32-C5).
    /// </summary>
    private async Task<(string Rom, string Memory, string? Storage)> BuildForTheMiniAsync(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "esp32c5-mini", "-o",
            Path.Combine(_scratch, "esp32c5-mini"));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("esp32c5-mini: the freestanding build, as the program uses no ESP-IDF feature (the CPU at 48 MHz)", lines);
        var name = Path.GetFileNameWithoutExtension(project);
        Assert.Contains(lines, line => Path.GetFileName(line) == name + ".bin");
        var rom = Assert.Single(lines, line => Path.GetFileName(line) == name + ".rom.bin");
        var memory = Assert.Single(lines, line => line.StartsWith("SRAM ", StringComparison.Ordinal));
        Assert.Matches(@"^SRAM \d+(\.\d)? KB( \+ heap \d+ KB)? of 369\.4 KB \(\d+\.\d%\) \(stack 16 KB reserved\)$", memory);
        Assert.Contains(lines, line => line.Contains("chipsharp flash writes it at 0x2000", StringComparison.Ordinal));
        return (rom, memory, lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*\\(?<name>[^\\""]+)\.csproj""")]
    private static partial Regex ProjectReference();
}
