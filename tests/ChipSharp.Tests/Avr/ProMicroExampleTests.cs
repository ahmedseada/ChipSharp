using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the Pro Micro (examples/promicro-*), not yet tried on a real board: the RX LED's blink (and
/// its timer event's), the USB console's command prompt, the button on D2, a knob setting an LED's brightness, the LCD
/// clock, a 74HC595 on SPI and the boot count in the EEPROM. What each folder must have: a program, a project and a
/// README that says it has not been tried on a board, builds and flashes it for the target "promicro" (the reset through
/// the 1200-baud touch, and the double tap of RST by hand), gives the size its build prints, and says Wokwi has no board
/// for it (no diagram.json). Each builds as its README says (dotnet build, then chipsharp build -t promicro), below
/// Caterina.
/// </summary>
public sealed partial class ProMicroExampleTests : IDisposable
{
    private static readonly string[] Names =
    [
        "promicro-adc-pwm", "promicro-blink", "promicro-button", "promicro-lcd-clock", "promicro-serial",
        "promicro-spi-shift-register", "promicro-storage", "promicro-timer-blink",
    ];

    /// <summary>The examples whose project references ChipSharp.Components too: the LCD and the DS1307, Settings.</summary>
    private static readonly string[] WithComponents = ["promicro-lcd-clock", "promicro-storage"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void There_are_the_Pro_Micros_examples_each_with_a_program_a_project_and_a_README()
    {
        Assert.Equal(Names, Examples());
        foreach (var example in Names)
        {
            foreach (var file in new[] { "Program.cs", "README.md" })
            {
                Assert.True(File.Exists(Path.Combine(Repository.Examples, example, file)), $"{example}: {file}");
            }

            Assert.EndsWith(".csproj", ExampleProjects.Project(example), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(Repository.Examples, example, "diagram.json")), $"{example}: Wokwi has no board for it");
        }
    }

    [Fact]
    public void Each_README_says_it_is_not_yet_tried_and_builds_and_flashes_the_program_for_the_Pro_Micro()
    {
        foreach (var example in Names)
        {
            var readme = Readme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            var program = Program(example);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            Assert.Contains("**Not yet tried on a real board.**", readme, StringComparison.Ordinal);
            Assert.Contains("Not yet tried on a real board.", program, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t promicro" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t promicro" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains("1200 baud", readme, StringComparison.Ordinal);
            Assert.Contains("RST to GND twice", readme, StringComparison.Ordinal);
            Assert.Contains("Wokwi has no ATmega32U4 board", readme, StringComparison.Ordinal);
            Assert.Contains("ChipSharp.Hardware", File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
            Assert.Equal(WithComponents.Contains(example),
                File.ReadAllText(ExampleProjects.Project(example)).Contains("ChipSharp.Components", StringComparison.Ordinal));
        }

        // the blink's avrdude line, as the flasher runs it on the bootloader's port
        Assert.Contains("avrdude -c avr109 -p atmega32u4 -P <the new port> -b 57600 -D -U flash:w:ProMicroBlink.hex:i",
            Readme("promicro-blink"), StringComparison.Ordinal);
        // the pins each program uses, by the Pro Micro's numbers: the RX LED (17), the button on D2
        Assert.Contains("const int RxLed = 17;", Program("promicro-blink"), StringComparison.Ordinal);
        Assert.Contains("Pin.WatchFalling(2);", Program("promicro-button"), StringComparison.Ordinal);
        Assert.Contains("| `D2` | one side of the push button |", Readme("promicro-button"), StringComparison.Ordinal);
        Assert.Contains("Console.Read()", Program("promicro-serial"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each example built as its README says: dotnet build of the project, then chipsharp build -t promicro of its .dll,
    /// which prints the .hex and the size line the README gives (and for the boot count where its values are kept, the
    /// EEPROM); the image ends below Caterina's 0x7000, its vector table is the chip's 43 entries, the reset's to the
    /// start-up.
    /// </summary>
    [AvrFact]
    [RunsLong]
    public async Task Each_example_builds_for_the_Pro_Micro_with_the_size_its_README_gives()
    {
        foreach (var example in Names)
        {
            var project = ExampleProjects.Project(example);
            var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(_scratch, example));
            var output = Path.Combine(_scratch, "promicro");

            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "promicro", "-o", output, "--keep");

            Assert.True(exitCode == 0, error);
            var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            var hex = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");
            Assert.Equal(Path.GetFullPath(hex), Path.GetFullPath(lines[0]));
            // (--keep's lines of the files it keeps between) the size, and for the boot count where its values are kept
            var size = Assert.Single(lines, line => line.StartsWith("flash ", StringComparison.Ordinal));
            Assert.Equal(example == "promicro-storage" ? AvrExampleRuns.Eeprom1Kb : null,
                lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal)));
            Assert.Matches(@"^flash [1-9]\d?\.\d KB of 28 KB \(\d+\.\d%\), RAM \d{1,3} bytes of 2\.5 KB \(stack 512 bytes reserved\)$", size);
            Assert.True(Readme(example).Contains($"`{size}`", StringComparison.Ordinal),
                $"{example}: the README does not give the size the build printed: `{size}`");

            var image = ProMicroBoardTests.Flash(hex);
            Assert.InRange(image.Length, 1, 0x7000);
            var vectors = ProMicroBoardTests.Vectors(image);
            Assert.Equal(43, vectors.Count);
            var symbols = ElfFile.Read(Path.ChangeExtension(hex, ".elf")).Symbols;
            Assert.Equal(symbols["chipsharp_reset"] / 2, vectors[0]);
            Assert.Equal(symbols["__vector_11"] / 2, vectors[11]); // USB_COM: the console's requests, in every program
        }
    }

    private static string[] Examples() =>
    [
        .. Directory.GetDirectories(Repository.Examples, "promicro-*").Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
}
