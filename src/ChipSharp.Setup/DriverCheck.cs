using System.Text.RegularExpressions;

namespace ChipSharp.Setup;

/// <summary>
/// What Windows can tell of a driver hint (a target's "tools.drivers"): for each "USB vvvv:pppp" in it, whether a driver
/// package that names that device is installed, which is an oem*.inf in %SystemRoot%\INF (a driver Windows Update, a
/// vendor's installer or Zadig installed). Offline, read-only, and best effort: a device whose driver is Windows' own
/// (usbser, WinUSB through its descriptors) has no such file, and a hint with no USB id is not checked.
/// </summary>
public sealed partial class DriverCheck
{
    private readonly string? _infFolder;
    private List<(string Path, string Text)>? _infs;

    /// <param name="infFolder">The folder of the installed driver packages; null for Windows' own (%SystemRoot%\INF), none elsewhere.</param>
    public DriverCheck(string? infFolder = null)
    {
        _infFolder = infFolder ?? (OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF")
            : null);
    }

    /// <summary>The USB ids in a hint: "1a86:7523" for "CH340 USB-serial, USB 1a86:7523: ...".</summary>
    public static IReadOnlyList<(string Vendor, string Product)> UsbIds(string hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        return [.. UsbId().Matches(hint).Select(match => (match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value.ToUpperInvariant()))];
    }

    /// <summary>
    /// "a driver is installed (C:\Windows\INF\oem65.inf)", "no driver for USB 1a86:7523 is installed yet", or null when
    /// it cannot tell (no USB id in the hint, or not Windows).
    /// </summary>
    public string? Check(string hint)
    {
        var ids = UsbIds(hint);
        if (ids.Count == 0 || _infFolder is null || !Directory.Exists(_infFolder))
        {
            return null;
        }

        foreach (var (vendor, product) in ids)
        {
            var key = $"VID_{vendor}&PID_{product}";
            if (Infs().FirstOrDefault(inf => inf.Text.Contains(key, StringComparison.OrdinalIgnoreCase)) is { Path: { } path })
            {
                return $"a driver is installed ({path})";
            }
        }

        return $"no driver for USB {string.Join(" or ", ids.Select(id => $"{id.Vendor}:{id.Product}".ToLowerInvariant()))} " +
            "is installed yet";
    }

    private List<(string Path, string Text)> Infs()
    {
        if (_infs is null)
        {
            _infs = [];
            try
            {
                foreach (var file in Directory.EnumerateFiles(_infFolder!, "oem*.inf").Order(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        _infs.Add((file, File.ReadAllText(file)));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // one that cannot be read is not counted
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be listed: nothing is found
            }
        }

        return _infs;
    }

    [GeneratedRegex(@"\bUSB ([0-9A-Fa-f]{4}):([0-9A-Fa-f]{4})\b")]
    private static partial Regex UsbId();
}
