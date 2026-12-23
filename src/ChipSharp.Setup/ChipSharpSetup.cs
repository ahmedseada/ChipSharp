using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Setup;

/// <summary>What <c>chipsharp setup</c> is asked for: the boards, their tools, the list and the tools folder.</summary>
public sealed class SetupRequest
{
    /// <summary>What is set up, for the lines: "uno", "every board".</summary>
    public required string What { get; init; }

    /// <summary>The command that installs what is missing, for the lines: "chipsharp setup -t uno".</summary>
    public required string Command { get; init; }

    /// <summary>The targets (one board, or every target), whose "tools" are set up.</summary>
    public required IReadOnlyList<TargetDescription> Targets { get; init; }

    /// <summary>The emulators' tools too ("emulate").</summary>
    public bool WithEmulators { get; init; }

    /// <summary>
    /// What a program that uses Wifi builds with too ("wifi": ESP-IDF, its GCC, CMake, Ninja and its Python, on a board whose
    /// chip file has an "espIdf" block): <c>--with-wifi</c>, the coordinator's decision of 2026-12-20 (about 0.8 GB to
    /// download, every board without it as before).
    /// </summary>
    public bool WithWifi { get; init; }

    /// <summary>
    /// The outside tools the boards' own flashers replaced too ("fallback": probe-rs where the flasher is "stlink"), which
    /// <c>chipsharp flash --flasher &lt;tool&gt;</c> runs instead: <c>--with-fallback</c>.
    /// </summary>
    public bool WithFallback { get; init; }

    /// <summary>The tools to download.</summary>
    public required ToolManifest Manifest { get; init; }

    /// <summary>Where the tools go: --tools-dir, else <see cref="InstalledTools.Root"/>.</summary>
    public required string ToolsRoot { get; init; }

    /// <summary>The tools folder build and flash look in without --tools-dir; null when there is none.</summary>
    public string? DefaultRoot { get; init; }

    /// <summary>Installs a Python's packages (esp-idf-python's): pip, by default.</summary>
    public IPackageInstaller Packages { get; init; } = new PipPackages();

    /// <summary>Reads the environment variables (for the line that says a variable named a tool).</summary>
    public Func<string, string?> Environment { get; init; } = System.Environment.GetEnvironmentVariable;

    /// <summary>The targets' tools together.</summary>
    public TargetTools Tools => TargetTools.Union(Targets.Select(TargetTools.Read));

