using System.Text.Json.Nodes;

namespace ChipSharp.Abstractions;

/// <summary>
/// A program that runs its code from the flash, through the cache (XIP), on a chip whose boot ROM otherwise loads the whole
/// program into its SRAM (the ESP32 family: the ROM's image is the program, so the SRAM, not the 4-16 MB of flash, is the
/// limit). The chip's file says where the cache shows the flash, in its "link.flash":
/// <code>
/// "link": { "flash": { "code": "irom", "constants": "drom", "sharedPages": false, "use": "needed" } }
/// </code>
/// "code" and "constants" name memory regions: the flash seen through the instruction bus and through the data bus (one
/// window on the ESP32-C5 and C6); "sharedPages" is true where one MMU entry serves a page of both (the S3, C3, C5, C6:
/// the constants then start in the page after the code's); "use" is "needed" (the default: only a program too big for the
/// SRAM gets it) or "always" (every program; a test board's).
/// <para>
/// A build links the program as always first; when it does not fit (the toolchain marks the error with
/// <see cref="DoesNotFit"/>) and the target has "link.flash", it builds the program again for <see cref="On"/>(target): the
/// program's own code (every function the code generator writes) in the code window and its constants in the constants'
/// window, while the runtime (the start-up, the interrupt entry and handlers, the heap, Storage, the timing loops: all its
/// C and assembly) stays in SRAM as before. So every program that fits is built exactly as before. The chip's runtime adds
/// its part to such a build only: <see cref="HeaderFileName"/>, which its C files look for (<c>__has_include</c>), and the
/// code that maps the flash at start-up.
/// </para>
/// </summary>
public static class CodeInFlashRuntime
{
    /// <summary>The header a chip runtime adds to a build whose code runs from the flash, and its C files look for.</summary>
    public const string HeaderFileName = "chipsharp_code_in_flash.h";

    /// <summary>
    /// The key of <see cref="Exception.Data"/> the toolchain sets on the error of a link that failed because the program does
    /// not fit in the target's memory regions.
    /// </summary>
    public const string DoesNotFit = "ChipSharp.DoesNotFit";

    /// <summary>"link.flash.use" of a build whose code runs from the flash.</summary>
    public const string Always = "always";

    /// <summary>True when <paramref name="target"/> can run code from its flash: its file has "link.flash".</summary>
    public static bool Available(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Settings["link"]?["flash"] is JsonObject;
    }

    /// <summary>True when a build for <paramref name="target"/> puts the program's code in the flash ("link.flash.use" "always").</summary>
    public static bool IsOn(TargetDescription target) =>
        Available(target) && string.Equals(target.Setting("link.flash.use"), Always, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="target"/> with its program's code in the flash: a copy whose "link.flash.use" is "always" (the target
    /// itself when it is so already).
    /// </summary>
    /// <exception cref="ChipSharpException">The target has no "link.flash".</exception>
    public static TargetDescription On(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Available(target))
        {
            throw new ChipSharpException($"Target '{target.Name}' cannot run code from its flash: it has no 'link.flash'.");
        }

        if (IsOn(target))
        {
            return target;
        }

        var settings = target.Settings.DeepClone().AsObject();
        settings["link"]!["flash"]!["use"] = Always;
        return new TargetDescription
        {
            Name = target.Name,
            InheritanceChain = target.InheritanceChain,
            Backend = target.Backend,
            Toolchain = target.Toolchain,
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
