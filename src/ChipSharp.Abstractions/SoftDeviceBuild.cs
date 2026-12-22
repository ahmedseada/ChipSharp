using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// Which programs are linked for a SoftDevice that the board keeps below the program (Bluetooth LE step 3, the BLE study
/// of 2026-12-20, route N1 and the owner's decision D6): those that call ChipSharp.Hardware's Ble or BleSerial, on a
/// target whose file says which SoftDevice ChipSharp's port needs and that the board has it. Today the nRF52840 SuperMini,
/// whose Adafruit UF2 bootloader keeps Nordic's MBR at 0x0 and the SoftDevice S140 6.1.1 at 0x1000-0x26000. No board of its
/// own: <c>chipsharp build -t nrf52840-supermini</c> links for the SoftDevice when the program uses Ble, and as before
/// otherwise, as a program that uses Wifi on the ESP32-S3 is built with ESP-IDF (<see cref="EspIdfBuild"/>). The switch is
/// the build's, after the program is translated (src/ChipSharp.Build/ChipSharpBuilder.cs), so every other program is built
/// from exactly the settings it had.
/// <para>
/// The target files say it in their <c>"ble"</c> entries (the board's merged key by key into the chip's):
/// <code>
/// chip:  "ble": { "radio": "...", "roles": ["beacon", "peripheral", "serial"], "softDeviceNeeded": "S140 6.1.1", "ramStart": "0x20003000" }
/// board: "ble": { "softDevice": "S140 6.1.1" }
/// </code>
/// <c>"roles"</c> is what ChipSharp drives on the radio so far (<see cref="Roles"/>: chipsharp check lets those members
/// through); <c>"softDeviceNeeded"</c> the SoftDevice the chip's port is written for, as Adafruit's bootloader names it in
/// INFO_UF2.TXT ("SoftDevice: S140 6.1.1"); <c>"softDevice"</c> the one the board has (none on a bare chip programmed
/// through SWD); <c>"ramStart"</c> where the program's RAM starts in such a build: below it is the SoftDevice's
/// (APP_RAM_BASE, which sd_ble_enable checks for the settings it is given: S140 SoftDevice Specification, "Memory resource
/// requirements"; ble.h, sd_ble_enable).
/// </para>
/// <para>
/// What the switch makes of the target (<see cref="On"/>): the capability "ble" true, so the chip's runtime adds the shared
/// core (chipsharp_ble.c) and its SoftDevice port, its start-up's check of the SoftDevice and the rest of what such a build
/// differs in (src/ChipSharp.Runtime.Nrf52840/Nrf52840Runtime.cs); the data region from "ramStart" to its end as before
/// (the stack stays at the RAM's end), the heap smaller by what the SoftDevice keeps.
/// </para>
/// </summary>
public static class SoftDeviceBuild
{
    /// <summary>The key of the target files' entries (<c>"ble"</c>), and the capability the switch turns on.</summary>
    public const string Key = "ble";

    /// <summary>What the TIR names of Ble's and BleSerial's runtime functions start with (ChipSharp.Runtime.BleAdvertise, ...).</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.Ble";

    /// <summary>
    /// The roles a target's <c>"ble.roles"</c> may name, each with the members of ChipSharp.Hardware it lets through
    /// (class name, then method names: a property's getter as IL names it). "beacon" (step 3: Ble.Advertise and Ble.Stop),
    /// "peripheral" (step 4: the GATT peripheral, Ble.Characteristic in each of its forms, Start, Stop, IsConnected,
    /// Write, Read and IsSubscribed) and "serial" (step 6: BleSerial, the Nordic UART Service, every member).
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<(string Class, string Member)>> RoleMembers { get; } =
        new Dictionary<string, IReadOnlyList<(string Class, string Member)>>(StringComparer.Ordinal)
        {
            ["beacon"] = [("ChipSharp.Hardware.Ble", "Advertise"), ("ChipSharp.Hardware.Ble", "Stop")],
            ["peripheral"] =
            [
                ("ChipSharp.Hardware.Ble", "Characteristic"), ("ChipSharp.Hardware.Ble", "Start"),
                ("ChipSharp.Hardware.Ble", "Stop"), ("ChipSharp.Hardware.Ble", "get_IsConnected"),
                ("ChipSharp.Hardware.Ble", "Write"), ("ChipSharp.Hardware.Ble", "Read"),
                ("ChipSharp.Hardware.Ble", "IsSubscribed"),
            ],
            ["serial"] =
            [
                ("ChipSharp.Hardware.BleSerial", "Open"), ("ChipSharp.Hardware.BleSerial", "Write"),
                ("ChipSharp.Hardware.BleSerial", "WriteByte"), ("ChipSharp.Hardware.BleSerial", "Read"),
                ("ChipSharp.Hardware.BleSerial", "ReadByte"), ("ChipSharp.Hardware.BleSerial", "Available"),
                ("ChipSharp.Hardware.BleSerial", "Flush"), ("ChipSharp.Hardware.BleSerial", "Connected"),
            ],
        };

    /// <summary>
    /// The roles <paramref name="target"/>'s <c>"ble.roles"</c> names: none when it names none (the radio is not driven, or
    /// the target has no "ble" entries).
    /// </summary>
    /// <exception cref="ChipSharpException">It is not a list of the roles in <see cref="RoleMembers"/>.</exception>
    public static IReadOnlyList<string> Roles(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings[Key] is not JsonObject ble || ble["roles"] is null)
        {
            return [];
        }

