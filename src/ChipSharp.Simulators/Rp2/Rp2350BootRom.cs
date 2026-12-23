// ChipSharp's own (W6e P4): where chipsim rp2350 finds the RP2350's boot ROM. rp2350js runs Raspberry Pi's A2 boot ROM,
// bootrom-combined.bin of the release A2 of github.com/raspberrypi/pico-bootrom-rp2350, which it embeds
// (src/bootroms/bootrom-rp2350-a2.ts); ChipSharp does not include it (setup/tools.json's "rp2350-bootrom" says why), so
// chipsim takes it from a file: the one CHIPSHARP_RP2350_BOOTROM names, else the one chipsharp setup's tools folder has.

using System.Globalization;
using System.Security.Cryptography;
using ChipSharp.Abstractions;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// The RP2350's boot ROM as chipsim rp2350 runs it: the file <see cref="Variable"/> names (or the folder with
/// <see cref="FileName"/> in it), else the tool <see cref="ToolId"/> in chipsharp setup's tools folder
/// (<see cref="InstalledTools"/>: &lt;root&gt;/rp2350-bootrom-&lt;version&gt;/bootrom-combined.bin); checked by its SHA-256, which
/// is that of rp2350js's embedded copy, so that the port runs the bytes rp2350js runs.
/// </summary>
public static class Rp2350BootRom
{
    /// <summary>The environment variable that names the boot ROM's file.</summary>
    public const string Variable = "CHIPSHARP_RP2350_BOOTROM";

    /// <summary>Its id in setup/tools.json.</summary>
    public const string ToolId = "rp2350-bootrom";

    /// <summary>The release asset's name, and the file's in the tool's folder.</summary>
    public const string FileName = "bootrom-combined.bin";

    /// <summary>Its length: the RP2350's 32 KB of boot ROM.</summary>
    public const int Size = 32768;

    /// <summary>
    /// The SHA-256 of rp2350js's embedded A2 image (src/bootroms/bootrom-rp2350-a2.ts at the commit tools/rp2350-sim/setup.mjs
    /// pins: 8192 little-endian words, whose SHA-1 is its header's, 73d193dceddbd82d2235ef42d9173de8d353e703), as
    /// setup/tools.json pins it.
    /// </summary>
    public const string Sha256 = "196c503fbb17b2ad21a1f496574786af698f9376af9a5f79e5e75293c9e12191";

    /// <summary>
    /// The boot ROM's bytes, read through <paramref name="environment"/>'s variables; null, with why in
    /// <paramref name="error"/> (a whole message, naming <see cref="Variable"/>), when it is not there or not that file.
    /// </summary>
    public static byte[]? Load(Func<string, string?> environment, out string? error)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // what fetches it: setup, for the RP2350 boards with --with-emulators (targets/chip/rp2350.json)
        const string Fetch = "or let chipsharp setup -t rp2350-zero --with-emulators fetch it (chipsim takes setup's copy when " +
            $"{Variable} is not set)";
        var wanted = $"Raspberry Pi's RP2350 boot ROM (the asset {FileName} of the release A2 of pico-bootrom-rp2350)";
        string path;
        string where;
        if (environment(Variable) is { } set && !string.IsNullOrWhiteSpace(set))
        {
            var full = Path.GetFullPath(set.Trim().Trim('"'));
            path = Directory.Exists(full) ? Path.Combine(full, FileName) : full;
            where = $"named by {Variable}";
            if (!File.Exists(path))
            {
                error = $"chipsim's RP2350 simulator runs {wanted}, and '{path}' ({where}) is not there. Set {Variable} to " +
                    $"that file ({Size} bytes), {Fetch}.";
                return null;
            }
        }
        else if (InstalledTools.Find(ToolId, environment) is { } tool)
        {
            path = tool.Program;
            where = "in chipsharp setup's tools folder";
        }
        else
        {
            var place = InstalledTools.Place(ToolId, environment) is { } inTools ? $", nor is it in {inTools}" : "";
            error = $"chipsim's RP2350 simulator runs {wanted}, which ChipSharp does not include: {Variable} is not set" +
                $"{place}. Set {Variable} to that file ({Size} bytes), {Fetch}.";
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = $"chipsim's RP2350 simulator runs {wanted}, and '{path}' ({where}) cannot be read: {e.Message} Set " +
                $"{Variable} to that file, {Fetch}.";
            return null;
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (sha256 != Sha256)
        {
            error = $"chipsim's RP2350 simulator runs {wanted}, and '{path}' ({where}) is not that file: it is " +
                $"{bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes with the SHA-256 {sha256}, where the boot ROM is {Size} bytes " +
                $"with the SHA-256 {Sha256}. " +
                $"Set {Variable} to that file, {Fetch}.";
            return null;
        }

        error = null;
        return bytes;
    }
}
