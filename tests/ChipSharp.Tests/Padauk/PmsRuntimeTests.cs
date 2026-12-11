using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Targets;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk OTP chips (one-time programmable: each real write burns a chip): the PMS154C, the PFS154's twin; the
/// PMS171B, whose MISC, TM2S and TM3B are not where the PFS154 has them; and the PMS152, which has no TM3. What
/// <see cref="PadaukRuntimeTests"/> holds every Padauk board to, and more of their own: each chip's file says its
/// program memory is one-time programmable, the words a program has of it (word 0 and the last ones are the system's)
/// and its RAM, as the datasheet's Table 1 does, with no factory IHRC trim, and chipsim's model agrees; the start-up
/// calls no trim; a program past the chip's words is refused by the build; and each runs the runtime's parts that are
/// its own in chipsim (the PMS154C: PWM on TM3 and TM2, the PFS154's program less the trim's call; the PMS171B: TM2S
/// at 0x1e and TM3B at 0x3f for PWM and the timer event, MISC and MISCLVR left alone, PB0 open-drain with no pull-high;
/// the PMS152: PWM on TM2's pins only, built without TM3's parts, and chipsharp check refusing TM3's pins).
/// </summary>
public sealed partial class PmsRuntimeTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    // board, the words a program has (datasheet 5.1, Table 1: from word 0 to the system's last ones), RAM, chipsim's ROM
    [InlineData("pms154c-bare", 2024, 128, 2048)]
    [InlineData("pms171b-bare", 1512, 96, 1536)]
    [InlineData("pms152-bare", 1254, 80, 1280)]
    public void Each_OTP_chips_file_says_one_time_programmable_its_words_and_RAM_and_no_factory_trim(string board, int words,
        int ram, int romWords)
    {
        var target = Targets.Load(board);
        var chip = PadaukBoards.Chip(board);
        var model = Assert.IsType<Pdk14Chip>(Simulation.Chips[chip](EmptyImage(chip))).Model;

        Assert.Equal("true", target.Setting("memory.program.otp"));
        Assert.Equal((words * 2).ToString(CultureInfo.InvariantCulture), target.Setting("memory.program.size"));
        Assert.Equal(ram.ToString(CultureInfo.InvariantCulture), target.Setting("memory.ram.size"));
        Assert.NotNull(target.Setting("programReserved.0x000")); // word 0, the system's
        Assert.Null(PadaukRuntime.FactoryIhrcTrim(target));
        Assert.Equal(chip.ToUpperInvariant(), target.Setting("easypdkprog.ic"));
        Assert.Equal((romWords, ram, (int?)null, (int?)null), (model.RomWords, model.RamBytes, model.IhrcTrimWord, model.BandgapTrimWord));
        Assert.Contains(chip, Simulation.Usage, StringComparison.Ordinal);
    }

    [SdccTheory]
    [InlineData("pms154c-bare")]
    [InlineData("pms171b-bare")]
    [InlineData("pms152-bare")]
    public void An_OTP_chips_start_up_calls_no_factory_trim_and_sets_the_clock_first(string board)
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Write(4, true);
            """, "Start", board);

        var words = StartUpWords(program);
        // mov a, #0x3c; mov.io 0x03, a (CLKMD: IHRC / 8): no call (0x3800-0x3fff) of a factory trim before it, or anywhere
        Assert.Equal([0x2f3c, 0x0183], words.Take(2));
        Assert.DoesNotContain(words, word => (word & 0x3800) == 0x3800);
    }

    [SdccTheory]
    [InlineData("pms154c-bare", 2024)]
    [InlineData("pms171b-bare", 1512)]
    [InlineData("pms152-bare", 1254)]
    public void A_program_past_the_OTP_chips_words_is_refused_by_the_build_in_its_words(string board, int words)
    {
        var target = Targets.Load(board);

        var error = Assert.Throws<ChipSharpException>(() => SdccPrograms.Build(target, _scratch, SdccPrograms.Code(target, $$"""
            const uint8_t big[{{words}}] = { 1, 2, 3 };
            uint8_t read_big(uint16_t i) { return big[i]; }
            """)));

        // each constant byte is a word (ret k): more than the chip has for a program
        Assert.Matches($@"^Blink does not fit in target '{board}': its code, constants and the starting values of its " +
            $@"variables need \d+ words of program memory, \d+ words more than the target's {words} words\. ", error.Message);
    }

    [SdccFact]
    public void The_PMS154C_runs_the_PFS154s_PWM_on_TM3_and_TM2_its_program_the_PFS154s_less_the_trims_call()
    {
        const string Pwm = """
            using ChipSharp.Hardware;

            Pwm.Output(13, 1000);
            Pwm.PulseMicroseconds(13, 300);
            Pwm.Output(3, 50);
            Pwm.PulseMicroseconds(3, 1500);
            Timing.DelayMilliseconds(100);
            """;

        var pms154c = Link(Pwm, "Pwm", "pms154c-bare");
        var pfs154 = Link(Pwm, "Pfs154Pwm", "pfs154-bare");

        output.WriteLine($"{pms154c}\n{pfs154}");
        // the same registers and runtime: two words less (call 0x7ed; mov.io ihrcr, a), the same RAM
        Assert.Equal(pfs154.Use.CodeUsed - 4, pms154c.Use.CodeUsed);
        Assert.Equal(pfs154.Use.DataUsed, pms154c.Use.DataUsed);
        var run = Simulation.Run(new SimulationOptions { Chip = "pms154c", Image = pms154c.Ihx, Milliseconds = 300 });
        Assert.True(run.ExitCode == 0, run.ToString());
        // PB5 on TM3: 1008 Hz (the system clock / 31 / 64), 300 us high; PA3 on TM2: 50 Hz as near as TM2 makes it
        var (pb5Hertz, pb5High) = LastPwm(run, "PB5");
        Assert.InRange(pb5Hertz, 1007, 1009);
        Assert.InRange(pb5High, 292, 308);
        var (pa3Hertz, pa3High) = LastPwm(run, "PA3");
        Assert.InRange(pa3Hertz, 48, 52);
        Assert.InRange(pa3High, 1470, 1530);
    }

    [SdccFact]
    public void The_PMS171B_writes_TM2S_at_0x1e_and_TM3B_at_0x3f_for_PWM_and_leaves_MISC_and_MISCLVR_alone()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pwm.Output(13, 1000);
            Pwm.PulseMicroseconds(13, 300);
            Pwm.Output(3, 50);
            Pwm.PulseMicroseconds(3, 1500);
            Timing.DelayMilliseconds(100);
            """, "Pwm", "pms171b-bare");

        output.WriteLine(program.ToString());
        // mov.io 0x1e, a (TM2S) and mov.io 0x3f, a (TM3B); never mov.io 0x17, a (MISC here, the PFS154's TM2S) nor
        // mov.io 0x35, a (MISCLVR here, the PFS154's TM3B)
        Assert.Contains((ushort)0x019e, program.Words);
        Assert.Contains((ushort)0x01bf, program.Words);
        Assert.DoesNotContain((ushort)0x0197, program.Words);
        Assert.DoesNotContain((ushort)0x01b5, program.Words);
        var run = Simulation.Run(new SimulationOptions { Chip = "pms171b", Image = program.Ihx, Milliseconds = 300 });
        Assert.True(run.ExitCode == 0, run.ToString());
        // as on the PFS154: PB5 on TM3 1008 Hz, 300 us high; PA3 on TM2 50 Hz, 1500 us high
        var (pb5Hertz, pb5High) = LastPwm(run, "PB5");
        Assert.InRange(pb5Hertz, 1007, 1009);
        Assert.InRange(pb5High, 292, 308);
        var (pa3Hertz, pa3High) = LastPwm(run, "PA3");
        Assert.InRange(pa3Hertz, 48, 52);
        Assert.InRange(pa3High, 1470, 1530);
        var io = (IPdk14Io)run.Chip;
        Assert.Equal(((byte)0, (byte)0), (io.Read(0x17), io.Read(0x35)));
    }

    [SdccFact]
    public void The_PMS171Bs_timer_event_runs_on_TM2_with_its_scalar_at_0x1e()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Timing.EveryMilliseconds(10);
            Timing.DelayMilliseconds(55);

            static partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(4);
            }
            """, "TimerBlink", "pms171b-bare");

        var run = Simulation.Run(new SimulationOptions { Chip = "pms171b", Image = program.Ihx, Milliseconds = 200 });

        // five times, every 10 ms from the first level of PA4, then the program has ended
        var levels = run.Pins.Where(change => change.Pin == "PA4").Select(change => change.Milliseconds).ToList();
        Assert.True(run.ExitCode == 0 && levels.Count == 6, run.ToString());
        Assert.All(levels.Skip(1).Select((at, i) => (at: at - levels[0], i)), toggle =>
            Assert.InRange(toggle.at, 10 * (toggle.i + 1), 10 * (toggle.i + 1) + 0.3));
        Assert.Equal((byte)0, ((IPdk14Io)run.Chip).Read(0x17)); // MISC: the watchdog's period, untouched
    }

    [SdccFact]
    public void The_PMS171Bs_PB0_has_no_pull_high_and_drives_only_low()
    {
        const string Pb0 = """
            using ChipSharp.Hardware;

            Pin.Input(8, Pull.Up);
            Timing.DelayMilliseconds(1);
            Pin.Output(8);
            Pin.Write(8, false);
            Timing.DelayMilliseconds(1);
            Pin.Write(8, true);
            Timing.DelayMilliseconds(1);
            """;
        List<string> States(string board, string chip)
        {
            var run = Simulation.Run(new SimulationOptions { Chip = chip, Image = Link(Pb0, chip, board).Ihx, Milliseconds = 20 });
            Assert.True(run.ExitCode == 0, run.ToString());
            return [.. run.Pins.Where(change => change.Pin == "PB0").Select(change => change.State)];
        }

        // datasheet 3 (PB0: open drain, no pull-high) and 6.17 (PBPH bit 0 reserved); the PMS154C's PB0 is a whole pin
        Assert.Equal(["low", "input"], States("pms171b-bare", "pms171b"));
        Assert.Equal(["input pull-up", "low", "high"], States("pms154c-bare", "pms154c"));
    }

    [Fact]
    public void Check_refuses_PWM_on_the_PMS152s_PB5_PB6_and_PB7_which_need_the_TM3_it_has_not()
    {
        var target = Targets.Load("pms152-bare");
        foreach (var (pin, name) in new[] { (13, "PB5"), (14, "PB6"), (15, "PB7") })
        {
            var program = $"Pwm{name}";
            var dll = CSharpCompiler.Compile([$"using ChipSharp.Hardware;\nPwm.Output({pin}, 1000);\nPwm.PulseMicroseconds({pin}, 300);\n"],
                [typeof(ChipSharp.Hardware.Pin).Assembly.Location], program);

            var analysis = WholeProgramPass.Check(IlAssembly.Load(dll, program + ".dll"), target);

            Assert.False(analysis.IsSupported, program);
            Assert.Contains($"pin {pin} ({name}) cannot be a PWM output on the target 'pms152-bare'", analysis.Summary,
                StringComparison.Ordinal);
        }
    }

    [SdccFact]
    public void The_PMS152s_PWM_is_TM2s_on_PA3_built_without_TM3s_parts()
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pwm.Output(3, 1000);
            Pwm.PulseMicroseconds(3, 300);
            Timing.DelayMilliseconds(100);
            """, "Pwm", "pms152-bare", stack: "16");

        // its 41 bytes of variables and the target's 48 for the stack outgrow the 80 bytes; the program is shallow, with no
        // event handler of its own
        output.WriteLine(program.ToString());
        // no TM3: none of the PFS154's TM3 addresses (0x32-0x35) read or written (mov.io either way)
        Assert.DoesNotContain(program.Words, word => word is >= 0x01b2 and <= 0x01b5 or >= 0x01f2 and <= 0x01f5);
        var run = Simulation.Run(new SimulationOptions { Chip = "pms152", Image = program.Ihx, Milliseconds = 300 });
        Assert.True(run.ExitCode == 0, run.ToString());
        // PA3 on TM2: 1008 Hz (the system clock / 31 / 64), 300 us high, as on the PFS154's TM3
        var (hertz, high) = LastPwm(run, "PA3");
        Assert.InRange(hertz, 1007, 1009);
        Assert.InRange(high, 292, 308);
    }

    /// <summary>A one-word image (stopsys at word 0) for loading chipsim's chip of <paramref name="chip"/>.</summary>
    private string EmptyImage(string chip)
    {
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, chip + ".ihx");
        File.WriteAllText(image, ":02000000760088\n:00000001FF\n");
        return image;
    }

    /// <summary>The last whole PWM period chipsim measured on <paramref name="pin"/> ("PB5"): its hertz and microseconds high.</summary>
    private static (double Hertz, double HighMicroseconds) LastPwm(SimulationResult run, string pin)
    {
        var match = run.After(pin + " PWM ").Select(line => PwmLine().Match(line)).LastOrDefault(match => match.Success);
        Assert.True(match is not null, $"no PWM on {pin}:\n{run}");
        return (double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>A PWM line of chipsim, after its time: "PB4 PWM 1000.00 Hz, duty 25.00% (250.00 us high)".</summary>
    [GeneratedRegex(@"PWM ([0-9.]+) Hz, duty [0-9.]+% \(([0-9.]+) us high\)$")]
    private static partial Regex PwmLine();

    /// <summary>The words of <paramref name="program"/>'s __sdcc_external_startup, which SDCC's start-up calls first, to its ret.</summary>
    private static List<ushort> StartUpWords(LinkedProgram program)
    {
        var start = (uint)program.Symbols["___sdcc_external_startup"] / 2;
        List<ushort> words = [];
        for (var word = start; words.Count == 0 || words[^1] != 0x0200; word++)
        {
            words.Add(program.Word(word));
        }

        return words;
    }

    /// <summary>
    /// C# with ChipSharp.Hardware built for <paramref name="board"/> as a build does (the whole-program pass, the c code
    /// generator, the padauk runtime, the toolchain sdcc), SDCC's files kept: the .ihx, its map's symbols, what it takes
    /// of the chip. <paramref name="stack"/> replaces the target's RAM for the stack (link.stack), for a program that is
    /// shallow and needs the room.
    /// </summary>
    private LinkedProgram Link(string source, string name, string board, string? stack = null)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var target = Targets.Load(board);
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
        return new LinkedProgram(binary.Path, SdccPrograms.MapSymbols(map), SdccMemoryUse.Read(binary, linked),
            IntelHexFile.Read(binary.Path));
    }

    private sealed record LinkedProgram(string Ihx, IReadOnlyDictionary<string, ulong> Symbols, SdccMemoryUse Use,
        IntelHexFile Hex)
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

        public override string ToString() => $"{Ihx}: {Use.CodeUsed / 2} words, {Use.DataUsed} bytes of RAM";
    }
}
