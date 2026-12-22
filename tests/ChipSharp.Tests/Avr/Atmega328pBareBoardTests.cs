using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The ATmega328P on its own, a DIP-28 on a breadboard with no bootloader, not yet tried on a real chip: the targets
/// "atmega328p-bare" (8 MHz from the internal RC oscillator, the factory fuses: the start-up sets the clock prescaler to
/// 1) and "atmega328p-bare-16mhz" (a 16 MHz crystal, the low fuse written once by hand), both flashed through ISP (the Uno
/// running ArduinoISP, or a USBASP). The Uno's chip, pin numbers and capabilities, with the whole 32 KB; the runtime
/// "atmega328p" times each board's clock from the header it writes (<see cref="Atmega328pRuntime.BoardClock"/>), and
/// only the RC board's start-up writes CLKPR; the Uno's examples build for both, as chipsharp build builds them. The
/// Uno's and the Nano's images stay as they were (checked by comparing builds of main's and this runtime).
/// </summary>
public sealed partial class Atmega328pBareBoardTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The examples written for the Uno, which build for both boards as they are.</summary>
    private static readonly string[] UnoExamples =
        ["uno-blink", "uno-button", "uno-lcd-clock", "uno-serial", "uno-servo", "uno-timer-blink", "uno-traffic-light"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Both_boards_are_the_Unos_chip_with_its_whole_flash_written_through_ISP()
    {
        var uno = Shipped.Load("uno");
        var rc = Shipped.Load("atmega328p-bare");
        var crystal = Shipped.Load("atmega328p-bare-16mhz");

        Assert.Equal(["atmega328p-bare", "atmega328p", "avr"], rc.InheritanceChain);
        Assert.Equal(["atmega328p-bare-16mhz", "atmega328p-bare", "atmega328p", "avr"], crystal.InheritanceChain);
        Assert.All(new[] { rc, crystal }, board =>
        {
            Assert.True(board.IsComplete);
            // flashed by ChipSharp's own STK500 client (avr-serial), avrdude its fallback (--flasher avrdude)
            Assert.Equal(("llvm", "zig", "atmega328p", "hex", "avr-serial"),
                (board.Backend, board.Toolchain, board.Runtime, board.Image, board.Flasher));
            Assert.Equal("[\"avrdude\"]", board.Settings["tools"]!["fallback"]!.ToJsonString());
            // no bootloader: the whole 32 KB (BOOTRST unprogrammed, the reset at 0); the Uno's RAM
            Assert.Equal(new MemoryRegion(0, 32768), board.Memory["flash"]);
            Assert.Equal(uno.Memory["ram"], board.Memory["ram"]);
            // the Uno's capabilities, events, pin numbers and names
            Assert.Equal(uno.Capabilities, board.Capabilities);
            Assert.Equal(uno.Settings["interrupts"]!.ToJsonString(), board.Settings["interrupts"]!.ToJsonString());
            Assert.Equal(uno.Settings["pinFunctions"]!.ToJsonString(), board.Settings["pinFunctions"]!.ToJsonString());
            Assert.Equal(uno.Settings["pinNames"]!.ToJsonString(), board.Settings["pinNames"]!.ToJsonString());
            // through ISP: the Uno as ISP (STK500 v1 at 19200 baud), the flash erased first, the port given; the DIP-28's
            // ISP pins for the messages
            Assert.Equal(new AvrdudeSettings("stk500v1", "atmega328p", 19200, Isp: true), AvrdudeSettings.Read(board));
            Assert.Equal((1, 17, 18, 19), IspPins.Read(board) is { } pins ? (pins.Reset, pins.Mosi, pins.Miso, pins.Sck) : default);
            Assert.Contains(board.Settings["tools"]!["drivers"]!.AsArray(),
                driver => driver!.GetValue<string>().Contains("USB 16c0:05dc", StringComparison.Ordinal));
            Assert.Null(board.Setting("pins.LED"));
        });

        Assert.Equal(("8000000", "rc", "1", "ATmega328P at 8 MHz"),
            (rc.Setting("clockHz"), rc.Setting("clock.source"), rc.Setting("clock.divider"), rc.Setting("boardName")));
        Assert.Equal(("16000000", "crystal", null, "ATmega328P at 16 MHz"),
            (crystal.Setting("clockHz"), crystal.Setting("clock.source"), crystal.Setting("clock.divider"),
                crystal.Setting("boardName")));
        // the buses' clocks: half the Uno's at 8 MHz, the Uno's at 16
        Assert.Equal(("[245,400000]", "[62500,4000000]"),
            (rc.Settings["i2c"]!["frequency"]!.ToJsonString(), rc.Settings["spi"]!["frequency"]!.ToJsonString()));
        Assert.Equal((uno.Settings["i2c"]!.ToJsonString(), uno.Settings["spi"]!.ToJsonString()),
            (crystal.Settings["i2c"]!.ToJsonString(), crystal.Settings["spi"]!.ToJsonString()));
    }

    [Fact]
    public void The_runtime_times_each_boards_clock_and_sets_the_prescaler_on_the_RC_board_alone()
    {
        static string? Define(string header, string name) =>
            header.Split('\n').SingleOrDefault(line => line.StartsWith($"#define {name} ", StringComparison.Ordinal))?[(name.Length + 9)..];
        static (string?, string?, string?, string?, string?, string?) Clock(string header) =>
            (Define(header, "ATMEGA328P_CLOCK_HZ"), Define(header, "ATMEGA328P_CLOCK_SHIFT"),
                Define(header, "ATMEGA328P_COUNT_SHIFT"), Define(header, "ATMEGA328P_UBRR_115200"),
                Define(header, "ATMEGA328P_ADC_PRESCALER"), Define(header, "ATMEGA328P_CLKPS"));

        // 16 MHz: two counts of Timer1 a microsecond, UBRR0 16, the ADC at / 128, CLKPR as the fuses set it
        foreach (var board in new[] { "uno", "nano", "atmega328p-bare-16mhz" })
        {
            Assert.Equal(("16000000ul", "0", "1", "16u", "7u", null), Clock(Atmega328pRuntime.BoardHeader(Shipped.Load(board))));
        }

        // 8 MHz from the RC: one count a microsecond, UBRR0 8, the ADC at / 64, and the start-up's prescaler 1 (CLKPS 0)
        var rc = Atmega328pRuntime.BoardHeader(Shipped.Load("atmega328p-bare"));
        Assert.Equal(("8000000ul", "1", "0", "8u", "6u", "0u"), Clock(rc));
        Assert.Equal("\"the ATmega328P at 8 MHz\"", Define(rc, "ATMEGA328P_BOARD"));
        Assert.Equal(new Atmega328pRuntime.BoardClock(8_000_000, 0, 1, 8, 6, 0),
            Atmega328pRuntime.BoardClock.Of(Shipped.Load("atmega328p-bare")));

        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("twelve", """{ "inherits": "atmega328p-bare-16mhz", "clockHz": 12000000 }"""),
            ("by-three", """{ "inherits": "atmega328p-bare", "clock": { "divider": 3 } }"""),
            ("by-two", """{ "inherits": "atmega328p-bare", "clock": { "divider": 2 } }"""),
            ("by-two-at-4", """{ "inherits": "atmega328p-bare", "clockHz": 4000000, "clock": { "divider": 2 } }"""),
            ("pll", """{ "inherits": "atmega328p-bare-16mhz", "clock": { "source": "pll" } }"""),
            ("crystal-divided", """{ "inherits": "atmega328p-bare", "clock": { "source": "crystal" } }""")));
        string Refused(string name) =>
            Assert.Throws<ChipSharpException>(() => Atmega328pRuntime.BoardHeader(targets.Load(name))).Message;

        Assert.Equal("Target 'twelve': the atmega328p runtime runs the chip at 16 MHz (a crystal, \"clockHz\": 16000000) or 8 " +
            "MHz (the internal RC oscillator, \"clockHz\": 8000000), not \"clockHz\" 12000000.", Refused("twelve"));
        Assert.StartsWith("Target 'by-three': the atmega328p runtime sets the clock prescaler for the internal RC oscillator " +
            "divided by 1, 2, 4, ... or 256", Refused("by-three"));
        Assert.Equal("Target 'by-two': its \"clockHz\" is \"8000000\", but the internal RC oscillator / 2 is 4000000 Hz.",
            Refused("by-two"));
        // 4 MHz is the RC / 2, but not a clock the runtime times
        Assert.StartsWith("Target 'by-two-at-4': the atmega328p runtime runs the chip at 16 MHz", Refused("by-two-at-4"));
        Assert.StartsWith("Target 'pll': \"clock.source\" is \"pll\"; the atmega328p runtime knows \"crystal\"", Refused("pll"));
        Assert.StartsWith("Target 'crystal-divided': the atmega328p runtime sets the clock prescaler",
            Refused("crystal-divided"));
    }

    [Fact]
    public void Check_takes_each_boards_bus_clocks_and_refuses_what_8_MHz_cannot_make()
    {
        var program = InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, 18, 19, 400_000);
                    Spi.Open(0, 13, 11, 12, 8_000_000, 0);
                }
            }
            """);

        Assert.True(WholeProgramPass.Check(program, Shipped.Load("atmega328p-bare-16mhz")).IsSupported);
        var rc = WholeProgramPass.Check(program, Shipped.Load("atmega328p-bare"));
        Assert.False(rc.IsSupported);
        Assert.Contains(rc.Groups, group => group.Line.Contains(
            "an SPI clock of 8000000 Hz (Spi.Open's frequency) is not one target 'atmega328p-bare' makes", StringComparison.Ordinal));
        Assert.DoesNotContain(rc.Groups, group => group.Line.Contains("I2C clock", StringComparison.Ordinal));
    }

    /// <summary>
    /// The Uno's examples, built with dotnet build and chipsharp build for both boards: each a .hex that fits the 32 KB;
    /// the RC board's start-up writes CLKPR (two STS to 0x61, CLKPCE then the prescaler), the crystal board's and the
    /// Uno's do not.
    /// </summary>
    [AvrFact]
    public async Task The_Unos_examples_build_for_both_boards_and_only_the_RC_boards_start_up_writes_CLKPR()
    {
        foreach (var example in UnoExamples)
        {
            var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(_scratch, example));
            foreach (var board in new[] { "atmega328p-bare", "atmega328p-bare-16mhz" })
            {
                var output = Path.Combine(_scratch, board);
                var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", output,
                    "--quiet-notes");

                Assert.True(exitCode == 0, $"{example} on {board}: {error}");
                var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.Matches(@"^flash \d+\.\d KB of 32 KB \(\d+\.\d%\), RAM \d+ bytes of 2 KB \(stack 512 bytes reserved\)$",
                    lines[1]);
                Assert.Equal(board == "atmega328p-bare" ? 2 : 0, StoresToClkpr(ProMicroBoardTests.Flash(lines[0])));
            }
        }

        var uno = Build("Blink", "uno", "using ChipSharp.Hardware; Pin.Output(13); Pin.Toggle(13);");
        Assert.Equal(0, StoresToClkpr(ProMicroBoardTests.Flash(uno)));
    }

    /// <summary>The STS instructions to CLKPR (data address 0x61) in an image: 1001 001r rrrr 0000, then the address.</summary>
    private static int StoresToClkpr(byte[] image)
    {
        var count = 0;
        for (var i = 0; i + 3 < image.Length; i += 2)
        {
            var word = image[i] | image[i + 1] << 8;
            if ((word & 0xFE0F) == 0x9200 && image[i + 2] == 0x61 && image[i + 3] == 0x00)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The C# program <paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: the .hex.</summary>
    private string Build(string name, string target, string source)
    {
        var folder = Path.Combine(_scratch, target, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
