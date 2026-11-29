using System.Buffers.Binary;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Bytecode.Vm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Runtime.Stm8;
using ChipSharp.Simulators;
using ChipSharp.Tests.Ch32v003;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Backends;

/// <summary>
/// What came of a program on a target: what it printed (<see cref="Run"/>, with .NET's for the same program), or why the
/// target does not take it (<see cref="Skipped"/>, one of <see cref="BackendSkips"/>' reasons, and the message that said
/// so).
/// </summary>
internal sealed record BackendOutcome(string? Skipped, string? Why, ProgramRun? Run, ProgramRun? Dotnet)
{
    public static BackendOutcome Skip(string reason, string why) => new(reason, why, null, null);
}

/// <summary>
/// Builds a program for a target of <see cref="BackendTargets"/> and runs it: on the PC as chipsharp build does it, for
/// the target's code generator, and with .NET; on an SDCC chip through the C code generator and SDCC with the tests'
/// startup and console (<see cref="ChipConsole"/>), on the ESP32-C5, the CH32V003, the ESP32 and the ESP32-S3 through
/// llvm, in chipsim, in process, and on the ESP32 and the ESP32-S3 through llvm in Espressif's QEMU.
/// </summary>
internal static class BackendRun
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");
    private static readonly string Cache = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache");

    /// <summary>How long a chip may run, in simulated milliseconds: every program ends well before.</summary>
    private const double ChipMilliseconds = 600_000;

    public static async Task<BackendOutcome> RunAsync(BackendTarget target, string name, string source, string folder)
    {
        var file = name.Replace('/', '_');
        var outcome = target.Chip switch
        {
            null => await OnThePcAsync(target, file, source, folder),
            "esp32c5" => InChipsim(target, file, source, folder, "USB"),
            "stm8s103" when target.Engine is not null => InChipsim(target, file, source, folder, "UART1"),
            "atmega328p" => await OnTheUnoAsync(target, file, source, folder),
            "ch32v003" => OnTheCh32v003(target, file, source, folder),
            "esp32" or "esp32s3" => OnTheXtensa(target, file, source, folder),
            { } chip when chip.StartsWith("qemu:", StringComparison.Ordinal) => await InQemuAsync(target, file, source, folder),
            _ => OnTheChip(target, file, source, folder),
        };
        if (outcome.Skipped is not null)
        {
            return outcome;
        }

        // .NET with a UTF-8 console, without the byte order mark: the text ChipSharp's runtimes write
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([source, StringPrograms.Utf8Console], file), file,
            Path.Combine(folder, "dotnet"));
        return outcome with { Dotnet = dotnet };
    }

    private static async Task<BackendOutcome> OnThePcAsync(BackendTarget target, string file, string source, string folder)
    {
        var dll = CSharpCompiler.CompileToFile(source, Path.Combine(folder, "dll", file + ".dll"));
        BuildResult result;
        try
        {
            result = ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = target.Target,
                Engine = target.Engine,
                TargetsFolder = ShippedTargets,
                OutputFolder = Path.Combine(folder, target.Name),
            });
        }
        catch (ChipSharpException e)
        {
            return BackendOutcome.Skip(BackendSkips.Classify(e.Message), e.Message);
        }

        if (target.Backend == "bytecode")
        {
            // the image, run in the reference VM, in process
            var vm = ReferenceVm.Run(await File.ReadAllBytesAsync(result.OutputPath), new VmOptions
            {
                InstructionLimit = 4_000_000_000,
            });
            return new BackendOutcome(null, null, new ProgramRun(vm.Output, vm.ExitCode, vm.Errors), null);
        }

        return new BackendOutcome(null, null, await HostRun.RunAsync(result.OutputPath, [], folder), null);
    }

    /// <summary>
    /// The program built for a chip (<paramref name="description"/>, its target with a console) through the C code
    /// generator and SDCC, with the tests' startup and console, into <paramref name="folder"/>: the module and the .ihx,
    /// or why the chip does not take it. <paramref name="report"/> takes the place of the empty report() (<see cref="UcsimStm8.ReportFile"/>).
    /// </summary>
    public static (TirModule? Module, LinkedBinary? Binary, BackendOutcome? Skip) BuildForChip(TargetDescription description,
        string file, string source, string folder, GeneratedFile? report = null)
    {
        var analysis = WholeProgramPass.Check(IlAssembly.Load(CSharpCompiler.Compile(source, file), file + ".dll"), description);
        if (!analysis.IsSupported)
        {
            return (null, null, BackendOutcome.Skip(BackendSkips.Classify(analysis), analysis.Summary));
        }

        var module = IlToTir.Lower(analysis.ToProgram());
        if (ChipConsole.Missing(module) is { Count: > 0 } missing)
        {
            return (module, null, BackendOutcome.Skip(BackendSkips.Runtime(missing), string.Join(", ", missing)));
        }

        try
        {
            // the runtimes' fmodf (C#'s % on floats; SDCC's libraries have none), a library file: linked when called
            var code = new CCodeGenerator().Generate(module, description);
            return (module, new SdccToolchain(new SdccToolchainOptions
            {
                OutputFolder = folder,
                ProgramName = file,
                CacheFolder = Cache,
            }).Build(new GeneratedCode([.. code.Files, ChipConsole.File(module, description), report ?? ChipConsole.ReportFile,
                Stm8Runtime.Source(Stm8Runtime.FmodfFileName)]), description), null);
        }
        catch (ChipSharpException e) when (BackendSkips.Classify(e.Message) is var reason && reason != BackendSkips.Other)
        {
            return (module, null, BackendOutcome.Skip(reason, e.Message));
        }
    }

    /// <summary>
    /// The program built for a chip as chipsharp build builds it (<paramref name="target"/>'s engine, the chip's runtime and
    /// image), or why the target does not take it: the check's reason, or the build's.
    /// </summary>
    private static (BuildResult? Result, BackendOutcome? Skip) BuildAsShipped(BackendTarget target, string file, string source,
        string folder)
    {
        var dll = CSharpCompiler.CompileToFile(source, Path.Combine(folder, "dll", file + ".dll"));
        var analysis = WholeProgramPass.Check(IlAssembly.Load(dll), target.Load());
        if (!analysis.IsSupported)
        {
            return (null, BackendOutcome.Skip(BackendSkips.Classify(analysis), analysis.Summary));
        }

        try
        {
            return (ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = target.Target,
                Engine = target.Engine,
                TargetsFolder = ShippedTargets,
                OutputFolder = Path.Combine(folder, target.Name),
            }), null);
        }
        catch (ChipSharpException e)
        {
            return (null, BackendOutcome.Skip(BackendSkips.Classify(e.Message), e.Message));
        }
    }

    /// <summary>
    /// The program built for a chip chipsim simulates as chipsharp build builds it (on the ESP32-C5 the llvm code
    /// generator for riscv32, the esp32c5 runtime, the ESP image; with the engine "interpreter" the bytecode and the VM),
    /// and run in chipsim: what it writes to the console (serial port <paramref name="console"/>: the ESP32-C5's USB
    /// Serial/JTAG port "USB", the STM8S103's UART1) is what it prints.
    /// </summary>
    private static BackendOutcome InChipsim(BackendTarget target, string file, string source, string folder, string console)
    {
        var (result, skip) = BuildAsShipped(target, file, source, folder);
        if (skip is not null)
        {
            return skip;
        }

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = target.Chip!,
            Image = result!.OutputPath,
            Milliseconds = ChipMilliseconds,
        });
        var ended = run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal);
        var errors = ended && run.ExitCode == 0 ? "" : $"{run.Stopped} (exit code {run.ExitCode}){Environment.NewLine}{run.Output}";
        return Outcome(target, run.SerialOf(console), ended ? run.ExitCode : 1, errors);
    }

    /// <summary>
    /// The program built for the Uno as chipsharp build builds it, and run in avr8js (tools/avr-sim): what it writes to
    /// USART0, the console, is what it prints.
    /// </summary>
    private static async Task<BackendOutcome> OnTheUnoAsync(BackendTarget target, string file, string source, string folder)
    {
        var (result, skip) = BuildAsShipped(target, file, source, folder);
        if (skip is not null)
        {
            return skip;
        }

        var run = await Avr.AvrSimulator.RunAsync(result!.OutputPath, (int)ChipMilliseconds);
        var ended = run.Stopped.Contains("stopped: the program has finished", StringComparison.Ordinal);
        var errors = ended && run.ExitCode == 0 ? "" : $"{run.Stopped} (exit code {run.ExitCode}){Environment.NewLine}{run.Output}";
        return Outcome(target, run.Usart0, ended ? run.ExitCode : 1, errors);
    }

    /// <summary>What a chip printed; with the engine "interpreter", a run the VM's stack check stopped is the chip's too little stack.</summary>
    private static BackendOutcome Outcome(BackendTarget target, byte[] printed, int exitCode, string errors) =>
        target.Engine is not null && System.Text.Encoding.UTF8.GetString(printed).EndsWith("Stack overflow.\r\n", StringComparison.Ordinal)
            ? BackendOutcome.Skip(BackendSkips.Stack, errors)
            : new BackendOutcome(null, null, new ProgramRun(printed, exitCode, errors), null);

    /// <summary>
    /// The program built for the CH32V003 as chipsharp build builds it (the llvm code generator for riscv32 with the ilp32e
    /// ABI, the riscv32e and ch32v003 runtimes), and run in chipsim's ch32v003: what it writes to USART1, the console, is
    /// what it prints. A stack check that finds the 2 KB run out (chipsharp_stack_overflow) is the reason the chip does
    /// not take it.
    /// </summary>
    private static BackendOutcome OnTheCh32v003(BackendTarget target, string file, string source, string folder)
    {
        var assembly = CSharpCompiler.Compile(source, file);
        var description = Ch32v003Build.Board;
        var analysis = Ch32v003Build.Check(assembly, file, description);
        if (!analysis.IsSupported)
        {
            return BackendOutcome.Skip(BackendSkips.Classify(analysis), analysis.Summary);
        }

        Ch32v003Program program;
        try
        {
            program = Ch32v003Build.Build(assembly, file, Path.Combine(folder, target.Name), description);
        }
        catch (ChipSharpException e) when (BackendSkips.Classify(e.Message) is var reason && reason != BackendSkips.Other)
        {
            return BackendOutcome.Skip(reason, e.Message);
        }

        var run = Ch32v003Build.Run(program, ChipMilliseconds, CStackChecks.OverflowSymbol);
        var errors = run.Ended ? "" : $"{run.Simulation.Stopped} (exit code {run.Simulation.ExitCode}){Environment.NewLine}" +
            run.Simulation.Output;
        return run.Called.Contains(CStackChecks.OverflowSymbol)
            ? BackendOutcome.Skip(BackendSkips.Stack, errors)
            : new BackendOutcome(null, null, new ProgramRun(run.Output, run.Ended ? 0 : 1, errors), null);
    }

    /// <summary>
    /// The program built for the ESP32 or the ESP32-S3 (the llvm code generator for xtensa, the xtensa runtime and the
    /// chip's, a heap of <see cref="XtensaBuild.Heap"/> for a program that makes objects) with the tests' console, and
    /// run in chipsim's esp32 or esp32s3: what it writes to the console is what it prints. A stack check that finds the
    /// stack run out (chipsharp_stack_overflow) is the reason the chip does not take it.
    /// </summary>
    private static BackendOutcome OnTheXtensa(BackendTarget target, string file, string source, string folder)
    {
        var (program, skip) = BuildForXtensa(target, file, source, folder, XtensaBuild.ConsoleSink, []);
        if (skip is not null)
        {
            return skip;
        }

        var run = XtensaBuild.Run(program!, target.Target, ChipMilliseconds);
        var errors = run.Ended ? "" : run.ToString();
        return run.Called.Contains("chipsharp_stack_overflow")
            ? BackendOutcome.Skip(BackendSkips.Stack, errors)
            : new BackendOutcome(null, null, new ProgramRun(run.Output, run.Ended ? 0 : 1, errors), null);
    }

    /// <summary>
    /// The program built for the ESP32 or the ESP32-S3 with the tests' console (<paramref name="sink"/>, and its
    /// <paramref name="linkFlags"/>) and, if it makes objects, the heap of <see cref="XtensaBuild.Heap"/>; or why the
    /// chip does not take it.
    /// </summary>
    private static (XtensaProgram? Program, BackendOutcome? Skip) BuildForXtensa(BackendTarget target, string file, string source,
        string folder, GeneratedFile sink, IReadOnlyList<string> linkFlags)
    {
        var assembly = CSharpCompiler.Compile(source, file);
        var description = XtensaBuild.WithConsole(target.Target, XtensaBuild.Heap(target.Target), linkFlags);
        var analysis = XtensaBuild.Check(assembly, file, description);
        if (!analysis.IsSupported)
        {
            return (null, BackendOutcome.Skip(BackendSkips.Classify(analysis), analysis.Summary));
        }

        try
        {
            return (XtensaBuild.Build(assembly, file, Path.Combine(folder, target.Name), description, sink), null);
        }
        catch (ChipSharpException e) when (BackendSkips.Classify(e.Message) is var reason && reason != BackendSkips.Other)
        {
            return (null, BackendOutcome.Skip(reason, e.Message));
        }
    }

    /// <summary>
    /// The program built for the ESP32 or the ESP32-S3 as chipsharp build builds it (the llvm code generator for xtensa,
    /// the chip's runtime, the images), and run in Espressif's QEMU (<see cref="Qemu.XtensaQemu.OptionsFor"/>: the ELF as
    /// QEMU loads it, or the ROM-direct image as the chip's ROM boots it): what it writes to UART0, the console, is what it
    /// prints; it ends at the runtime's halt. Until the chip's runtime implements the hardware contract (its console
    /// among it: <see cref="Qemu.XtensaTargets.Missing"/>), the program is built with the tests' console on UART0
    /// (<see cref="XtensaBuild.QemuSink"/>) and a heap, as <see cref="OnTheXtensa"/> builds it for chipsim.
    /// </summary>
    private static async Task<BackendOutcome> InQemuAsync(BackendTarget target, string file, string source, string folder)
    {
        string image;
        if (Qemu.XtensaTargets.Missing(target.Target) is null)
        {
            var dll = CSharpCompiler.CompileToFile(source, Path.Combine(folder, "dll", file + ".dll"));
            try
            {
                image = ChipSharpBuilder.Build(dll, new BuildOptions
                {
                    Target = target.Target,
                    Engine = target.Engine,
                    TargetsFolder = ShippedTargets,
                    OutputFolder = Path.Combine(folder, target.Name),
                    // the .elf next to the images: QEMU's runs take their entry and stops from it
                    KeepIntermediates = true,
                }).OutputPath;
            }
            catch (ChipSharpException e)
            {
                return BackendOutcome.Skip(BackendSkips.Classify(e.Message), e.Message);
            }
        }
        else
        {
            var (program, skip) = BuildForXtensa(target, file, source, folder, XtensaBuild.QemuSink(target.Target),
                XtensaBuild.QemuLinkFlags);
            if (skip is not null)
            {
                return skip;
            }

            image = program!.Elf;
        }

        var machine = Qemu.QemuMachine.Get(target.Chip!["qemu:".Length..]);
        var run = await Qemu.XtensaQemu.RunAsync(Qemu.XtensaQemu.OptionsFor(machine, image) with
        {
            Milliseconds = ChipMilliseconds,
        });
        var ended = run.Stop == Qemu.QemuStop.Finished;
        return new BackendOutcome(null, null, new ProgramRun(run.Uart0, ended ? 0 : 1, ended ? "" : run.ToString()), null);
    }

    private static BackendOutcome OnTheChip(BackendTarget target, string file, string source, string folder)
    {
        var description = target.Load();
        var (built, binary, skip) = BuildForChip(description, file, source, Path.Combine(folder, target.Name));
        if (skip is not null)
        {
            return skip;
        }

        var module = built!;

        var symbols = SdccPrograms.MapSymbols(Path.ChangeExtension(binary!.Path, ".map"));
        var (report, kind, value) = ((int)symbols["_report"], (int)symbols["_cs_kind"], (int)symbols["_cs_value"]);
        var bigEndian = description.Endian == Endianness.Big;
        var reports = new List<(byte Kind, uint Value)>();
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = target.Chip!,
            Image = binary.Path,
            Milliseconds = ChipMilliseconds,
        }, setUp: chip => chip.Hooks = new Dictionary<int, Action<SimulatedChip>>
        {
            [report] = c => reports.Add((c.Ram[kind], bigEndian
                ? BinaryPrimitives.ReadUInt32BigEndian(c.Ram.AsSpan(value, 4))
                : BinaryPrimitives.ReadUInt32LittleEndian(c.Ram.AsSpan(value, 4)))),
        });

        var (output, failure, ended) = ChipConsole.Text(reports, module);
        var errors = (failure is null ? "" : $"stopped by {failure}\n") +
            (ended ? "" : $"it did not end: {run.Stopped} (at 0x{run.Chip.ProgramCounter:x})\n") +
            (run.ExitCode == 0 ? "" : run.Output);

        // a stack check found the stack run out (or the simulator, a stack past the end of RAM): the chip has too little
        if (failure == CStackChecks.OverflowSymbol || run.Stopped.Contains("the stack has grown past", StringComparison.Ordinal))
        {
            return BackendOutcome.Skip(BackendSkips.Stack, errors);
        }

        return new BackendOutcome(null, null, new ProgramRun(output, run.ExitCode != 0 || failure is not null || !ended ? 1 : 0,
            errors), null);
    }
}
