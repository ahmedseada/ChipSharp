using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs are built with OpenThread on a chip whose IEEE 802.15.4 radio ChipSharp drives without its maker's SDK:
/// those that call ChipSharp.Hardware's ThreadNetwork, on a board whose file says what the port needs. Today the nRF52840
/// SuperMini, with its console on UARTE0 or on USB. No board of its own: <c>chipsharp build -t nrf52840-supermini</c> builds
/// OpenThread in when the program uses ThreadNetwork, and as before otherwise, as a program that uses Ble is linked for the
/// SoftDevice there (<see cref="SoftDeviceBuild"/>). The switch is the build's, after the program is translated
/// (src/ChipSharp.Build/ChipSharpBuilder.cs), so every other program is built from exactly the settings it had.
/// <para>
/// The target files say it in their <c>"thread"</c> entries (the board's merged key by key into the chip's):
/// <code>
/// chip:  "thread": { "settings": "0xF0000", "eventPriority": 6, "heap": "192K" }
/// board: "thread": { "clock": "crystal" }
/// </code>
/// <c>"settings"</c> is where the flash begins that OpenThread keeps the network in, up to where Storage's area ended
/// (<c>"storage.to"</c>), which ends there instead; <c>"eventPriority"</c> the level ChipSharp's own interrupts have, above
/// OpenThread's loop, which has the lowest for itself; <c>"heap"</c> the heap's budget beside OpenThread's memory;
/// <c>"clock"</c> says that the board has the 32.768 kHz crystal the radio's times are counted on ("crystal": the only one the
/// port knows), without which there is no Thread on it.
/// </para>
/// </summary>
public static class ThreadBuild
{
    /// <summary>The key of the target files' entries (<c>"thread"</c>), and the capability the switch turns on.</summary>
    public const string Key = "thread";

    /// <summary>The setting the switch gives the target's copy for the ARMv7-M runtime: the level of its interrupts.</summary>
    public const string EventPrioritySetting = "eventPriority";

    /// <summary>What the TIR names of ThreadNetwork's runtime functions start with (ChipSharp.Runtime.ThreadCreate, ...).</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.Thread";

    /// <summary>
    /// True when <paramref name="target"/>'s chip is one the port is for (its file has the <c>"thread"</c> entries), whether or
    /// not the board has what the port needs (<see cref="Available"/>).
    /// </summary>
    public static bool HasPort(TargetDescription target) => Text(target, "settings") is not null;

    /// <summary>
    /// True when a program that uses ThreadNetwork is built with OpenThread on <paramref name="target"/>: its chip has the port
    /// and its board the crystal. False for a target that is such a build already.
    /// </summary>
    public static bool Available(TargetDescription target) => HasPort(target) && Text(target, "clock") == "crystal" && !IsOn(target);

    /// <summary>True when <paramref name="target"/> is a build with OpenThread (<see cref="On"/>).</summary>
    public static bool IsOn(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.HasCapability(Key) && HasPort(target);
    }

    /// <summary>True when <paramref name="module"/> calls a function of ThreadNetwork's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// <paramref name="target"/> as a program that uses ThreadNetwork is built for it: a copy with the capability "thread",
    /// what of OpenThread the program needs (<paramref name="parts"/>, which <see cref="Parts"/> reads), the heap of
    /// <c>"thread.heap"</c> where the target has one, ChipSharp's interrupts at <c>"thread.eventPriority"</c>, Storage's area up
    /// to <c>"thread.settings"</c> and, for the linker, where OpenThread's settings are. Its name stays, so the outputs stay in
    /// the board's folder.
    /// </summary>
    /// <exception cref="ChipSharpException">The target is not one (<see cref="Available"/>), or its settings are not well formed.</exception>
    public static TargetDescription On(TargetDescription target, EspIdfThread parts)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(parts);
        if (!Available(target))
        {
            throw new ChipSharpException($"Target '{target.Name}' cannot build a program with OpenThread: its files do not say " +
                $"what the port needs ('{Key}.settings', '{Key}.clock').");
        }

