using ChipSharp.Abstractions;
using ChipSharp.Bytecode;
using ChipSharp.Bytecode.Vm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// Programs made bytecode and run in the reference VM, as the tests check the emitter: C# compiled by Roslyn, read and
/// lowered to TIR for a target (the host by default: 8-byte pointers, a heap), emitted as an image and run.
/// </summary>
internal static class BytecodeRun
{
    public static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The program's TIR for <paramref name="target"/>, or why the whole-program pass does not take it.</summary>
    public static (TirModule? Module, AnalysisResult Analysis) Lower(string source, string name, TargetDescription target)
    {
        var file = name.Replace('/', '_');
        var analysis = WholeProgramPass.Check(IlAssembly.Load(CSharpCompiler.Compile(source, file), file + ".dll"), target);
        return analysis.IsSupported ? (IlToTir.Lower(analysis.ToProgram()), analysis) : (null, analysis);
    }

    /// <summary>The program's image for <paramref name="target"/>.</summary>
    public static BytecodeProgram Emit(string source, string name, TargetDescription target)
    {
        var (module, analysis) = Lower(source, name, target);
        return module is null
            ? throw new ChipSharpException(analysis.Summary)
            : BytecodeEmitter.Emit(module, module.UsesHeap ? target : target.WithoutHeap());
    }

    /// <summary>The program emitted for the host and run in the reference VM.</summary>
    public static VmRun Run(string source, string name = "Test", string input = "") =>
        ReferenceVm.Run(Emit(source, name, Targets.Load("host")).Image, new VmOptions
        {
            Input = input,
            InstructionLimit = 2_000_000_000,
        });
}
