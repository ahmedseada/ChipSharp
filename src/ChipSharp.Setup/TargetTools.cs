using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Setup;

/// <summary>
/// The tools a target needs, its file's "tools" (inherited as the other settings are: the architecture names the build's,
/// the chip or the board adds its flasher's), each a tool id of setup/tools.json:
/// <code>
/// "tools": { "build": ["zig"], "flash": ["avrdude"], "emulate": ["node"],
///            "drivers": ["CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver, which Windows Update installs"] }
/// </code>
/// "emulate" are the emulators' (<c>chipsharp setup --with-emulators</c>); "wifi" are what a program that uses Wifi builds
/// with on a board whose chip file has an "espIdf" block (ESP-IDF and its tools: src/ChipSharp.Abstractions/EspIdfBuild.cs;
/// <c>chipsharp setup --with-wifi</c>); "fallback" are the outside tools a board's own flasher replaced, which
/// <c>chipsharp flash --flasher &lt;tool&gt;</c> runs instead (probe-rs for a board whose flasher is ChipSharp's own
/// "stlink"; <c>chipsharp setup --with-fallback</c>); "drivers" are hints, as setup installs no driver: a "USB vvvv:pppp"
/// in one lets <c>chipsharp setup --check</c> look for a driver of that device.
/// </summary>
/// <param name="Build">What <c>chipsharp build</c> runs (LLVM, Zig, esp-clang, SDCC).</param>
/// <param name="Flash">What <c>chipsharp flash</c> runs (avrdude, esptool, probe-rs, ...); none for a copy onto a drive.</param>
/// <param name="Emulate">What runs the target's programs off the board (Arduino's AVR core's bootloaders, the RP2350's boot ROM, QEMU, Renode).</param>
/// <param name="Drivers">The drivers the board's USB devices need, as hints.</param>
public sealed record TargetTools(IReadOnlyList<string> Build, IReadOnlyList<string> Flash, IReadOnlyList<string> Emulate,
    IReadOnlyList<string> Drivers)
{
    /// <summary>What a program that uses Wifi builds with (ESP-IDF, its GCC, CMake, Ninja, its Python): <c>--with-wifi</c>.</summary>
    public IReadOnlyList<string> Wifi { get; init; } = [];

    /// <summary>
    /// The outside tools the board's own flasher replaced, which <c>chipsharp flash --flasher &lt;tool&gt;</c> runs instead
    /// (each tool's id is its flasher's name): <c>--with-fallback</c>.
    /// </summary>
    public IReadOnlyList<string> Fallback { get; init; } = [];

    /// <summary>The target's "tools"; empty lists for what it does not say.</summary>
    public static TargetTools Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        ChipSharpException Error(string message) => new($"Target '{target.Name}': {message}");

        if (target.Settings["tools"] is not { } node)
        {
            return new TargetTools([], [], [], []);
        }

        if (node is not JsonObject tools)
        {
            throw Error("\"tools\" must be an object: { \"build\": [...], \"flash\": [...], \"emulate\": [...], \"fallback\": [...], \"drivers\": [...] }.");
        }

        foreach (var (key, _) in tools)
        {
            if (key is not ("build" or "flash" or "emulate" or "wifi" or "fallback" or "drivers"))
            {
                throw Error($"\"tools.{key}\" is none of \"build\", \"flash\", \"emulate\", \"wifi\", \"fallback\" and \"drivers\".");
            }
        }

        List<string> List(string key)
        {
            if (tools[key] is not { } list)
            {
                return [];
            }

            if (list is not JsonArray items || items.Any(item => item is not JsonValue v || !v.TryGetValue(out string? s)
                    || string.IsNullOrWhiteSpace(s)))
            {
                throw Error($"\"tools.{key}\" must be a list of texts, e.g. [\"llvm\"].");
            }

            return [.. items.Select(item => item!.GetValue<string>().Trim())];
        }

        return new TargetTools(List("build"), List("flash"), List("emulate"), List("drivers"))
        {
            Wifi = List("wifi"),
            Fallback = List("fallback"),
        };
    }

    /// <summary>The tools to install, in order (build, flash, then the emulators'), each once.</summary>
    public IReadOnlyList<string> Needed(bool withEmulators) => Needed(withEmulators, withWifi: false);

    /// <summary>The tools to install, in order (build, the Wi-Fi build's, flash, then the emulators'), each once.</summary>
    public IReadOnlyList<string> Needed(bool withEmulators, bool withWifi) => Needed(withEmulators, withWifi, withFallback: false);

    /// <summary>
    /// The tools to install, in order (build, the Wi-Fi build's, flash, the fallback flashers', then the emulators'), each
    /// once.
    /// </summary>
    public IReadOnlyList<string> Needed(bool withEmulators, bool withWifi, bool withFallback) =>
        [.. Build.Concat(withWifi ? Wifi : []).Concat(Flash).Concat(withFallback ? Fallback : []).Concat(withEmulators ? Emulate : [])
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>What a tool is for here: "build", "wifi", "flash", "fallback" or "emulate" (the first that names it).</summary>
    public string Use(string id) =>
        Build.Contains(id, StringComparer.OrdinalIgnoreCase) ? "build"
        : Wifi.Contains(id, StringComparer.OrdinalIgnoreCase) ? "wifi"
        : Flash.Contains(id, StringComparer.OrdinalIgnoreCase) ? "flash"
        : Fallback.Contains(id, StringComparer.OrdinalIgnoreCase) ? "fallback"
        : "emulate";

    /// <summary>The tools and drivers of several targets together, each once, in the targets' order.</summary>
    public static TargetTools Union(IEnumerable<TargetTools> all)
    {
        ArgumentNullException.ThrowIfNull(all);

        var list = all.ToList();
        static List<string> Once(IEnumerable<string> items) => [.. items.Distinct(StringComparer.OrdinalIgnoreCase)];
        return new TargetTools(Once(list.SelectMany(t => t.Build)), Once(list.SelectMany(t => t.Flash)),
            Once(list.SelectMany(t => t.Emulate)), [.. list.SelectMany(t => t.Drivers).Distinct(StringComparer.Ordinal)])
        {
            Wifi = Once(list.SelectMany(t => t.Wifi)),
            Fallback = Once(list.SelectMany(t => t.Fallback)),
        };
    }
}
