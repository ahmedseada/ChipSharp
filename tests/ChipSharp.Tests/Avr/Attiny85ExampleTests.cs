using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The example projects for the ATtiny85 (examples/attiny85-*, the chip on its own through an Uno as ISP) and the
/// Digispark (examples/digispark-*, micronucleus), not yet tried on a real chip: the blinks (and the timer event's), the
/// consoles sent bit by bit, the buttons on INT0, a knob setting an LED's brightness, an LCD on the USI's two-wire mode, a
/// 74HC595 on its three-wire mode and the boot count in the EEPROM. The attiny85-* examples that use PB0 to PB2 alone,
/// the pins the Digispark keeps free, are for both targets, their READMEs with a section for the Digispark. What each
/// folder must have: a program, a project and a README that says it has not been tried, builds and flashes it for each
/// of its targets (the Uno's port for ISP, the plug-in for micronucleus), gives the size each build prints, the wiring of
/// a USB-UART adapter for a console, and why there is no Wokwi circuit. Each builds as its README says (dotnet build, then
/// chipsharp build), with no instruction the avr25 core lacks, within its board's flash.
/// </summary>
public sealed partial class Attiny85ExampleTests : IDisposable
{
    private static readonly string[] Names =
    [
        "attiny85-adc-pwm", "attiny85-blink", "attiny85-button", "attiny85-i2c-lcd1602", "attiny85-serial",
        "attiny85-spi-shift-register", "attiny85-storage", "attiny85-timer-blink", "digispark-blink", "digispark-button",
        "digispark-serial",
    ];

    /// <summary>The attiny85-* examples built for the Digispark too: those on PB0 to PB2 alone, which fit its 6012 bytes.</summary>
    private static readonly string[] ForBoth =
        ["attiny85-adc-pwm", "attiny85-spi-shift-register", "attiny85-storage", "attiny85-timer-blink"];

    /// <summary>The examples whose project references ChipSharp.Components too: the LCD.</summary>
    private static readonly string[] WithComponents = ["attiny85-i2c-lcd1602"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>The .dll of each example built, by the example's folder.</summary>
    private readonly Dictionary<string, string> _dlls = [];

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The targets an example is built for, as its README says: the Digispark's, the chip's, or both.</summary>
    private static string[] Targets(string example) =>
        example.StartsWith("digispark-", StringComparison.Ordinal) ? ["digispark"]
        : ForBoth.Contains(example) ? ["attiny85", "digispark"]
        : ["attiny85"];

    [Fact]
    public void There_are_the_ATtiny85s_and_the_Digisparks_examples_each_with_a_program_a_project_and_a_README()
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
            var project = Path.GetFileNameWithoutExtension(ExampleProjects.Project(example));
            foreach (var target in Targets(example))
            {
                var tried = target == "digispark" ? "board" : "chip";
                Assert.Contains($"**Not yet tried on a real {tried}.**", readme, StringComparison.Ordinal);
                Assert.Contains($"Not yet tried on a real {tried}.", program, StringComparison.Ordinal);
                Assert.Contains($@"chipsharp build bin\Release\net10.0\{project}.dll -t {target}" + "\n", readme, StringComparison.Ordinal);
                Assert.Contains($@"chipsharp flash bin\Release\net10.0\{project}.dll -t {target}" +
                    (target == "attiny85" ? " --port COM5" : "") + "\n", readme, StringComparison.Ordinal);
                _ = SimulatorCommand(example, target);
            }

            Assert.Contains("there is no `diagram.json` here", readme, StringComparison.Ordinal);
            Assert.Contains("ChipSharp.Hardware", File.ReadAllText(ExampleProjects.Project(example)), StringComparison.Ordinal);
            Assert.Equal(WithComponents.Contains(example),
                File.ReadAllText(ExampleProjects.Project(example)).Contains("ChipSharp.Components", StringComparison.Ordinal));
            if (example.EndsWith("-serial", StringComparison.Ordinal))
            {
                // the console: its pin, its speed, and the adapter's wiring
                Assert.Contains("**115200 baud, 8N1**", readme, StringComparison.Ordinal);
                Assert.Contains("USB-UART adapter's `RX`", readme, StringComparison.Ordinal);
                Assert.Contains("**5 V logic**", readme, StringComparison.Ordinal);
                Assert.Contains("refuses `Console.Read`", readme, StringComparison.Ordinal);
            }
        }

