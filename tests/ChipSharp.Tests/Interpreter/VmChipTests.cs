using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Vm;
using ChipSharp.Build;
using ChipSharp.Bytecode;
using ChipSharp.Image.Uf2;
using ChipSharp.Ir;
using ChipSharp.Runtime.Ch32v003;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Ch32v003;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// The C VM on the chips clang builds for (the Pico's Cortex-M0+, the ESP32-C5's RV32IMAC, the CH32V003's RV32EC): the
/// hand-assembled checks of the PC's tests, built with each chip's runtime as an interpreter build is, run in each one's
/// simulator, print what .NET prints over the console; and the VM's size on each.
/// </summary>
public sealed class VmChipTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task The_checks_run_on_the_simulated_Pico()
    {
        // rp2040js sets the overflow flag of SBCS wrong for comparisons of extreme longs (see
        // docs/contributing/tests.md)
        var (program, checks) = Checks(ChipChecks.NoExtremeLongComparisons);
        var target = Targets.Load("pico").WithoutHeap();
        var elf = Build(program, target, new Rp2040Runtime());
        var uf2 = Path.ChangeExtension(elf, ".uf2");
        using (var output = File.Create(uf2))
        {
            new Uf2ImageFormat().Package(new LinkedBinary(elf), target, output);
        }

        var run = await Rp2040Simulator.RunAsync(uf2, 20_000);

        checks.AssertOutput(Encoding.UTF8.GetString(run.Uart0));
    }

    [Ch32v003Fact]
    public void The_checks_run_on_the_simulated_ESP32_C5()
    {
        var (program, checks) = Checks(ChipChecks.All);
        var elf = Build(program, Targets.Load("esp32c5-devkitc").WithoutHeap(), new Esp32c5Runtime());

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32c5", Image = elf, Milliseconds = 20_000 });

        checks.AssertOutput(Encoding.UTF8.GetString(run.SerialOf("USB")));
    }

    [Ch32v003Fact]
    public void The_checks_of_whole_numbers_run_on_the_simulated_CH32V003()
    {
        var (program, checks) = Checks(ChipChecks.Small);
        var elf = Build(program, Targets.Load("ch32v003-evt").WithoutHeap(), new Ch32v003Runtime());

        var run = Simulation.Run(new SimulationOptions { Chip = "ch32v003", Image = elf, Milliseconds = 20_000 });

        checks.AssertOutput(Encoding.UTF8.GetString(run.SerialOf("USART1")));
    }

    /// <summary>Which checks a chip runs: all, all but the comparisons of extreme longs, or a few for 16 KB of flash.</summary>
    internal enum ChipChecks
    {
        All,
        NoExtremeLongComparisons,
        Small,
    }

    /// <summary>The program of checks for a chip with 4-byte pointers: the memory checks, then those <paramref name="which"/> says.</summary>
    private static (VmProgram Program, VmOpcodeChecks Checks) Checks(ChipChecks which)
    {
        var vm = new VmAssembler(pointerSize: 4);
        var main = vm.Method(frameCells: 24, returnCells: 1, maxStack: 32);
        vm.Method(parameterCells: 1, returnCells: 1).Op(Opcode.LdL0).Op(Opcode.LdL0).Op(Opcode.MulI32).Op(Opcode.Ret);
        vm.Method(parameterCells: 1, returnCells: 1)
            .Op(Opcode.LdL0).Op(Opcode.LdcI32_1).Branch(Opcode.BgtS8, "recurse").Op(Opcode.LdcI32_1).Op(Opcode.Ret)
            .Label("recurse").Op(Opcode.LdL0).Op(Opcode.LdL0).Op8(Opcode.AddI32S8, 0xFF).Op16(Opcode.CallW, 2)
            .Op(Opcode.MulI32).Op(Opcode.Ret);
        var checks = new VmOpcodeChecks(vm, main);
        checks.AddMemory(1, 2);
        switch (which)
        {
            case ChipChecks.Small:
                checks.AddSome();
                break;
            default:
                checks.ExtremeLongComparisons = which == ChipChecks.All;
                checks.AddArithmetic();
                break;
        }

        main.Op(Opcode.LdcI32_0).Op(Opcode.Ret);
        return (vm.Build("Checks"), checks);
    }

    /// <summary>Builds <paramref name="program"/> for a chip as an interpreter build does; returns the .elf.</summary>
    private string Build(VmProgram program, TargetDescription target, IArchRuntime runtime)
    {
        var code = VmCodeGenerator.Generate(program, target);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = _scratch, ProgramName = program.Name })
            .Build(new GeneratedCode(
            [
                .. code.Files,
                .. runtime.Startup(target).Files,
                .. runtime.InterruptEntry(target).Files,
                .. runtime.Atomics(target).Files,
            ]), target);
        var sizes = InterpreterSizes.Read(binary, program.Image.Length);
        Assert.NotNull(sizes.Vm);
        Assert.True(sizes.Vm > 1000, sizes.Text);
        return binary.Path;
    }
}
