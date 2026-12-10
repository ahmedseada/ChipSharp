using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's external flash files (<see cref="IExternalFlashRuntime"/>): those whose code calls a
/// function of ChipSharp.Hardware.ExternalFlash's (ChipSharp_Runtime_ExternalFlashRead and the others), on a target whose
/// file says <c>"externalFlash": true</c>. A build adds the files of such a program only, so every other program is
/// compiled from exactly the files it was before.
/// </summary>
public static class ExternalFlashRuntime
{
    /// <summary>What the names of ExternalFlash's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.ExternalFlash";

    /// <summary>True when <paramref name="module"/> calls a function of ExternalFlash's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The external flash files <paramref name="runtime"/> has for <paramref name="target"/> when
    /// <paramref name="module"/> uses ExternalFlash and the target has it; none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is IExternalFlashRuntime flash && HardwareContract.Has(target, "externalFlash") && UsedBy(module)
            ? flash.ExternalFlash(target).Files
            : [];
    }
}
