using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs get a chip's device mode files (<see cref="IDeviceModeRuntime"/>): those whose code calls a function of
/// ChipSharp.Hardware's I2cTarget or SpiPeripheral (ChipSharp_Runtime_I2cTargetOpen, ...), on a target whose file says
/// <c>"i2cTarget": true</c> or <c>"spiPeripheral": true</c>. A build adds the files of such a program only, for the class
/// it uses, so every other program is compiled from exactly the files it was before (and the interrupt handlers these
/// files define are the runtime's weak ones there).
/// </summary>
public static class DeviceModeRuntime
{
    /// <summary>The capability of ChipSharp.Hardware.I2cTarget.</summary>
    public const string I2cTargetCapability = "i2cTarget";

    /// <summary>The capability of ChipSharp.Hardware.SpiPeripheral.</summary>
    public const string SpiPeripheralCapability = "spiPeripheral";

    /// <summary>What the names of I2cTarget's runtime functions start with, as the TIR names them.</summary>
    public const string I2cTargetPrefix = "ChipSharp.Runtime.I2cTarget";

    /// <summary>What the names of SpiPeripheral's runtime functions start with, as the TIR names them.</summary>
    public const string SpiPeripheralPrefix = "ChipSharp.Runtime.SpiPeripheral";

    /// <summary>True when <paramref name="module"/> calls a runtime function whose name starts with <paramref name="prefix"/>.</summary>
    public static bool UsedBy(TirModule module, string prefix)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The device mode files <paramref name="runtime"/> has for <paramref name="target"/>: those of the classes
    /// <paramref name="module"/> uses and the target has, each file once; none otherwise.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        if (runtime is not IDeviceModeRuntime device)
        {
            return [];
        }

        var files = new List<GeneratedFile>();
        if (HardwareContract.Has(target, I2cTargetCapability) && UsedBy(module, I2cTargetPrefix))
        {
            files.AddRange(device.I2cTarget(target).Files);
        }

        if (HardwareContract.Has(target, SpiPeripheralCapability) && UsedBy(module, SpiPeripheralPrefix))
        {
            files.AddRange(device.SpiPeripheral(target).Files);
        }

        return [.. files.DistinctBy(file => file.FileName)];
    }
}
