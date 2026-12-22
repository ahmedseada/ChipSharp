using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// Measures one program on one chip with one engine (<see cref="MeasureAsync"/>): builds it as chipsharp build does
/// (the shipped target, its flags as they are; the build's work folder kept, to read its map), reads what each part of
/// its flash is (<see cref="LinkedProgram"/>), runs it in the chip's simulator with a <see cref="CycleProfile"/> (the PC:
/// three times, the fastest's wall clock), and compares what it printed with .NET. A program too big for the chip is
/// linked again for the chip with more memory (<see cref="MeasureChip.Unbounded"/>), to measure what it would need.
/// </summary>
internal sealed partial class Measurer
{
    private static readonly string HardwareAssembly = typeof(ChipSharp.Hardware.Pin).Assembly.Location;
    private static readonly string ComponentsAssembly = typeof(ChipSharp.Components.Lcd).Assembly.Location;

    private readonly string _scratch;
    private readonly string _targets;
    private readonly TargetLoader _loader;
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _dotnet = new(StringComparer.Ordinal);

    /// <summary>A measurer that works in <paramref name="scratch"/> (made; the caller deletes it).</summary>
    public Measurer(string scratch)
    {
        _scratch = Directory.CreateDirectory(scratch).FullName;
        _targets = PrepareTargets(Path.Combine(_scratch, "targets"));
        _loader = new TargetLoader(_targets);
    }

    /// <summary>Keep each build's and run's files (for looking into a measurement) rather than deleting them when it is done.</summary>
    public bool KeepFiles { get; init; }

    /// <summary>
    /// The shipped target files, copied into <paramref name="folder"/>, and beside them each chip's target with more memory
    /// (measure/&lt;target&gt;-unbounded.json: it inherits the chip's, with <see cref="MeasureChip.Unbounded"/>'s regions).
    /// </summary>
    public static string PrepareTargets(string folder)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        foreach (var file in Directory.GetFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        Directory.CreateDirectory(Path.Combine(folder, "measure"));
        foreach (var chip in MeasureChip.All.Where(chip => chip.Unbounded.Length > 0))
        {
            File.WriteAllText(Path.Combine(folder, "measure", chip.UnboundedTarget + ".json"),
                $$"""{ "name": "{{chip.UnboundedTarget}}", "inherits": "{{chip.Target}}", "memory": {{chip.Unbounded}} }""");
        }

        return folder;
    }

    public async Task<Measurement> MeasureAsync(MeasureProgram program, MeasureChip chip, IMeasureEngine engine)
    {
        var row = new Measurement
        {
            Program = program.Name, Kind = program.IsExample ? "example" : "corpus", Chip = chip.Name, Engine = engine.Name,
            Status = "", ClockHz = chip.ClockHz,
        };
        if (engine.Unavailable(chip) is { } unavailable)
        {
            return row with { Status = Measurement.NotAvailable, Reason = unavailable };
        }

        if (chip.Missing is { } missing)
        {
            return row with { Status = Measurement.NoTool, Reason = FirstLine(missing) };
        }

        var folder = Path.Combine(_scratch, "runs", program.FileName, chip.Name, engine.Name);
        try
        {
            return await MeasureInAsync(program, chip, engine, row, folder);
        }
        finally
        {
            if (!KeepFiles)
            {
                Scratch.Delete(folder);
            }
        }
    }

