using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// Whether ChipSharp builds C# for an Xtensa board yet: its target file (esp32-devkitc, esp32s3-devkitc), the runtime
/// it names, and that runtime's hardware contract (Pin.Output defined in its C), which the Xtensa milestone's waves bring.
/// Until then the suites' cases on them are skipped with the reason.
/// </summary>
internal static partial class XtensaTargets
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly Dictionary<string, Lazy<string?>> Found = QemuMachine.All.ToDictionary(machine => machine.Target,
        machine => new Lazy<string?>(() => Find(machine.Target)));

    /// <summary>Null when programs build for <paramref name="target"/> and run in QEMU here; otherwise why not.</summary>
    public static string? Missing(string target) => QemuTools.MissingQemu.Value ?? Found[target].Value;

    private static string? Find(string target)
    {
        if (!Shipped.Names.Contains(target, StringComparer.OrdinalIgnoreCase))
        {
            return $"The target '{target}' is not in ChipSharp yet (the Xtensa milestone's targets, its wave 0): its " +
                "programs run in Espressif's QEMU once it, and its runtime, are.";
        }

        if (PicoTools.MissingLlvm.Value is { } llvm)
        {
            return llvm;
        }

        var description = Shipped.Load(target);
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), description, "Program",
            Path.GetTempPath()));
        if (description.Runtime is not { } name || !registry.TryGet<IArchRuntime>(name, out var runtime))
        {
            return $"The runtime \"{description.Runtime}\" of '{target}' is not in ChipSharp yet: its programs run in " +
                "Espressif's QEMU once it implements the hardware contract.";
        }

        // the hardware contract's first function, Pin.Output, defined in a C file: a runtime that has it implements the
        // contract
        return runtime.Startup(description).Files.Any(file => !file.FileName.EndsWith(".h", StringComparison.Ordinal) &&
            PinOutputDefinition().IsMatch(file.Content))
            ? null
            : $"The runtime of '{target}' does not implement the hardware contract yet: its programs run in Espressif's " +
                "QEMU once it does.";
    }

    [GeneratedRegex(@"\bChipSharp_Runtime_PinOutput\s*\([^;{]*\)\s*\{")]
    private static partial Regex PinOutputDefinition();
}
