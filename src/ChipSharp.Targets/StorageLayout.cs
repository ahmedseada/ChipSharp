using ChipSharp.Abstractions;

namespace ChipSharp.Targets;

/// <summary>
/// Where a target's storage area is (ChipSharp.Hardware.Storage), from its file: the capability <c>"storage": true</c>
/// and the setting <c>"storage"</c>:
/// <code>
/// "storage": { "memory": "flash", "erase": 4096, "write": 1 }
/// </code>
/// <list type="bullet">
/// <item><c>"memory"</c>: the memory region the area is in. The code region ("link.code": the flash the program is in):
/// the area is the flash after the program, from the first erase unit it leaves free (no lower than <c>"from"</c>, when
/// given) to the region's end (or <c>"to"</c>); the linker script gives a program that uses Storage the two addresses
/// (<see cref="StartSymbol"/>, <see cref="EndSymbol"/>). Another region (the data EEPROM, <c>"eeprom"</c>): all of it.
/// <see cref="EspFlash"/>: the SPI flash an ESP32's ROM loads the image from, which is not in the address map: the flash
/// after the image to the board's "esp.flashSize", which the runtime finds from the image's own header. The ESP8266's is
/// the same, to its "esp8266.flashSize": its code runs from the flash's map, and the linker script gives the area's start
/// (<see cref="StartSymbol"/>, the first erase unit after the code, an address in that map).</item>
/// <item><c>"erase"</c> and <c>"write"</c>: the bytes an erase and a write work in, powers of two (1 and 1 for an
/// EEPROM).</item>
/// <item><c>"from"</c>: the lowest address the area may start at (the STM32F411's first 128 KB sector, 0x08020000: its
/// lower sectors are smaller, and the program keeps them); <c>"to"</c>: the area's end when it is not the region's (the
/// nRF52840's 0xF4000: the bootloader's own flash is above, the region for code ends below at 0xEA000).</item>
/// </list>
/// </summary>
/// <param name="Memory">The memory region the area is in, or <see cref="EspFlash"/>.</param>
/// <param name="EraseSize">The bytes an erase works in.</param>
/// <param name="WriteSize">The bytes a write works in.</param>
/// <param name="From">The lowest address the area may start at; null for the region's start.</param>
/// <param name="To">The address the area ends at; null for the region's end.</param>
public sealed record StorageLayout(string Memory, ulong EraseSize, ulong WriteSize, ulong? From, ulong? To)
{
    /// <summary>The "memory" of the ESP32 family's area: the SPI flash after the image, to "esp.flashSize".</summary>
    public const string EspFlash = "espFlash";

    /// <summary>The linker script's symbol at the area's first byte, for a program that uses Storage.</summary>
    public const string StartSymbol = "__chipsharp_storage_start";

    /// <summary>The linker script's symbol one past the area's last byte.</summary>
    public const string EndSymbol = "__chipsharp_storage_end";

    /// <summary>True when the area is the flash after the program (its memory is the code region).</summary>
    public bool AfterProgram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Memory == target.Setting("link.code");
    }

    /// <summary>
    /// The layout of <paramref name="target"/>'s area; null when it has none (no <c>"storage": true</c>).
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is missing or wrong.</exception>
    public static StorageLayout? Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.HasCapability("storage"))
        {
            return null;
        }

        var memory = target.Setting("storage.memory") ?? throw Wrong(target, "storage.memory",
            "is missing: name the memory region of the area (\"flash\", \"eeprom\") or \"espFlash\"");
        if (memory != EspFlash && !target.Memory.ContainsKey(memory))
        {
            throw Wrong(target, "storage.memory", $"is \"{memory}\", which is not one of its memory regions " +
                $"({string.Join(", ", target.Memory.Keys)}) nor \"{EspFlash}\"");
        }

        var layout = new StorageLayout(memory, PowerOfTwo(target, "storage.erase"), PowerOfTwo(target, "storage.write"),
            Address(target, "storage.from"), Address(target, "storage.to"));
        return layout.WriteSize <= layout.EraseSize
            ? layout
            : throw Wrong(target, "storage.write", "is more than \"storage.erase\": a write works in part of an erase unit");
    }

    private static ulong PowerOfTwo(TargetDescription target, string key)
    {
        var size = Address(target, key) ?? throw Wrong(target, key, "is missing: write the bytes it works in, e.g. 4096");
        return size != 0 && (size & (size - 1)) == 0 ? size : throw Wrong(target, key, $"is {size}, not a power of two");
    }

    private static ulong? Address(TargetDescription target, string key)
    {
        var text = target.Setting(key);
        try
        {
            return text is null ? null : SizeParser.Parse(text);
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw Wrong(target, key, $"is \"{text}\"; write it like 4096, 4K or 0x08020000");
        }
    }

    private static ChipSharpException Wrong(TargetDescription target, string key, string what) =>
        new($"Target '{target.Name}': '{key}' {what}.");
}