    private async Task<Measurement> MeasureInAsync(MeasureProgram program, MeasureChip chip, IMeasureEngine engine,
        Measurement row, string folder)
    {
        var dll = Compile(program, Path.Combine(folder, "dll"));
        Built built;
        try
        {
            built = Build(dll, chip.Target, Path.Combine(folder, "build"), engine);
        }
        catch (ChipSharpException e) when (e.Message.Contains(" does not fit", StringComparison.Ordinal) && chip.Unbounded.Length > 0)
        {
            // too big for the chip: linked again with more memory, to measure what it would need, and not run
            try
            {
                var bigger = Build(dll, chip.UnboundedTarget, Path.Combine(folder, "unbounded"), engine);
                return Sized(row, chip, engine, bigger, fitsAsBuilt: false) with
                {
                    Status = Measurement.TooBig, Reason = FirstLine(e.Message),
                };
            }
            catch (ChipSharpException again) when (UndefinedFunctions().Matches(again.Message) is { Count: > 0 } undefined)
            {
                // it would not link however big the chip: the chip's runtime lacks functions it calls
                return row with
                {
                    Status = Measurement.Unsupported,
                    Reason = "calls what the chip's runtime has not: " +
                        string.Join(", ", undefined.Select(m => m.Groups["name"].Value).Distinct().Order(StringComparer.Ordinal)),
                };
            }
            catch (ChipSharpException again)
            {
                // still too big: what the first build said it needs (to a tenth of a KB), its parts unknown
                var needed = NeededFlash(e.Message);
                var real = _loader.Load(chip.Target);
                return row with
                {
                    Status = Measurement.TooBig, Reason = FirstLine(e.Message) + " (" + FirstLine(again.Message) + ")",
                    Flash = needed, FlashOther = needed, FlashSize = (long)real.Memory[real.Setting("link.code") ?? "flash"].Size,
                };
            }
        }
        catch (ChipSharpException e) when (UndefinedFunctions().Matches(e.Message) is { Count: > 0 } undefined)
        {
            return row with
            {
                Status = Measurement.Unsupported,
                Reason = "calls what the chip's runtime has not: " +
                    string.Join(", ", undefined.Select(m => m.Groups["name"].Value).Distinct().Order(StringComparer.Ordinal)),
            };
        }
        catch (ChipSharpException e)
        {
            return row with { Status = IsUnsupported(e.Message) ? Measurement.Unsupported : Measurement.BuildFailed, Reason = Why(e.Message) };
        }

        row = Sized(row, chip, engine, built, fitsAsBuilt: true);
        var run = chip.Simulator switch
        {
            MeasureSimulator.None => await OnThePcAsync(built),
            MeasureSimulator.Chipsim => InChipsim(program, chip, engine, built),
            _ => await InNodeAsync(program, chip, engine, built, folder),
        };

        // a corpus program must end; an example runs its whole window (one that ends before is fine too)
        var finished = run.ExitCode == 0 && (run.Ended || program.IsExample);
        var split = run.Profile?.Split(built.Linked!, engine);
        var window = run.Profile is { Started: true } p ? (p.EndNanos - p.StartNanos) / 1e6 : 0;
        var slept = run.Profile?.SleptNanos / 1e6 ?? 0;
        var timed = program.IsExample || split?.Delay > 0 || (slept > 0.01 && slept > window * 0.005);
        var dotnet = program.IsExample ? null : await DotnetOutputAsync(program);
        var matches = dotnet is null ? "" : run.Output.SequenceEqual(dotnet) ? "yes" : "no";
        return row with
        {
            Status = finished ? Measurement.Ok : Measurement.RunFailed,
            Reason = finished ? "" : run.Why,
            RunClass = timed ? Measurement.Timed : Measurement.Compute,
            Ended = run.Ended,
            MatchesDotnet = matches,
            OutputHash = Convert.ToHexString(SHA256.HashData(run.Output))[..16].ToLowerInvariant(),
            StartupCycles = run.Profile?.StartupCycles ?? 0,
            WindowCycles = run.Profile?.WindowCycles ?? 0,
            ProgramCycles = split?.Program ?? 0,
            RuntimeCycles = split?.Runtime ?? 0,
            IoCycles = split?.IoWait ?? 0,
            DelayCycles = split?.Delay ?? 0,
            ComputeCycles = split?.Compute ?? 0,
            WindowMs = window,
            SleptMs = slept,
            StackPeak = run.Profile is { Started: true, MinStackPointer: < long.MaxValue } profile && built.StackTop > 0
                ? Math.Max(0, built.StackTop - (chip.PushStoresAtStackPointer ? 1 : 0) - profile.MinStackPointer)
                : 0,
            WallMicroseconds = run.WallMicroseconds,
            TopFunctions = split is null ? [] : [.. split.Functions.Take(15)],
        };
    }

    /// <summary>A build: its result, and what it linked (null for the PC, whose .exe is read for its size only).</summary>
    private sealed record Built(BuildResult Result, LinkedProgram? Linked, long StackTop);

