using System.Text.Json.Nodes;

namespace ChipSharp.Abstractions;

/// <summary>
/// The two ways a Padauk program is built (docs/contributing/padauk-backend.md):
/// <list type="bullet">
/// <item><see cref="Own"/>: ChipSharp's own code generator, assembler and linker (backend and toolchain
/// <see cref="OwnName"/>).</item>
/// <item><see cref="Sdcc"/>: today's route, the C back end and SDCC. It is what every Padauk target file names
/// (<c>"backend": "c"</c>, <c>"toolchain": "sdcc"</c>).</item>
/// </list>
/// A Padauk target says which it builds with by default in <c>"padauk": { "backend": ... }</c>. The flash chips say
/// <see cref="Own"/>; the OTP chips say <see cref="Sdcc"/>, since a part written once cannot be written again.
/// <c>chipsharp build</c> and <c>chipsharp check</c> take <c>--backend</c> to choose per build.
/// </summary>
public static class PadaukBackends
{
    /// <summary>ChipSharp's own code generator, assembler and linker.</summary>
    public const string Own = "own";

    /// <summary>The C back end and SDCC, as every Padauk target file has them.</summary>
    public const string Sdcc = "sdcc";

    /// <summary>The setting a Padauk target names its default in.</summary>
    public const string Key = "padauk.backend";

    /// <summary>The name of the own route's code generator and of its toolchain.</summary>
    public const string OwnName = "padauk";

    /// <summary>The option that chooses per build.</summary>
    public const string Option = "--backend";

    /// <summary>True for a Padauk target: one whose file says which of the two it builds with.</summary>
    public static bool IsPadauk(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Setting(Key) is not null;
    }

    /// <summary>True when <paramref name="target"/> is built with ChipSharp's own back end (after <see cref="Apply"/>).</summary>
    public static bool IsOwn(TargetDescription? target) =>
        target is not null && string.Equals(target.Backend, OwnName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="target"/> as the build of <paramref name="option"/> (<c>--backend</c>'s value; null for the
    /// target's own default) sees it:
    /// <list type="bullet">
    /// <item>For <see cref="Own"/>, a copy whose "backend" and "toolchain" are <see cref="OwnName"/>.</item>
    /// <item>For <see cref="Sdcc"/>, the target itself, unchanged: the SDCC route builds exactly as before.</item>
    /// <item>A target that is no Padauk one comes back unchanged, unless an option was given, which is refused.</item>
    /// </list>
    /// </summary>
    /// <exception cref="ChipSharpException">The option is given for a target that is no Padauk one, or a value is neither.</exception>
    public static TargetDescription Apply(TargetDescription target, string? option)
    {
        ArgumentNullException.ThrowIfNull(target);
        var given = string.IsNullOrWhiteSpace(option) ? null : option.Trim();
        if (!IsPadauk(target))
        {
            return given is null
                ? target
                : throw new ChipSharpException(
                    $"{Option} {given} is for a Padauk target, and '{target.Name}' is not one: it is built with its own " +
                    $"backend (\"{target.Backend}\"). Leave {Option} out.");
        }

        var (choice, where) = given is null ? (target.Setting(Key)!, $"Target '{target.Name}': \"{Key}\"") : (given, Option);
        return choice.ToLowerInvariant() switch
        {
            Sdcc => target,
            Own => WithParts(target, OwnName, OwnName),
            _ => throw new ChipSharpException(
                $"{where} is '{choice}'; write \"{Own}\" (ChipSharp's own code generator) or \"{Sdcc}\" (through C and SDCC)."),
        };
    }

    /// <summary>
    /// The message's ending that tells a program the own back end refuses how to build it all the same: the SDCC route,
    /// which keeps recursion and floats.
    /// </summary>
    public static string SdccHint(string target) =>
        $"Build it through C and SDCC, which take it: chipsharp build ... -t {target} {Option} {Sdcc}.";

    /// <summary>A copy of <paramref name="target"/> with another code generator and toolchain, both in its settings too.</summary>
    private static TargetDescription WithParts(TargetDescription target, string backend, string toolchain)
    {
        var settings = target.Settings.DeepClone().AsObject();
        settings["backend"] = JsonValue.Create(backend);
        settings["toolchain"] = JsonValue.Create(toolchain);
        return new TargetDescription
        {
            Name = target.Name,
            InheritanceChain = target.InheritanceChain,
            Backend = backend,
            Toolchain = toolchain,
            Runtime = target.Runtime,
            Triple = target.Triple,
            Cpu = target.Cpu,
            PointerSize = target.PointerSize,
            Endian = target.Endian,
            Image = target.Image,
            Flasher = target.Flasher,
            Memory = target.Memory,
            Pins = target.Pins,
            Capabilities = target.Capabilities,
            HeapSize = target.HeapSize,
            StackSize = target.StackSize,
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }
}
