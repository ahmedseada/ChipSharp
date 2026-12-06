using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// Downloads served from this computer's files: each file a test makes is at https://downloads.test/&lt;name&gt;, and every
/// URL opened is kept, so that a test can say what was (or was not) downloaded. No test reaches the network.
/// </summary>
internal sealed class FakeDownloads : IDownloadSource
{
    private readonly Dictionary<Uri, string> _files = [];

    /// <summary>The URLs opened, in order.</summary>
    public List<Uri> Opened { get; } = [];

    /// <summary>Serves <paramref name="path"/>; returns its URL.</summary>
    public Uri Serve(string path)
    {
        var url = new Uri($"https://downloads.test/{Path.GetFileName(path)}");
        _files[url] = path;
        return url;
    }

    public Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken)
    {
        Opened.Add(url);
        var path = _files.TryGetValue(url, out var file) ? file : throw new ChipSharpException($"{url}: 404");
        return Task.FromResult<(Stream, long?)>((File.OpenRead(path), new FileInfo(path).Length));
    }
}

/// <summary>
/// A test's folder for chipsharp setup: the tools folder (<see cref="Root"/>), the downloads (archives of each kind made
/// from files given as text), a list of tools (setup/tools.json's format) naming them, and a stand-in for 7-Zip.
/// </summary>
internal sealed class SetupScratch : IDisposable
{
    public SetupScratch()
    {
        Directory.CreateDirectory(Downloads);
    }

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>The tools folder.</summary>
    public string Root => Path.Combine(Folder, "tools");

    public string Downloads => Path.Combine(Folder, "downloads");

    public FakeDownloads Source { get; } = new();

    public void Dispose() => Scratch.Delete(Folder);

    /// <summary>A zip of the files, each a path in the archive (/ between its parts) and its text.</summary>
    public string Zip(string name, params (string Path, string Text)[] files)
    {
        var path = Path.Combine(Downloads, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }

        return path;
    }

