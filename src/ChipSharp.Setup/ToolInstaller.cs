using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Setup;

/// <summary>
/// Installs a tool of setup/tools.json into the tools folder (<see cref="InstalledTools"/>), as
/// &lt;root&gt;\&lt;id&gt;-&lt;version&gt;:
/// <list type="number">
/// <item>downloads it, and its "also" downloads, into a work folder in the root (&lt;root&gt;\.setup\&lt;id&gt;-&lt;version&gt;,
/// named as its lock is, so that a run that was killed leaves it to the next holder of that lock, which takes each whole
/// download whose size and SHA-256 are the list's and clears the rest; <see cref="Sweep"/>),
/// checking each one's size and SHA-256 against the list's before anything is unpacked: a download that differs is
/// deleted, and the error names the tool, the SHA-256 the list has and the one the download has;</item>
/// <item>unpacks each, in order, by its kind (<see cref="ArchiveKind"/>), leaving out its "exclude" paths: a zip and a
/// tar.gz by .NET itself; a tar.xz's xz layer by the tool "7zr" and a tar.bz2's bzip2 layer by the tool "7zip"
/// (<c>x -so</c>, the tar read by .NET as it comes); a 7z by 7zr and an NSIS installer by 7zip (<c>x</c>): <b>an
/// installer is never run</b>, only unpacked. A "file" is the program itself, saved as the tool's "exe". 7zr and 7zip are
/// installed first when a download needs them. On Linux and macOS the system's own xz and bzip2 undo those layers instead
/// (<c>xz -dc</c>, <c>bzip2 -dc</c>), as 7-Zip publishes no single-program 7zr there;</item>
/// <item>takes each archive's "root" folder into the tool's folder, checks that its program ("exe") is there, moves the
/// folder into place and writes <see cref="InstalledTools.InfoFile"/> (its id, version, SHA-256, the date, the program,
/// the URL).</item>
/// </list>
/// Nothing else changes: no PATH, no registry, no installer, no administrator. A tool already installed with the list's
/// version and SHA-256 is not downloaded again. A step that fails leaves nothing behind: the work folder goes, with the
/// downloads. Several runs at once install a tool once: the first holds its lock (<see cref="LockAsync"/>) from the
/// download to the <see cref="InstalledTools.InfoFile"/>, and the others wait, then find it installed.
/// </summary>
public sealed partial class ToolInstaller
{
    /// <summary>The work folders' folder in the root.</summary>
    public const string WorkFolder = ".setup";

    /// <summary>The most paths of a download's "exclude" the progress line names; more are given by their count.</summary>
    private const int ExcludesNamed = 8;

    /// <summary>How long a download may stall (no byte read) before it fails.</summary>
    public static readonly TimeSpan StallLimit = TimeSpan.FromMinutes(2);

    /// <summary>How often a run that waits for another's install looks again.</summary>
    private static readonly TimeSpan LockPoll = TimeSpan.FromMilliseconds(250);

    /// <summary>How many looks in a row the lock's file may be refused, for another reason than being held, before it is an error.</summary>
    private const int LockRefusals = 8;

    private readonly ToolManifest _manifest;
    private readonly IDownloadSource _source;

