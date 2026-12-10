using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's storage files (<see cref="IStorageRuntime"/>): those whose code calls a function of
/// ChipSharp.Hardware.Storage's (ChipSharp_Runtime_StorageRead and the others), on a target whose file says
/// <c>"storage": true</c>. A build adds the files of such a program only, so every other program is compiled from
/// exactly the files it was before.
/// </summary>
public static class StorageRuntime
{
    /// <summary>What the names of Storage's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.Storage";

    /// <summary>True when <paramref name="module"/> calls a function of Storage's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The storage files <paramref name="runtime"/> has for <paramref name="target"/> when <paramref name="module"/> uses
    /// Storage and the target has it; none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is IStorageRuntime storage && HardwareContract.Has(target, "storage") && UsedBy(module)
            ? storage.Storage(target).Files
            : [];
    }
}