    /// <summary>What a run printed, how it ended, its profile (none for the PC) and the PC's wall clock.</summary>
    private sealed record Run(byte[] Output, int ExitCode, bool Ended, string Why, CycleProfile? Profile, double WallMicroseconds);

    /// <summary>The usings an example project has without writing them (Directory.Build.props: ImplicitUsings).</summary>
    private const string ImplicitUsings = """
        global using global::System;
        global using global::System.Collections.Generic;
        global using global::System.IO;
        global using global::System.Linq;
        global using global::System.Threading;
        global using global::System.Threading.Tasks;
        """;

    private static string Compile(MeasureProgram program, string folder)
    {
        Directory.CreateDirectory(folder);
        string[] references = program.IsExample ? [HardwareAssembly, ComponentsAssembly] : [HardwareAssembly];
        var dll = Path.Combine(folder, program.FileName + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(program.IsExample ? [.. program.Sources, ImplicitUsings] : program.Sources,
            references, program.FileName));
        if (program.IsExample)
        {
            // a library the program references is found next to it, and compiled with it
            File.Copy(ComponentsAssembly, Path.Combine(folder, Path.GetFileName(ComponentsAssembly)), overwrite: true);
        }

        return dll;
    }

    private Built Build(string dll, string target, string folder, IMeasureEngine engine)
    {
        var work = Path.Combine(folder, "work");
        var options = engine.Configure(new BuildOptions
        {
            Target = target,
            TargetsFolder = _targets,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });
        var result = ChipSharpBuilder.Build(dll, options, context => DefaultComponents.CreateRegistry(context with { WorkFolder = work }));
        var name = Path.GetFileNameWithoutExtension(result.OutputPath);
        var map = Path.Combine(work, name + ".map");
        if (!File.Exists(map))
        {
            return new Built(result, null, 0); // the PC: lld-link writes no map
        }

        if (File.Exists(Path.Combine(work, name + ".ihx")))
        {
            // every object the build compiled; the program's are those of the C files the code generator wrote
            var objects = Directory.GetFiles(work, "*.rel").ToDictionary(rel => Path.GetFileName(rel), File.ReadAllText,
                StringComparer.Ordinal);
            var program = Directory.GetFiles(options.OutputFolder!, "*.c").Select(c => Path.GetFileName(c) + ".rel")
                .ToHashSet(StringComparer.Ordinal);
            var ram = result.Target.Memory[result.Target.Setting("link.data") ?? "ram"];
            return new Built(result, LinkedProgram.FromSdcc(File.ReadAllText(map), objects, program), (long)ram.End);
        }

        var linked = LinkedProgram.FromLld(File.ReadAllText(map), File.ReadAllBytes(Path.Combine(work, name + ".elf")),
            // an interpreter's build has no .ll: none of its functions is the program's own code, its VM's are known by name
            File.Exists(Path.Combine(work, name + ".ll")) ? File.ReadAllText(Path.Combine(work, name + ".ll")) : "");
        var top = linked.Symbols.GetValueOrDefault("__chipsharp_stack_top");
        if (result.Target.Setting("link.dataOffset") is { } offset)
        {
            top -= (long)SizeParser.Parse(offset); // an AVR's RAM is at 0x800000 in its .elf
        }

        return new Built(result, linked, top);
    }