    public ToolInstaller(string root, ToolManifest manifest, IDownloadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>The tools folder.</summary>
    public string Root { get; }

    /// <summary>Gets each line of progress: what is downloaded, unpacked and installed.</summary>
    public Action<string>? Line { get; init; }

    /// <summary>Gets the bytes downloaded so far, and how many there are when known, as a download goes.</summary>
    public Action<long, long?>? Downloaded { get; init; }

    /// <summary>Installs a Python's packages (a tool with <see cref="ToolEntry.Packages"/>): pip, by default.</summary>
    public IPackageInstaller Packages { get; init; } = new PipPackages();

    /// <summary>The folder a tool's version goes in: &lt;root&gt;\&lt;id&gt;-&lt;version&gt;.</summary>
    public string FolderOf(ToolEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Path.Combine(Root, $"{entry.Id}-{entry.Version}");
    }

    /// <summary>The tool as installed in its folder, when it is the list's version and download; null otherwise.</summary>
    public InstalledTool? Installed(ToolEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var folder = FolderOf(entry);
        return Directory.Exists(folder) && InstalledTools.Read(folder) is { } tool
            && string.Equals(tool.Id, entry.Id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(tool.Version, entry.Version, StringComparison.Ordinal)
            && (entry.Download is null || string.Equals(tool.Sha256, entry.Download.Sha256, StringComparison.OrdinalIgnoreCase))
            ? tool
            : null;
    }

    /// <summary>
    /// The bytes installing <paramref name="entry"/> downloads: its downloads, and those of the 7-Zip tools its archives
    /// need that are not installed yet; null when the list does not give every size.
    /// </summary>
    public long? DownloadSize(ToolEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (Installed(entry) is not null)
        {
            return 0;
        }

        long total = 0;
        foreach (var tool in _manifest.UnpackersOf(entry).Where(tool => Installed(tool) is null))
        {
            if (DownloadSize(tool) is not { } size)
            {
                return null;
            }

            total += size;
        }

        return entry.Download?.TotalSize is { } own && (entry.Packages is null || entry.PackagesSize is not null)
            ? total + own + (entry.PackagesSize ?? 0)
            : null;
    }

    /// <summary>
    /// Installs <paramref name="entry"/> (and the 7-Zip tools first, when its downloads need them); returns it as
    /// installed. One installed already, with the list's version and SHA-256, is returned at once.
    /// </summary>
    public async Task<InstalledTool> InstallAsync(ToolEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (Installed(entry) is { } already)
        {
            return already;
        }

        var download = entry.Download ?? throw new ChipSharpException(entry.Unavailable is { } reason
            ? $"{_manifest.Source} has no {ToolManifest.Platform} download of {entry.Name} ({entry.Id}): {reason}"
            : $"{_manifest.Source} has no {ToolManifest.Platform} download of {entry.Name} ({entry.Id}): install it by hand" +
              (entry.Homepage is null ? "." : $" ({entry.Homepage})."));

        var unpackers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in _manifest.UnpackersOf(entry))
        {
            unpackers[tool.Id] = (await InstallAsync(tool, cancellationToken).ConfigureAwait(false)).Program;
        }

        var installing = await LockAsync(entry, cancellationToken).ConfigureAwait(false);
        var work = Path.Combine(Root, WorkFolder, $"{entry.Id}-{entry.Version}");
        try
        {
            // what killed runs left: this tool's work folder, kept for its whole downloads, and any other no run holds
            var kept = Sweep(entry, download.All, work);
            if (Installed(entry) is { } meanwhile)
            {
                // by the run this one waited for, or by one that ended just before this one took the lock
                Line?.Invoke($"{entry.Id} {entry.Version}: installed in {meanwhile.Folder} by another chipsharp setup");
                return meanwhile;
            }

            Directory.CreateDirectory(work);

            // every download first, each checked: nothing is unpacked unless all of them are the list's
            var downloads = download.All;
            var files = new List<string>();
            for (var i = 0; i < downloads.Count; i++)
            {
                var file = DownloadFile(work, downloads[i], i);
                if (kept.Contains(file))
                {
                    Line?.Invoke($"{entry.Id} {entry.Version}: taking the download of {downloads[i].Url} a stopped chipsharp setup " +
                        "left (its size and SHA-256 checked)");
                    files.Add(file);
                    continue;
                }

                var size = downloads[i].Size is { } known ? $" ({Sizes.Text(known)})" : "";
                Line?.Invoke($"{entry.Id} {entry.Version}: downloading {downloads[i].Url}{size}");
                await DownloadAsync(entry, downloads[i], file, cancellationToken).ConfigureAwait(false);
                files.Add(file);
            }

            // then each unpacked in order, its root folder taken into the tool's folder
            var staged = Path.Combine(work, "tool");
            for (var i = 0; i < downloads.Count; i++)
            {
                var item = downloads[i];
                var unpacker = _manifest.UnpackerOf(item.Archive) is { } id ? unpackers[id] : null;
                var unpacked = Path.Combine(work, string.Create(CultureInfo.InvariantCulture, $"unpacked{i}"));
                Directory.CreateDirectory(unpacked);
                // what is left out, by name; a long list (Linux LLVM's) by its count
                var without = item.Exclude.Count switch
                {
                    0 => "",
                    <= ExcludesNamed => $", without {string.Join(", ", item.Exclude)}",
                    var count => string.Create(CultureInfo.InvariantCulture, $", without {count} paths (its \"exclude\")"),
                };
                Line?.Invoke($"{entry.Id} {entry.Version}: SHA-256 checked ({item.HashSource}); unpacking the " +
                    $"{Describe(item.Archive, unpacker is null)}{without}");
                await UnpackAsync(entry, item, i == 0 ? entry.Exe : FileName(item.Url), files[i], unpacked, unpacker,
                    cancellationToken).ConfigureAwait(false);
                File.Delete(files[i]);

                var source = item.Root.Length == 0 ? unpacked : Path.Combine(unpacked, item.Root);
                if (!Directory.Exists(source))
                {
                    throw new ChipSharpException($"{entry.Name} ({entry.Id} {entry.Version}): the download {item.Url} has no " +
                        $"folder '{item.Root}' (its \"root\" in {_manifest.Source}); it has {Listing(unpacked)}.");
                }

                Merge(source, staged);
            }

            if (!File.Exists(Path.Combine(staged, entry.Exe)))
            {
                throw new ChipSharpException($"{entry.Name} ({entry.Id} {entry.Version}): '{entry.Exe}' (its \"exe\" in " +
                    $"{_manifest.Source}) is not in what was unpacked; the tool's folder has {Listing(staged)}.");
            }

            if (!OperatingSystem.IsWindows())
            {
                // a zip made on Windows keeps no Unix permissions, and a "file" has none: its program must run all the same
                MakeRunnable(Path.Combine(staged, entry.Exe));
            }

            var folder = FolderOf(entry);
            if (Directory.Exists(folder))
            {
                // a version left half there, or the list's same version with another download: replaced
                Delete(folder);
            }

            Directory.Move(staged, folder);
            if (entry.Packages is { } packages)
            {
                // a Python's packages, into it where it stays (pip writes its own paths into what it installs); the tool is
                // installed (its InfoFile written) only once they are
                Line?.Invoke($"{entry.Id} {entry.Version}: installing the packages {Path.GetFileName(packages)} pins, each by its SHA-256");
                try
                {
                    await Packages.InstallAsync(Path.Combine(folder, entry.Exe), packages, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    Delete(folder);
                    throw;
                }
            }

            WriteInfo(entry, download, folder);
            var installed = InstalledTools.Read(folder)
                ?? throw new ChipSharpException($"{entry.Name} ({entry.Id}): {folder} was installed but cannot be read back.");
            Line?.Invoke($"{entry.Id} {entry.Version}: installed in {folder}");
            return installed;
        }
        finally
        {
            await installing.DisposeAsync().ConfigureAwait(false);
            Delete(work);
            DeleteIfEmpty(Path.Combine(Root, WorkFolder));
        }
    }

    /// <summary>A download's file in the work folder: download0.zip, download1.tar.xz.</summary>
    private static string DownloadFile(string work, ToolDownload download, int index) =>
        Path.Combine(work, string.Create(CultureInfo.InvariantCulture, $"download{index}{Extension(download)}"));

    /// <summary>
    /// Clears what runs that were killed left in &lt;root&gt;\.setup, as the run that holds <paramref name="entry"/>'s lock
    /// starts: in this tool's own work folder (<paramref name="work"/>) each whole download whose size and SHA-256 are the
    /// list's is kept, and returned, and everything else goes; the work folder of another tool goes when its lock can be
    /// taken now (no run is installing it); a work folder of an older ChipSharp's (a random name: abcdefgh.xyz) goes when
    /// nothing in it was written for an hour. Best effort: what cannot be deleted stays, for a later run.
    /// </summary>
    private HashSet<string> Sweep(ToolEntry entry, IReadOnlyList<ToolDownload> downloads, string work)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var folder = Path.Combine(Root, WorkFolder);
        string[] leftovers;
        try
        {
            leftovers = Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return kept;
        }

        foreach (var leftover in leftovers)
        {
            try
            {
                if (string.Equals(leftover, work, StringComparison.Ordinal))
                {
                    var whole = downloads.Select((download, i) => (File: DownloadFile(work, download, i), Download: download))
                        .Where(d => File.Exists(d.File) && IsWhole(d.File, d.Download)).Select(d => d.File).ToHashSet(StringComparer.Ordinal);
                    foreach (var file in Directory.GetFiles(work).Where(file => !whole.Contains(file)))
                    {
                        File.Delete(file);
                    }

                    foreach (var inner in Directory.GetDirectories(work))
                    {
                        Delete(inner);
                    }

                    kept.UnionWith(whole);
                    if (whole.Count == 0)
                    {
                        Line?.Invoke($"{entry.Id} {entry.Version}: cleared what a stopped chipsharp setup left in {work}");
                    }

                    continue;
                }

                var name = Path.GetFileName(leftover);
                if (OlderName().IsMatch(name))
                {
                    if (DateTime.UtcNow - LastWrite(leftover) > TimeSpan.FromHours(1))
                    {
                        Delete(leftover);
                    }

                    continue;
                }

                // another tool's: only while its lock is free, which this run then holds for that moment
                using var free = TryLock(Path.Combine(folder, name + ".lock"));
                if (free is not null)
                {
                    Delete(leftover);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // in use, or cannot be deleted now: a later run clears it
            }
        }

        return kept;
    }

    /// <summary>True when <paramref name="file"/> is the whole download: its size and SHA-256 are the list's.</summary>
    private static bool IsWhole(string file, ToolDownload download)
    {
        if (download.Size is { } size && new FileInfo(file).Length != size)
        {
            return false;
        }

        using var stream = File.OpenRead(file);
        return string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), download.Sha256, StringComparison.Ordinal);
    }

