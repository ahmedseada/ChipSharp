using System.Globalization;
using ChipSharp.Build;
using ChipSharp.Live;
using ChipSharp.Simulators;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The interpreter's firmware for live upload with the real VM (chipsharp build --engine interpreter --live-loader) on the
/// chips that take uploads, the Pico in rp2040js and the ESP32-C5 in chipsim: each example builds as a firmware (its
/// events too: the functions their interrupts' entries call first are in the stable lists, ABI 3), and the next
/// example's bytecode (chipsharp build --emit bytecode, what chipsharp run uploads) goes into it frame by frame while the
/// program built in runs on (in its delays and its Console.ReadLine too: the VM polls the loader there), and runs.
/// </summary>
public sealed class LiveExampleTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string> PicoExamples => new(LiveExamples.Of("pico"));

    [SimulatorTheory]
    [MemberData(nameof(PicoExamples))]
    public async Task A_Pico_examples_live_firmware_takes_the_next_example_uploaded_and_runs_it(string example)
    {
        var examples = LiveExamples.Of("pico");
        var next = examples[(examples.ToList().IndexOf(example) + 1) % examples.Count];
        var firmware = Build(example, "pico", live: true);
        var image = File.ReadAllBytes(Build(next, "pico", live: false).OutputPath);
        Assert.NotNull(firmware.Memory.Interpreter);

        var (run, frames, text, _) = await RunPico(firmware.OutputPath, image, 600, LiveExamples.Devices(example, next));

        var what = $"{example} with {next} uploaded: {Answers(frames)}\n{text}\n{run}";
        Assert.True(run.ExitCode == 0, what);
        Assert.True(frames.Count > 0 && frames[^1].Type == LiveProtocol.Info, what);
        Assert.True(!frames.Any(frame => frame.Type == LiveProtocol.Nak), what);
        var info = LiveInfo.Parse(frames[^1].Payload)!;
        Assert.Equal((LiveState.Running, LiveProgramSource.Uploaded, (uint)image.Length),
            (info.State, info.Source, info.ProgramLength));
        Assert.DoesNotContain("Unhandled exception", text, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task An_uploaded_programs_timer_and_pin_events_run_in_the_firmware()
    {
        // the timer blink into the button's firmware: GPIO 25 every 500 ms from the upload on
        var button = Build("pico-button", "pico", live: true);
        var timer = Build("pico-timer-blink", "pico", live: true);
        var blinkImage = File.ReadAllBytes(Build("pico-timer-blink", "pico", live: false).OutputPath);
        var buttonImage = File.ReadAllBytes(Build("pico-button", "pico", live: false).OutputPath);

        var (blinks, _, _, started) = await RunPico(button.OutputPath, blinkImage, 1600);
        // the button into the timer blink's firmware, then three presses of GPIO 15
        var (presses, _, _, _) = await RunPico(timer.OutputPath, buttonImage, 1200, presses: 3);

        Assert.True(blinks.ExitCode == 0, blinks.ToString());
        var led = blinks.Pins.Where(p => p.Pin == 25 && p.State is "low" or "high" && p.Milliseconds > started + 1).ToList();
        Assert.True(led.Count >= 3, blinks.ToString());
        for (var i = 1; i < led.Count; i++)
        {
            Assert.InRange(led[i].Milliseconds - led[i - 1].Milliseconds, 499.9, 500.5);
        }

        Assert.True(presses.ExitCode == 0, presses.ToString());
        var running = presses.Pins.Where(p => p.Pin == 25 && p.State is "low" or "high").Select(p => p.Milliseconds).ToList();
        var pressed = PressTimes(presses);
        Assert.Equal(3, pressed.Count);
        // each press toggles the LED within a millisecond, and nothing else does once the button's program runs
        foreach (var time in pressed)
        {
            Assert.True(running.Any(t => t >= time && t < time + 1), presses.ToString());
        }

        Assert.Equal(3, running.Count(t => t >= pressed[0]));
    }

    public static TheoryData<string> Esp32c5Examples => new(LiveExamples.Of("esp32c5-devkitc"));

    [Esp32c5.Esp32c5Theory]
    [MemberData(nameof(Esp32c5Examples))]
    public void An_ESP32_C5_examples_live_firmware_takes_the_next_example_uploaded_and_runs_it(string example)
    {
        // (the firmware's heap is the target's "vm.liveHeap", 96 KB: with the VM of every opcode, a thunk for every
        // runtime function, its stack and the upload's copy in SRAM, the 224 KB of a program built ahead of time would
        // leave too little of the 369 KB)
        var examples = LiveExamples.Of("esp32c5-devkitc");
        var next = examples[(examples.ToList().IndexOf(example) + 1) % examples.Count];
        var firmware = Build(example, "esp32c5-devkitc", live: true);
        var image = File.ReadAllBytes(Build(next, "esp32c5-devkitc", live: false).OutputPath);
        Assert.Equal(96UL * 1024, firmware.Memory.Heap);

        // the console is the USB Serial/JTAG port; a frame every 80 ms (a write of 256 bytes to the SPI flash)
        List<byte[]> frames = [.. LiveImages.Upload(image, 256)];
        frames.Add(LiveImages.Frame(LiveProtocol.Hello, (byte)(frames.Count + 1)));
        var devices = SimulationOptions.Parse("esp32c5", [firmware.OutputPath, .. LiveExamples.Devices(example, next)]);
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp32c5",
            Image = firmware.OutputPath,
            Milliseconds = 100 + 80 * frames.Count + 500,
            Sends = [.. frames.Select((frame, i) => new SerialSend(frame, 100 + 80 * i, "USB"))],
            Devices = devices.Devices,
            Analog = devices.Analog,
        });
        var (answers, text) = LiveImages.Split(run.SerialOf("USB"));

        var what = $"{example} with {next} uploaded: {Answers(answers)}\n{text}\n{run.Output}";
        Assert.True(run.ExitCode == 0, what);
        Assert.True(answers.Count > 0 && answers[^1].Type == LiveProtocol.Info, what);
        Assert.True(!answers.Any(frame => frame.Type == LiveProtocol.Nak), what);
        var info = LiveInfo.Parse(answers[^1].Payload)!;
        Assert.Equal((LiveState.Running, LiveProgramSource.Uploaded, (uint)image.Length),
            (info.State, info.Source, info.ProgramLength));
        Assert.DoesNotContain("Unhandled exception", text, StringComparison.Ordinal);
    }

    /// <summary>The example built for <paramref name="board"/>: a firmware for live upload with it built in, or its bytecode.</summary>
    private BuildResult Build(string example, string board, bool live)
    {
        var dll = LiveExamples.Compile(example, Path.Combine(_scratch, "dll", example));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = ShippedTargets,
            OutputFolder = Path.Combine(_scratch, live ? "firmware" : "bytecode", example),
            Engine = live ? Engines.Interpreter : null,
            LiveLoader = live,
            Emit = live ? BuildEmit.Native : BuildEmit.Bytecode,
        });
    }

    /// <summary>The answers, and what each nak said.</summary>
    private static string Answers(List<LiveFrame> frames) => LiveImages.Answers(frames) + string.Concat(frames
        .Where(frame => frame.Type == LiveProtocol.Nak).Select(frame => $"\n  nak #{frame.Seq}: {LiveNak.Parse(frame.Payload)?.Describe()}"));

    private static List<double> PressTimes(SimulatorRun run) =>
    [
        .. run.Output.Split('\n').Where(line => line.Contains("input: GPIO15 high", StringComparison.Ordinal))
            .Select(line => double.Parse(line.TrimStart('[').Split(" ms]")[0], CultureInfo.InvariantCulture)),
    ];

    /// <summary>
    /// Runs <paramref name="firmware"/> with an upload of <paramref name="image"/> on UART0 from 100 ms on, then hello;
    /// <paramref name="after"/> ms more after it; with <paramref name="presses"/> presses of a button on GPIO 15 then,
    /// 200 ms apart. A frame every 70 ms, as no answer is waited for: one may wait for a 4 KB sector's erase (30 ms in
    /// rp2040js, the interrupts off) before the loader reads the next. Started: when run went.
    /// </summary>
    private async Task<(SimulatorRun Run, List<LiveFrame> Frames, string Text, double Started)> RunPico(string firmware,
        byte[] image, int after, IReadOnlyList<string>? devices = null, int presses = 0)
    {
        const int gap = 70;
        List<byte[]> frames = [.. LiveImages.Upload(image, 256)];
        frames.Add(LiveImages.Frame(LiveProtocol.Hello, (byte)(frames.Count + 1)));
        var options = new List<string>(devices ?? []);
        for (var i = 0; i < frames.Count; i++)
        {
            var file = Path.Combine(_scratch, Guid.NewGuid().ToString("N") + ".bin");
            await File.WriteAllBytesAsync(file, frames[i]);
            options.AddRange(["--send-file", string.Create(CultureInfo.InvariantCulture, $"0={file}@{100 + gap * i}ms")]);
        }

        var end = 100 + gap * frames.Count;
        for (var i = 0; i < presses; i++)
        {
            options.AddRange(["--input", string.Create(CultureInfo.InvariantCulture, $"15=high@{end + 100 + 200 * i}ms"),
                "--input", string.Create(CultureInfo.InvariantCulture, $"15=low@{end + 200 + 200 * i}ms")]);
        }

        var run = await Rp2040Simulator.RunAsync(firmware, end + after, [.. options]);
        var (answers, text) = LiveImages.Split(run.Uart0);
        return (run, answers, text, 100 + gap * (frames.Count - 2));
    }
}
