using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;

namespace ChipSharp.Setup;

/// <summary>How a tool's download is packed: setup/tools.json's "archive".</summary>
public enum ArchiveKind
{
    /// <summary>"zip": read by .NET (System.IO.Compression).</summary>
    Zip,

    /// <summary>"tar.gz": read by .NET (GZipStream and TarReader).</summary>
    TarGz,

    /// <summary>"tar.xz": its xz layer by the tool "7zr" (<c>7zr x -so</c>), the tar inside by .NET.</summary>
    TarXz,

    /// <summary>"tar.bz2": its bzip2 layer by the tool "7zip" (<c>7z x -so</c>), the tar inside by .NET.</summary>
    TarBz2,

    /// <summary>"7z": unpacked by the tool "7zr" (<c>7zr x</c>).</summary>
    SevenZip,

    /// <summary>"nsis": an NSIS installer, never run: unpacked by the tool "7zip" (<c>7z x</c>), which reads its files.</summary>
    Nsis,

    /// <summary>"file": the program itself, saved under the name its tool's "exe" gives.</summary>
    File,
}

/// <summary>A tool's download for one kind of computer (setup/tools.json's "windows-x64"), or one of its "also".</summary>
/// <param name="Url">Where it is: https only (<see cref="HttpsDownloadSource"/> refuses anything else).</param>
/// <param name="Sha256">Its SHA-256, 64 lower-case hex digits: a download that has another is deleted, never unpacked.</param>
/// <param name="HashSource">"published" (the publisher's own checksum) or "pinned" (taken when the list was written).</param>
/// <param name="Archive">How it is packed.</param>
/// <param name="Root">The folder in the archive that is the tool's folder ("" for the archive's top).</param>
/// <param name="Size">Its size in bytes, which the download must have; null when the list does not say.</param>
/// <param name="Exclude">Paths in the archive, relative to <paramref name="Root"/>, that are not unpacked (a folder with all in it).</param>
/// <param name="Note">What the list says of it, if anything.</param>
public sealed record ToolDownload(Uri Url, string Sha256, string HashSource, ArchiveKind Archive, string Root, long? Size,
    IReadOnlyList<string> Exclude, string? Note)
{
    /// <summary>The downloads unpacked into the same tool folder after this one, in order ("also").</summary>
    public IReadOnlyList<ToolDownload> Also { get; init; } = [];

    /// <summary>This download, then those of <see cref="Also"/>.</summary>
    public IReadOnlyList<ToolDownload> All => [this, .. Also];

    /// <summary>The bytes of all of them; null when the list does not give every size.</summary>
    public long? TotalSize => All.All(download => download.Size is not null) ? All.Sum(download => download.Size!.Value) : null;
}

/// <summary>A tool of setup/tools.json.</summary>
/// <param name="Id">Its id, which the target files' "tools" lists name: "llvm", "zig", "avrdude", ...</param>
/// <param name="Name">What it is: "LLVM (clang, ld.lld and llvm-dlltool)".</param>
/// <param name="Version">Its version: the folder it goes in is &lt;tools folder&gt;\&lt;id&gt;-&lt;version&gt;.</param>
/// <param name="Homepage">Its project's page.</param>
/// <param name="License">Its license.</param>
/// <param name="Optional">True for one only the repository's tests and simulators use (Node.js, QEMU, Renode).</param>
/// <param name="Download">This computer's download (<see cref="ToolManifest.Platform"/>); null when the list has none.</param>
/// <param name="Exe">Its program, relative to its folder ("bin/clang.exe"): being there proves the tool is installed.</param>
/// <param name="Variable">The environment variable ChipSharp reads for it, if any (CHIPSHARP_LLVM_BIN).</param>
/// <param name="VariablePoints">What that variable names, relative to the tool's folder ("bin", "zig.exe").</param>
public sealed record ToolEntry(string Id, string Name, string Version, string? Homepage, string? License, bool Optional,
    ToolDownload? Download, string Exe, string? Variable, string? VariablePoints)
{
    /// <summary>
    /// For a Python ("exe" its python.exe): the list of the packages installed into it once it is unpacked (the entry's
    /// "packages", a file beside the list: setup/esp-idf-python.txt), each pinned to a version and its SHA-256
    /// (<see cref="PipPackages"/>); its full path. Null for every other tool.
    /// </summary>
    public string? Packages { get; init; }

    /// <summary>What those packages download, in bytes ("packagesSize"); null when the list does not say.</summary>
    public long? PackagesSize { get; init; }

    /// <summary>
    /// Why this computer has no download of it, when the list says ("unavailable" in its platform's object, e.g. no
    /// official Linux build); null otherwise.
    /// </summary>
    public string? Unavailable { get; init; }
}