    /// <summary>When anything in <paramref name="folder"/> was last written (the folder's own time when it is empty).</summary>
    private static DateTime LastWrite(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTimeUtc)
            .Append(Directory.GetLastWriteTimeUtc(folder)).Max();

    /// <summary>The lock in <paramref name="file"/> when no run holds it now; null when one does.</summary>
    private static FileStream? TryLock(string file)
    {
        try
        {
            return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException e) when (IsHeld(e))
        {
            return null;
        }
    }

    /// <summary>
    /// Takes the lock on a tool's install: the file &lt;root&gt;\.setup\&lt;id&gt;-&lt;version&gt;.lock, held open by one run at a
    /// time (in this process and others); another run says that it waits, and does. A run that is killed holds nothing: the
    /// system closes its files. The file is deleted as it is closed. On Windows the system does that, however the run ended.
    /// On Linux and macOS .NET does, and the lock is flock's: a killed run's file stays, unlocked, and the next run takes
    /// it; a file deleted between its opening and its locking is opened again (.NET 10's SafeFileHandle.Unix.cs, Init, does
    /// so for just these options). A file system without flock (some network drives) locks nothing: no run waits there.
    /// </summary>
    private async Task<FileStream> LockAsync(ToolEntry entry, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Root, WorkFolder);
        var file = Path.Combine(folder, $"{entry.Id}-{entry.Version}.lock");
        var waiting = false;
        var refusals = 0;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(folder);
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException e) when (IsHeld(e))
            {
                refusals = 0;
                if (!waiting)
                {
                    waiting = true;
                    Line?.Invoke($"{entry.Id} {entry.Version}: another chipsharp setup is installing it; waiting for it to finish");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a run that ends deletes the file, and the folder when nothing is left in it: Windows can refuse both for that
                // moment. A tools folder that cannot be written refuses them every time.
                if (++refusals == LockRefusals)
                {
                    throw new ChipSharpException($"{entry.Name} ({entry.Id} {entry.Version}) cannot be installed: the tools folder " +
                        $"{Root} cannot be written ({e.Message.TrimEnd('.')}). Give another folder with --tools-dir, or set " +
                        $"{InstalledTools.RootVariable}.", e);
                }
            }

            await Task.Delay(LockPoll, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// True for the error of opening a file another process holds: Windows' ERROR_SHARING_VIOLATION (32), elsewhere flock's
    /// EWOULDBLOCK, which .NET gives as the error's number (11 on Linux, 35 on macOS).
    /// </summary>
    private static bool IsHeld(IOException e) =>
        (e.HResult & 0xFFFF) == (OperatingSystem.IsWindows() ? 32 : OperatingSystem.IsMacOS() ? 35 : 11);

    /// <summary>Downloads into <paramref name="file"/>, then checks its size and SHA-256; a download that differs is deleted.</summary>
    private async Task DownloadAsync(ToolEntry entry, ToolDownload download, string file, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long count = 0;
        var (content, length) = await _source.OpenAsync(download.Url, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            await using (output.ConfigureAwait(false))
            {
                var buffer = new byte[1 << 16];
                while (true)
                {
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    stall.CancelAfter(StallLimit);
                    int read;
                    try
                    {
                        read = await content.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new ChipSharpException($"{entry.Name} ({entry.Id}): the download from {download.Url} stalled " +
                            $"(nothing came for {StallLimit.TotalMinutes:0} minutes after {Sizes.Text(count)}).");
                    }
                    catch (IOException e)
                    {
                        throw new ChipSharpException($"{entry.Name} ({entry.Id}): the download from {download.Url} broke off " +
                            $"after {Sizes.Text(count)}: {e.Message}", e);
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    count += read;
                    Downloaded?.Invoke(count, length ?? download.Size);
                }
            }
        }

        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        var wrongSize = download.Size is { } size && size != count;
        if (wrongSize || !string.Equals(actual, download.Sha256, StringComparison.Ordinal))
        {
            File.Delete(file);
            var sizes = wrongSize
                ? string.Create(CultureInfo.InvariantCulture, $" It is {count} bytes, not the {download.Size} the list says.")
                : "";
            throw new ChipSharpException(
                $"The download of {entry.Name} {entry.Version} ({entry.Id}, {download.Url}) is not the file " +
                $"{_manifest.Source} names: its SHA-256 is {actual}, and the list's is {download.Sha256}.{sizes} It was " +
                "deleted, nothing was unpacked and nothing was installed. The file at that URL has changed, or the download " +
                "was tampered with: do not use it until the list is checked.");
        }
    }

    /// <summary>Unpacks <paramref name="file"/> into <paramref name="folder"/> by its kind, leaving out its "exclude" paths.</summary>
    private static async Task UnpackAsync(ToolEntry entry, ToolDownload download, string fileName, string file, string folder,
        string? unpacker, CancellationToken cancellationToken)
    {
        var skip = new Exclusions(download);
        try
        {
            switch (download.Archive)
            {
                case ArchiveKind.Zip:
                    ExtractZip(file, folder, skip);
                    break;

                case ArchiveKind.TarGz:
                    var compressed = File.OpenRead(file);
                    await using (compressed.ConfigureAwait(false))
                    {
                        var gzip = new GZipStream(compressed, CompressionMode.Decompress);
                        await using (gzip.ConfigureAwait(false))
                        {
                            await ExtractTarAsync(gzip, folder, skip, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    break;

                case ArchiveKind.TarXz or ArchiveKind.TarBz2 when unpacker is not null:
                    // 7zr (xz) or 7-Zip (bzip2) undoes the compression onto its standard output; the tar is read as it comes
                    await StreamTarAsync(entry, unpacker, ["x", "-so", file], folder, skip, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case ArchiveKind.TarXz or ArchiveKind.TarBz2:
                    // on Linux and macOS the system's xz or bzip2 does it (xz -dc, bzip2 -dc)
                    var decompressor = download.Archive == ArchiveKind.TarXz ? "xz" : "bzip2";
                    await StreamTarAsync(entry, SystemProgram(entry, decompressor), ["-dc", file], folder, skip,
                        cancellationToken).ConfigureAwait(false);
                    break;

                case ArchiveKind.SevenZip or ArchiveKind.Nsis:
                    // 7-Zip reads an NSIS installer's files as it does a 7z's: the installer itself never runs
                    List<string> arguments = ["x", "-y", "-o" + folder, .. skip.Switches, file];
                    var name = Path.GetFileNameWithoutExtension(unpacker!);
                    var (exitCode, output) = await ProgrammerTool.RunAsync(name, unpacker!, arguments, cancellationToken)
                        .ConfigureAwait(false);
                    if (exitCode != 0)
                    {
                        throw new ChipSharpException($"{entry.Name} ({entry.Id}) could not be unpacked: {name} ('{unpacker}') " +
                            $"ended with exit code {exitCode}.{ProgrammerTool.Said(name, output)}");
                    }

                    skip.DeleteFrom(folder);
                    break;

                case ArchiveKind.File:
                    var program = Path.Combine(folder, download.Root, fileName);
                    Directory.CreateDirectory(Path.GetDirectoryName(program)!);
                    File.Copy(file, program);
                    break;

                default:
                    throw new ChipSharpException($"{entry.Name} ({entry.Id}): '{download.Archive}' downloads are not unpacked by " +
                        "this chipsharp.");
            }
        }
        catch (Exception e) when (e is InvalidDataException or FormatException or EndOfStreamException or IOException
                                      or UnauthorizedAccessException)
        {
            throw new ChipSharpException(
                $"{entry.Name} ({entry.Id}): its {ToolManifest.Kind(download.Archive)} from {download.Url} cannot be unpacked: {e.Message}", e);
        }
    }

    /// <summary>
    /// A zip's entries into <paramref name="folder"/>, none outside it, those excluded left out; on Linux and macOS a
    /// symbolic link stays one, when what it names is inside the folder (ESP-IDF's zip has a few).
    /// </summary>
    private static void ExtractZip(string file, string folder, Exclusions skip)
    {
        using var zip = ZipFile.OpenRead(file);
        foreach (var item in zip.Entries)
        {
            var name = item.FullName.Replace('\\', '/');
            if (skip.Excludes(name))
            {
                continue;
            }

            var path = Inside(folder, name);
            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!OperatingSystem.IsWindows() && IsZipLink(item))
            {
                // a symbolic link a zip made on Unix holds (its target is the entry's bytes): a link here too, when what it
                // names is inside the folder, as a tar's; on Windows it stays the small file of its target's name
                using var reader = new StreamReader(item.Open());
                var target = reader.ReadToEnd();
                if (Path.IsPathRooted(target))
                {
                    throw new InvalidDataException($"'{name}' is a link to '{target}', outside the folder it is unpacked into.");
                }

                Inside(folder, Path.GetRelativePath(folder,
                    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, target))).Replace('\\', '/'));
                File.Delete(path);
                File.CreateSymbolicLink(path, target);
                continue;
            }

            item.ExtractToFile(path, overwrite: true);
        }
    }

    /// <summary>
    /// True for a zip entry that is a symbolic link: the file type link (S_IFLNK) in the Unix mode that the high 16 bits of
    /// its external attributes hold (a zip made on Unix; one made on Windows has 0 there).
    /// </summary>
    private static bool IsZipLink(ZipArchiveEntry item) =>
        ((item.ExternalAttributes >> 16) & 0xF000) == 0xA000;

    /// <summary>
    /// A tar's entries into <paramref name="folder"/>, none outside it, those excluded left out. On Windows a link (hard or
    /// symbolic) becomes a copy of the file it names, as Windows makes a symbolic link for an administrator only; elsewhere
    /// a symbolic link stays one (LLVM's clang++ and ld.lld are links to clang and lld), when what it names is inside the
    /// folder, and a hard link becomes a copy.
    /// </summary>
    private static async Task ExtractTarAsync(Stream stream, string folder, Exclusions skip, CancellationToken cancellationToken)
    {
        var links = new List<(string Path, string Target)>();
        var reader = new TarReader(stream, leaveOpen: true);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } item)
            {
                var name = item.Name.Replace('\\', '/');
                while (name.StartsWith("./", StringComparison.Ordinal))
                {
                    name = name[2..];
                }

                if (name.Length == 0 || skip.Excludes(name))
                {
                    continue;
                }

                var path = Inside(folder, name);
                switch (item.EntryType)
                {
                    case TarEntryType.Directory:
                        Directory.CreateDirectory(path);
                        break;
                    case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        await item.ExtractToFileAsync(path, overwrite: true, cancellationToken).ConfigureAwait(false);
                        break;
                    case TarEntryType.HardLink:
                        // a hard link names its file from the archive's top
                        links.Add((path, Inside(folder, item.LinkName.Replace('\\', '/'))));
                        break;
                    case TarEntryType.SymbolicLink:
                        // a symbolic link names its file from the link's own folder
                        var target = Inside(folder, Path.GetRelativePath(folder,
                            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, item.LinkName))).Replace('\\', '/'));
                        if (!OperatingSystem.IsWindows() && !Path.IsPathRooted(item.LinkName))
                        {
                            // the link itself, as the archive has it (relative, and checked to stay inside the folder)
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            File.Delete(path);
                            File.CreateSymbolicLink(path, item.LinkName);
                        }
                        else
                        {
                            links.Add((path, target));
                        }

                        break;
                    default:
                        // devices, FIFOs and the like: nothing a tool needs
                        break;
                }
            }
        }

        // the links last, when what they name is there (a link to a link too, a pass later)
        for (var pass = 0; links.Count > 0 && pass < 8; pass++)
        {
            foreach (var link in links.ToList())
            {
                if (File.Exists(link.Target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(link.Path)!);
                    File.Copy(link.Target, link.Path, overwrite: true);
                    links.Remove(link);
                }
                else if (Directory.Exists(link.Target))
                {
                    Merge(link.Target, link.Path, move: false);
                    links.Remove(link);
                }
            }
        }
    }

    /// <summary>
    /// Runs <c>&lt;7-Zip&gt; x -so &lt;file&gt;</c> (or, on Linux and macOS, <c>xz -dc &lt;file&gt;</c> or
    /// <c>bzip2 -dc &lt;file&gt;</c>) and reads the tar it writes as it comes.
    /// </summary>
    private static async Task StreamTarAsync(ToolEntry entry, string unpacker, IReadOnlyList<string> arguments,
        string folder, Exclusions skip, CancellationToken cancellationToken)
    {
        var name = Path.GetFileNameWithoutExtension(unpacker);
        var start = new ProcessStartInfo(unpacker)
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

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new ChipSharpException($"{name} ('{unpacker}') could not be started.");
        }
        catch (Win32Exception e)
        {
            throw new ChipSharpException($"{name} ('{unpacker}') could not be started: {e.Message}", e);
        }

        using (process)
        {
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            var output = process.StandardOutput.BaseStream;
            try
            {
                await ExtractTarAsync(output, folder, skip, cancellationToken).ConfigureAwait(false);

                // what follows the tar's end (7-Zip pads it), so that the program is not left writing into a full pipe
                await output.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is InvalidDataException or FormatException or EndOfStreamException or IOException
                                          or OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                if (e is OperationCanceledException)
                {
                    throw;
                }

                throw new ChipSharpException($"{entry.Name} ({entry.Id}) could not be unpacked: the tar {name} ('{unpacker}') " +
                    $"wrote is broken ({e.Message}).{ProgrammerTool.Said(name, await errors.ConfigureAwait(false))}", e);
            }

            if (process.ExitCode != 0)
            {
                throw new ChipSharpException($"{entry.Name} ({entry.Id}) could not be unpacked: {name} ('{unpacker}') ended " +
                    $"with exit code {process.ExitCode}.{ProgrammerTool.Said(name, await errors.ConfigureAwait(false))}");
            }
        }
    }

    /// <summary>The full path of <paramref name="name"/> in <paramref name="folder"/>; an error for one that would be outside it.</summary>
    private static string Inside(string folder, string name)
    {
        var top = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine(top, name));
        var within = top.EndsWith(Path.DirectorySeparatorChar) ? top : top + Path.DirectorySeparatorChar;
        // names compared as the file system compares them: on Linux "../Tools" is not "../tools"
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return path.StartsWith(within, comparison) || string.Equals(path, top, comparison)
            ? path
            : throw new InvalidDataException($"'{name}' would be outside the folder it is unpacked into.");
    }

    /// <summary>
    /// Moves (or copies) everything in <paramref name="source"/> into <paramref name="target"/>, which is made when it is not
    /// there; a file both have is replaced by the source's.
    /// </summary>
    private static void Merge(string source, string target, bool move = true)
    {
        if (move && !Directory.Exists(target))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(source, target);
            return;
        }

        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            var to = Path.Combine(target, Path.GetFileName(file));
            if (move)
            {
                File.Move(file, to, overwrite: true);
            }
            else
            {
                File.Copy(file, to, overwrite: true);
            }
        }

        foreach (var folder in Directory.GetDirectories(source))
        {
            Merge(folder, Path.Combine(target, Path.GetFileName(folder)), move);
        }
    }

    private static void WriteInfo(ToolEntry entry, ToolDownload download, string folder)
    {
        var info = new JsonObject
        {
            ["id"] = entry.Id,
            ["version"] = entry.Version,
            ["sha256"] = download.Sha256,
            ["installed"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["exe"] = entry.Exe,
            ["url"] = download.Url.ToString(),
        };
        if (download.Also.Count > 0)
        {
            info["also"] = new JsonArray([.. download.Also.Select(also => (JsonNode)new JsonObject
            {
                ["url"] = also.Url.ToString(),
                ["sha256"] = also.Sha256,
            })]);
        }

        File.WriteAllText(Path.Combine(folder, InstalledTools.InfoFile),
            info.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
    }

    /// <summary>"'bin', 'include', 'lib' and 3 files": what a folder has, for a message.</summary>
    private static string Listing(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return "nothing";
        }

        var folders = Directory.GetDirectories(folder).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var parts = folders.Take(8).Select(name => $"'{name}'").Concat(files.Take(4).Select(name => $"'{name}'")).ToList();
        if (folders.Count + files.Count > parts.Count)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{folders.Count + files.Count - parts.Count} more"));
        }

        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    /// <summary>The last part of a URL's path, for a "file" of "also": "tool.exe".</summary>
    private static string FileName(Uri url) => Uri.UnescapeDataString(url.Segments[^1]).Trim('/') is { Length: > 0 } name
        ? name
        : "download";

    /// <summary>
    /// The name's ending a download is saved with: its kind's, except a 7z that is a self-extracting .exe (7-Zip's own
    /// installer), which keeps ".exe": 7zr looks for the archive after the program's part only in a file named .exe
    /// ("download0.7z" it opens as a plain 7z at its start: "Cannot open the file as [7z] archive").
    /// </summary>
    private static string Extension(ToolDownload download) =>
        download.Archive == ArchiveKind.SevenZip && FileName(download.Url).EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? ".exe"
            : Extension(download.Archive);

    private static string Extension(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => ".zip",
        ArchiveKind.TarGz => ".tar.gz",
        ArchiveKind.TarXz => ".tar.xz",
        ArchiveKind.TarBz2 => ".tar.bz2",
        ArchiveKind.SevenZip => ".7z",
        ArchiveKind.Nsis => ".exe",
        _ => ".download",
    };

    /// <summary>
    /// The system's own <paramref name="program"/> (xz, bzip2) on the PATH, which undoes a tar's compression on Linux and
    /// macOS; an error that says how to install it when it is not there.
    /// </summary>
    private static string SystemProgram(ToolEntry entry, string program)
    {
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder, program)).FirstOrDefault(File.Exists);
        return found ?? throw new ChipSharpException($"{entry.Name} ({entry.Id}) could not be unpacked: its download needs " +
            $"the program {program}, which is not on the PATH. Install it with the system's package manager (the package " +
            $"{(program == "xz" ? "xz-utils on Debian and Ubuntu, xz on Fedora and Arch" : "bzip2")}), then run setup again.");
    }

    /// <summary>Lets everyone who may read <paramref name="program"/> run it (chmod a+x, as far as it is readable).</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void MakeRunnable(string program)
    {
        var mode = File.GetUnixFileMode(program);
        var runnable = mode | UnixFileMode.UserExecute
            | (mode.HasFlag(UnixFileMode.GroupRead) ? UnixFileMode.GroupExecute : UnixFileMode.None)
            | (mode.HasFlag(UnixFileMode.OtherRead) ? UnixFileMode.OtherExecute : UnixFileMode.None);
        if (runnable != mode)
        {
            File.SetUnixFileMode(program, runnable);
        }
    }

    /// <summary>
    /// "tar.xz (7zr, then .NET)": the kind and what unpacks it, for the progress line; <paramref name="system"/> when the
    /// system's xz or bzip2 undoes a tar's compression (Linux, macOS).
    /// </summary>
    private static string Describe(ArchiveKind kind, bool system) => (kind, system) switch
    {
        (ArchiveKind.TarXz, true) => "tar.xz (xz, then .NET)",
        (ArchiveKind.TarBz2, true) => "tar.bz2 (bzip2, then .NET)",
        _ => Describe(kind),
    };

    /// <summary>"tar.xz (7zr and .NET)": the kind and what unpacks it, for the progress line.</summary>
    private static string Describe(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => "zip (.NET)",
        ArchiveKind.TarGz => "tar.gz (.NET)",
        ArchiveKind.TarXz => "tar.xz (7zr, then .NET)",
        ArchiveKind.TarBz2 => "tar.bz2 (7-Zip, then .NET)",
        ArchiveKind.SevenZip => "7z (7zr)",
        ArchiveKind.Nsis => "NSIS installer (7-Zip; it is not run)",
        _ => "file (copied)",
    };

    private static void Delete(string folder)
    {
        for (var attempt = 1; Directory.Exists(folder); attempt++)
        {
            try
            {
                // a tool's InfoFile first: should the run be killed on the way, what is left does not count as installed
                File.Delete(Path.Combine(folder, InstalledTools.InfoFile));
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 10)
            {
                // a virus scanner, or a program that has just ended, can hold a file for a moment
                Thread.Sleep(TimeSpan.FromMilliseconds(100 * attempt));
            }
        }
    }

    /// <summary>The name an older ChipSharp gave a work folder: Path.GetRandomFileName's, eight letters or digits, a dot, three more.</summary>
    [GeneratedRegex(@"^[a-z0-9]{8}\.[a-z0-9]{3}$")]
    private static partial Regex OlderName();

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // another setup is using it
        }
    }

    /// <summary>A download's "exclude": paths in the archive, below its "root", that are not unpacked.</summary>
    private sealed class Exclusions(ToolDownload download)
    {
        private readonly List<string> _paths =
            [.. download.Exclude.Select(path => download.Root.Length == 0 ? path : $"{download.Root}/{path}")];

        /// <summary>7-Zip's switches that leave them out: -x!path (a folder with all in it).</summary>
        public IEnumerable<string> Switches => _paths.Select(path => "-x!" + path.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>True for an entry (its path in the archive, / between its parts) that is one of them, or in one.</summary>
        public bool Excludes(string name)
        {
            var path = name.TrimEnd('/');
            return _paths.Any(excluded => string.Equals(path, excluded, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(excluded + "/", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Deletes them from what a program unpacked, should it have left one there.</summary>
        public void DeleteFrom(string folder)
        {
            foreach (var path in _paths.Select(excluded => Path.Combine(folder, excluded.Replace('/', Path.DirectorySeparatorChar))))
            {
                if (Directory.Exists(path))
                {
                    Delete(path);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
