using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChipSharp.Abstractions;

/// <summary>
/// The line a build prints when a compiler it ran is not the version <c>chipsharp setup</c> pins (setup/tools.json, next to
/// chipsharp.exe): one found through its CHIPSHARP_* variable, on the PATH or in its usual folder, which come before
/// setup's own in every search (an order kept on purpose: it is how a person picks another copy). The line names the
/// program, its version, how it was found and what makes setup's own be used. Setup's own copy, a copy of the pinned
/// version anywhere, and a tool setup does not pin print nothing; the version is read (the program run once, its version
/// option) only when the program is not setup's own.
/// </summary>
public static partial class ToolNotice
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(5);
    private static readonly Lazy<JsonElement?> Pinned = new(ReadManifest);

    /// <summary>
    /// The line for <paramref name="program"/>, the tool <paramref name="id"/> of setup/tools.json (named
    /// <paramref name="name"/> in the line), whose own variable is <paramref name="variable"/>; null when it is setup's
    /// own, or of the pinned version, or the tool is not pinned. <paramref name="versionArguments"/> make it print its
    /// version ("--version"; Zig's "version").
    /// </summary>
    public static string? For(string name, string id, string program, string? variable, Func<string, string?> environment,
        params string[] versionArguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(environment);
        if (InstalledTools.Root(environment) is { } root && Inside(program, root))
        {
            return null;
        }

        if (PinnedVersion(id) is not { } pinned)
        {
            return null;
        }

        var said = Version(program, versionArguments);
        if (said is not null && said.Contains(pinned, StringComparison.Ordinal))
        {
            return null;
        }

        var version = said is null ? "its version not read" : VersionText().Match(said) is { Success: true } match ? match.Value : said;
        var folder = Path.GetDirectoryName(program) ?? program;
        var (how, remedy) = variable is not null && !string.IsNullOrWhiteSpace(environment(variable))
            ? ($"set by {variable}", $"unset {variable}")
            : OnPath(folder, environment)
                ? ("found on the PATH", "take its folder off the PATH")
                : ($"found in {folder}", "move it away");
        var setup = InstalledTools.Find(id, environment) is { } installed
            ? $"chipsharp setup's {installed.Version} ({installed.Folder})"
            : $"chipsharp setup's {pinned} (chipsharp setup -t <board> installs it)";
        return $"{name} is {program} ({version}), {how}: not {setup}, the version ChipSharp is checked with, so the code it " +
            $"makes may differ; {remedy} for setup's to be used.";
    }

    /// <summary>setup/tools.json's version of tool <paramref name="id"/>, or null.</summary>
    public static string? PinnedVersion(string id) =>
        Pinned.Value is { } tools && tools.TryGetProperty(id, out var tool) && tool.ValueKind == JsonValueKind.Object
        && tool.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;

    private static JsonElement? ReadManifest()
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "setup", "tools.json");
            if (!File.Exists(file))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return document.RootElement.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Object
                ? tools.Clone()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // the program's first line of output for its version option, or null when it gave none in time
    private static string? Version(string program, string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(program)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(VersionTimeout))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            return (output.Result + "\n" + error.Result).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool Inside(string path, string root)
    {
        var full = Path.GetFullPath(path);
        var folder = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        return full.StartsWith(folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static bool OnPath(string folder, Func<string, string?> environment)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return (environment("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(entry =>
            {
                try
                {
                    return string.Equals(Path.GetFullPath(entry.Trim('"')).TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar), full, comparison);
                }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return false;
                }
            });
    }

    // a version as the tools print it: 4.6.0 #16555 (SDCC), 23.1.6 (clang), 0.17.1 (Zig)
    [GeneratedRegex(@"\d+\.\d+(\.\d+)?( #\d+)?")]
    private static partial Regex VersionText();
}