    /// <summary>The first target that needs the tool <paramref name="id"/>.</summary>
    public TargetDescription? TargetFor(string id) => Targets.FirstOrDefault(target =>
        TargetTools.Read(target) is var tools && tools.Build.Concat(tools.Wifi).Concat(tools.Flash).Concat(tools.Fallback).Concat(tools.Emulate)
            .Contains(id, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// <c>chipsharp setup</c>: the tools a board needs (its target file's "tools"), each found where a build or a flash would
/// take it, else installed from setup/tools.json into the tools folder (<see cref="ToolInstaller"/>); and the drivers its
/// USB devices need, which it cannot install, as hints. <see cref="Check"/> only says where each tool is and what is
/// missing (offline); <see cref="InstallAsync"/> installs what is missing. Both return the exit code: 0 when every tool
/// is there, 1 when one is not.
/// </summary>
public static class ChipSharpSetup
{
    /// <summary>The width of a tool's id in the lines: 13, or more when an id of the request is longer (esp-idf-python).</summary>
    private const int IdWidth = 13;

    /// <summary>
    /// Says where each tool of the request is, or that it is missing and why, then the drivers' hints (with what Windows
    /// says of each) and how much installing the missing ones would download. Nothing is downloaded or changed.
    /// </summary>
    public static int Check(SetupRequest request, IToolLocator locator, DriverCheck drivers, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(output);

        var tools = request.Tools;
        var needed = Needed(request, tools);
        var width = Width(needed);
        var installer = new ToolInstaller(request.ToolsRoot, request.Manifest, new NoDownloads());
        output.WriteLine($"Tools for {request.What} ({Uses(tools, request)}), the tools folder {request.ToolsRoot}:");
        var missing = new List<ToolEntry>();
        foreach (var entry in needed)
        {
            var use = tools.Use(entry.Id);
            var (path, why) = Where(request, locator, entry);
            if (path is not null)
            {
                output.WriteLine($"  {entry.Id.PadRight(width)}{use,-8} found    {Describe(request, entry, path)}");
            }
            else
            {
                missing.Add(entry);
                output.WriteLine($"  {entry.Id.PadRight(width)}{use,-8} missing  {why}");
                if (entry.Download is null && entry.Unavailable is { } reason)
                {
                    // no download for this computer (no official Linux build): setup cannot install it, and says why
                    output.WriteLine($"  {new string(' ', width + 8)} setup has no {ToolManifest.Platform} download of it: {reason}");
                }
            }
        }

        if (needed.Count == 0)
        {
            output.WriteLine("  none: ChipSharp builds and flashes it with nothing else");
        }

        Fallback(request, tools, output);
        Emulators(request, tools, output);
        WifiTools(request, tools, installer, output);
        Drivers(tools, drivers, output);
        if (missing.Count == 0)
        {
            output.WriteLine($"Every tool {request.What} needs is here.");
            Note(request, output);
            return 0;
        }

        var sizes = missing.Select(entry => (entry, Size: installer.DownloadSize(entry))).ToList();
        var total = sizes.All(item => item.Size is not null) ? sizes.Sum(item => item.Size!.Value) : (long?)null;
        var each = string.Join(", ", sizes.Select(item => item.Size is { } size ? $"{item.entry.Id} {Sizes.Text(size)}" : item.entry.Id));
        var count = missing.Count == 1 ? "1 tool is" : string.Create(CultureInfo.InvariantCulture, $"{missing.Count} tools are");
        output.WriteLine($"{count} missing: {request.Command} installs {(missing.Count == 1 ? "it" : "them")}, downloading " +
            $"{(total is { } bytes ? Sizes.Text(bytes) : "them")} ({each}).");
        Note(request, output);
        return 1;
    }

    /// <summary>
    /// Installs each tool of the request that is not found (one found anywhere a build or a flash looks is left as it is),
    /// one line or a few each; then the drivers' hints. A tool that cannot be installed stops the run with its error.
    /// </summary>
    public static async Task<int> InstallAsync(SetupRequest request, IToolLocator locator, DriverCheck drivers,
        IDownloadSource source, TextWriter output, Action<long, long?>? downloaded = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);

        var tools = request.Tools;
        var needed = Needed(request, tools);
        var width = Width(needed);
        var installer = new ToolInstaller(request.ToolsRoot, request.Manifest, source)
        {
            Line = line => output.WriteLine($"  {line}"),
            Downloaded = downloaded,
            Packages = request.Packages,
        };
        output.WriteLine($"Setting up {request.What} ({Uses(tools, request)}) in {request.ToolsRoot}");

        // what is there already, and what is not
        var toInstall = new List<ToolEntry>();
        foreach (var entry in needed)
        {
            if (installer.Installed(entry) is { } installed)
            {
                output.WriteLine($"  {entry.Id.PadRight(width)}installed already: {installed.Program}");
            }
            else if (Where(request, locator, entry) is ({ } found, _) && !Under(request.ToolsRoot, found))
            {
                output.WriteLine($"  {entry.Id.PadRight(width)}found: {Describe(request, entry, found)}");
            }
            else
            {
                toInstall.Add(entry);
            }
        }

        var problems = 0;
        if (toInstall.Count > 0)
        {
            var sizes = toInstall.Select(entry => (entry, Size: installer.DownloadSize(entry))).ToList();
            var each = string.Join(", ", sizes.Select(item => item.Size is { } size ? $"{item.entry.Id} {Sizes.Text(size)}" : item.entry.Id));
            output.WriteLine(sizes.All(item => item.Size is not null)
                ? $"  to download: {Sizes.Text(sizes.Sum(item => item.Size!.Value))} ({each})"
                : $"  to download: {each}");
        }

        foreach (var entry in toInstall)
        {
            if (entry.Download is null)
            {
                problems++;
                output.WriteLine(entry.Unavailable is { } reason
                    ? $"  {entry.Id.PadRight(width)}missing: setup has no {ToolManifest.Platform} download of it: {reason}"
                    : $"  {entry.Id.PadRight(width)}missing: {request.Manifest.Source} has no {ToolManifest.Platform} " +
                      $"download of it; install it by hand{(entry.Homepage is null ? "" : $" ({entry.Homepage})")}");
                continue;
            }

            var installed = await installer.InstallAsync(entry, cancellationToken).ConfigureAwait(false);

            // the program installed must be what a build or a flash now finds: a variable set elsewhere wins over it
            var (found, why) = Where(request, locator, entry);
            if (found is null)
            {
                problems++;
                output.WriteLine($"  note: {entry.Id} is installed in {installed.Folder}, but ChipSharp does not find it: {why}");
            }
            else if (!Under(installed.Folder, found))
            {
                output.WriteLine($"  note: {entry.Id} is installed in {installed.Folder}, but ChipSharp takes {found} first");
            }
        }

        Fallback(request, tools, output);
        Emulators(request, tools, output);
        WifiTools(request, tools, installer, output);
        Drivers(tools, drivers, output);
        output.WriteLine(problems == 0
            ? $"{Capital(request.What)} is set up: {request.Command} --check says where each tool is."
            : $"{Capital(request.What)} is not set up: see the notes above.");
        Note(request, output);
        return problems == 0 ? 0 : 1;
    }

    /// <summary>The request's tools as the list has them, in order; an error for one the list does not have.</summary>
    private static List<ToolEntry> Needed(SetupRequest request, TargetTools tools)
    {
        var entries = new List<ToolEntry>();
        foreach (var id in tools.Needed(request.WithEmulators, request.WithWifi, request.WithFallback))
        {
            if (!request.Manifest.Tools.TryGetValue(id, out var entry))
            {
                var target = request.TargetFor(id);
                throw new ChipSharpException($"Target '{target?.Name ?? request.What}' needs the tool '{id}' (its \"tools\"), " +
                    $"which {request.Manifest.Source} does not list.");
            }

            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>Where the locator finds the tool, or why it does not (the first sentence of its message).</summary>
    private static (string? Path, string Why) Where(SetupRequest request, IToolLocator locator, ToolEntry entry)
    {
        try
        {
            return (locator.Find(entry, request.TargetFor(entry.Id)), "");
        }
        catch (ChipSharpException e)
        {
            return (null, FirstSentence(e.Message));
        }
    }

    /// <summary>
    /// "D:\Tools\zig\zig.exe", with "(chipsharp setup's, 0.17.1)" when it is in the tools folder, or "(CHIPSHARP_ZIG)" when
    /// its variable named it.
    /// </summary>
    private static string Describe(SetupRequest request, ToolEntry entry, string path)
    {
        if (Under(request.ToolsRoot, path) && InstalledTools.FindIn(request.ToolsRoot, entry.Id) is { } tool && Under(tool.Folder, path))
        {
            return $"{path} (chipsharp setup's, {tool.Version})";
        }

        return entry.Variable is { } variable && request.Environment(variable) is { } value && !string.IsNullOrWhiteSpace(value)
            ? $"{path} ({variable})"
            : path;
    }

    /// <summary>
    /// The fallback flashers' tools a request leaves out, in a line: "(--with-fallback adds probe-rs: what chipsharp flash
    /// --flasher probe-rs runs in place of the board's own flasher)". A tool another list of the request installs is not in
    /// it: the board's build and flash tools, the Wi-Fi build's with --with-wifi (esptool, which the ESP-IDF build runs),
    /// the emulators' with --with-emulators.
    /// </summary>
    private static void Fallback(SetupRequest request, TargetTools tools, TextWriter output)
    {
        // a board that inherits the list but flashes with the tool itself (esptool) has nothing to add, nor one whose
        // Wi-Fi build list has it, with --with-wifi
        IEnumerable<string> installed =
        [
            .. tools.Build, .. tools.Flash, .. request.WithWifi ? tools.Wifi : [], .. request.WithEmulators ? tools.Emulate : [],
        ];
        var extra = tools.Fallback.Except(installed, StringComparer.OrdinalIgnoreCase).ToList();
        if (!request.WithFallback && extra.Count > 0)
        {
            var which = extra.Count == 1 ? extra[0] : "<tool>";
            output.WriteLine($"  (--with-fallback adds {string.Join(", ", extra)}: what chipsharp flash --flasher " +
                $"{which} runs in place of the board's own flasher)");
        }
    }

    /// <summary>The emulators' tools a request leaves out, in a line.</summary>
    private static void Emulators(SetupRequest request, TargetTools tools, TextWriter output)
    {
        if (!request.WithEmulators && tools.Emulate.Count > 0)
        {
            output.WriteLine($"  (--with-emulators adds {string.Join(", ", tools.Emulate)}: " +
                "what the repository's simulators and emulators run on)");
        }
    }

    /// <summary>
    /// The Wi-Fi build's tools a request leaves out, in a line, with what installing them downloads: "(--with-wifi adds
    /// esp-idf, xtensa-esp-elf, cmake, ninja, esp-idf-python: what a program that uses Wifi, Ble, EspNow, ThreadNetwork,
    /// Zigbee or Ethernet builds with, 0.8 GB to download)" (EspIdfTools.Uses).
    /// </summary>
    private static void WifiTools(SetupRequest request, TargetTools tools, ToolInstaller installer, TextWriter output)
    {
        if (request.WithWifi || tools.Wifi.Count == 0)
        {
            return;
        }

        var sizes = tools.Wifi.Select(id => request.Manifest.Tools.TryGetValue(id, out var entry) ? installer.DownloadSize(entry) : null).ToList();
        var size = sizes.All(s => s is not null) ? $", {Sizes.Text(sizes.Sum(s => s!.Value))} to download" : "";
        output.WriteLine($"  (--with-wifi adds {string.Join(", ", tools.Wifi)}: what a program that uses " +
            $"{ChipSharp.Toolchain.EspIdf.EspIdfTools.Uses} builds with{size})");
    }

    /// <summary>The id column's width: 13, or the longest id and a space.</summary>
    private static int Width(IReadOnlyList<ToolEntry> needed) => Math.Max(IdWidth, needed.Select(entry => entry.Id.Length + 1).DefaultIfEmpty(0).Max());

    private static void Drivers(TargetTools tools, DriverCheck drivers, TextWriter output)
    {
        if (tools.Drivers.Count == 0)
        {
            return;
        }

        output.WriteLine(drivers.Heading);
        foreach (var hint in tools.Drivers)
        {
            output.WriteLine($"  {drivers.Show(hint)}");
            if (drivers.Check(hint) is { } said)
            {
                output.WriteLine($"    {said}");
            }
        }
    }

    /// <summary>When the tools went elsewhere than build and flash look: how to make them look there.</summary>
    private static void Note(SetupRequest request, TextWriter output)
    {
        if (request.DefaultRoot is { } root && !string.Equals(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar),
                request.ToolsRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine($"note: build and flash look for the tools in {root}: set {InstalledTools.RootVariable}=" +
                $"{request.ToolsRoot} for them to look here.");
        }
    }

    /// <summary>"build, flash", "build, wifi, flash", or "build, flash, emulate".</summary>
    private static string Uses(TargetTools tools, SetupRequest request) =>
        string.Join(", ", new[] { ("build", true), ("wifi", request.WithWifi && tools.Wifi.Count > 0), ("flash", tools.Flash.Count > 0),
                ("fallback", request.WithFallback && tools.Fallback.Except(tools.Flash, StringComparer.OrdinalIgnoreCase).Any()), ("emulate", request.WithEmulators) }
            .Where(use => use.Item2).Select(use => use.Item1));

    /// <summary>
    /// Whether <paramref name="path"/> is in <paramref name="folder"/>, or the folder itself, which a tool that is no program is
    /// found as (ESP-IDF, Espressif's Zigbee stack).
    /// </summary>
    private static bool Under(string folder, string path)
    {
        var top = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (Path.GetFullPath(path.Split(' ')[0]).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .StartsWith(top, StringComparison.OrdinalIgnoreCase);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A message's first sentence: up to the first ". " outside parentheses.</summary>
    internal static string FirstSentence(string message)
    {
        var depth = 0;
        for (var i = 0; i < message.Length - 1; i++)
        {
            switch (message[i])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '.' when depth == 0 && message[i + 1] is ' ' or '\n' or '\r':
                    return message[..(i + 1)];
            }
        }

        return message;
    }

    /// <summary>The source of a run that downloads nothing (<see cref="Check"/>).</summary>
    private sealed class NoDownloads : IDownloadSource
    {
        public Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("chipsharp setup --check downloads nothing.");
    }
}
