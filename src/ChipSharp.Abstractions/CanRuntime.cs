using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's CAN files (<see cref="ICanRuntime"/>): those whose code calls a function of
/// ChipSharp.Hardware.Can's (ChipSharp_Runtime_CanOpen and the others), on a target whose file gives it buses
/// (<c>"can": 1</c> or more). Such a program gets <see cref="HeaderFileName"/>, src/ChipSharp.Runtime.Shared's
/// chipsharp_can.h (the receive buffer, the filters' check, the bit timing's search, the frame's packing, which every
/// chip's CAN file shares), and the chip's own CAN files. A build adds them for such a program only, so every other
/// program is compiled from exactly the files it was before, to the byte.
/// </summary>
public static class CanRuntime
{
    /// <summary>What the names of Can's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.Can";

    /// <summary>The header every chip's CAN file includes.</summary>
    public const string HeaderFileName = "chipsharp_can.h";

    private static readonly Lazy<GeneratedFile> Header = new(() => new GeneratedFile(HeaderFileName, Text()));

    /// <summary>True when <paramref name="module"/> calls a function of Can's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The CAN files for <paramref name="target"/> when <paramref name="module"/> uses Can, the target has it and its
    /// runtime has them (the shared header first); none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is ICanRuntime can && HardwareContract.Has(target, "can") && UsedBy(module)
            ? [Header.Value, .. can.Can(target).Files]
            : [];
    }

    private static string Text()
    {
        using var stream = typeof(CanRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
