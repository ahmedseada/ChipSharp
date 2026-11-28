using ChipSharp.Abstractions;
using ChipSharp.Ir;
using ChipSharp.Runtime.Vm;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// The "vm" code generator, which a build for the engine "interpreter" uses in place of the target's "backend": the
/// program becomes ChipSharp bytecode (ChipSharp.Bytecode's emitter), and the files it gives the toolchain are the VM
/// (<see cref="VmSources"/>), the glue (<see cref="VmGlue"/>: the image, the thunks, the entry points, the VM's
/// settings for the program) and nothing of the program in native code; the toolchain compiles them with the target's C
/// compiler and links them with the chip's runtime, as it links native code.
/// </summary>
public sealed class VmCodeGenerator : ICodeGenerator
{
    private readonly Func<TirModule, TargetDescription, VmProgram>? _emit;

    /// <summary>A code generator that makes the bytecode with <paramref name="emit"/> (ChipSharp.Bytecode's emitter).</summary>
    public VmCodeGenerator(Func<TirModule, TargetDescription, VmProgram>? emit = null)
    {
        _emit = emit;
    }

    public string Name => "vm";

    public GeneratedCode Generate(TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);
        if (_emit is null)
        {
            throw new ChipSharpException(
                $"Target '{target.Name}': the engine \"interpreter\" needs ChipSharp's bytecode emitter, which this build " +
                "of ChipSharp does not have yet; build with the engine \"native\".");
        }

        return Generate(_emit(module, target) with { Name = module.Name }, target);
    }

    /// <summary>The files of a build of <paramref name="program"/>, already in bytecode, for <paramref name="target"/>.</summary>
    public static GeneratedCode Generate(VmProgram program, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(target);
        return new GeneratedCode([.. VmSources.Files, .. VmGlue.Write(program, target)])
        {
            BytecodeBytes = program.Image.Length,
        };
    }
}