        // the ISP: the Uno's wiring, the capacitor, the avrdude line, and the fuses written by chipsharp fuses
        var blink = Readme("attiny85-blink");
        Assert.Contains("| pin 1 (`RESET`) | the Uno's `D10` (ISP) |", blink, StringComparison.Ordinal);
        Assert.Contains("**10 uF capacitor**", blink, StringComparison.Ordinal);
        Assert.Contains("avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U flash:w:Attiny85Blink.hex:i", blink,
            StringComparison.Ordinal);
        Assert.Contains("chipsharp fuses -t attiny85 --port COM5\n", blink.Replace("\r\n", "\n", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.Contains("It never writes RSTDISBL on", blink, StringComparison.Ordinal);
        Assert.DoesNotContain("-U lfuse", blink, StringComparison.Ordinal);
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
        // the Digispark's button: on P2 (INT0), its LED the board's own on P1
        Assert.Contains("const int Button = 2;", Program("digispark-button"), StringComparison.Ordinal);
        Assert.Contains("Pin.WatchFalling(Button);", Program("digispark-button"), StringComparison.Ordinal);
        Assert.Contains("const int Led = 1;", Program("digispark-button"), StringComparison.Ordinal);
        // the spi example's Digispark line reads no console on P0, its latch
        Assert.Contains("--console none", SimulatorCommand("attiny85-spi-shift-register", "digispark"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The LCD example does not fit the Digispark: built for it, the build stops with the message its README quotes (its
    /// Digispark section), the 7.0 KB it needs and the 1.2 KB it is over.
    /// </summary>
    [AvrFact]
    [RunsLong]
    public async Task The_LCD_example_does_not_fit_the_Digispark_as_its_README_says()
    {
        var dll = await DllAsync("attiny85-i2c-lcd1602");

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "digispark", "-o", Path.Combine(_scratch, "digispark"));

        Assert.NotEqual(0, exitCode);
        var message = (error + "\n" + printed).Split('\n').Select(line => line.TrimEnd('\r'))
            .Single(line => line.StartsWith("error: Attiny85I2cLcd1602 does not fit in target 'digispark': ", StringComparison.Ordinal));
        var sentence = message[..(message.IndexOf(" KB. ", StringComparison.Ordinal) + 4)];
        Assert.EndsWith("need 7.0 KB of flash, 1.2 KB more than the target's 5.9 KB.", sentence);
        Assert.Contains($"`{sentence}`", Readme("attiny85-i2c-lcd1602"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each example built as its README says: dotnet build of the project, then chipsharp build of its .dll for each of
    /// its targets, which prints the .hex and the size line the README gives (and for the boot count where its values are
    /// kept, the EEPROM); the image fits its board's flash (6012 bytes on the Digispark, 8 KB on the chip), its vector
    /// table is 15 RJMPs, the reset's to the start-up and TIM0_OVF's to the clock's handler, and its code has no
    /// instruction the avr25 core lacks.
    /// </summary>
    [AvrFact]
    [RunsLong]
    public async Task Each_example_builds_for_its_target_with_the_size_its_README_gives_and_avr25_code()
    {
        foreach (var (example, target) in Names.SelectMany(example => Targets(example).Select(target => (example, target))))
        {
            var project = ExampleProjects.Project(example);
            var dll = await DllAsync(example);
            var output = Path.Combine(_scratch, target);

            var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output, "--keep");

            Assert.True(exitCode == 0, $"{example} for {target}: {error}");
            var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            var hex = Path.Combine(output, Path.GetFileNameWithoutExtension(project) + ".hex");
            Assert.Equal(Path.GetFullPath(hex), Path.GetFullPath(lines[0]));
            // (--keep's lines of the files it keeps between) the size, and for the boot count where its values are kept
            var size = Assert.Single(lines, line => line.StartsWith("flash ", StringComparison.Ordinal));
            Assert.Equal(example == "attiny85-storage" ? AvrExampleRuns.Eeprom512 : null,
                lines.SingleOrDefault(line => line.StartsWith("storage ", StringComparison.Ordinal)));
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

    /// <summary>The example's .dll, built with dotnet build the first time it is asked for.</summary>
    private async Task<string> DllAsync(string example)
    {
        if (!_dlls.TryGetValue(example, out var dll))
        {
            dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(_scratch, example));
            _dlls[example] = dll;
        }

        return dll;
    }

    private static string[] Examples() =>
    [
        .. new[] { "attiny85-*", "digispark-*" }.SelectMany(pattern => Directory.GetDirectories(Repository.Examples, pattern))
            .Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal),
    ];

    private static string Readme(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));

    private static string Program(string example) => File.ReadAllText(Path.Combine(Repository.Examples, example, "Program.cs"));
}