/// <summary>
/// The tools <c>chipsharp setup</c> downloads, setup/tools.json, which ships next to chipsharp.exe: for each tool its
/// version, its download for each kind of computer (the URL, its SHA-256, how it is packed, what to leave out, more
/// downloads into the same folder) and the program that proves it is installed. Comments and trailing commas are allowed.
/// </summary>
public sealed partial class ToolManifest
{
    /// <summary>The list's folder and file, next to chipsharp.exe (and in the repository).</summary>
    public const string RelativePath = "setup/tools.json";

    /// <summary>7-Zip's 7zr.exe, a "file" itself: it reads the 7z archives and the xz layer of a tar.xz.</summary>
    public const string SevenZipReduced = "7zr";

    /// <summary>7-Zip itself (7z.exe and 7z.dll), which 7zr unpacks: it reads the NSIS installers and the bzip2 layer of a tar.bz2.</summary>
    public const string SevenZip = "7zip";

    private static readonly JsonDocumentOptions FileOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private ToolManifest(string source, IReadOnlyDictionary<string, ToolEntry> tools, string platform)
    {
        Source = source;
        Tools = tools;
        ListPlatform = platform;
    }

    /// <summary>
    /// This computer's key in the list: "windows-x64" on Windows (on an Arm PC too, which runs x64 programs), else
    /// "&lt;os&gt;-&lt;architecture&gt;", e.g. "linux-x64".
    /// </summary>
    public static string Platform { get; } = OperatingSystem.IsWindows()
        ? "windows-x64"
        : $"{(OperatingSystem.IsMacOS() ? "macos" : "linux")}-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";

    /// <summary>Where the list was read from, for the messages.</summary>
    public string Source { get; }

    /// <summary>The platform whose downloads were read ("windows-x64", "linux-x64"): <see cref="Platform"/> by default.</summary>
    public string ListPlatform { get; }

    /// <summary>The tools, by id (case ignored).</summary>
    public IReadOnlyDictionary<string, ToolEntry> Tools { get; }

    /// <summary>The tool <paramref name="id"/>; an error when the list does not have it.</summary>
    public ToolEntry this[string id] => Tools.TryGetValue(id, out var entry)
        ? entry
        : throw new ChipSharpException($"{Source} has no tool '{id}' (it has {string.Join(", ", Tools.Keys)}).");

    /// <summary>
    /// The tool that unpacks <paramref name="kind"/>: "7zr" for a 7z and a tar.xz, "7zip" for an NSIS installer and a
    /// tar.bz2; null for what .NET reads itself (zip, tar.gz) and for a file.
    /// </summary>
    public static string? Unpacker(ArchiveKind kind) => kind switch
    {
        ArchiveKind.SevenZip or ArchiveKind.TarXz => SevenZipReduced,
        ArchiveKind.Nsis or ArchiveKind.TarBz2 => SevenZip,
        _ => null,
    };

    /// <summary>
    /// The tool that unpacks <paramref name="kind"/> on <paramref name="platform"/>: on Windows <see cref="Unpacker(ArchiveKind)"/>;
    /// elsewhere none for a tar.xz and a tar.bz2, whose xz and bzip2 layers the system's own xz and bzip2 undo (every Linux
    /// has them; 7-Zip publishes no single-program 7zr for Linux), and "7zip" (its 7zz) for a 7z and an NSIS installer.
    /// </summary>
    public static string? Unpacker(ArchiveKind kind, string platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return IsWindows(platform)
            ? Unpacker(kind)
            : kind is ArchiveKind.SevenZip or ArchiveKind.Nsis ? SevenZip : null;
    }

