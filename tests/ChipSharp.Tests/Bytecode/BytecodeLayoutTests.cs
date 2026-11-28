using System.Globalization;
using ChipSharp.Bytecode.Vm;
using ChipSharp.Tests.Backends;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// The emitter on the layouts the chips have, which the backend conformance suite (the PC's 8-byte pointers) does not
/// reach: every sample emitted for the Pico (4-byte pointers, a heap) prints in the reference VM what .NET printed for
/// it; the narrowing's programs (i8 and i16 arithmetic) print the same narrowed as not; and the density the
/// interpreter engine is for: the CH32V003 examples' bytecode against their native code.
/// </summary>
public sealed class BytecodeLayoutTests(ITestOutputHelper output)
{
    public static TheoryData<string> SampleNames => [.. Samples.Names];

    [Theory]
    [MemberData(nameof(SampleNames))]
    public void Each_sample_made_bytecode_for_the_Pico_prints_what_dotnet_printed(string name)
    {
        var source = File.ReadAllText(Path.Combine(Samples.Folder, name + ".cs"));
        var program = BytecodeRun.Emit(source, name, BytecodeRun.Targets.Load("pico"));
        var run = ReferenceVm.Run(program.Image, new VmOptions { InstructionLimit = 2_000_000_000 });

        Assert.True(run.ExitCode == 0, $"{name}: exit code {run.ExitCode}\n{run.Errors}");
        Assert.Equal(Samples.ExpectedOutput(name), run.Output);
    }

    public static TheoryData<string> NarrowingNames =>
        [.. ConformancePrograms.All.Select(p => p.Name).Where(n => n.StartsWith("Narrowing/", StringComparison.Ordinal))];

    [Theory]
    [MemberData(nameof(NarrowingNames))]
    public void A_narrowed_program_prints_what_it_prints_not_narrowed(string name)
    {
        var source = ConformancePrograms.Source(name);
        var host = BytecodeRun.Targets.Load("host");
        var plain = ReferenceVm.Run(BytecodeRun.Emit(source, name, CSdcc.With(host, "narrowing", "false")).Image);
        var narrowed = BytecodeRun.Emit(source, name, CSdcc.With(host, "narrowing", "true"));
        var run = ReferenceVm.Run(narrowed.Image);

        Assert.True(plain.ExitCode == 0, plain.Errors);
        Assert.True(run.ExitCode == 0, run.Errors);
        Assert.Contains(narrowed.UsedOpcodes, op => op is ChipSharp.Bytecode.Opcode.Sext8 or ChipSharp.Bytecode.Opcode.Sext16);
        Assert.Equal(plain.Text, run.Text);
    }

    [HostFact]
    public void The_CH32V003_examples_take_less_bytecode_than_native_code()
    {
        var target = BytecodeRun.Targets.Load("ch32v003-evt");
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        var all = new List<ProgramSizes>();
        try
        {
            foreach (var example in Directory.GetDirectories(Path.Combine(Repository.Root, "examples"), "ch32v003-*"))
            {
                var bin = Path.Combine(example, "bin", "Release", "net10.0");
                var dll = Directory.Exists(bin)
                    ? Directory.GetFiles(bin, "*.dll").FirstOrDefault(f => !Path.GetFileName(f).StartsWith("ChipSharp.", StringComparison.Ordinal))
                    : null;
                if (dll is null)
                {
                    continue;
                }

                var analysis = Frontend.Analysis.WholeProgramPass.Check(Frontend.Il.IlAssembly.Load(dll), target);
                var module = Frontend.Lowering.IlToTir.Lower(analysis.ToProgram());
                var sizes = BytecodeDensity.Measure(Path.GetFileName(example), module, target, folder);
                all.Add(sizes);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{sizes.Program}: native {sizes.NativeCode} + {sizes.NativeData}, bytecode {sizes.BytecodeCode} + " +
                    $"{sizes.BytecodeConst} + {sizes.BytecodeTables}"));
            }
        }
        finally
        {
            Scratch.Delete(folder);
        }

        Assert.NotEmpty(all);
        var code = (double)all.Sum(s => s.NativeCode) / all.Sum(s => s.BytecodeCode);
        var total = (double)all.Sum(s => s.Native) / all.Sum(s => s.Bytecode);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"code {code:0.00}x, all {total:0.00}x"));
        Assert.True(code >= 1.5, $"the examples' native code is only {code:0.00} times their bytecode's");
        Assert.True(total >= 1.0, $"the examples' native code and data are only {total:0.00} times their whole images");
    }
}
