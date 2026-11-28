using ChipSharp.Abstractions;
using ChipSharp.Bytecode;
using ChipSharp.Ir;
using ChipSharp.Runtime.Vm;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// The "vm" code generator, which a build for the engine "interpreter" uses in place of the target's "backend": the
/// program becomes ChipSharp bytecode (<see cref="BytecodeEmitter"/>), and the files it gives the toolchain are the VM
/// (<see cref="VmSources"/>) and the glue (<see cref="VmGlue"/>: the image, the thunks, the entry points, the VM's
/// settings for the program), nothing of the program in native code; the toolchain compiles them with the target's C
/// compiler and links them with the chip's runtime, as it links native code.
/// </summary>
public sealed class VmCodeGenerator : ICodeGenerator
{
    private readonly Func<TirModule, TargetDescription, VmProgram> _emit;

    /// <summary>A code generator that makes the bytecode with ChipSharp.Bytecode's emitter.</summary>
    public VmCodeGenerator()
        : this(Emit)
    {
    }

    /// <summary>A code generator that makes the bytecode with <paramref name="emit"/>.</summary>
    public VmCodeGenerator(Func<TirModule, TargetDescription, VmProgram> emit)
    {
        ArgumentNullException.ThrowIfNull(emit);
        _emit = emit;
    }

    public string Name => "vm";

    public GeneratedCode Generate(TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);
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

    /// <summary>The program in bytecode, with what the glue needs of its externals, data symbols and handlers.</summary>
    public static VmProgram Emit(TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);
        var program = BytecodeEmitter.Emit(module, target);
        return new VmProgram(program.Image,
            [.. program.Externals.Select(e => new VmExternal(e.Symbol, e.ParameterTypes, e.ReturnType))],
            program.DataSymbols,
            [.. program.Interrupts.Select(i => new VmInterrupt(i.Method, i.Symbol))])
        {
            Name = module.Name,
        };
    }
}
