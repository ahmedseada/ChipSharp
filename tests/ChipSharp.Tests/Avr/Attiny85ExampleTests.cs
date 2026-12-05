using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the ATtiny85 (examples/attiny85-*, the chip on its own through an Uno as ISP) and the
/// Digispark (examples/digispark-*, micronucleus), not yet tried on a real chip: the blinks, the consoles sent bit by bit
/// and the button on INT0. What each folder must have: a program, a project and a README that says it has not been tried,
/// builds and flashes it for its target (the Uno's port for ISP, the plug-in for micronucleus), gives the size its build
/// prints, the wiring of a USB-UART adapter for a console, and why there is no Wokwi circuit. Each builds as its README
/// says (dotnet build, then chipsharp build), with no instruction the avr25 core lacks, within its board's flash.
/// </summary>
public sealed partial class Attiny85ExampleTests : IDisposable
{
    private static readonly string[] Names =
        ["attiny85-blink", "attiny85-button", "attiny85-serial", "digispark-blink", "digispark-serial"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string Target(string example) => example.StartsWith("digispark-", StringComparison.Ordinal) ? "digispark" : "attiny85";

    [Fact]
    public void There_are_the_blinks_the_consoles_and_the_button_each_with_a_program_a_project_and_a_README()
    {
        Assert.Equal(Names, Examples());
        foreach (var example in Names)
        {
            foreach (var file in new[] { "Program.cs", "README.md" })
            {
                Assert.True(File.Exists(Path.Combine(Repository.Examples, example, file)), $"{example}: {file}");
            }

            Assert.EndsWith(".csproj", ExampleProjects.Project(example), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(Repository.Examples, example, "diagram.json")),
                $"{example}: no Wokwi circuit (its ATtiny85 is not among wokwi-elements)");
        }
    }

    [Fact]
    public void Each_README_says_it_is_not_yet_tried_and_builds_and_flashes_the_program_for_its_target()
    {
        foreach (var example in Names)
        {
            var readme = Readme(example).Replace("\r\n", "\n", StringComparison.Ordinal);
            var program = Program(example);
            var target = Target(example);
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            var tried = target == "digispark" ? "board" : "chip";
            Assert.Contains($"**Not yet tried on a real {tried}.**", readme, StringComparison.Ordinal);
            Assert.Contains($"Not yet tried on a real {tried}.", program, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t {target}" + "\n", readme, StringComparison.Ordinal);
            Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t {target}" +
                (target == "attiny85" ? " --port COM5" : "") + "\n", readme, StringComparison.Ordinal);
            Assert.Contains("there is no `diagram.json` here", readme, StringComparison.Ordinal);
            Assert.Contains("ChipSharp.Hardware", File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
            Assert.DoesNotContain("ChipSharp.Components", File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
            if (example.EndsWith("-serial", StringComparison.Ordinal))
            {
                // the console: its pin, its speed, and the adapter's wiring
                Assert.Contains("**115200 baud, 8N1**", readme, StringComparison.Ordinal);
                Assert.Contains("USB-UART adapter's `RX`", readme, StringComparison.Ordinal);
                Assert.Contains("**5 V logic**", readme, StringComparison.Ordinal);
                Assert.Contains("refuses `Console.Read`", readme, StringComparison.Ordinal);
            }
        }

        // the ISP: the Uno's wiring, the capacitor, the avrdude line, and the fuses never written but by hand
        var blink = Readme("attiny85-blink");
        Assert.Contains("| pin 1 (`RESET`) | the Uno's `D10` (ISP) |", blink, StringComparison.Ordinal);
        Assert.Contains("**10 uF capacitor**", blink, StringComparison.Ordinal);
        Assert.Contains("avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U flash:w:Attiny85Blink.hex:i", blink,
            StringComparison.Ordinal);
        Assert.Contains("avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U lfuse:w:0xE2:m", blink, StringComparison.Ordinal);
        Assert.Contains("**Never write a high fuse with RSTDISBL programmed**", blink, StringComparison.Ordinal);
        // micronucleus: the plug-in, the driver
        var digispark = Readme("digispark-blink");
        Assert.Contains("micronucleus --run --timeout 60 DigisparkBlink.hex", digispark, StringComparison.Ordinal);
        Assert.Contains("**unplug the Digispark, run `flash`, then plug it in**", digispark, StringComparison.Ordinal);
        Assert.Contains("libusb", digispark, StringComparison.Ordinal);
        // the pins: the Digispark's LED on P1, its console on P0; the chip's LED on PB4, its console on PB3, the button on PB2
        Assert.Contains("const int Led = 1;", Program("digispark-blink"), StringComparison.Ordinal);
        Assert.Contains("| `P0` | the USB-UART adapter's `RX` (or `RXD`) |", Readme("digispark-serial"), StringComparison.Ordinal);
        Assert.Contains("const int Led = 4;", Program("attiny85-blink"), StringComparison.Ordinal);
        Assert.Contains("| pin 2 (`PB3`) | the USB-UART adapter's `RX` (or `RXD`) |", Readme("attiny85-serial"),
            StringComparison.Ordinal);
        Assert.Contains("Pin.WatchFalling(2);", Program("attiny85-button"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each example built as its README says: dotnet build of the project, then chipsharp build of its .dll for its
    /// target, which prints the .hex and the size line the README gives; the image fits its board's flash (6012 bytes on
    /// the Digispark, 8 KB on the chip), its vector table is 15 RJMPs, the reset's to the start-up and TIM0_OVF's to the
    /// clock's handler, and its code has no instruction the avr25 core lacks.
    /// </summary>
    [AvrFact]
    [RunsLong]
    public async Task Each_example_builds_for_its_target_with_the_size_its_README_gives_and_avr25_code()
    {
        foreach (var example in Names)
        {
            var target = Target(example);
            var project = ExampleProjects.Project(example);
            var dll = await ExampleProjects.DotnetBuildAsync(project, Path.Combine(_scratch, example));
            var output = Path.Combine(_scratch, target);

            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output, "--keep");

            Assert.True(exitCode == 0, error);
            var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            var hex = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");
            Assert.Equal(Path.GetFullPath(hex), Path.GetFullPath(lines[0]));
            var size = lines[^1];
            Assert.Matches(target == "digispark"
                ? @"^flash \d\.\d KB of 5\.9 KB \(\d+\.\d%\), RAM \d{1,3} bytes of 512 bytes \(stack 256 bytes reserved\)$"
                : @"^flash \d\.\d KB of 8 KB \(\d+\.\d%\), RAM \d{1,3} bytes of 512 bytes \(stack 256 bytes reserved\)$", size);
            Assert.True(Readme(example).Contains($"`{size}`", StringComparison.Ordinal),
                $"{example}: the README does not give the size the build printed: `{size}`");

            var image = ProMicroBoardTests.Flash(hex);
            Assert.InRange(image.Length, 1, target == "digispark" ? 6012 : 8192);
            var vectors = Attiny85BoardTests.Vectors(image);
            Assert.Equal(15, vectors.Count);
            var elf = Path.ChangeExtension(hex, ".elf");
            var symbols = ElfFile.Read(elf).Symbols;
            Assert.Equal(symbols["chipsharp_reset"] / 2, vectors[0]);
            Assert.Equal(symbols["__vector_5"] / 2, vectors[5]); // TIM0_OVF: the clock, in every program
            Assert.Empty(Attiny85BoardTests.Avr25Missing(elf));
        }
    }

    private static string[] Examples() =>
    [
        .. new[] { "attiny85-*", "digispark-*" }.SelectMany(pattern => Directory.GetDirectories(Repository.Examples, pattern))
            .Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
}
