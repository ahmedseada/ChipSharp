using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ChipSharp.Abstractions;

/// <summary>
/// The tools <c>chipsharp setup</c> installs (LLVM, Zig, avrdude, probe-rs, ...), each in a folder of its own,
/// &lt;root&gt;\&lt;id&gt;-&lt;version&gt;, with <see cref="InfoFile"/> in it: its id, version, SHA-256, when it was installed
/// and its program, relative to the folder, whose being there proves the tool is. The root is the environment variable
/// <see cref="RootVariable"/>, else %LOCALAPPDATA%\ChipSharp\tools (on Linux and macOS $XDG_DATA_HOME/ChipSharp/tools, else
/// ~/.local/share/ChipSharp/tools). Every place ChipSharp finds an external tool looks here last, after the tool's own
/// variable, the PATH and the folders it is usually in: a tool setup installed is found with nothing set. Of two versions
/// of a tool there, the newer is taken.
/// </summary>
public static partial class InstalledTools
{
    /// <summary>The environment variable that moves the tools' folder (the root).</summary>
    public const string RootVariable = "CHIPSHARP_TOOLS";

    /// <summary>The file in each tool's folder that says what is installed there.</summary>
    public const string InfoFile = "installed.json";

    /// <summary>
    /// The tools' folder: <see cref="RootVariable"/>, else %LOCALAPPDATA%\ChipSharp\tools (elsewhere than Windows,
    /// $XDG_DATA_HOME/ChipSharp/tools, else $HOME/.local/share/ChipSharp/tools), the variables read through
    /// <paramref name="environment"/>; null when none of them is set.
    /// </summary>
    public static string? Root(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (Value(environment(RootVariable)) is { } set)
        {
            return Path.GetFullPath(set);
        }

        string? data;
        if (OperatingSystem.IsWindows())
        {
            data = Value(environment("LOCALAPPDATA"));
        }
        else
        {
            data = Value(environment("XDG_DATA_HOME"))
                ?? (Value(environment("HOME")) is { } home ? Path.Combine(home, ".local", "share") : null);
        }

        return data is null ? null : Path.GetFullPath(Path.Combine(data, "ChipSharp", "tools"));
    }

    /// <summary>The newest version of the tool <paramref name="id"/> installed in the root; null when there is none.</summary>
    public static InstalledTool? Find(string id, Func<string, string?> environment) =>
        Root(environment) is { } root ? FindIn(root, id) : null;

    /// <summary>
    /// The newest version of the tool <paramref name="id"/> in <paramref name="root"/>: of its folders &lt;id&gt;-&lt;version&gt;,
    /// those with an <see cref="InfoFile"/> for that id whose program is there, the one with the highest version; null when
    /// there is none.
    /// </summary>
    public static InstalledTool? FindIn(string root, string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (!Directory.Exists(root))
        {
            return null;
        }

        IEnumerable<string> folders;
        try
        {
            folders = Directory.GetDirectories(root, id + "-*");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return folders.Select(Read)
            .Where(tool => tool is not null && string.Equals(tool.Id, id, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(tool => tool!.Version, VersionOrder.Instance)
            .FirstOrDefault();
    }

    /// <summary>
    /// The tool installed in <paramref name="folder"/>, from its <see cref="InfoFile"/>; null when the file is missing or
    /// not what setup writes, or the program it names is not there.
    /// </summary>
    public static InstalledTool? Read(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var info = Path.Combine(folder, InfoFile);
        if (!File.Exists(info))
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(File.ReadAllText(info)) is not JsonObject json)
            {
                return null;
            }

            string? Text(string key) => json[key] is JsonValue value && value.TryGetValue(out string? text)
                && !string.IsNullOrWhiteSpace(text) ? text : null;
            if (Text("id") is not { } id || Text("version") is not { } version || Text("exe") is not { } exe)
            {
                return null;
            }

            var full = Path.GetFullPath(folder);
            var program = Path.GetFullPath(Path.Combine(full, exe));
            return File.Exists(program) ? new InstalledTool(id, version, full, program, Text("sha256")) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException
                                      or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// The file <paramref name="fileName"/> (e.g. llvm-dlltool.exe) in the folder of the installed tool
    /// <paramref name="id"/>'s program; null when the tool is not installed, or that file is not next to its program.
    /// </summary>
    public static string? Program(string id, string fileName, Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        if (Find(id, environment) is not { } tool)
        {
            return null;
        }

        var path = Path.Combine(Path.GetDirectoryName(tool.Program)!, fileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Where a finder's message says it looked in the tools' folder for <paramref name="id"/>, in quotes:
    /// "'C:\Users\me\AppData\Local\ChipSharp\tools\zig-*' (chipsharp setup's)"; null when there is no root.
    /// </summary>
    public static string? Place(string id, Func<string, string?> environment) =>
        Root(environment) is { } root ? $"'{Path.Combine(root, id + "-*")}' (chipsharp setup's)" : null;

    private static string? Value(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim().Trim('"');

    /// <summary>Orders versions such as 0.17.0, 22.1.4 and 9.2.2-20261109 by their numbers, in turn.</summary>
    private sealed partial class VersionOrder : IComparer<string?>
    {
        public static readonly VersionOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var a = Numbers(x ?? "");
            var b = Numbers(y ?? "");
            for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
            {
                if (a[i] != b[i])
                {
                    return a[i].CompareTo(b[i]);
                }
            }

            return a.Count != b.Count ? a.Count.CompareTo(b.Count) : string.CompareOrdinal(x, y);
        }

        private static List<long> Numbers(string version) =>
            [.. Digits().Matches(version).Select(match => long.Parse(match.Value, CultureInfo.InvariantCulture))];

        [GeneratedRegex(@"\d{1,18}")]
        private static partial Regex Digits();
    }
}

/// <summary>A tool <c>chipsharp setup</c> installed: <see cref="InstalledTools"/>.</summary>
/// <param name="Id">The tool's id in setup/tools.json, e.g. "zig".</param>
/// <param name="Version">Its version, e.g. "0.17.0".</param>
/// <param name="Folder">Its folder, &lt;root&gt;\&lt;id&gt;-&lt;version&gt;.</param>
/// <param name="Program">Its program, the file that proves it is there (zig.exe, bin\clang.exe).</param>
/// <param name="Sha256">The SHA-256 of the download it was unpacked from; null when the file does not say.</param>
public sealed record InstalledTool(string Id, string Version, string Folder, string Program, string? Sha256);