    /// <summary>The tool that unpacks <paramref name="kind"/> on this list's platform (<see cref="ListPlatform"/>).</summary>
    public string? UnpackerOf(ArchiveKind kind) => Unpacker(kind, ListPlatform);

    /// <summary>True for a Windows platform key ("windows-x64").</summary>
    public static bool IsWindows(string platform) => platform.StartsWith("windows-", StringComparison.Ordinal);

    /// <summary>The tools that unpack <paramref name="entry"/>'s downloads, each once, in the order they are needed.</summary>
    public IReadOnlyList<ToolEntry> UnpackersOf(ToolEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var ids = (entry.Download?.All ?? []).Select(download => UnpackerOf(download.Archive)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return [.. ids.Select(id => this[id])];
    }

    /// <summary>
    /// The list a chipsharp running from <paramref name="baseFolder"/> takes: setup\tools.json next to it (where the
    /// package puts it), else, run from the repository's build, the one in the repository (the first folder above with
    /// ChipSharp.slnx); else the path next to it, which a message names.
    /// </summary>
    public static string DefaultPath(string baseFolder)
    {
        var next = Path.GetFullPath(Path.Combine(baseFolder, RelativePath));
        if (File.Exists(next))
        {
            return next;
        }

        for (var folder = new DirectoryInfo(baseFolder); folder is not null; folder = folder.Parent)
        {
            var inRepository = Path.Combine(folder.FullName, RelativePath);
            if (File.Exists(Path.Combine(folder.FullName, "ChipSharp.slnx")) && File.Exists(inRepository))
            {
                return Path.GetFullPath(inRepository);
            }
        }

        return next;
    }

    /// <summary>Reads and checks the list in <paramref name="path"/>, for <paramref name="platform"/> (default: this computer's).</summary>
    public static ToolManifest Load(string path, string? platform = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException(
                $"The list of the tools chipsharp setup installs, '{path}', cannot be read: {e.Message} Give one with " +
                "--manifest <file>.", e);
        }

        return Parse(text, Path.GetFullPath(path), platform ?? Platform);
    }