    /// <summary>The row with the build's sizes: the whole from its memory report, the parts from what it linked.</summary>
    private Measurement Sized(Measurement row, MeasureChip chip, IMeasureEngine engine, Built built, bool fitsAsBuilt)
    {
        var memory = built.Result.Memory;
        if (memory.Code is null || memory.Data is null)
        {
            var size = (long)memory.FileSize;
            return row with { Flash = size, FlashOther = size, Fits = true };
        }

        var parts = (built.Linked?.Pieces ?? []).Where(piece => piece.Kind != PieceKind.Bss)
            .GroupBy(engine.Part).ToDictionary(group => group.Key, group => group.Sum(piece => piece.Size));
        long Part(FlashPart part) => parts.GetValueOrDefault(part);
        var flash = (long)memory.Code.Used;
        var shared = memory.Code.Region == memory.Data.Region;
        var real = _loader.Load(chip.Target);
        var flashSize = (long)real.Memory[memory.Code.Region].Size;
        var ramSize = (long)real.Memory[memory.Data.Region].Size;
        var ramStatic = shared ? Math.Max(0, (long)memory.Data.Used - flash) : (long)memory.Data.Used;
        var ramNeeded = (shared ? (long)memory.Data.Used : ramStatic) + (long)memory.Heap + (long)memory.Stack;
        return row with
        {
            Flash = flash,
            FlashCode = Part(FlashPart.Code),
            FlashConstants = Part(FlashPart.Constants),
            FlashData = Part(FlashPart.Data),
            FlashRuntime = Part(FlashPart.Runtime),
            FlashVm = Part(FlashPart.Vm),
            FlashBytecode = Part(FlashPart.Bytecode),
            FlashOther = flash - parts.Values.Sum(),
            FlashSize = flashSize,
            RamStatic = ramStatic,
            Heap = (long)memory.Heap,
            StackReserved = (long)memory.Stack,
            RamSize = ramSize,
            Fits = fitsAsBuilt || (flash <= flashSize && ramNeeded <= ramSize),
        };
    }

    private static async Task<Run> OnThePcAsync(Built built)
    {
        var folder = Path.GetDirectoryName(built.Result.OutputPath)!;
        ProgramRun? first = null;
        var fastest = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            var run = await HostRun.RunAsync(built.Result.OutputPath, [], folder);
            fastest = Math.Min(fastest, watch.Elapsed.TotalMicroseconds);
            first ??= run;
        }

