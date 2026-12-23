using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// An ESP-IDF build that stopped because the app is bigger than its partition, said in plain words. ESP-IDF's build checks
/// the app against the partition table (components/partition_table/check_sizes.py, check_partition, run by the build's
/// app_check_size step) and stops with, in ESP-IDF v6.1.1:
/// <code>
/// Error: app partition is too small for binary chipsharp.bin size 0x194440:
///   - Part 'factory' 0/0 @ 0x10000 size 0x180000 (overflow 0x14440)
/// </code>
/// <see cref="Explain"/> finds those lines in the build's output and gives the sizes in KB, the target, what of ESP-IDF's
/// the program uses that takes room in the app (only what it uses), what to do, and the log's path.
/// </summary>
public static partial class EspIdfAppTooBig
{
    /// <summary>
    /// The parts of an ESP-IDF app that ChipSharp's features bring and that take most of its room, each with the classes
    /// that bring it, in the order the message names them: Wi-Fi's driver and its supplicant (Wifi, WifiAccessPoint and
    /// EspNow share it), Bluetooth LE's NimBLE and controller, OpenThread, Espressif's Zigbee stack, the Ethernet drivers,
    /// lwIP (Net's, beside any of them).
    /// </summary>
    private static readonly (EspIdfFeature[] Features, string Text)[] Parts =
    [
        ([EspIdfBuild.Wifi, EspIdfBuild.AccessPoint, EspIdfBuild.EspNow], "Wi-Fi's driver and its WPA supplicant ({0})"),
        ([EspIdfBuild.Ble], "Bluetooth LE's NimBLE and its controller ({0})"),
        ([EspIdfBuild.Thread], "OpenThread and the 802.15.4 radio's driver ({0})"),
        ([EspIdfBuild.Zigbee], "Espressif's Zigbee stack and the 802.15.4 radio's driver ({0})"),
        ([EspIdfBuild.Ethernet], "the Ethernet MAC's and PHY's drivers ({0})"),
        ([EspIdfBuild.Net], "lwIP, the TCP/IP stack ({0})"),
    ];

    /// <summary>
    /// The plain message for a build whose <paramref name="output"/> has ESP-IDF's size check's error; null for any other
    /// failure. <paramref name="target"/> is the build's target, whose features are the program's
    /// (<see cref="EspIdfBuild.FeaturesOf"/>); <paramref name="log"/> is the build's whole log.
    /// </summary>
    public static string? Explain(string output, TargetDescription target, string log)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(log);
        var match = TooSmall().Match(output.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!match.Success)
        {
            return null;
        }

        var app = long.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var partition = long.Parse(match.Groups["partition"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var features = EspIdfBuild.FeaturesOf(target);
        var uses = Parts
            .Select(part => (part.Text, Classes: part.Features.Where(features.Contains).SelectMany(f => f.HardwareClasses)
                .Select(name => name[(name.LastIndexOf('.') + 1)..]).Distinct().ToList()))
            .Where(part => part.Classes.Count > 0)
            .Select(part => string.Format(CultureInfo.InvariantCulture, part.Text, string.Join(", ", part.Classes)))
            .ToList();
        var takes = uses.Count == 0
            ? "The program's own code and constants take it. Make them smaller: big constant tables, or many generic types."
            : $"Most of it is what the program uses of ESP-IDF: {Join(uses)}. Leave out what the program does not need, " +
              "or make its own code and constants smaller.";
        return $"The program's ESP-IDF app is {Kb(app)}, {Kb(app - partition)} more than its {Kb(partition)} partition on " +
            $"'{target.Name}'. {takes} ESP-IDF's size check: \"{match.Groups["line"].Value.Trim()}\". The whole log: '{log}'.";
    }

    private static string Kb(long bytes) => (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";

    private static string Join(List<string> parts) =>
        parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];

    /// <summary>
    /// check_sizes.py's error and its first partition line: "Error: app partition is too small for binary X size 0x...:"
    /// (or "All app partitions are", or "1/2 app partitions are"), then "  - Part 'factory' 0/0 @ 0x10000 size 0x180000
    /// (overflow 0x14440)".
    /// </summary>
    [GeneratedRegex(@"Error: (?<line>(\S+ partition is|All \S+ partitions are|\d+/\d+ \S+ partitions are) too small for binary \S+ size 0x(?<size>[0-9a-fA-F]+)):\n\s*- Part '[^']*' \S+ @ 0x[0-9a-fA-F]+ size 0x(?<partition>[0-9a-fA-F]+) \(overflow 0x[0-9a-fA-F]+\)")]
    private static partial Regex TooSmall();
}