        var (from, to) = Settings(target);
        if (Text(target, "eventPriority") is not { } level || !int.TryParse(level, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            throw Wrong(target, "eventPriority", "is the priority level of ChipSharp's interrupts beside OpenThread, a number");
        }

        var settings = target.Settings.DeepClone().AsObject();
        settings[EventPrioritySetting] = level;
        var block = settings[Key]!.AsObject();
        block["router"] = parts.Router ? "true" : "false";
        block["codes"] = parts.Codes ? "true" : "false";
        block["adds"] = parts.Adds ? "true" : "false";
        settings["storage"]!["to"] = Hex(from);
        if (settings["link"] is not JsonObject link || link["flags"] is not JsonArray flags)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.flags' is missing, which '{Key}' adds to.");
        }

        // ot-nrf528xx's own names of its settings' area (src/src/flash_nosd.c), which its linker script gives it
        flags.Add($"--defsym=__start_ot_flash_data={Hex(from)}");
        flags.Add($"--defsym=__stop_ot_flash_data={Hex(to)}");
        if (settings["capabilities"] is not JsonObject capabilities)
        {
            capabilities = [];
            settings["capabilities"] = capabilities;
        }

        capabilities[Key] = true;
        var values = new Dictionary<string, string>(target.Capabilities, StringComparer.OrdinalIgnoreCase) { [Key] = "true" };
        var heap = target.HeapSize;
        if (heap is not null)
        {
            heap = Bytes(target, "heap");
            capabilities["heap"] = JsonValue.Create(heap.Value);
            values["heap"] = heap.Value.ToString(CultureInfo.InvariantCulture);
        }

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
            Capabilities = values,
            HeapSize = heap,
            StackSize = target.StackSize,
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }

    /// <summary>What of OpenThread <paramref name="target"/>'s copy (<see cref="On"/>) was made for.</summary>
    public static EspIdfThread Parts(TargetDescription target) =>
        new(Text(target, "router") is not "false", Text(target, "codes") is not "false",
            Text(target, "adds") is not "false");

    /// <summary>
    /// The flash OpenThread keeps its settings in: from <c>"thread.settings"</c> to the end of the target's Storage area
    /// (<c>"storage.to"</c>), an even number of its erase units, as OpenThread moves its settings from one half to the other.
    /// </summary>
    /// <exception cref="ChipSharpException">They are missing, or are not such a piece of flash.</exception>
    public static (ulong From, ulong To) Settings(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var from = Address(Text(target, "settings"));
        var to = Address(target.Setting("storage.to"));
        return from is { } start && to is { } end && Address(target.Setting("storage.erase")) is { } erase and > 0
            && start < end && (end - start) % (2 * erase) == 0 && start % erase == 0
                ? (start, end)
                : throw Wrong(target, "settings", "is the address where OpenThread's settings begin in the flash, an even number of " +
                    "erase units ('storage.erase') before the end of Storage's area ('storage.to')");
    }

    private static ulong Bytes(TargetDescription target, string key)
    {
        var text = Text(target, key) ?? "";
        var kilo = text.EndsWith('K');
        return ulong.TryParse(kilo ? text[..^1] : text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size > 0
            ? kilo ? size * 1024 : size
            : throw Wrong(target, key, "is the heap's size in a program that uses ThreadNetwork, e.g. \"192K\"");
    }

    private static ChipSharpException Wrong(TargetDescription target, string key, string what) =>
        new($"Target '{target.Name}': '{Key}.{key}' {what}.");

    private static string Hex(ulong address) => $"0x{address:X}";

    private static ulong? Address(string? text) =>
        text is null ? null
        : text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? hex : null
            : ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? Text(TargetDescription target, string key)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Setting($"{Key}.{key}") is { Length: > 0 } text ? text : null;
    }
}
