using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The Pico's console on its own USB port (the board "pico-usb"), run in rp2040js with tools/rp2040-sim's USB host
/// (usb-host.mjs: Windows' enumeration, a terminal's open, the touch; it checks the address, the data toggles, the
/// buffers made AVAILABLE as the datasheet asks and the STALLs): the device the PC finds, the example's prompt, the output
/// dropped before the port opens and whole after, a flood through the 256-byte buffer, a line from an interrupt handler,
/// a failure's message, and the 1200-baud touch's reboot into BOOTSEL through the boot ROM's reset_usb_boot, while the
/// program runs and after it has ended. Not yet tried on a real board.
/// </summary>
public sealed partial class PicoUsbSimulatorTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Counts every 50 ms ten times, then ends.</summary>
    internal const string Counts = """
        using System;
        using ChipSharp.Hardware;

        for (var i = 0; i < 10; i++)
        {
            Console.WriteLine($"count {i}");
            Timing.DelayMilliseconds(50);
        }

        Console.WriteLine("done");
        """;

    /// <summary>60 lines of 64 bytes at once, 3,845 bytes through the console's 256-byte buffer.</summary>
    internal const string Flood = """
        using System;
        using ChipSharp.Hardware;

        Timing.DelayMilliseconds(200);
        for (var i = 0; i < 60; i++)
        {
            Console.WriteLine($"line {i:D2} 0123456789abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH");
        }

        Console.WriteLine("end");
        while (true)
        {
        }
        """;

    /// <summary>A line from the timer event's method, every 100 ms: the console written with the USB interrupt held back.</summary>
    internal const string FromInterrupt = """
        using System;
        using ChipSharp.Hardware;

        Timing.EveryMilliseconds(100);
        while (true)
        {
        }

        partial class Program
        {
            static int ticks;

            [Interrupt(Event.Timer)]
            static void Tick()
            {
                ticks++;
                Console.WriteLine($"tick {ticks} from the timer's interrupt, a line long enough to fill most of a packet");
            }
        }
        """;

    /// <summary>An index outside its array, 200 ms in: .NET's message on the console, then the failure stop.</summary>
    internal const string Fails = """
        using System;
        using ChipSharp.Hardware;

        Timing.DelayMilliseconds(200);
        Console.WriteLine("before");
        int[] numbers = [1, 2, 3];
        var index = 3;
        Console.WriteLine(numbers[index]);
        """;

    [SimulatorFact]
    public async Task The_PC_enumerates_the_console_as_a_CDC_ACM_port_with_the_runtimes_descriptors()
    {
        var run = await RunAsync(Counts, "Counts", 300);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "USB attached, full speed",
                "USB bus reset",
                "USB SET_ADDRESS 5",
                "USB device 1209:0001, USB 2.00, class ef/02/01, endpoint 0 of 64 bytes",
                "USB configuration: 2 interfaces, CDC ACM (interface 0, data 1, with an interface association), notification IN " +
                "0x81, bulk IN 0x83 and OUT 0x02 of 64 bytes, 500 mA",
                "USB strings: manufacturer \"ChipSharp\", product \"ChipSharp Pico\"",
                "USB SET_CONFIGURATION 1",
                "USB port opened: 115200 baud, DTR on",
            ],
            UsbSteps(run));
        Assert.InRange(Time(run, "USB attached"), 0, 1);
        Assert.InRange(Time(run, "USB bus reset") - Time(run, "USB attached"), 99.99, 100.01);
        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task The_example_answers_its_commands_over_the_USB_console()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "pico-usb-serial", "Program.cs"));
        var run = await RunAsync(source, "PicoUsbSerial", 700, "--usb-send", @"\r@300ms", "--usb-send", "on\\r@400ms",
            "--usb-send", "status\\r@500ms", "--usb-send", "hello\\r\\n@600ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            ["", "ChipSharp on a Pico, over USB. Commands: on, off, status", "> on", "LED on", "> status", "LED on, 2 commands",
                "> hello", "you said: hello"],
            Console(run));
        var led = run.Pins.Where(p => p.Pin == 25 && p.State is "low" or "high").ToList();
        Assert.Equal(["low", "high"], led.Select(p => p.State));
        Assert.InRange(led[1].Milliseconds, 400, 401);
        Assert.Contains("] USB: >  (no line ending)", run.Output, StringComparison.Ordinal); // the prompt, waiting
        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the program writes before the PC opens the port is dropped, not kept (as the Pro Micro's and Arduino's Serial
    /// do): the host checks that nothing comes on the bulk IN endpoint before; after, every line comes.
    /// </summary>
    [SimulatorFact]
    public async Task The_output_before_the_port_opens_is_dropped_and_the_rest_comes_whole()
    {
        var run = await RunAsync(Counts, "Counts", 700, "--usb-open", "275");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.InRange(Time(run, "USB port opened"), 275, 275.01);
        Assert.Equal(["count 6", "count 7", "count 8", "count 9", "done"], Console(run));
        Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);

        // never opened: everything dropped, and the program runs on as it would (no wait for the PC)
        var closed = await RunAsync(Counts, "Counts", 700, "--usb-open", "650");
        Assert.True(closed.ExitCode == 0, closed.ToString());
        Assert.Empty(Console(closed));
        Assert.Contains("the program has finished", closed.Stopped, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task A_flood_of_output_and_lines_from_an_interrupt_handler_arrive_whole_and_in_order()
    {
        var file = Path.Combine(_scratch, "flood.bin");
        var flood = await RunAsync(Flood, "Flood", 400, "--usb-file", file);

        Assert.True(flood.ExitCode == 0, flood.ToString());
        var expected = string.Concat(Enumerable.Range(0, 60)
            .Select(i => $"line {i:D2} 0123456789abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH\r\n")) + "end\r\n";
        Assert.Equal(expected, Encoding.ASCII.GetString(File.ReadAllBytes(file)));

        var ticks = await RunAsync(FromInterrupt, "FromInterrupt", 450);
        Assert.True(ticks.ExitCode == 0, ticks.ToString());
        Assert.Equal(
            [.. Enumerable.Range(2, 3).Select(i => $"tick {i} from the timer's interrupt, a line long enough to fill most of a packet")],
            Console(ticks));
        Assert.DoesNotContain("USB error", ticks.Output, StringComparison.Ordinal);
    }

    /// <summary>A failure's message goes out before the chip stops (the failure stop's breakpoint stops the run).</summary>
    [SimulatorFact]
    public async Task A_failures_message_goes_out_before_the_failure_stop()
    {
        var run = await RunAsync(Fails, "Fails", 400);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Equal(["before", "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array."],
            Console(run));
        Assert.Contains("breakpoint", run.Stopped, StringComparison.Ordinal);
    }

    /// <summary>
    /// The PC opens the port at 1200 baud with DTR on, then drops DTR: the program reboots the chip into BOOTSEL through
    /// the boot ROM's reset_usb_boot (the stand-in ROM's 'UB'), after its pull-up goes off, while it runs and after it has
    /// ended. DTR on at 1200 baud is no reset.
    /// </summary>
    [SimulatorFact]
    public async Task The_1200_baud_touch_reboots_the_chip_into_BOOTSEL_while_the_program_runs_and_after_it_has_ended()
    {
        foreach (var (at, ended) in new[] { (300, false), (700, true) })
        {
            var run = await RunAsync(Counts, "Counts", 1000, "--usb-touch", at.ToString(CultureInfo.InvariantCulture));

            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Equal(ended, Console(run).Contains("done"));
            Assert.InRange(Time(run, "USB port: 1200 baud, DTR off"), at + 1, at + 1.01);
            Assert.InRange(Time(run, "USB detached") - Time(run, "USB port: 1200 baud, DTR off"), 0, 0.2);
            Assert.InRange(Time(run, "reboot:") - Time(run, "USB detached"), 2, 2.1);
            Assert.Contains("reboot: reset_usb_boot(0x00000000, 0x00000000): the chip restarts in BOOTSEL mode, as the drive RPI-RP2",
                run.Output, StringComparison.Ordinal);
            Assert.EndsWith("stopped: the program rebooted the chip into BOOTSEL (the boot ROM's reset_usb_boot), as the 1200-baud " +
                "touch asks", run.Stopped, StringComparison.Ordinal);
            Assert.DoesNotContain("USB error", run.Output, StringComparison.Ordinal);
        }
    }

    /// <summary>A program for the Pico on UART0 never meets the USB host: no USB line, its console UART0's.</summary>
    [SimulatorFact]
    public async Task A_program_with_its_console_on_UART0_never_attaches_to_USB()
    {
        var program = PicoBuild.Build(Counts, "Counts", Path.Combine(_scratch, "uart0"));
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.DoesNotContain("USB", run.Output, StringComparison.Ordinal);
        Assert.StartsWith("count 0\r\ncount 1\r\n", Encoding.ASCII.GetString(run.Uart0), StringComparison.Ordinal);
    }

    private async Task<SimulatorRun> RunAsync(string source, string name, int milliseconds, params string[] options)
    {
        var uf2 = BuildUf2(source, name, Path.Combine(_scratch, name), Targets.Load("pico-usb"), new Rp2040Runtime());
        return await Rp2040Simulator.RunAsync(uf2, milliseconds, options);
    }

    /// <summary>
    /// Builds C# for <paramref name="target"/> (a board of <paramref name="runtime"/>'s) as chipsharp build does, into
    /// <paramref name="folder"/>: the .uf2.
    /// </summary>
    internal static string BuildUf2(string source, string name, string folder, TargetDescription target, IArchRuntime runtime)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(IlAssembly.Load(bytes, name + ".dll"), target));
        target = module.UsesHeap ? target : target.WithoutHeap();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name }).Build(code, target);
        var uf2 = Path.ChangeExtension(binary.Path, ".uf2");
        using (var output = File.Create(uf2))
        {
            new Uf2ImageFormat().Package(binary, target, output);
        }

        return uf2;
    }

    /// <summary>
    /// The lines the console wrote, as the host read them over the bulk IN endpoint (not the one it had not ended when the
    /// run stopped, which the host prints with " (no line ending)").
    /// </summary>
    internal static List<string> Console(SimulatorRun run) =>
    [
        .. Lines(run).Select(line => UsbLine().Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value)
            .Where(line => !line.EndsWith(" (no line ending)", StringComparison.Ordinal)),
    ];

    /// <summary>The host's lines of the bus and the enumeration, in order (not the console's).</summary>
    internal static List<string> UsbSteps(SimulatorRun run) =>
        [.. Lines(run).Select(line => Step().Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value)];

    /// <summary>The simulated time of the first line that starts with <paramref name="text"/> after its time.</summary>
    internal static double Time(SimulatorRun run, string text)
    {
        var match = Lines(run).Select(line => Timed().Match(line))
            .First(m => m.Success && m.Groups[2].Value.StartsWith(text, StringComparison.Ordinal));
        return double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static IEnumerable<string> Lines(SimulatorRun run) => run.Output.Split('\n').Select(line => line.TrimEnd('\r'));

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] USB: (.*)$")]
    private static partial Regex UsbLine();

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (USB (?!error)(?!port: )[A-Za-z].*)$")]
    private static partial Regex Step();

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (.*)$")]
    private static partial Regex Timed();
}