        return new Run(first!.Output, first.ExitCode, first.ExitCode == 0, first.ExitCode == 0 ? "" : FirstLine(first.Errors),
            null, fastest);
    }

    private static Run InChipsim(MeasureProgram program, MeasureChip chip, IMeasureEngine engine, Built built)
    {
        var start = built.Linked!.Symbols.GetValueOrDefault(engine.WindowStart, -1);
        Func<long, long> normalize = chip.Name == "ch32v003"
            ? address => address < 0x4000 ? address + 0x08000000 : address // the core runs the flash at its alias at 0 first
            : address => address;
        CycleProfile? profile = null;
        var result = Simulation.Run(SimulationOptions.Parse(chip.ChipsimName!,
            [built.Result.OutputPath, "--ms", program.Milliseconds.ToString(CultureInfo.InvariantCulture), .. program.SimulatorOptions]),
            setUp: simulated => simulated.Profiler = profile = new CycleProfile(simulated, start, normalize, Waits(built.Linked!)));
        profile!.Finish(chip.ClockHz);
        var ended = result.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal);
        return new Run(result.SerialOf(chip.Console!), result.ExitCode, ended, result.Stopped, profile, 0);
    }

    private static async Task<Run> InNodeAsync(MeasureProgram program, MeasureChip chip, IMeasureEngine engine, Built built,
        string folder)
    {
        var start = built.Linked!.Symbols.GetValueOrDefault(engine.WindowStart, -1);
        var (script, port) = chip.Simulator == MeasureSimulator.Rp2040js
            ? (Path.Combine(Repository.Simulator, "run.mjs"), "--uart0")
            : (Path.Combine(AvrTools.Simulator, "run.mjs"), "--usart0");
        var console = Path.Combine(folder, "console.bin");
        var json = Path.Combine(folder, "profile.json");
        var waits = Path.Combine(folder, "waits.json");
        await File.WriteAllTextAsync(waits, CycleProfile.WaitsJson(Waits(built.Linked!)));
        string[] from = start >= 0 ? ["--profile-from", start.ToString(CultureInfo.InvariantCulture)] : [];
        string[] arguments =
        [
            built.Result.OutputPath, "--ms", program.Milliseconds.ToString(CultureInfo.InvariantCulture),
            port, console, "--profile", json, "--profile-waits", waits, .. from, .. program.SimulatorOptions,
        ];
        int exitCode;
        string output, errors;
        if (chip.Simulator == MeasureSimulator.Rp2040js)
        {
            // the Pico: chipsim's RP2040, in this process, with run.mjs's options (its profile is profile.mjs's, byte for byte)
            try
            {
                (exitCode, output, errors) = await ChipsimRun.RunAsync(["rp2040", .. arguments], built.Result.OutputPath,
                    TimeSpan.FromMinutes(20));
            }
            catch (TimeoutException)
            {
                return new Run([], 1, false, "the simulator ran for more than 20 minutes", null, 0);
            }
        }
        else
        {
            var info = new ProcessStartInfo(PicoTools.Node ?? "node")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            };
            foreach (var argument in (string[])[script, .. arguments])
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info) ?? throw new InvalidOperationException("node did not start.");
            var said = process.StandardOutput.ReadToEndAsync();
            var wrote = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return new Run([], 1, false, "the simulator ran for more than 20 minutes", null, 0);
            }

            (exitCode, output, errors) = (process.ExitCode, await said, await wrote);
        }

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var stopped = lines.LastOrDefault() ?? FirstLine(errors);
        var profile = File.Exists(json) ? CycleProfile.ReadJson(await File.ReadAllTextAsync(json)) : null;
        return new Run(File.Exists(console) ? await File.ReadAllBytesAsync(console) : [], exitCode,
            stopped.Contains("stopped: the program has finished", StringComparison.Ordinal),
            stopped.Length > 16 && stopped[0] == '[' ? stopped[16..] : stopped, profile, 0);
    }

    /// <summary>The runtime's functions that wait, for a peripheral or for time (<see cref="CycleProfile.WaitKindOf"/>).</summary>
    private static IEnumerable<MeasuredFunction> Waits(LinkedProgram linked) =>
        linked.Functions.Where(f => !f.DefinedByProgram && CycleProfile.WaitKindOf(f.Name) != WaitKind.None);

    /// <summary>What .NET prints for a corpus program (once a measurement run), as the backend conformance suite runs it.</summary>
    private Task<byte[]> DotnetOutputAsync(MeasureProgram program) =>
        _dotnet.GetOrAdd(program.Name, _ => new Lazy<Task<byte[]>>(async () =>
        {
            var run = await HostRun.RunOnDotnetAsync(StringPrograms.ForDotnet(program.Sources[0], program.FileName),
                program.FileName, Path.Combine(_scratch, "dotnet", program.FileName), failing: true);
            return run.Output;
        })).Value;

    /// <summary>The flash a build that does not fit says it needs ("need 95.3 KB of flash"), in bytes; 0 when it does not say.</summary>
    public static long NeededFlash(string message)
    {
        var match = NeededLine().Match(message);
        if (!match.Success)
        {
            return 0;
        }

        var number = double.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
        return (long)Math.Round(number * match.Groups["unit"].Value switch { "KB" => 1024, "MB" => 1024 * 1024, _ => 1 });
    }

    [GeneratedRegex(@"need (?<number>[\d.]+) (?<unit>bytes|KB|MB) of (?:flash|program memory|SRAM)")]
    private static partial Regex NeededLine();

    // SDCC's linker: "?ASlink-Warning-Undefined Global _ChipSharp_Runtime_SqrtFloat32 referenced by module Projectile";
    // ld.lld's: "undefined symbol: ChipSharp_Runtime_SqrtFloat32"
    [GeneratedRegex(@"(?:Undefined Global _|undefined symbol: )(?<name>[A-Za-z_]\w*)")]
    private static partial Regex UndefinedFunctions();

    /// <summary>The whole-program pass refuses the program for the chip (what it lacks: a heap, a 64-bit double, a pin, ...).</summary>
    private static bool IsUnsupported(string message) =>
        message.Contains("ChipSharp does not compile yet", StringComparison.Ordinal)
        || message.Contains("uses double (C#'s 64-bit floating point)", StringComparison.Ordinal)
        || message.Contains("16-bit addresses reach on the target", StringComparison.Ordinal);

    /// <summary>The line that says why: the first feature a refusal names, else the message's first line.</summary>
    private static string Why(string message)
    {
        var lines = message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var text = lines.Length > 1 && lines[0].Contains("ChipSharp does not compile yet", StringComparison.Ordinal) ? lines[1] : lines[0];
        return text.Length > 200 ? text[..200] : text;
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 200 ? line[..200] : line;
    }
}
