using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk chips' console (padauk_console*.s): Console.Write's text sent bit by bit on PA7, 8N1, at 57600 baud at
/// 2 MHz and 115200 at 8 MHz, a 'U' before the first byte; its text, chars, ints, uints and bools as .NET writes them;
/// ConsolePort's raw bytes; read in chipsim (--console) at the bit, with the timer event's interrupts coming meanwhile.
/// </summary>
public sealed partial class PadaukRuntimeTests
{
    /// <summary>What the console's test writes: text of 1 byte a char and of 2, surrogates paired and alone, the numbers.</summary>
    private const string ConsoleText = """
        using System;

        Console.Write("Hello, ");
        Console.WriteLine("chip");
        Console.WriteLine(-42);
        Console.WriteLine(0);
        Console.WriteLine(int.MinValue);
        Console.WriteLine(3000000000u);
        Console.WriteLine(uint.MaxValue);
        Console.Write('x');
        Console.WriteLine(true);
        Console.WriteLine(false);
        Console.WriteLine("café");
        Console.WriteLine("10 €");
        Console.WriteLine("\U0001F600!");
        Console.Write('\uD83D');
        Console.Write('\uDE00');
        Console.WriteLine();
        Console.WriteLine("a\uDC00b\uD800");
        Console.WriteLine((string)null);
        Console.WriteLine('é');
        """;

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_boards_console_is_PA7_at_57600_baud_at_2_MHz_and_115200_at_8_MHz_each_bit_whole_cycles(string board)
    {
        var target = Targets.Load(board);
        var eight = board.EndsWith("-8mhz", StringComparison.Ordinal);

        var console = PadaukRuntime.ConsoleOf(target);

        Assert.True(target.HasConsole);
        Assert.Equal("false", target.Capabilities["consoleInput"]);
        Assert.Equal((7, PadaukRuntime.IoRegister(target, "pa"), PadaukRuntime.IoRegister(target, "pac"), 7),
            (console.Pin, console.Data, console.Control, console.Bit));
        // 57600 baud at 2 MHz: 35 cycles (57143, 0.8% slow); 115200 at 8 MHz: 69 (115942, 0.6% fast). The wait makes all
        // but the core's bit loop's of them (9 on the PDK14 and PDK15, 14 on the PDK13, which puts the bit on its pin by
        // two skips): its loop's 3 cycles, and 0 to 2 more (the PDK13's PMS150C: 7 loops at 2 MHz, 18 and 1 at 8 MHz)
        var overhead = PadaukRuntime.ConsoleCycles(PadaukRuntime.Core(target)).Overhead;
        var cycles = eight ? 69 : 35;
        Assert.Equal((eight ? 115200 : 57600, cycles, (cycles - overhead) / 3, (cycles - overhead) % 3),
            (console.Baud, console.Cycles, console.Loops, console.Extra));
        Assert.Equal(console.Cycles, overhead + 3 * console.Loops + console.Extra);
        Assert.InRange(Math.Abs(console.ActualBaud / console.Baud - 1), 0, 0.01);
        var include = PadaukRuntime.ConsoleInclude(target);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture,
            $"    PADAUK_CONSOLE_DATA = 0x{console.Data:x2}\n    PADAUK_CONSOLE_CONTROL = 0x{console.Control:x2}\n" +
            $"    PADAUK_CONSOLE_BIT = 7\n"), include);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"    PADAUK_CONSOLE_LOOPS = {console.Loops}\n"), include);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"    PADAUK_CONSOLE_EXTRA = {console.Extra}\n"), include);
        Assert.Contains("    PADAUK_CONSOLE_IDLE = 16\n", include);
        // the console's files in the library, after the others (its C for SDCC last); the include among the headers
        var files = new PadaukRuntime().Startup(target).Files;
        Assert.Equal(
            [.. PadaukRuntime.LibraryFileNames, .. PadaukRuntime.ConsoleFileNames, .. PadaukRuntime.SdccConsoleFileNames],
            files.Where(file => file.Library && file.FileName.StartsWith("padauk_", StringComparison.Ordinal)).Select(file => file.FileName));
        Assert.Equal(include, Assert.Single(files, file => file.FileName == PadaukRuntime.ConsoleIncludeFileName).Content);
    }

    [Fact]
    public void A_console_speed_pin_or_board_without_one_is_an_error_that_says_what_it_can_be_and_no_console_none()
    {
        var targets = Variant(
            ("padauk-fast", """{ "name": "padauk-fast", "inherits": "pfs154-bare", "consoleTx": { "baud": 115200 } }"""),
            ("padauk-pa5", """{ "name": "padauk-pa5", "inherits": "pfs154-bare", "consoleTx": { "pin": 5 } }"""),
            ("padauk-pa1", """{ "name": "padauk-pa1", "inherits": "pfs154-bare", "consoleTx": { "pin": 1 } }"""),
            ("padauk-no-speed", """{ "name": "padauk-no-speed", "inherits": "pfs154", "clockHz": 2000000, "clock": { "source": "ihrc", "divider": 8 } }"""),
            ("padauk-quiet", """{ "name": "padauk-quiet", "inherits": "pfs154-bare", "capabilities": { "console": false } }"""));

        // 115200 at 2 MHz: 17 cycles a bit, 2.1% fast; PA5, the reset pin; PA1, which no Padauk chip has
        Assert.StartsWith("Target 'padauk-fast': its console cannot send 115200 baud at its 2000000 Hz system clock (a bit " +
            "would be 17 cycles, 2.1% fast): give \"consoleTx.baud\" a speed within 2%",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ConsoleOf(targets.Load("padauk-fast"))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("Target 'padauk-pa5': \"consoleTx.pin\" is \"5\"; the console sends on a pin of its chip's",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ConsoleOf(targets.Load("padauk-pa5"))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("Target 'padauk-pa1': \"consoleTx.pin\" is \"1\"",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ConsoleOf(targets.Load("padauk-pa1"))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("Target 'padauk-no-speed': \"consoleTx.baud\" is \"\"; give the console's speed in baud",
            Assert.Throws<ChipSharpException>(() => new PadaukRuntime().Startup(targets.Load("padauk-no-speed"))).Message,
            StringComparison.Ordinal);
        // a board whose console is off: no console's files, nor the include
        var quiet = new PadaukRuntime().Startup(targets.Load("padauk-quiet")).Files.Select(file => file.FileName).ToList();
        Assert.DoesNotContain(PadaukRuntime.ConsoleIncludeFileName, quiet);
        Assert.DoesNotContain(quiet, name => PadaukRuntime.ConsoleFileNames.Contains(name));
        Assert.Contains("padauk_string_types.s", quiet);
    }

    [SdccTheory]
    [InlineData("pfs154-bare")]
    [InlineData("pfs154-bare-8mhz")]
    [InlineData("pms152-bare-8mhz")]
    public async Task Console_writes_text_chars_ints_uints_and_bools_on_PA7_as_dotnet_writes_them(string board)
    {
        var name = "Console" + board.Replace("-", "", StringComparison.Ordinal);
        var program = Link(ConsoleText, name, board: board);
        var baud = PadaukRuntime.ConsoleOf(Targets.Load(board)).Baud;

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = program.Ihx, Milliseconds = 100, Console = new PinConsoleOption("PA7", baud),
        });

        output.WriteLine(program.ToString());
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        // the first character, the console's 'U', at the board's speed to the cycle: 57143 or 115942 baud
        Assert.Contains(board.EndsWith("-8mhz", StringComparison.Ordinal)
            ? "CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us, 0.6% fast of 115200)"
            : "CONSOLE 57143 baud, 8N1 on PA7 (bit 17.500 us, 0.8% slow of 57600)", run.Output, StringComparison.Ordinal);
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([ConsoleText, StringPrograms.Utf8Console], name),
            name, Path.Combine(_scratch, "dotnet"));
        Assert.Equal(dotnet.Output, run.SerialOf(PinConsole.Name));
        // what it takes: the text's module and the bytes', the numbers', the bools', the string types' two words
        Assert.Subset(program.Library.ToHashSet(), new HashSet<string>
        {
            "padauk_console.s.rel", "padauk_console_text.s.rel", "padauk_console_number.s.rel", "padauk_console_bool.s.rel",
            "padauk_string_types.s.rel",
        });
        Assert.DoesNotContain("padauk_console_port.s.rel", program.Library);
    }

    [SdccFact]
    public void The_console_sends_a_U_by_itself_first_the_line_idle_around_it_and_each_bit_69_cycles_at_8_MHz()
    {
        var program = Link("""
            using System;

            Console.Write("A");
            """, "ConsoleBits", board: "pfs154-bare-8mhz");
        var edges = new List<(long Ticks, bool High)>();

        var run = Simulation.Run(new SimulationOptions { Chip = "pfs154", Image = program.Ihx, Milliseconds = 10 },
            setUp: chip => chip.PinLevelChanged += (port, bit, high) =>
            {
                if (port.Letter == 'A' && bit == 7)
                {
                    edges.Add((chip.Ticks, high));
                }
            });

        Assert.True(run.ExitCode == 0, run.ToString());
        // the line up (high), then 'U': its 10 edges, each a bit (69 cycles of 8 MHz, 138 ticks of chipsim's 16 MHz) after
        // the one before; then 'A' (0x41: the start bit, 1, 0, 0, 0, 0, 0, 1, 0, the stop bit) after 16 idle bits and more
        Assert.True(edges[0].High, run.ToString());
        var u = edges.Skip(1).Take(10).ToList();
        Assert.Equal([false, true, false, true, false, true, false, true, false, true], u.Select(edge => edge.High));
        Assert.All(u.Zip(u.Skip(1)), pair => Assert.Equal(138, pair.Second.Ticks - pair.First.Ticks));
        Assert.InRange(u[0].Ticks - edges[0].Ticks, 16 * 138, 17 * 138);
        var a = edges.Skip(11).ToList();
        Assert.InRange(a[0].Ticks - u[^1].Ticks, 17 * 138, 18 * 138);
        Assert.Equal([(0L, false), (138L, true), (276L, false), (7 * 138L, true), (8 * 138L, false), (9 * 138L, true)],
            a.Select(edge => (edge.Ticks - a[0].Ticks, edge.High)));
    }

    [SdccFact]
    public void The_timer_events_interrupts_never_stretch_a_bit_they_wait_for_the_byte()
    {
        // the timer event every 300 us (its handler takes tens of microseconds at 2 MHz), toggling PA4, while Main writes
        // 45 bytes at 57600 baud (174 us each, interrupts off)
        var program = Link("""
            using System;
            using ChipSharp.Hardware;

            Pin.Output(4);
            Timing.EveryMicroseconds(300);
            Console.WriteLine("The quick brown fox jumps over the lazy dog");
            Timing.Stop();

            static partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(4);
            }
            """, "ConsoleTimer");

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "pfs154", Image = program.Ihx, Milliseconds = 50, Console = new PinConsoleOption("PA7", 57600),
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        Assert.Equal(["The quick brown fox jumps over the lazy dog"], run.SerialLines);
        Assert.True(run.Pins.Count(change => change.Pin == "PA4") > 40, run.ToString());
    }

    [SdccFact]
    public void ConsolePort_sends_each_byte_as_it_is_with_no_U_and_finds_nothing_to_read()
    {
        // WriteByte (a span of one byte, in RAM); ConsolePort's spans of more (Write, Read) take about 170 bytes of RAM as
        // the c code generator writes ChipSharp.Library's ConsolePort for SDCC, more than these chips have
        var program = Link("""
            using ChipSharp.Hardware;

            ConsolePort.Open();
            ConsolePort.WriteByte(0x00);
            ConsolePort.WriteByte(0xff);
            ConsolePort.WriteByte(0x55);
            if (ConsolePort.Available() == 0 && ConsolePort.Connected())
            {
                ConsolePort.WriteByte((byte)'+');
            }

            ConsolePort.Flush();
            """, "ConsolePortBytes", board: "pfs154-bare-8mhz");

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "pfs154", Image = program.Ihx, Milliseconds = 20, Console = new PinConsoleOption("PA7", 115200),
        });

        // 0x00 first, not the console's 'U': every byte is the program's
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        Assert.Equal([0x00, 0xff, 0x55, (byte)'+'], run.SerialOf(PinConsole.Name));
        Assert.Contains("padauk_console_port.s.rel", program.Library);
        Assert.DoesNotContain("padauk_console_text.s.rel", program.Library);
    }
}