    /// <summary>Reads and checks a list's text; <paramref name="source"/> names it in the messages.</summary>
    public static ToolManifest Parse(string json, string source, string platform)
    {
        ArgumentNullException.ThrowIfNull(json);
        ChipSharpException Error(string message) => new($"{source}: {message}");

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: FileOptions);
        }
        catch (JsonException e)
        {
            throw Error($"not valid JSON (line {e.LineNumber + 1}): {e.Message}");
        }

        if (root is not JsonObject top || top["tools"] is not JsonObject tools)
        {
            throw Error("it must be an object with \"tools\": { \"<id>\": { ... }, ... }.");
        }

        var entries = new Dictionary<string, ToolEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, node) in tools)
        {
            if (!ToolId().IsMatch(id))
            {
                throw Error($"'{id}' is not a tool id: lower-case letters, digits and '-', e.g. \"probe-rs\".");
            }

            if (node is not JsonObject tool)
            {
                throw Error($"tool '{id}' must be an object.");
            }

            entries[id] = Entry(id, tool, platform, source, message => Error($"tool '{id}': {message}"));
        }

        // the tools that unpack the others must be in the list, and none may need itself to be unpacked
        foreach (var entry in entries.Values)
        {
            CheckUnpackers(entry, [], entries, platform, Error);
        }

        return new ToolManifest(source, entries, platform);
    }

    private static void CheckUnpackers(ToolEntry entry, List<string> chain, Dictionary<string, ToolEntry> entries,
        string platform, Func<string, ChipSharpException> error)
    {
        chain.Add(entry.Id);
        foreach (var download in entry.Download?.All ?? [])
        {
            if (Unpacker(download.Archive, platform) is not { } unpacker)
            {
                continue;
            }

            if (!entries.TryGetValue(unpacker, out var tool))
            {
                throw error($"tool '{entry.Id}' has a {Kind(download.Archive)} download, which the tool '{unpacker}' " +
                    "unpacks, and the list has no such tool.");
            }

            if (chain.Contains(tool.Id, StringComparer.OrdinalIgnoreCase))
            {
                throw error($"{string.Join(" -> ", chain)} -> {tool.Id}: a tool cannot need itself to be unpacked " +
                    $"(the tool '{tool.Id}' must be a \"file\", a \"zip\" or a \"tar.gz\").");
            }

            CheckUnpackers(tool, chain, entries, platform, error);
        }

        chain.RemoveAt(chain.Count - 1);
    }

    /// <summary>The kind as the list writes it: "tar.xz".</summary>
    public static string Kind(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => "zip",
        ArchiveKind.TarGz => "tar.gz",
        ArchiveKind.TarXz => "tar.xz",
        ArchiveKind.TarBz2 => "tar.bz2",
        ArchiveKind.SevenZip => "7z",
        ArchiveKind.Nsis => "nsis",
        _ => "file",
    };

    private static ToolEntry Entry(string id, JsonObject tool, string platform, string source, Func<string, ChipSharpException> error)
    {
        var optional = tool["optional"] switch
        {
            null => false,
            JsonValue v when v.TryGetValue(out bool b) => b,
            _ => throw error("\"optional\" must be true or false."),
        };

        ToolDownload? download = null;
        string? unavailable = null;
        JsonObject? own = null;
        if (tool[platform] is { } platformNode)
        {
            if (platformNode is not JsonObject json)
            {
                throw error($"\"{platform}\" must be an object: {{ \"url\": ..., \"sha256\": ..., \"archive\": ... }}.");
            }

            own = json;
        }

        // a platform with no download says why: { "unavailable": "no official Linux build: ..." }
        if (own is not null && Text(own, "unavailable", platform + ".", error) is { } reason)
        {
            if (own["url"] is not null)
            {
                throw error($"\"{platform}\" has both a download (\"url\") and \"unavailable\": it is one or the other.");
            }

            unavailable = reason;
        }
        else if (own is { } json)
        {
            download = Download(json, platform + ".", error);
            if (json["also"] is { } alsoNode)
            {
                if (alsoNode is not JsonArray also || also.Any(item => item is not JsonObject))
                {
                    throw error($"\"{platform}.also\" must be a list of downloads, each an object as \"{platform}\" is.");
                }

                download = download with
                {
                    Also = [.. also.Select((item, i) => Download(item!.AsObject(), $"{platform}.also[{i}].", error))],
                };
            }
        }

        // "exe", "envPoints", "packages" and "packagesSize": the tool's, unless its platform's object gives its own (a Linux
        // program has no .exe, and may sit in another folder of its archive: bin/python3, not python.exe)
        var exe = InsidePath(Required(tool, "exe", "", error), "exe", error);
        if (exe.Length == 0)
        {
            throw error("\"exe\" is missing.");
        }

        if (own is not null && Text(own, "exe", platform + ".", error) is { } platformExe)
        {
            exe = InsidePath(platformExe, platform + ".exe", error);
            if (exe.Length == 0)
            {
                throw error($"\"{platform}.exe\" is empty.");
            }
        }

        var envPoints = Text(tool, "envPoints", "", error) is { } points ? InsidePath(points, "envPoints", error) : null;
        if (own is not null && Text(own, "envPoints", platform + ".", error) is { } platformPoints)
        {
            envPoints = InsidePath(platformPoints, platform + ".envPoints", error);
        }

        // a Python's packages: a list beside this one (setup/esp-idf-python.txt), and what they download
        var packagesList = own is not null && Text(own, "packages", platform + ".", error) is { } platformList
            ? platformList
            : Text(tool, "packages", "", error);
        var packages = packagesList is { } list
            ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source)) ?? "", InsidePath(list, "packages", error)))
            : null;
        long? packagesSize = (own?["packagesSize"] ?? tool["packagesSize"]) switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out long n) && n > 0 => n,
            _ => throw error("\"packagesSize\" must be what the packages download, in bytes, a number above 0."),
        };
        return new ToolEntry(id, Required(tool, "name", "", error), Required(tool, "version", "", error),
            Text(tool, "homepage", "", error), Text(tool, "license", "", error), optional, download, exe,
            Text(tool, "env", "", error), envPoints)
        {
            Packages = packages,
            PackagesSize = packagesSize,
            Unavailable = unavailable,
        };
    }

    private static ToolDownload Download(JsonObject json, string where, Func<string, ChipSharpException> error)
    {
        var url = Required(json, "url", where, error);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw error($"\"{where}url\" is '{url}', which is not a whole URL.");
        }

        var sha256 = Required(json, "sha256", where, error);
        if (!Sha256Text().IsMatch(sha256))
        {
            throw error($"\"{where}sha256\" is '{sha256}': it must be 64 lower-case hex digits.");
        }

        var hashSource = Text(json, "hashSource", where, error) ?? "pinned";
        if (hashSource is not ("published" or "pinned"))
        {
            throw error($"\"{where}hashSource\" is '{hashSource}': it must be \"published\" or \"pinned\".");
        }

        var archive = Required(json, "archive", where, error) switch
        {
            "zip" => ArchiveKind.Zip,
            "tar.gz" => ArchiveKind.TarGz,
            "tar.xz" => ArchiveKind.TarXz,
            "tar.bz2" => ArchiveKind.TarBz2,
            "7z" => ArchiveKind.SevenZip,
            "nsis" => ArchiveKind.Nsis,
            "file" => ArchiveKind.File,
            var other => throw error($"\"{where}archive\" is '{other}': it must be \"zip\", \"tar.gz\", \"tar.xz\", " +
                "\"tar.bz2\", \"7z\", \"nsis\" or \"file\"."),
        };

        long? size = json["size"] switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out long n) && n > 0 => n,
            _ => throw error($"\"{where}size\" must be the download's size in bytes, a number above 0."),
        };

        List<string> exclude = [];
        if (json["exclude"] is { } excludeNode)
        {
            if (excludeNode is not JsonArray items || items.Any(item => item is not JsonValue v || !v.TryGetValue(out string? _)))
            {
                throw error($"\"{where}exclude\" must be a list of paths, e.g. [\"$PLUGINSDIR\", \"uninstall.exe\"].");
            }

            exclude = [.. items.Select(item => InsidePath(item!.GetValue<string>(), where + "exclude", error))];
            if (exclude.Any(path => path.Length == 0))
            {
                throw error($"\"{where}exclude\" has an empty path, which would leave out everything.");
            }
        }

        if (archive == ArchiveKind.File && exclude.Count > 0)
        {
            throw error($"\"{where}exclude\": a \"file\" download is one program, with nothing to leave out.");
        }

        var root = InsidePath(Text(json, "root", where, error) ?? "", where + "root", error);
        return new ToolDownload(uri, sha256, hashSource, archive, root, size, exclude, Text(json, "note", where, error));
    }

    private static string? Text(JsonObject json, string key, string where, Func<string, ChipSharpException> error) =>
        json[key] switch
        {
            null => null,
            JsonValue v when v.TryGetValue(out string? s) => s,
            _ => throw error($"\"{where}{key}\" must be text."),
        };

    private static string Required(JsonObject json, string key, string where, Func<string, ChipSharpException> error) =>
        Text(json, key, where, error) is { Length: > 0 } text ? text : throw error($"\"{where}{key}\" is missing.");

    /// <summary>A path inside the tool's folder or archive, with / as its separator: not rooted, no "..".</summary>
    private static string InsidePath(string path, string key, Func<string, ChipSharpException> error)
    {
        var trimmed = path.Replace('\\', '/').Trim('/');
        if (Path.IsPathRooted(path) || trimmed.Contains(':', StringComparison.Ordinal)
            || trimmed.Split('/').Any(part => part is ".." or "."))
        {
            throw error($"\"{key}\" is '{path}': it must be a path inside the tool's folder, without '..'.");
        }

        return trimmed;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex ToolId();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Text();
}

/// <summary>Sizes as the setup's lines write them: "859.5 MB", "54 KB".</summary>
public static class Sizes
{
    public static string Text(long bytes) => bytes switch
    {
        >= 1L << 30 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB"),
        >= 1L << 20 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.0} MB"),
        >= 1L << 10 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1L << 10)} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes"),
    };
}