        if (ble["roles"] is not JsonArray roles || roles.Any(role => role is not JsonValue value
                || !value.TryGetValue(out string? name) || !RoleMembers.ContainsKey(name)))
        {
            throw new ChipSharpException($"Target '{target.Name}': '{Key}.roles' must list what ChipSharp drives on the " +
                $"radio, of {string.Join(", ", RoleMembers.Keys.Select(role => $"\"{role}\""))}, e.g. [\"beacon\"].");
        }

        return [.. roles.Select(role => role!.GetValue<string>())];
    }

    /// <summary>The SoftDevice the chip's port is written for (<c>"ble.softDeviceNeeded"</c>, e.g. "S140 6.1.1"); null for none.</summary>
    public static string? Needed(TargetDescription target) => Text(target, "softDeviceNeeded");

    /// <summary>The SoftDevice the board keeps in its flash (<c>"ble.softDevice"</c>); null when its file names none.</summary>
    public static string? Present(TargetDescription target) => Text(target, "softDevice");

    /// <summary>
    /// True when a program that uses Ble is linked for the SoftDevice on <paramref name="target"/>: its file names the
    /// roles ChipSharp drives and the SoftDevice the port needs, and the board has that one. Its console may be the
    /// chip's USB port (the board "nrf52840-supermini-usb"): POWER's USB events then come through the SoftDevice
    /// (Bluetooth LE step 5). False for a target that is such a build already.
    /// </summary>
    public static bool Available(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return !IsOn(target) && Roles(target).Count > 0 && Needed(target) is { } needed
            && string.Equals(Present(target), needed, StringComparison.Ordinal);
    }

    /// <summary>True when <paramref name="target"/> is a build for the SoftDevice (<see cref="On"/>): it has the capability and a SoftDevice to need.</summary>
    public static bool IsOn(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.HasCapability(Key) && Needed(target) is not null;
    }

    /// <summary>True when <paramref name="module"/> calls a function of Ble's or BleSerial's.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// Where the program's RAM starts in a build for the SoftDevice: <c>"ble.ramStart"</c>, inside the data region
    /// (<c>"link.data"</c>), above its origin, a multiple of 4.
    /// </summary>
    /// <exception cref="ChipSharpException">It is missing, not an address, or not inside the data region.</exception>
    public static ulong RamStart(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = Text(target, "ramStart") ?? throw new ChipSharpException($"Target '{target.Name}': '{Key}.ramStart' is " +
            "missing: where the program's RAM starts in a program that uses Bluetooth LE (below it is the SoftDevice's), " +
            "e.g. \"0x20003000\".");
        var (name, region) = DataRegion(target);
        if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || !ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var start)
            || start <= region.Origin || start >= region.End || start % 4 != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': '{Key}.ramStart' is \"{text}\"; it is an address in hex, " +
                $"a multiple of 4, inside the data region {name} (0x{region.Origin:X8}-0x{region.End:X8}) and above its start.");
        }

        return start;
    }

    /// <summary>
    /// <paramref name="target"/> as a program that uses Ble is linked for it: a copy with the capability "ble" true, its
    /// data region (<c>"link.data"</c>, the nRF52840's "ram") from <see cref="RamStart"/> to its end as before, and a heap
    /// (for a target with one) smaller by the bytes the region lost, so that the variables keep their room. Its name stays,
    /// so the outputs stay in the board's folder. The target itself when it is so already.
    /// </summary>
    /// <exception cref="ChipSharpException">The target is not one (<see cref="Available"/>), or its settings are not well formed.</exception>
    public static TargetDescription On(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (IsOn(target))
        {
            return target;
        }

        if (!Available(target))
        {
            throw new ChipSharpException($"Target '{target.Name}' cannot link a program for a SoftDevice: its file names " +
                $"none it has, or no role ChipSharp drives ('{Key}.roles', '{Key}.softDeviceNeeded', '{Key}.softDevice').");
        }

        var start = RamStart(target);
        var (name, region) = DataRegion(target);
        var kept = start - region.Origin;
        var memory = new Dictionary<string, MemoryRegion>(target.Memory, StringComparer.Ordinal)
        {
            [name] = new MemoryRegion(start, region.End - start),
        };

        var settings = target.Settings.DeepClone().AsObject();
        if (settings["memory"]?[name] is JsonObject ram)
        {
            ram["origin"] = $"0x{start:x}";
            ram["size"] = $"0x{region.End - start:x}";
        }

        if (settings["capabilities"] is not JsonObject capabilities)
        {
            capabilities = [];
            settings["capabilities"] = capabilities;
        }

        capabilities[Key] = true;
        var values = new Dictionary<string, string>(target.Capabilities, StringComparer.OrdinalIgnoreCase) { [Key] = "true" };
        ulong? heap = null;
        if (target.HeapSize is { } size)
        {
            if (size <= kept)
            {
                throw new ChipSharpException($"Target '{target.Name}': a heap of {size} bytes does not fit beside the " +
                    $"{kept} bytes of RAM the SoftDevice keeps below '{Key}.ramStart'.");
            }

            heap = size - kept;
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
            Memory = memory,
            Pins = target.Pins,
            Capabilities = values,
            HeapSize = heap,
            StackSize = target.StackSize,
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }

    /// <summary>The data region (<c>"link.data"</c>) and its name.</summary>
    private static (string Name, MemoryRegion Region) DataRegion(TargetDescription target)
    {
        var name = target.Setting("link.data") ?? "ram";
        return target.Memory.TryGetValue(name, out var region)
            ? (name, region)
            : throw new ChipSharpException($"Target '{target.Name}': its data region '{name}' (link.data) is not one of its " +
                "memory regions.");
    }

    private static string? Text(TargetDescription target, string key)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Settings[Key] is JsonObject ble && ble[key] is JsonValue value && value.TryGetValue(out string? text)
            && text.Length > 0
                ? text
                : null;
    }
}
