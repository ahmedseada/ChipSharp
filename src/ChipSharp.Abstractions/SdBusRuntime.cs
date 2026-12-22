using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's SD bus files (<see cref="ISdBusRuntime"/>): those whose code calls a function of
/// ChipSharp.Hardware.SdBus's (ChipSharp_Runtime_SdBusCommand and the others), on a target whose file says
/// <c>"sdBus": true</c>. A build adds the files of such a program only, so every other program is compiled from exactly
/// the files it was before.
/// </summary>
public static class SdBusRuntime
{
    /// <summary>What the names of SdBus's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.SdBus";

    /// <summary>True when <paramref name="module"/> calls a function of SdBus's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The SD bus files <paramref name="runtime"/> has for <paramref name="target"/> when <paramref name="module"/> uses
    /// SdBus and the target has it; none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is ISdBusRuntime bus && HardwareContract.Has(target, "sdBus") && UsedBy(module)
            ? bus.SdBus(target).Files
            : [];
    }
}
