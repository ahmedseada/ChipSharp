using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's camera bus files (<see cref="ICameraBusRuntime"/>): those whose code calls a function of
/// ChipSharp.Hardware.CameraBus's (ChipSharp_Runtime_CameraBusCapture and the others), on a target whose file says
/// <c>"camera": true</c>. A build adds the files of such a program only, so every other program is compiled from exactly
/// the files it was before.
/// </summary>
public static class CameraBusRuntime
{
    /// <summary>What the names of CameraBus's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.CameraBus";

    /// <summary>True when <paramref name="module"/> calls a function of CameraBus's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The camera bus files <paramref name="runtime"/> has for <paramref name="target"/> when <paramref name="module"/>
    /// uses CameraBus and the target has it; none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is ICameraBusRuntime bus && HardwareContract.Has(target, "camera") && UsedBy(module)
            ? bus.CameraBus(target).Files
            : [];
    }
}
