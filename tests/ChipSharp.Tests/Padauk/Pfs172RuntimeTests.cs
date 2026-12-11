using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk runtime on the PFS172's register map (pfs172-bare; and pfs122-bare, whose chip has the same map): port
/// B's registers one address up from the PFS154's (PB 0x15, PBC 0x16, PBPH 0x17), TM2 at 0x30-0x33, TM3 at 0x34-0x37,
/// the code options (ROP, 0x3D) written 0, and port A's pins all push-pull (PA5 too). C# programs built for the board
/// and run in chipsim's model of the chip, which has the registers at the chip's addresses only: a PFS154 address left
/// anywhere would write another register, or none.
/// The blink, the start-up's words and the files the runtime writes from the chip's target file are the theories of
/// <see cref="PadaukRuntimeTests"/> over every Padauk board.
/// </summary>
public sealed partial class Pfs172RuntimeTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SdccTheory]
    [InlineData("pfs172-bare")]
    [InlineData("pfs122-bare")]
    public void Port_Bs_pins_are_written_at_its_own_addresses_and_PA5_drives_high_as_a_push_pull_output(string board)
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(9);
            Pin.Write(9, true);
            Pin.Output(15);
            Pin.Toggle(15);
            Pin.Output(5);
            Pin.Write(5, true);
            Timing.DelayMilliseconds(5);
            Pin.Write(9, false);
            Timing.DelayMilliseconds(5);
            """, "Ports", board);

        var run = Run(board, program, 50);

        // each an output, low (the latch's reset value), then: PB1 high and 5 ms later low, PB7 high (PBC at 0x16, PB at
        // 0x15); PA5 high, where the PFS154's open-drain PA5 would let go ("input")
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["low", "high", "low"], States(run, "PB1"));
        Assert.Equal(["low", "high"], States(run, "PB7"));
        Assert.Equal(["low", "high"], States(run, "PA5"));
        var pb1 = run.Pins.Where(change => change.Pin == "PB1").Select(change => change.Milliseconds).ToList();
        Assert.InRange(pb1[2] - pb1[1], 5, 5.3);
    }

    [SdccTheory]
    [InlineData("pfs172-bare")]
    [InlineData("pfs122-bare")]
    public void Buttons_on_PA0_and_PB0_held_high_by_their_pull_ups_toggle_LEDs_through_the_pin_event(string board)
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pin.Output(4);
            Pin.Output(9);
            Pin.Input(0, Pull.Up);
            Pin.Input(8, Pull.Up);
            Pin.WatchFalling(0);
            Pin.WatchFalling(8);
            while (true)
            {
            }

            static partial class Program
            {
                // one method for both pins: the one pressed reads low
                [Interrupt(Event.Pin)]
                static void Pressed()
                {
                    if (!Pin.Read(0))
                    {
                        Pin.Toggle(4);
                    }

                    if (!Pin.Read(8))
                    {
                        Pin.Toggle(9);
                    }
                }
            }
            """, "Buttons", board);

        // PA0 pressed (to GND) at 10 and 30 ms, PB0 at 20 ms, let go between
        var run = Run(board, program, 50,
        [
            new("PA0", false, 10), new("PA0", true, 15), new("PB0", false, 20), new("PB0", true, 25), new("PA0", false, 30),
            new("PA0", true, 35),
        ]);

        // PAPH at 0x12, PBPH at 0x17; INTEN/INTRQ bits 0 and 1 with ROP's bits 0-1 at 0
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(run.Pins, change => change.Pin == "PA0" && change.State == "input pull-up");
        Assert.Contains(run.Pins, change => change.Pin == "PB0" && change.State == "input pull-up");
        var pa4 = run.Pins.Where(change => change.Pin == "PA4").Skip(1).Select(change => change.Milliseconds).ToList();
        var pb1 = run.Pins.Where(change => change.Pin == "PB1").Skip(1).Select(change => change.Milliseconds).ToList();
        Assert.True(pa4.Count == 2 && pb1.Count == 1, run.ToString());
        Assert.All(pa4.Zip([10.0, 30.0]), pair => Assert.InRange(pair.First, pair.Second, pair.Second + 0.15));
        Assert.InRange(pb1[0], 20, 20.15);
    }

    [SdccTheory]
    [InlineData("pfs172-bare")]
    [InlineData("pfs122-bare")]
    public void PWM_on_PB5_and_PA3_and_the_timer_event_run_on_TM3_and_TM2_at_the_chips_addresses(string board)
    {
        var program = Link("""
            using ChipSharp.Hardware;

            Pwm.Output(13, 1000);
            Pwm.PulseMicroseconds(13, 300);
            Pwm.Output(3, 50);
            Pwm.PulseMicroseconds(3, 1500);
            Timing.DelayMilliseconds(100);
            Pwm.Stop(3);
            Pin.Output(4);
            Timing.EveryMilliseconds(10);
            Timing.DelayMilliseconds(55);

            static partial class Program
            {
                [Interrupt(Event.Timer)]
                static void Tick() => Pin.Toggle(4);
            }
            """, "PwmTimer", board);

        var run = Run(board, program, 300);

        Assert.True(run.ExitCode == 0, run.ToString());
        // PB5 on TM3: 1008 Hz (the system clock / 31 / 64), 300 us high; PA3 on TM2: 50 Hz as near as it makes it, then
        // an input again (TM2C at 0x30, TM2S at 0x32; TM3C at 0x34, TM3S at 0x36; the IHRC at 16 MHz: ROP bit 5 is 0)
        var pb5 = Pwm(run, "PB5").Last(period => period.Hertz > 0);
        Assert.InRange(pb5.Hertz, 1007, 1009);
        Assert.InRange(pb5.HighMicroseconds, 292, 308);
        var pa3 = Pwm(run, "PA3").Last(period => period.Hertz > 0);
        Assert.InRange(pa3.Hertz, 48, 52);
        Assert.InRange(pa3.HighMicroseconds, 1470, 1530);
        Assert.StartsWith("input", run.Pins.Last(change => change.Pin == "PA3").State, StringComparison.Ordinal);
        // then TM2 as the timer event: PA4 toggled every 10 ms, 5 times in the 55 ms
        var pa4 = run.Pins.Where(change => change.Pin == "PA4").Select(change => change.Milliseconds).ToList();
        Assert.True(pa4.Count == 6, run.ToString());
        Assert.All(pa4.Skip(1).Select((at, i) => (at, i)), toggle =>
            Assert.InRange(toggle.at - pa4[0], 10 * (toggle.i + 1), 10 * (toggle.i + 1) + 0.3));
    }

    /// <summary>The states <paramref name="pin"/> was put in, in order.</summary>
    private static List<string> States(SimulationResult run, string pin) =>
        [.. run.Pins.Where(change => change.Pin == pin).Select(change => change.State)];

    /// <summary>The PWM periods chipsim measured on <paramref name="pin"/> (0 Hz for "steady").</summary>
    private static List<(double Hertz, double HighMicroseconds)> Pwm(SimulationResult run, string pin) =>
    [
        .. run.Lines.Select(line => PwmLine().Match(line)).Where(match => match.Success && match.Groups["pin"].Value == pin)
            .Select(match => match.Groups["hz"].Success
                ? (double.Parse(match.Groups["hz"].Value, CultureInfo.InvariantCulture),
                    double.Parse(match.Groups["high"].Value, CultureInfo.InvariantCulture))
                : (0.0, 0.0)),
    ];

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (?<pin>P[A-F][0-7]) PWM (?:(?<hz>[0-9.]+) Hz, duty [0-9.]+% \((?<high>[0-9.]+) us high\)|steady \w+)$")]
    private static partial Regex PwmLine();

    /// <summary><paramref name="ihx"/> in chipsim on <paramref name="board"/>'s chip, for <paramref name="milliseconds"/>.</summary>
    private SimulationResult Run(string board, string ihx, double milliseconds, IReadOnlyList<PinInput>? inputs = null)
    {
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = ihx, Milliseconds = milliseconds, Inputs = inputs ?? [],
        });
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>
    /// C# with ChipSharp.Hardware built for <paramref name="board"/> as a build does (the whole-program pass, the c code
    /// generator, the runtime, the toolchain sdcc): its .ihx.
    /// </summary>
    private string Link(string source, string name, string board)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var target = Targets.Load(board);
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
        var use = SdccMemoryUse.Read(binary, linked);
        output.WriteLine($"{name} on {board}: {use.CodeUsed / 2} words, {use.DataUsed} bytes of RAM");
        Assert.NotNull(IntelHexFile.Read(binary.Path));
        return binary.Path;
    }
}
