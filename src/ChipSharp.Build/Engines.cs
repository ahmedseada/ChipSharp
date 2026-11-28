using ChipSharp.Abstractions;

namespace ChipSharp.Build;

/// <summary>
/// The ways a program runs on a chip: compiled to the chip's own code (native), or to ChipSharp's bytecode, which the
/// VM (src/ChipSharp.Runtime.Vm, C) runs from the chip's flash (interpreter). Both link the same chip runtime and call
/// the same hardware contract; a target picks one with <c>"engine"</c> (native when not given), and
/// <c>chipsharp build --engine</c> overrides it.
/// </summary>
public static class Engines
{
    /// <summary>The target's "backend" writes the program's code.</summary>
    public const string Native = "native";

    /// <summary>The "vm" code generator writes the program's bytecode and the VM that runs it.</summary>
    public const string Interpreter = "interpreter";

    /// <summary>The code generator that writes an interpreter build: bytecode, the VM and their glue.</summary>
    public const string InterpreterBackend = "vm";

    /// <summary>The engine of a build: the option, else the target's "engine", else <see cref="Native"/>.</summary>
    /// <exception cref="ChipSharpException">The engine named is neither.</exception>
    public static string Of(BuildOptions options, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(target);
        var (engine, where) = string.IsNullOrWhiteSpace(options.Engine)
            ? (target.Setting("engine"), $"Target '{target.Name}': \"engine\"")
            : (options.Engine, "--engine");
        return engine?.Trim().ToLowerInvariant() switch
        {
            null or "" or Native => Native,
            Interpreter => Interpreter,
            _ => throw new ChipSharpException(
                $"{where} is '{engine}'; write \"{Native}\" (the chip's own code) or \"{Interpreter}\" (bytecode run by the VM)."),
        };
    }
}
