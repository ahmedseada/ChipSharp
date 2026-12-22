using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Pdk14;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Targets;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk chips' runtime (src/ChipSharp.Runtime.Padauk, on src/ChipSharp.Runtime.Pdk14). On every Padauk board
/// (<see cref="PadaukBoards"/>): its parts and what a build links of them, the files it writes from the chip's target file
/// (its registers and interrupt bits, TM3 or none), the start-up's words (the factory's trim, the clock, easypdkprog's
/// marker, the code options), what the runtime's tables take for granted of the chip, and a blink in chipsim on the
/// board's chip. On a board made here from the PFS154's (no TM3, no factory trim, ROP): what those switches do. On the
/// PFS154: its clock, what chipsharp check says of what the chip cannot do, and C# programs built for pfs154-bare and run
/// in chipsim: a blink (and what it takes of the chip), a button on the pin event, the timer event, PWM and the clock.
/// </summary>
public sealed partial class PadaukRuntimeTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_Padauk_board_is_built_with_the_padauk_runtime_on_the_pdk14_one_which_a_build_finds_by_its_name(string board)
    {
        var target = Targets.Load(board);
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), target, "Blink", _scratch));

        Assert.Equal("padauk", target.Runtime);
        Assert.Equal(PadaukRuntime.Architecture, target.InheritanceChain[^1]);
        Assert.IsType<PadaukRuntime>(registry.Get<IArchRuntime>("padauk"));
        Assert.IsType<Pdk14Runtime>(registry.Get<IArchRuntime>("pdk14"));
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Only_the_start_up_and_the_interrupt_handler_are_linked_whole_every_other_file_is_in_the_library(string board)
    {
        var target = Targets.Load(board);
        var chip = PadaukBoards.Chip(board);
        var runtime = new PadaukRuntime();

        List<GeneratedFile> files = [.. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files];

        Assert.Empty(runtime.Atomics(target).Files);
        static bool IsSource(GeneratedFile file) => file.FileName.EndsWith(".c", StringComparison.Ordinal)
            || file.FileName.EndsWith(".s", StringComparison.Ordinal);
        Assert.Equal(["pdk14_startup.c", "padauk_startup.c", "pdk14_interrupt.s"],
            files.Where(file => IsSource(file) && !file.Library).Select(file => file.FileName));
        Assert.All(files.Where(file => !IsSource(file)), file => Assert.False(file.Library, file.FileName));
        Assert.Equal(files.Count, files.Select(file => file.FileName).Distinct().Count());
        // the headers: the contract, the PDK14 runtime's, the chip's from chips/<chip>.json and the one that includes
        // them, the runtime's, the target's clock, its chip's I/O registers and its console's pin and speed
        Assert.Equal(
            [
                "chipsharp_hardware.h", "pdk14_runtime.h", $"{chip}_registers.h", $"{chip}_interrupts.h", $"{chip}_pins.h",
                "padauk_chip.h", "padauk_runtime.h", "padauk_clock.h", "padauk_clock.inc", "padauk_io.inc",
                "padauk_console.inc",
            ],
            files.Where(file => !IsSource(file)).Select(file => file.FileName));
        // the failures with parameters, a file each
        Assert.Equal(Pdk14Runtime.ArgumentFailures.Select(failure => Pdk14Runtime.FailureFileName(failure.Name)),
            files.Select(file => file.FileName).Where(name => name.StartsWith("pdk14_fail_", StringComparison.Ordinal)));
        Assert.Contains("CHIPSHARP_NORETURN void ChipSharp_Runtime_LengthBelowZero(chipsharp_i32 value)\n{\n    (void)value;\n" +
            "    chipsharp_halt_failure();\n}\n", files.Single(file => file.FileName == "pdk14_fail_LengthBelowZero.c").Content);
    }

    [Fact]
    public void The_clock_is_the_IHRC_divided_as_the_target_says_with_easypdkprogs_calibration_marker_for_it()
    {
        var target = Targets.Load("pfs154-bare");

        var header = PadaukRuntime.ClockHeader(target);

        Assert.Equal((2_000_000, 8, (byte)0x3c), PadaukRuntime.SystemClock(target));
        Assert.Contains("#define PADAUK_SYSTEM_CLOCK_HZ 2000000ul\n", header);
        Assert.Contains("#define PADAUK_SYSTEM_CLOCK_SHIFT 3u\n", header);
        Assert.Contains("#define PADAUK_CLKMD \"0x3c\"\n", header);
        // the flasher's marker, word for word: 'R', 'C', 1, 2000000 in 4 bytes, 5000 in 2, IHRCR's address
        Assert.Equal(EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000),
            PadaukRuntime.IhrcCalibrationMarker(2_000_000, PadaukRuntime.CalibrationMillivolts));
        Assert.Contains("#define PADAUK_IHRC_CALIBRATION \\\n    \"and a, #0x52\\n\" \\\n    \"and a, #0x43\\n\" \\\n" +
            "    \"and a, #0x01\\n\" \\\n    \"and a, #0x80\\n\" \\\n    \"and a, #0x84\\n\" \\\n    \"and a, #0x1e\\n\" \\\n" +
            "    \"and a, #0x00\\n\" \\\n    \"and a, #0x88\\n\" \\\n    \"and a, #0x13\\n\" \\\n    \"and a, #0x0b\\n\"\n", header);
        Assert.Contains("    PADAUK_SYSTEM_CLOCK_SHIFT = 3\n", PadaukRuntime.ClockInclude(target));
        // the PFS154's factory trim, called before the clock; no ROP
        Assert.Contains("#define PADAUK_FACTORY_TRIM \"call #0x7ed\\n\" \\\n    \"mov.io 0x0b, a\\n\"\n", header);
        Assert.Contains("#define PADAUK_ROP \"\"\n", header);
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_chip_has_a_board_at_2_MHz_and_one_at_8_MHz_whose_marker_easypdkprog_trims_for_8_MHz(string board)
    {
        var target = Targets.Load(board);
        var eight = board.EndsWith("-8mhz", StringComparison.Ordinal);

        // the chip's board at 2 MHz, IHRC / 8, and its -8mhz twin at IHRC / 2 (CLKMD 0x34), which inherits it whole
        Assert.Equal(eight ? (8_000_000, 2, (byte)0x34) : (2_000_000, 8, (byte)0x3c), PadaukRuntime.SystemClock(target));
        var twin = eight ? board[..^"-8mhz".Length] : board + "-8mhz";
        Assert.Contains(twin, PadaukBoards.Names);
        Assert.Equal(PadaukBoards.Chip(board), PadaukBoards.Chip(twin));
        if (eight)
        {
            Assert.Equal(twin, target.InheritanceChain[1]);
            var header = PadaukRuntime.ClockHeader(target);
            Assert.Contains("#define PADAUK_SYSTEM_CLOCK_HZ 8000000ul\n", header);
            Assert.Contains("#define PADAUK_SYSTEM_CLOCK_SHIFT 1u\n", header);
            Assert.Contains("#define PADAUK_CLKMD \"0x34\"\n", header);
            // easypdkprog's marker for 8000000 Hz (0x7a1200, low byte first) at 5000 mV
            Assert.Contains("    \"and a, #0x00\\n\" \\\n    \"and a, #0x12\\n\" \\\n    \"and a, #0x7a\\n\" \\\n" +
                "    \"and a, #0x00\\n\" \\\n    \"and a, #0x88\\n\" \\\n    \"and a, #0x13\\n\"", header);
            Assert.Contains("    PADAUK_SYSTEM_CLOCK_SHIFT = 1\n", PadaukRuntime.ClockInclude(target));
        }
    }

    [Fact]
    public void A_clock_the_runtime_does_not_set_up_is_an_error_that_says_which_it_does()
    {
        var folder = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json",
            SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        File.WriteAllText(Path.Combine(folder, "board", "pfs154-odd.json"),
            """{ "name": "pfs154-odd", "inherits": "pfs154", "clockHz": 1600000, "clock": { "source": "ihrc", "divider": 10 } }""");
        File.WriteAllText(Path.Combine(folder, "board", "pfs154-wrong.json"),
            """{ "name": "pfs154-wrong", "inherits": "pfs154", "clockHz": 4000000, "clock": { "source": "ihrc", "divider": 8 } }""");
        var targets = new TargetLoader(folder);

        var odd = Assert.Throws<ChipSharpException>(() => PadaukRuntime.ClockHeader(targets.Load("pfs154-odd")));
        var wrong = Assert.Throws<ChipSharpException>(() => PadaukRuntime.ClockHeader(targets.Load("pfs154-wrong")));

        Assert.StartsWith("Target 'pfs154-odd': the Padauk runtime runs it on the IHRC divided by 2, 4, 8, 16, 32 or 64",
            odd.Message);
        Assert.Equal("Target 'pfs154-wrong': its \"clockHz\" is \"4000000\", but the IHRC / 8 is 2000000 Hz.", wrong.Message);
    }

    [Fact]
    public void Check_says_what_the_PFS154_does_not_have_a_pin_the_pin_event_cannot_watch_and_a_pin_with_no_PWM()
    {
        var target = Targets.Load("pfs154-bare");
        string Summary(string statements, string name)
        {
            var dll = CSharpCompiler.Compile(["using ChipSharp.Hardware;\n" + statements + """

                static partial class Program
                {
                    [Interrupt(Event.Pin)]
                    static void Changed() => Pin.Toggle(4);
                }
                """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name);
            var analysis = WholeProgramPass.Check(IlAssembly.Load(dll, name + ".dll"), target);
            Assert.False(analysis.IsSupported, name);
            return analysis.Summary;
        }

        Assert.Contains("pin 3 (PA3) cannot be watched (the pin event) on the target 'pfs154-bare'",
            Summary("Pin.Input(3);\nPin.WatchRising(3);", "WatchPa3"));
        var watch = Summary("Pin.Watch(12);", "WatchPb4");
        Assert.True(watch.Contains("pin 12 (PB4) cannot be watched (the pin event)", StringComparison.Ordinal)
            && watch.Contains("Watched (the pin event) can be pins 0 (PA0) or 8 (PB0).", StringComparison.Ordinal), watch);
        Assert.Contains("pin 4 (PA4) cannot be a PWM output on the target 'pfs154-bare'",
            Summary("Pin.Watch(0);\nPwm.Output(4, 1000);", "PwmPa4"));
        Assert.Contains("ChipSharp.Hardware.Uart needs a serial port (UART), and the target 'pfs154-bare' has none",
            Summary("Pin.Watch(8);\nUart.Open(0, 1, 2, 9600);", "Uart"));
        Assert.Contains("Pwm.Duty takes a double, and the target 'pfs154-bare' has no 64-bit double",
            Summary("Pin.Watch(0);\nPwm.Output(13, 1000);\nPwm.Duty(13, 0.5);", "Duty"));
    }

    [SdccFact]
    public void Before_anything_else_the_PFS154s_start_up_trims_the_IHRC_sets_the_clock_and_has_easypdkprogs_marker()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Write(4, true);
            """, "Start");

        // at the address the map gives __sdcc_external_startup, which SDCC's start-up calls first
        var start = (uint)program.Symbols["___sdcc_external_startup"] / 2;
        ushort[] trimAndClock = [0x3fed, 0x018b, 0x2f3c, 0x0183]; // call 0x7ed, mov.io 0x0b,a, mov a,#0x3c, mov.io 0x03,a
        Assert.Equal([.. trimAndClock, .. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000), (ushort)0x0200],
            Enumerable.Range(0, 15).Select(i => program.Word(start + (uint)i)));
        // the marker once in the program, as easypdkprog wants it
        var marker = EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000);
        Assert.Single(Enumerable.Range(0, 2048 - marker.Count),
            word => marker.Select((value, i) => program.Word((uint)(word + i)) == value).All(same => same));
    }

    [SdccTheory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_boards_start_up_has_its_chips_trim_its_clock_easypdkprogs_marker_then_its_chips_code_options(string board)
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Write(4, true);
            """, "Start", board: board);

        Assert.Equal(StartUp(Targets.Load(board)), StartUpWords(program, Targets.Load(board)));
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void The_assemblys_include_has_every_register_and_interrupt_bit_of_the_chips_file_and_whether_it_has_TM3(string board)
    {
        var target = Targets.Load(board);

        var include = PadaukRuntime.IoInclude(target);

        var equates = IncludeLine().Matches(include).ToDictionary(match => match.Groups[1].Value,
            match => int.Parse(match.Groups[2].Value.StartsWith("0x", StringComparison.Ordinal)
                ? match.Groups[2].Value[2..] : match.Groups[2].Value,
                match.Groups[2].Value.StartsWith("0x", StringComparison.Ordinal) ? NumberStyles.HexNumber : NumberStyles.None,
                CultureInfo.InvariantCulture));
        var registers = Entries(target, "ioRegisters");
        var sources = Entries(target, "interruptSources");
        // then the core's, from the arch's "pdk" (PDK_CORE picks the PDK13's forms of the assembly; the I/O space and the
        // bits above it bound Registers' tables), and each pin's PWM output code (PadaukCoreTests holds them to the chips' data)
        var ioSpace = int.Parse(target.Setting("pdk.ioSpace")!, CultureInfo.InvariantCulture);
        Assert.Equal(
            [
                .. registers.Select(entry => ("IO_" + entry.Key.ToUpperInvariant(), Number(entry.Value))),
                .. sources.Select(entry => ("INT_" + entry.Key.ToUpperInvariant(), entry.Value.GetValue<int>())),
                ("PADAUK_HAS_TM3", registers.Any(entry => entry.Key == "tm3c") ? 1 : 0),
                ("PDK_CORE", int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture)),
                ("PADAUK_IO_SPACE", ioSpace),
                ("PADAUK_IO_MASK", 0x100 - ioSpace),
                .. PadaukRuntime.PwmPinCodes(target).Select((code, pin) => ($"PADAUK_PWM_{pin}", code)),
            ],
            equates.Select(pair => (pair.Key, pair.Value)));
        Assert.All(PadaukRuntime.IoRegistersUsed, name => Assert.Contains("IO_" + name.ToUpperInvariant(), equates.Keys));
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void Every_chips_file_is_one_the_runtimes_tables_and_switches_take(string board)
    {
        var target = Targets.Load(board);
        var tm3 = target.Setting("ioRegisters.tm3c") is not null;

        // padauk_pin.s's table of pins (no PA1, PA2), the same on every chip; port B whole on a chip with it (none at all
        // on one without: the PMS150C); the pin event on PA0 and, with port B, PB0, INTEN and INTRQ bits 0 and 1
        // (padauk_pin_event.s); PWM on the pins whose timer output the chip's data gives (padauk_pwm.s, PadaukCoreTests)
        Assert.Subset(new HashSet<int> { 0, 3, 4, 5, 6, 7 }, Numbers(target.Settings["ports"]!["A"]!["pins"]).ToHashSet());
        if (PadaukRuntime.HasPortB(target))
        {
            Assert.Subset(new HashSet<int> { 0, 1, 2, 3, 4, 5, 6, 7 }, Numbers(target.Settings["ports"]!["B"]!["pins"]).ToHashSet());
            Assert.Equal([0, 8], Numbers(target.Settings["pinFunctions"]!["pinEvent"]));
            Assert.Equal(("0", "1"), (target.Setting("interruptSources.pa0"), target.Setting("interruptSources.pb0")));
        }
        else
        {
            Assert.Equal([0], Numbers(target.Settings["pinFunctions"]!["pinEvent"]));
            Assert.Equal(("0", null), (target.Setting("interruptSources.pa0"), target.Setting("interruptSources.pb0")));
        }

        Assert.Equal(("0", "6"), (target.Setting("interrupts.pin.irq"), target.Setting("interrupts.timer.irq")));
        Assert.Equal(target.Setting("interruptSources.tm2"), target.Setting("interrupts.timer.irq"));
        var codes = PadaukRuntime.PwmPinCodes(target);
        Assert.Equal(Numbers(target.Settings["pinFunctions"]!["pwm"]).Order(), Enumerable.Range(0, 16).Where(pin => codes[pin] != 0));
        Assert.Equal(tm3 ? "2" : "1", target.Capabilities["pwm"]);
        // the IHRC every PDK14 chip has, its dividers the runtime's; pull-highs only (no Pull.Down yet)
        Assert.Equal(PadaukRuntime.IhrcHertz.ToString(CultureInfo.InvariantCulture), target.Setting("clocks.ihrcHz"));
        Assert.Subset(new HashSet<int> { 2, 4, 8, 16, 32, 64 }, Numbers(target.Settings["clocks"]!["ihrcDividers"]).ToHashSet());
        Assert.Equal("false", target.Capabilities["pullDown"]);
        // the factory's trim is a word the program leaves alone; ROP's value is the one chipsim models
        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            Assert.Contains(trim, target.Settings["programReserved"]!.AsObject().Select(word => Number(JsonValue.Create(word.Key)!)));
        }

        Assert.True(PadaukRuntime.CodeOptions(target) is null or (_, 0), board);
        Assert.Equal("0x0b", target.Setting("ioRegisters.ihrcr")); // easypdkprog's marker names IHRCR at 0x0b
    }

    [Fact]
    public void The_assembly_names_no_IO_address_but_FLAGs_and_Registers_tables()
    {
        // every other address is the chip's, from padauk_io.inc: a PFS154 address left in a shared file would be another
        // register on the PFS172 or the PMS171B
        var raw = new Regex(@"^\s*(?!;)\S+\.io\s+(?:a,\s*)?0x(?!00\b)[0-9a-f]+|^\s*[a-z_][a-z0-9_]*\s*==?\s*0x[0-9a-f]+",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (var name in PadaukRuntime.LibraryFileNames)
        {
            var text = PadaukRuntime.Source(name).Content;
            var found = raw.Matches(text).Select(match => match.Value.Trim()).ToList();
            if (name is "padauk_register_read.s" or "padauk_register_write.s")
            {
                // the I/O space by its addresses, FLAG's (0x00) aside, as far as the largest core's (the PDK15's 128; the
                // smaller cores' tables stop at their PADAUK_IO_SPACE): read's one table, a mov.io for each of 0x01-0x7f;
                // write's PDK13 and PDK14 table (0x01-0x3f) and the PDK15's two halves (0x40-0x7f, then 0x01-0x3f), as
                // pcadd reaches 255 words and a register takes 3
                var addresses = found.Select(text => Convert.ToInt32(RawAddress().Match(text).Groups[1].Value, 16))
                    .Order().ToList();
                var once = Enumerable.Range(1, 0x7f);
                Assert.Equal(name == "padauk_register_read.s" ? once : once.Concat(Enumerable.Range(1, 0x3f)).Order(), addresses);
                continue;
            }

            Assert.True(found.Count == 0, $"{name}: {string.Join(", ", found)}");
        }
    }

    [Fact]
    public void A_chips_file_without_a_register_the_runtime_uses_or_with_half_of_ROPs_settings_is_an_error_that_says_so()
    {
        var targets = Variant(
            ("padauk-no-tm2s", """{ "name": "padauk-no-tm2s", "inherits": "pfs154-bare", "ioRegisters": { "tm2s": null } }"""),
            ("padauk-no-tm3b", """{ "name": "padauk-no-tm3b", "inherits": "pfs154-bare", "ioRegisters": { "tm3b": null } }"""),
            ("padauk-rop-only", """{ "name": "padauk-rop-only", "inherits": "pfs154-bare", "padauk": { "rop": "0x00" } }"""),
            ("padauk-no-rop", """{ "name": "padauk-no-rop", "inherits": "pfs154-bare", "ioRegisters": { "rop": "0x3d" } }"""));

        Assert.Equal("Target 'padauk-no-tm2s': the Padauk runtime needs \"ioRegisters.tm2s\" of its chip's file.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("padauk-no-tm2s"))).Message);
        Assert.Equal("Target 'padauk-no-tm3b': the Padauk runtime needs \"ioRegisters.tm3b\" of its chip's file.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("padauk-no-tm3b"))).Message);
        Assert.StartsWith("Target 'padauk-rop-only': \"padauk.rop\" is what the start-up writes into the chip's ROP register",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ClockHeader(targets.Load("padauk-rop-only"))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("Target 'padauk-no-rop': its chip has a ROP register (\"ioRegisters.rop\")",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ClockHeader(targets.Load("padauk-no-rop"))).Message,
            StringComparison.Ordinal);
    }

    [SdccFact]
    public async Task A_chip_without_TM3_or_the_factory_trim_and_with_ROP_is_built_as_its_file_says()
    {
        // the PMS152's switches on the PFS154's registers: no TM3, no factory trim (an OTP chip), ROP at 0x3d written 0
        var targets = Variant(("padauk-switches", """
            {
              "name": "padauk-switches", "inherits": "pfs154-bare",
              "ioRegisters": { "tm3c": null, "tm3ct": null, "tm3s": null, "tm3b": null, "rop": "0x3d" },
              "interruptSources": { "tm3": null },
              "padauk": { "factoryIhrcTrim": null, "rop": "0x00" },
              "pinFunctions": { "pwm": [3, 10, 12] },
              "capabilities": { "pwm": 1, "timers": 2 }
            }
            """));
        const string Fade = """
            using ChipSharp.Hardware;

            Pwm.Output(3, 1000);
            Pwm.PulseMicroseconds(3, 300);
            Timing.DelayMilliseconds(30);
            Pwm.Stop(3);
            """;

        var switches = Link(Fade, "Switches", board: "padauk-switches", targets: targets);
        var pfs154 = Link(Fade, "Fade");

        var target = targets.Load("padauk-switches");
        Assert.Contains("    PADAUK_HAS_TM3 = 0\n", PadaukRuntime.IoInclude(target));
        Assert.DoesNotContain("IO_TM3", PadaukRuntime.IoInclude(target));
        // no call of a trim; the code options after the marker: mov a, #0x00; mov.io 0x3d, a
        ushort[] clock = [0x2f3c, 0x0183];
        Assert.Equal([.. clock, .. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000), 0x2f00, 0x01bd, 0x0200],
            StartUpWords(switches));
        Assert.Equal(StartUp(target), StartUpWords(switches));
        // PWM without TM3's parts: none of its registers (0x32-0x35) read or written, and fewer words than the PFS154's
        Assert.DoesNotContain(switches.Words, word => word is >= 0x01b2 and <= 0x01b5 or >= 0x01f2 and <= 0x01f5);
        Assert.Contains(pfs154.Words, word => word is >= 0x01b2 and <= 0x01b5);
        output.WriteLine($"{switches}\n{pfs154}");
        Assert.True(switches.Use.CodeUsed < pfs154.Use.CodeUsed, $"{switches.Use.CodeUsed} {pfs154.Use.CodeUsed}");
        // and PA3's PWM, on TM2, as on the PFS154 (chipsim's PFS154 keeps 0x3d as a byte)
        var run = await Pfs154.RunAsync(switches.Ihx, new ChipStimulus(100));
        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        var pa3 = run.Pwm.Last(period => period.Pin == 3 && period.Hertz > 0);
        Assert.InRange(pa3.Hertz, 1007, 1009);
        Assert.InRange(pa3.HighMicroseconds, 292, 308);
    }

    [SdccTheory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void A_blink_runs_in_chipsim_on_every_Padauk_boards_chip_toggling_its_LED_every_500_ms(string board)
    {
        var target = Targets.Load(board);
        var led = int.Parse(target.Pins["LED"], CultureInfo.InvariantCulture);
        var program = Link($$"""
            using ChipSharp.Hardware;

            Pin.Output({{led}});
            while (true)
            {
                Pin.Toggle({{led}});
                Timing.DelayMilliseconds(500);
            }
            """, "Blink", board: board);

        var run = Simulation.Run(new SimulationOptions { Chip = PadaukBoards.Chip(board), Image = program.Ihx, Milliseconds = 1600 });

        var name = target.Settings["pinNames"]![led]!.GetValue<string>();
        var toggles = run.Pins.Where(change => change.Pin == name && change.State is "high" or "low")
            .Select(change => change.Milliseconds).ToList();
        Assert.True(run.ExitCode == 0 && toggles.Count == 5, run.ToString());
        Assert.All(toggles.Skip(2).Zip(toggles.Skip(1)), pair => Assert.InRange(pair.First - pair.Second, 500, 500.2));
    }

    [SdccFact]
    public async Task A_blink_takes_a_few_hundred_words_and_toggles_its_LED_every_500_ms()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            while (true)
            {
                Pin.Toggle(4);
                Timing.DelayMilliseconds(500);
            }
            """, "Blink");

        output.WriteLine(program.ToString());
        var run = await Pfs154.RunAsync(program.Ihx, new ChipStimulus(2600));

        Assert.True(run.Stop == ChipStop.TimeUp, run.ToString());
        var toggles = run.Levels(4).Select(change => change.Milliseconds).ToList();
        Assert.True(toggles.Count == 7, run.ToString());
        Assert.All(toggles.Skip(2).Zip(toggles.Skip(1)), pair => Assert.InRange(pair.First - pair.Second, 500, 500.2));
        // the program memory and RAM a blink takes, the memory report's words and bytes
        Assert.InRange(program.Use.CodeUsed / 2, 200UL, 400UL);
        Assert.InRange(program.Use.DataUsed, 1UL, 40UL);
        // the runtime's library files it has: the pins it uses, the delay, T16, the stops; nothing of the events
        Assert.Equal(["padauk_delay_milliseconds.s.rel", "padauk_pin.s.rel", "padauk_pin_output.s.rel",
            "padauk_pin_toggle.s.rel", "padauk_t16.s.rel", "pdk14_stops.s.rel"], program.Library.Order(StringComparer.Ordinal));
    }

    [SdccFact]
    public async Task A_button_on_PA0_toggles_the_LED_through_the_pin_event_on_its_falling_edges()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Input(0);
            Registers.Write(0x12, 0x01); // PAPH: PA0's pull-up on
            Pin.WatchFalling(0);
            while (true)
            {
            }

            static partial class Program
            {
                [Interrupt(Event.Pin)]
                static void Pressed() => Pin.Toggle(4);
            }
            """, "Button");

        // pressed at 10, 30 and 50 ms (to GND), let go between
        var run = await Pfs154.RunAsync(program.Ihx, new ChipStimulus(70)
        {
            Inputs = [new(0, false, 10), new(0, true, 20), new(0, false, 30), new(0, true, 40), new(0, false, 50)],
        });

        Assert.True(run.Stop == ChipStop.TimeUp, run.ToString());
        Assert.Contains(run.Pins, change => change.Pin == 0 && change.State == "input pull-up");
        var toggles = run.Levels(4).Skip(1).Select(change => change.Milliseconds).ToList();
        Assert.True(toggles.Count == 3, run.ToString());
        Assert.All(toggles.Zip([10.0, 30.0, 50.0]), pair => Assert.InRange(pair.First, pair.Second, pair.Second + 0.15));
    }

    [SdccFact]
    public async Task The_timer_event_toggles_the_LED_every_10_ms_while_Main_waits_and_After_comes_once()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Timing.EveryMilliseconds(10);
            Timing.DelayMilliseconds(55);
            Timing.AfterMicroseconds(2500);
            Timing.DelayMilliseconds(20);

            static partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(4);
            }
            """, "TimerBlink");

        var run = await Pfs154.RunAsync(program.Ihx, new ChipStimulus(200));

        // 5 times every 10 ms, then once 2.5 ms after the delay, then the program has ended
        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        var levels = run.Levels(4);
        var toggles = levels.Skip(1).Select(change => change.Milliseconds - levels[0].Milliseconds).ToList();
        Assert.True(toggles.Count == 6, run.ToString());
        Assert.All(toggles.Take(5).Select((at, i) => (at, i)), toggle =>
            Assert.InRange(toggle.at, 10 * (toggle.i + 1), 10 * (toggle.i + 1) + 0.3));
        Assert.InRange(toggles[5], 57.5, 58.0);
    }

    [SdccFact]
    public async Task PWM_on_PB5_and_PA3_makes_the_frequencies_and_pulses_asked_for()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pwm.Output(13, 1000);
            Pwm.PulseMicroseconds(13, 300);
            Pwm.Output(3, 50);
            Pwm.PulseMicroseconds(3, 1500);
            Timing.DelayMilliseconds(100);
            Pwm.Stop(3);
            Timing.DelayMilliseconds(10);
            """, "Pwm");

        var run = await Pfs154.RunAsync(program.Ihx, new ChipStimulus(300));

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        // PB5: 1008 Hz (the system clock / 31 / 64), 300 us high to a count of 15.5 us; PA3: 50 Hz as near as TM2 makes it
        var pb5 = run.Pwm.Last(period => period.Pin == 13 && period.Hertz > 0);
        Assert.InRange(pb5.Hertz, 1007, 1009);
        Assert.InRange(pb5.HighMicroseconds, 292, 308);
        var pa3 = run.Pwm.Last(period => period.Pin == 3 && period.Hertz > 0);
        Assert.InRange(pa3.Hertz, 48, 52);
        Assert.InRange(pa3.HighMicroseconds, 1470, 1530);
        Assert.StartsWith("input", run.Pins.Last(change => change.Pin == 3).State, StringComparison.Ordinal);
    }

    [SdccFact]
    public async Task The_clock_counts_microseconds_for_Stopwatch_and_milliseconds_for_TickCount64()
    {
        var program = Link("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Output(9);
            var start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - start < 70_000)
            {
            }

            Pin.Toggle(4);
            start = Environment.TickCount64;
            Timing.DelayMilliseconds(20);
            start = Environment.TickCount64 - start;
            if (start >= 20 && start <= 21)
            {
                Pin.Toggle(9);
            }
            """, "Clock", stack: "16"); // its 101 bytes of variables and the target's 48 for the stack outgrow the 128; the loop is shallow

        var run = await Pfs154.RunAsync(program.Ihx, new ChipStimulus(200));

        // 70 ms of Stopwatch, past a round of T16 (65.536 ms); 20 ms of TickCount64 (or 21, as the milliseconds fall)
        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        var levels = run.Levels(4);
        Assert.InRange(levels[1].Milliseconds - levels[0].Milliseconds, 70, 70.3);
        Assert.True(run.Levels(9).Count == 2, run.ToString());
    }

    private static ChipSimulator Pfs154 => ChipSimulators.Get("pfs154-bare");

    /// <summary>
    /// The words <paramref name="target"/>'s start-up must have, from its file: the factory's trim (<c>call</c> its word,
    /// <c>mov.io ihrcr, a</c>) on a chip with one, CLKMD for the clock, easypdkprog's marker, the code options (<c>mov a,
    /// #k</c>, <c>mov.io rop, a</c>) on a chip with ROP, and the return.
    /// </summary>
    private static List<ushort> StartUp(TargetDescription target)
    {
        // in the target's core's codes (PDK13, PDK14, PDK15: the simulator's tables), so a new core's boards take it as data
        var core = Core(target);
        var (hertz, _, mode) = PadaukRuntime.SystemClock(target);
        List<ushort> words = [];
        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            words.AddRange([core.Encode(PdkOp.Call, trim), core.Encode(PdkOp.MovIoA, PadaukRuntime.IoRegister(target, "ihrcr"))]);
        }

        words.AddRange([core.Encode(PdkOp.MovAK, mode), core.Encode(PdkOp.MovIoA, PadaukRuntime.IoRegister(target, "clkmd")),
            .. EasyPdkProgFlasher.IhrcCalibrationMarker((uint)hertz, 5000, PdkWords.Of(target))]);
        if (PadaukRuntime.CodeOptions(target) is var (address, value))
        {
            words.AddRange([core.Encode(PdkOp.MovAK, value), core.Encode(PdkOp.MovIoA, address)]);
        }

        words.Add(core.Encode(PdkOp.RetK, 0)); // ret 0
        return words;
    }

    /// <summary>The words of <paramref name="program"/>'s __sdcc_external_startup, which SDCC's start-up calls first, to its ret.</summary>
    private static List<ushort> StartUpWords(LinkedProgram program, TargetDescription? target = null)
    {
        var ret = Core(target ?? Targets.Load("pfs154-bare")).Encode(PdkOp.RetK, 0);
        var start = (uint)program.Symbols["___sdcc_external_startup"] / 2;
        List<ushort> words = [];
        for (var word = start; words.Count == 0 || words[^1] != ret; word++)
        {
            words.Add(program.Word(word));
        }

        return words;
    }

    /// <summary>The simulator's core of <paramref name="target"/>'s arch ("pdk.core"): its instructions' codes.</summary>
    private static PdkCore Core(TargetDescription target) =>
        PdkCore.All.Single(core => core.Number == PadaukRuntime.Core(target).Number);

    /// <summary>The shipped targets, and <paramref name="boards"/> (name, JSON) beside them, in the scratch folder.</summary>
    private TargetLoader Variant(params (string Name, string Json)[] boards)
    {
        var folder = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*.json",
            SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        foreach (var (name, json) in boards)
        {
            File.WriteAllText(Path.Combine(folder, "board", name + ".json"), json);
        }

        return new TargetLoader(folder);
    }

    /// <summary>The entries of the object setting <paramref name="key"/>, but those a board sets to null.</summary>
    private static List<KeyValuePair<string, JsonNode>> Entries(TargetDescription target, string key) =>
        [.. target.Settings[key]!.AsObject().Where(entry => entry.Value is not null).Select(entry => KeyValuePair.Create(entry.Key, entry.Value!))];

    private static int Number(JsonNode node) => node.GetValueKind() == System.Text.Json.JsonValueKind.Number
        ? node.GetValue<int>()
        : int.Parse(node.GetValue<string>()[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static IEnumerable<int> Numbers(JsonNode? node) => node!.AsArray().Select(number => number!.GetValue<int>());

    /// <summary>An equate of padauk_io.inc: "    IO_PA = 0x10".</summary>
    [GeneratedRegex(@"^    ([A-Z_0-9]+) = (0x[0-9a-f]+|\d+)$", RegexOptions.Multiline)]
    private static partial Regex IncludeLine();

    /// <summary>The address of a raw mov.io: "mov.io a, 0x05", "mov.io 0x45, a".</summary>
    [GeneratedRegex(@"0x([0-9a-f]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RawAddress();

    /// <summary>
    /// C# with ChipSharp.Hardware built for <paramref name="board"/> (of <paramref name="targets"/>, the shipped ones by
    /// default) as a build does (the whole-program pass, the c code generator, the runtime, the toolchain sdcc), SDCC's
    /// files kept: the .ihx, its map's symbols, what it takes of the chip, and the library files linked.
    /// <paramref name="stack"/> replaces the target's RAM for the stack (link.stack), for a program that is shallow and
    /// needs the room.
    /// </summary>
    private LinkedProgram Link(string source, string name, string? stack = null, string board = "pfs154-bare",
        TargetLoader? targets = null)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var target = (targets ?? Targets).Load(board);
        if (stack is not null)
        {
            target = CSdcc.WithStack(target, stack);
        }

        var module = ChipSharpBuilder.Translate(dll, target);
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var runtime = new PadaukRuntime();
        var binary = new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = Path.Combine(folder, "sdcc"),
            ProgramName = name,
            CacheFolder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache"),
        }).Build(new GeneratedCode(
        [
            .. new CCodeGenerator().Generate(module, linked).Files, .. runtime.Startup(linked).Files,
            .. runtime.InterruptEntry(linked).Files,
        ]), linked);
        var map = Path.ChangeExtension(binary.Path, ".map");
        // "./Blink.lib    [ padauk_pin_toggle.s.rel ]": the files of the build's library the linker took
        var library = File.ReadAllLines(map).Where(line => line.StartsWith($"./{name}.lib ", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf('[', StringComparison.Ordinal) + 1)..line.IndexOf(']', StringComparison.Ordinal)].Trim())
            .ToList();
        return new LinkedProgram(binary.Path, SdccPrograms.MapSymbols(map), SdccMemoryUse.Read(binary, linked), library,
            IntelHexFile.Read(binary.Path));
    }

    private sealed record LinkedProgram(string Ihx, IReadOnlyDictionary<string, ulong> Symbols, SdccMemoryUse Use,
        IReadOnlyList<string> Library, IntelHexFile Hex)
    {
        private readonly Dictionary<uint, byte> _bytes = Hex.Blocks
            .SelectMany(block => block.Data.Select((value, i) => (Address: block.Address + (uint)i, value)))
            .ToDictionary(b => b.Address, b => b.value);

        /// <summary>The program memory's word at <paramref name="address"/> (a word address), 0x3fff where blank.</summary>
        public ushort Word(uint address) => _bytes.TryGetValue(2 * address, out var low)
            ? (ushort)(low | _bytes.GetValueOrDefault(2 * address + 1) << 8)
            : (ushort)0x3fff;

        /// <summary>Every word the image fills.</summary>
        public IEnumerable<ushort> Words => _bytes.Keys.Where(address => address % 2 == 0).Order().Select(address => Word(address / 2));

        public override string ToString() => $"{Ihx}: {Use.CodeUsed / 2} words, {Use.DataUsed} bytes of RAM; " +
            string.Join(", ", Library);
    }
}