    /// <summary>A tar.gz of the files, made by .NET.</summary>
    public string TarGz(string name, params (string Path, string Text)[] files)
    {
        var path = Path.Combine(Downloads, name);
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.Fastest);
        using var tar = new TarWriter(gzip, TarEntryFormat.Pax);
        foreach (var (entry, text) in files)
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, entry) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) });
        }

        return path;
    }

    /// <summary>A tar.xz (-J) or a tar.bz2 (-j) of the files, made by Windows' own tar.</summary>
    public string TarBy(string name, string compression, params (string Path, string Text)[] files)
    {
        var source = Path.Combine(Folder, "tar-" + Guid.NewGuid().ToString("N"));
        foreach (var (entry, text) in files)
        {
            var file = Path.Combine(source, entry);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        var path = Path.Combine(Downloads, name);
        var top = files.Select(file => file.Path.Split('/')[0]).Distinct().ToList();
        Run(Tar, ["-c", compression, "-f", path, "-C", source, .. top]);
        return path;
    }

    /// <summary>A file of its own: the program a "file" download is.</summary>
    public string Program(string name, string text)
    {
        var path = Path.Combine(Downloads, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// A stand-in for 7zr.exe and 7z.exe, a batch file: <c>x -so &lt;file&gt;</c> writes the archive's tar to standard
    /// output and <c>x -y -o&lt;folder&gt; ... &lt;file&gt;</c> unpacks it, both with Windows' tar (which reads a zip, a
    /// tar.xz and a tar.bz2), and each call's arguments go to calls.txt next to where it is installed. It runs nothing
    /// it unpacks.
    /// </summary>
    public string FakeSevenZip(string name) => Program(name, string.Join("\r\n",
        "@echo off",
        ">>\"%~dp0calls.txt\" echo %*",
        "if \"%~2\"==\"-so\" goto stream",
        "set \"out=\"",
        "set \"file=\"",
        ":next",
        "if \"%~1\"==\"\" goto unpack",
        "set \"arg=%~1\"",
        "call :option",
        "set \"file=%~1\"",
        "shift",
        "goto next",
        ":option",
        "if /i \"%arg:~0,2%\"==\"-o\" set \"out=%arg:~2%\"",
        "exit /b 0",
        ":unpack",
        $"\"{Tar}\" -x -f \"%file%\" -C \"%out%\"",
        "exit /b %errorlevel%",
        ":stream",
        $"\"{Tar}\" -c -f - \"@%~3\"",
        "exit /b %errorlevel%",
        ""));

    /// <summary>A download's object for the list: the file served, its SHA-256 and size, its kind and root.</summary>
    public JsonObject Download(string file, string archive, string root = "", string[]? exclude = null, string? sha256 = null,
        long? size = null)
    {
        var download = new JsonObject
        {
            ["url"] = Source.Serve(file).ToString(),
            ["sha256"] = sha256 ?? Sha256(file),
            ["hashSource"] = "published",
            ["archive"] = archive,
            ["root"] = root,
            ["size"] = size ?? new FileInfo(file).Length,
        };
        if (exclude is not null)
        {
            download["exclude"] = new JsonArray([.. exclude.Select(path => (JsonNode)path)]);
        }

        return download;
    }

    /// <summary>A tool's object for the list.</summary>
    public static JsonObject Tool(string name, string version, string exe, JsonObject? download, string? env = null,
        params JsonObject[] also)
    {
        var tool = new JsonObject { ["name"] = name, ["version"] = version, ["exe"] = exe };
        if (download is not null)
        {
            if (also.Length > 0)
            {
                download["also"] = new JsonArray([.. also.Cast<JsonNode>()]);
            }

            tool[ToolManifest.Platform] = download;
        }

        if (env is not null)
        {
            tool["env"] = env;
        }

        return tool;
    }

    /// <summary>7zr (a "file") and 7zip (a "7z" that 7zr unpacks), both <see cref="FakeSevenZip"/>.</summary>
    public (string Id, JsonObject Tool)[] SevenZipTools() =>
    [
        ("7zr", Tool("7zr", "1.0", "7zr.cmd", Download(FakeSevenZip("7zr.cmd"), "file"))),
        ("7zip", Tool("7-Zip", "1.0", "7z.cmd",
            Download(Zip("7z-setup.exe", ("7z.cmd", File.ReadAllText(FakeSevenZip("7z-copy.cmd")))), "7z"))),
    ];

    /// <summary>Writes the list and reads it back.</summary>
    public ToolManifest Manifest(params (string Id, JsonObject Tool)[] tools)
    {
        var path = Path.Combine(Folder, "tools.json");
        var all = new JsonObject();
        foreach (var (id, tool) in tools)
        {
            all[id] = tool;
        }

        File.WriteAllText(path, "// a test's list\n" + new JsonObject { ["tools"] = all }.ToJsonString());
        return ToolManifest.Load(path);
    }

    /// <summary>An installer of this folder's tools, its lines kept.</summary>
    public ToolInstaller Installer(ToolManifest manifest, List<string> lines) =>
        new(Root, manifest, Source) { Line = lines.Add };

    /// <summary>
    /// A tool as chipsharp setup leaves it in <paramref name="root"/>: &lt;id&gt;-&lt;version&gt; with its program and its
    /// installed.json; returns the program's path.
    /// </summary>
    public static string Installed(string root, string id, string version, string exe)
    {
        var folder = Path.Combine(root, $"{id}-{version}");
        var program = Path.Combine(folder, exe);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, "");
        File.WriteAllText(Path.Combine(folder, InstalledTools.InfoFile), new JsonObject
        {
            ["id"] = id, ["version"] = version, ["sha256"] = new string('0', 64), ["installed"] = "2026-12-06T12:00:00Z",
            ["exe"] = exe,
        }.ToJsonString());
        return program;
    }

    public static string Sha256(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));

    /// <summary>Every file in a folder, its path from the folder with / between the parts, sorted.</summary>
    public static List<string> Files(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal)]
            : [];

    private static string Tar => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "tar.exe");

    private static void Run(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program}: {errors}");
    }
}
