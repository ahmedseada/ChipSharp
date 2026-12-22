using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>What the ESP-IDF toolchain of one build works with (<see cref="EspIdfToolchain"/>).</summary>
public sealed record EspIdfToolchainOptions
{
    /// <summary>The build's own folder for the toolchain's files (BuildContext.WorkFolder).</summary>
    public required string OutputFolder { get; init; }

    /// <summary>The program's file name without extension, e.g. "WifiProto".</summary>
    public required string ProgramName { get; init; }

    /// <summary>esp-clang's clang, as the clang toolchain takes it (null: the target's "clang.llvm").</summary>
    public string? ClangPath { get; init; }

    /// <summary>esp-clang's bin folder, as the clang toolchain takes it.</summary>
    public string? LlvmBinFolder { get; init; }

    /// <summary>Flags added to every esp-clang compile (the clang toolchain's ExtraFlags: --verify-heap's).</summary>
    public IReadOnlyList<string> ExtraFlags { get; init; } = [];

    /// <summary>
    /// Reuse esp-clang's objects and ESP-IDF's build folder from builds before (false: --no-cache, which builds ESP-IDF
    /// whole in the build's own folder, about a minute).
    /// </summary>
    public bool UseCache { get; init; } = true;

    /// <summary>Where the ESP-IDF projects are kept, one folder per configuration (null: <see cref="EspIdfToolchain.BuildsFolder"/>).</summary>
    public string? BuildsFolder { get; init; }
}

/// <summary>
/// The toolchain "esp-idf" (<see cref="EspIdfBuild.Toolchain"/>): builds a program that reaches an ESP-IDF feature (Wifi)
/// as an ESP-IDF app, for a target <see cref="EspIdfBuild.On"/> made (the Wi-Fi study, section 2.1):
/// <list type="number">
/// <item>esp-clang compiles the program and the runtime's portable files as a chip build does
/// (<see cref="ClangToolchain.CompileOnly"/>: its flags and build cache), with <c>-D</c><see cref="EspIdfBuild.Define"/>;
/// nothing is linked.</item>
/// <item>The ESP-IDF project (<see cref="EspIdfProject"/>) is written around the objects, with the runtime's glue and
/// sdkconfig lines (<see cref="IEspIdfRuntime"/>, the target's runtime among <c>runtimes</c>), in a folder kept for its
/// configuration: ESP-IDF's version and tools, the chip, the network, the features, sdkconfig.defaults and the partition
/// table (<see cref="BuildsFolder"/>\&lt;key&gt;). A file is written only when it changed, so a second program with the same
/// configuration is only linked again (3.7-3.9 s measured: the Wi-Fi study, section 2.1; the handoff of 2026-12-20,
/// section 0). One build at a time uses a folder (a lock file beside it): builds of other configurations run at once.</item>
/// <item>ESP-IDF builds it as idf.py would, without idf.py: CMake configures the folder once (the line idf.py runs,
/// tools/idf_py_actions/tools.py: -G Ninja, PYTHON_DEPS_CHECKED, PYTHON, ESP_PLATFORM, IDF_TARGET, SDKCONFIG,
/// SDKCONFIG_DEFAULTS, CCACHE_ENABLE=0), then Ninja builds; their output goes to build\chipsharp-build.log, whose last
/// lines a failure shows. The environment is <see cref="EspIdfTools.Variables"/>, and ESPTOOL_WRAPPER, through which
/// ESP-IDF runs esptool (components/esptool_py/project_include.cmake: "&lt;python&gt; &lt;wrapper&gt; esptool --chip
/// &lt;target&gt; ..." in place of "&lt;python&gt; -m esptool"): <see cref="WrapperFileName"/> runs the esptool
/// <c>chipsharp flash</c> runs (EsptoolLocator: esptool 5.7.0, Espressif's standalone program, as setup installs it), so
/// the build's Python needs no esptool package (which PyPI has as source only) nor its cryptography.</item>
/// <item>The app's ELF, its map, its image, the bootloader's and the partition table's (<see cref="AppSuffix"/>,
/// <see cref="BootloaderSuffix"/>, <see cref="PartitionsSuffix"/>) and esp_idf_size's report of the map
/// (<see cref="EspIdfSizes.FileSuffix"/>) are copied into the build's own folder; the ELF is the linked program.</item>
/// </list>
/// </summary>
/// <param name="options">The build's settings.</param>
/// <param name="runtimes">The ESP-IDF runtimes, one of which the target names (its "runtime").</param>
public sealed class EspIdfToolchain(EspIdfToolchainOptions options, IReadOnlyList<IEspIdfRuntime> runtimes) : IToolchain
{
    /// <summary>The environment variable that moves <see cref="BuildsFolder"/>.</summary>
    public const string BuildsVariable = "CHIPSHARP_ESP_IDF_BUILDS";

    /// <summary>The app's image beside the ELF in the build's folder: Name.idf-app.bin (the image's Name.bin).</summary>
    public const string AppSuffix = ".idf-app.bin";

    /// <summary>The bootloader's image beside the ELF: Name.idf-bootloader.bin.</summary>
    public const string BootloaderSuffix = ".idf-bootloader.bin";

    /// <summary>The partition table's image beside the ELF: Name.idf-partitions.bin.</summary>
    public const string PartitionsSuffix = ".idf-partitions.bin";

    /// <summary>
    /// ESP-IDF's log of this program's build (CMake's and Ninja's output) beside the ELF: Name.idf-build.log, copied while
    /// the project's folder is still locked, so it is this build's even when other programs of the same configuration
    /// build beside it; kept in the output folder with the intermediates (a companion of the ELF).
    /// </summary>
    public const string LogSuffix = ".idf-build.log";

    /// <summary>The script ESP-IDF's build runs esptool through (ESPTOOL_WRAPPER), in the project's folder.</summary>
    public const string WrapperFileName = "esptool_wrapper.py";

    /// <summary>The log of ESP-IDF's build in its build folder.</summary>
    public const string LogFileName = "chipsharp-build.log";

    /// <summary>Part of every configuration's key: a new layout of the projects makes new folders.</summary>
    private const string KeyVersion = "chipsharp-esp-idf-project 1";

    /// <summary>How long a build waits for another build of the same configuration to finish with its folder.</summary>
    private static readonly TimeSpan LockWait = TimeSpan.FromMinutes(30);

    /// <summary>How long ESP-IDF's build may take.</summary>
    private static readonly TimeSpan BuildTime = TimeSpan.FromMinutes(30);

    private readonly EspIdfToolchainOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly IReadOnlyList<IEspIdfRuntime> _runtimes = runtimes ?? throw new ArgumentNullException(nameof(runtimes));

    public string Name => EspIdfBuild.Toolchain;

    /// <summary>For tests: reads environment variables through this.</summary>
    internal Func<string, string?> Environment { get; init; } = System.Environment.GetEnvironmentVariable;

    /// <summary>For tests: finds the esptool ESP-IDF's build runs (that of <c>chipsharp flash</c>).</summary>
    internal Func<EsptoolTool> FindEsptool { get; init; } = () => new EsptoolFlasher().FindEsptool();

    /// <summary>
    /// <see cref="WrapperFileName"/>: ESP-IDF runs "&lt;python&gt; &lt;it&gt; esptool --chip &lt;target&gt; ..."; it runs
    /// <paramref name="esptool"/> with what follows "esptool".
    /// </summary>
    public static string Wrapper(EsptoolTool esptool)
    {
        ArgumentNullException.ThrowIfNull(esptool);
        static string Literal(string text) => "r\"" + text + "\"";
        return "# ESP-IDF's build runs esptool through this script (ESPTOOL_WRAPPER: ESP-IDF's components/esptool_py/\n" +
            "# project_include.cmake runs \"<python> <this> esptool --chip <target> ...\"): the esptool chipsharp flash runs.\n" +
            "# Written by chipsharp build: src/ChipSharp.Toolchain.EspIdf/EspIdfToolchain.cs\n" +
            "import subprocess\nimport sys\n\n" +
            $"sys.exit(subprocess.call([{string.Join(", ", new[] { esptool.Path }.Concat(esptool.Prefix).Select(Literal))}] + sys.argv[2:]))\n";
    }

    /// <summary>The text of <see cref="EspIdfBuild.GlueHeaderFileName"/>, which the generated component's include folder has.</summary>
    public static string GlueHeader { get; } = Embedded(EspIdfBuild.GlueHeaderFileName);

    /// <summary>
    /// Where the ESP-IDF projects are kept, one folder per configuration: <see cref="BuildsVariable"/>, else
    /// %LOCALAPPDATA%\ChipSharp\idf (a short path: CMake warns of paths past 250 characters, and ESP-IDF's are long).
    /// Deleting it is always safe: the next build of each configuration builds ESP-IDF again.
    /// </summary>
    public static string BuildsFolder(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment(BuildsVariable) is { } set && !string.IsNullOrWhiteSpace(set))
        {
            return Path.GetFullPath(set.Trim().Trim('"'));
        }

        var local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(local)
            ? Path.Combine(Path.GetTempPath(), "chipsharp-idf")
            : Path.Combine(local, "ChipSharp", "idf");
    }

    public LinkedBinary Build(GeneratedCode code, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(target);
        var runtime = RuntimeFor(target);
        var features = EspIdfBuild.FeaturesOf(target);
        var network = EspIdfBuild.Network(target);
        var tools = EspIdfTools.Find(target, Environment);

        var clang = new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = _options.OutputFolder,
            ProgramName = _options.ProgramName,
            ClangPath = _options.ClangPath,
            LlvmBinFolder = _options.LlvmBinFolder,
            ExtraFlags = _options.ExtraFlags,
            UseCache = _options.UseCache,
        });
        // -fno-ident: no .comment in the objects, whose "clang version" text builds of esp-clang write differently (its
        // Linux build "Espressif clang version"): ESP-IDF's GNU ld keeps every object's .comment in the .elf, whose SHA-256
        // the app description holds, so the app is then the same from Windows and Linux (a freestanding build's linker
        // script discards .comment instead)
        var objects = clang.CompileOnly(code, target, ["-D" + EspIdfBuild.Define, "-fno-ident"]);
        var sources = code.Files.Where(file => Path.GetExtension(file.FileName).ToLowerInvariant() is ".ll" or ".c" or ".s")
            .Select(file => file.FileName).ToList();
        var objectNames = ObjectNames(sources);

        var glue = runtime.Glue(target, features).Files;
        var header = code.Files.FirstOrDefault(file => file.FileName == HardwareContract.HeaderFileName)
            ?? throw new ChipSharpException($"The runtime '{runtime.Name}' gives no {HardwareContract.HeaderFileName}, which the glue includes.");
        var sdkconfig = EspIdfProject.Sdkconfig(target, runtime.Sdkconfig(target, features));
        var partitions = EspIdfProject.Partitions(target);
        var project = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CMakeLists.txt"] = EspIdfProject.ProjectCMakeLists(),
            [WrapperFileName] = Wrapper(FindEsptool()),
            ["sdkconfig.defaults"] = sdkconfig,
            [EspIdfProject.PartitionsFileName] = partitions,
            [EspIdfProject.MainFolder + "/CMakeLists.txt"] = EspIdfProject.MainCMakeLists(),
            [EspIdfProject.MainFolder + "/main.c"] = EspIdfProject.MainSource(),
            [EspIdfProject.IncludeFolder + "/" + HardwareContract.HeaderFileName] = header.Content,
            [EspIdfProject.IncludeFolder + "/" + EspIdfBuild.GlueHeaderFileName] = GlueHeader,
            [EspIdfProject.ComponentFolder + "/CMakeLists.txt"] = EspIdfProject.ComponentCMakeLists(
                [.. glue.Where(file => file.FileName.EndsWith(".c", StringComparison.OrdinalIgnoreCase)).Select(file => file.FileName)],
                objectNames, EspIdfProject.Requires(features, network, runtime.Components(target, features)), network),
        };
        foreach (var file in glue)
        {
            project.Add(EspIdfProject.PathOf(file), file.Content);
        }

        if (features.Contains(EspIdfBuild.Zigbee))
        {
            project.Add(EspIdfProject.ZigbeeFolder + "/CMakeLists.txt", EspIdfProject.ZigbeeCMakeLists(
                EspIdfTools.FindZigbee(target, Environment), target.Setting("espIdf.target")!, EspIdfZigbee.Of(target).Router));
        }

        var key = Key(tools, target, network, features, project);
        var folder = _options.UseCache
            ? Path.Combine(_options.BuildsFolder ?? BuildsFolder(Environment), key)
            : Path.Combine(Path.GetFullPath(_options.OutputFolder), "idf");
        var elf = Path.Combine(Path.GetFullPath(_options.OutputFolder), _options.ProgramName + ".elf");
        using (Lock(folder))
        {
            WriteProject(folder, project, objects, objectNames);
            RunBuild(folder, tools, target);
            var build = Path.Combine(folder, "build");
            Copy(Path.Combine(build, EspIdfProject.Name + ".elf"), elf);
            Copy(Path.Combine(build, EspIdfProject.Name + ".map"), Path.ChangeExtension(elf, ".map"));
            Copy(Path.Combine(build, EspIdfProject.Name + ".bin"), Path.ChangeExtension(elf, null) + AppSuffix);
            Copy(Path.Combine(build, "bootloader", "bootloader.bin"), Path.ChangeExtension(elf, null) + BootloaderSuffix);
            Copy(Path.Combine(build, "partition_table", "partition-table.bin"), Path.ChangeExtension(elf, null) + PartitionsSuffix);
            Copy(Path.Combine(build, LogFileName), Path.ChangeExtension(elf, null) + LogSuffix);
        }

        WriteSizes(tools, elf);
        return new LinkedBinary(elf) { Companions = [Path.ChangeExtension(elf, null) + LogSuffix] };
    }

    /// <summary>The ESP-IDF runtime <paramref name="target"/> names.</summary>
    /// <exception cref="ChipSharpException">None of the runtimes has its name.</exception>
    internal IEspIdfRuntime RuntimeFor(TargetDescription target) =>
        _runtimes.FirstOrDefault(runtime => string.Equals(runtime.Name, target.Runtime, StringComparison.OrdinalIgnoreCase))
        ?? throw new ChipSharpException($"Target '{target.Name}' cannot be built with ESP-IDF: its runtime '{target.Runtime}' " +
            $"is not an ESP-IDF runtime ({(_runtimes.Count == 0 ? "there is none" : string.Join(", ", _runtimes.Select(r => r.Name)))}).");

    /// <summary>
    /// The objects' names in the component: each source's with ".o"; the program's own .ll is always program.ll.o, so that
    /// two programs with the same runtime's files have the same list of objects (EspIdfProject.ObjectsResponse).
    /// </summary>
    internal static IReadOnlyList<string> ObjectNames(IReadOnlyList<string> sources)
    {
        var programs = sources.Count(source => source.EndsWith(".ll", StringComparison.OrdinalIgnoreCase));
        return [.. sources.Select(source => programs == 1 && source.EndsWith(".ll", StringComparison.OrdinalIgnoreCase)
            ? "program.ll.o"
            : source + ".o")];
    }

    /// <summary>
    /// The configuration's key, 12 hex digits of a SHA-256: ESP-IDF's folder, version and tools, the chip, the network, the
    /// features, and the project's files (a Zigbee program's stack, by its folder and which of its archives, among them) but
    /// the program's own (its objects, the component's CMakeLists.txt) and the glue
    /// (which ESP-IDF builds again when it changes).
    /// </summary>
    internal static string Key(EspIdfTools tools, TargetDescription target, string network, IReadOnlyList<EspIdfFeature> features,
        IReadOnlyDictionary<string, string> project)
    {
        var parts = new List<string>
        {
            KeyVersion, tools.Idf, tools.Version, tools.Compiler, tools.Cmake, tools.Ninja, tools.Python,
            target.Setting("espIdf.target") ?? "", network, string.Join(",", features.Select(feature => feature.Name)),
        };
        foreach (var (path, text) in project.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            if (path == "CMakeLists.txt" || path == WrapperFileName || path == "sdkconfig.defaults" || path == EspIdfProject.PartitionsFileName
                || path.StartsWith(EspIdfProject.MainFolder + "/", StringComparison.Ordinal)
                || path.StartsWith(EspIdfProject.ZigbeeFolder + "/", StringComparison.Ordinal))
            {
                parts.Add(path);
                parts.Add(text);
            }
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\0", parts)));
        return Convert.ToHexString(bytes, 0, 6).ToLowerInvariant();
    }

    /// <summary>
    /// The project's files and objects into <paramref name="folder"/>, each only when it changed (ESP-IDF's build then does
    /// only what a change needs), and the objects' response file and stamp (EspIdfProject.ObjectsResponse, ObjectsStamp),
    /// which the component's CMakeLists.txt links with and depends on; files of the component a build before had and this
    /// one does not are deleted.
    /// </summary>
    private static void WriteProject(string folder, IReadOnlyDictionary<string, string> project, IReadOnlyList<string> objects,
        IReadOnlyList<string> objectNames)
    {
        try
        {
            foreach (var (path, text) in project)
            {
                var full = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                var bytes = Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"));
                if (!File.Exists(full) || !File.ReadAllBytes(full).AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(full, bytes);
                }
            }

            var objectsFolder = Path.Combine(folder, EspIdfProject.ObjectsFolder.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(objectsFolder);
            var contents = new List<byte[]>();
            for (var i = 0; i < objects.Count; i++)
            {
                var target = Path.Combine(objectsFolder, objectNames[i]);
                var bytes = File.ReadAllBytes(objects[i]);
                contents.Add(bytes);
                if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(target, bytes);
                }
            }

            // the objects' list for the linker and their hash, which the link depends on (each only when it changed)
            string[] listed = [EspIdfProject.ObjectsResponseFileName, EspIdfProject.ObjectsStampFileName];
            string[] texts = [EspIdfProject.ObjectsResponse(objectNames), EspIdfProject.ObjectsStamp(objectNames, contents)];
            for (var i = 0; i < listed.Length; i++)
            {
                var path = Path.Combine(objectsFolder, listed[i]);
                var bytes = Encoding.UTF8.GetBytes(texts[i]);
                if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(path, bytes);
                }
            }

            // what a build before left that this one has not
            var component = Path.Combine(folder, EspIdfProject.ComponentFolder.Replace('/', Path.DirectorySeparatorChar));
            var kept = new HashSet<string>(project.Keys.Select(path => Path.GetFullPath(Path.Combine(folder, path))), StringComparer.OrdinalIgnoreCase);
            kept.UnionWith(objectNames.Concat(listed).Select(name => Path.GetFullPath(Path.Combine(objectsFolder, name))));
            foreach (var stale in Directory.EnumerateFiles(component, "*", SearchOption.AllDirectories)
                         .Where(path => !kept.Contains(Path.GetFullPath(path))).ToList())
            {
                File.Delete(stale);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot write the ESP-IDF project in '{folder}': {e.Message}", e);
        }
    }

    /// <summary>CMake (once for the folder) and Ninja, with ESP-IDF's environment; a failure shows the log's last lines.</summary>
    private void RunBuild(string folder, EspIdfTools tools, TargetDescription target)
    {
        var build = Path.Combine(folder, "build");
        Directory.CreateDirectory(build);
        var log = Path.Combine(build, LogFileName);
        File.WriteAllText(log, "");
        var variables = new Dictionary<string, string?>(tools.Variables(Environment), StringComparer.OrdinalIgnoreCase)
        {
            ["ESPTOOL_WRAPPER"] = Path.Combine(folder, WrapperFileName).Replace('\\', '/'),
        };
        if (EspIdfBuild.FeaturesOf(target).Contains(EspIdfBuild.Thread))
        {
            // ESP-IDF's OpenThread compiles in when it was built and the commit of the Git repository it is in
            // (components/openthread/CMakeLists.txt: string(TIMESTAMP), which takes the time from SOURCE_DATE_EPOCH, and git
            // rev-parse): the same program gives the same image on another day, and whatever repository holds ESP-IDF's folder
            variables["SOURCE_DATE_EPOCH"] = "0";
            variables["GIT_CEILING_DIRECTORIES"] = tools.Idf;
        }

        if (!File.Exists(Path.Combine(build, "build.ninja")))
        {
            string Slashes(string path) => path.Replace('\\', '/');
            Run(tools.Cmake,
            [
                "-G", "Ninja", "-S", folder, "-B", build, "-DPYTHON_DEPS_CHECKED=1", $"-DPYTHON={Slashes(tools.Python)}",
                "-DESP_PLATFORM=1", $"-DIDF_TARGET={target.Setting("espIdf.target")}", $"-DSDKCONFIG={Slashes(Path.Combine(build, "sdkconfig"))}",
                $"-DSDKCONFIG_DEFAULTS={Slashes(Path.Combine(folder, "sdkconfig.defaults"))}", "-DCCACHE_ENABLE=0",
                $"-DCMAKE_MAKE_PROGRAM={Slashes(tools.Ninja)}",
            ], build, variables, log, "CMake (ESP-IDF's configure step)");
        }

        // an app bigger than its partition is said in plain words (EspIdfAppTooBig), every other failure with the log's end
        Run(tools.Ninja, ["-C", build], build, variables, log, "ESP-IDF's build (Ninja)",
            output => EspIdfAppTooBig.Explain(output, target, log));
    }

    /// <summary>esp_idf_size's JSON report of the app's map, beside the ELF (<see cref="EspIdfSizes.FileSuffix"/>).</summary>
    private void WriteSizes(EspIdfTools tools, string elf)
    {
        var map = Path.ChangeExtension(elf, ".map");
        var json = Path.ChangeExtension(elf, null) + EspIdfSizes.FileSuffix;
        var log = Path.ChangeExtension(elf, null) + ".size.log";
        File.WriteAllText(log, "");
        var output = Run(tools.Python, ["-m", "esp_idf_size", "--format", "json2", map], Path.GetDirectoryName(elf)!,
            tools.Variables(Environment), log, "ESP-IDF's size tool (esp_idf_size)");
        File.WriteAllText(json, output);
    }

    /// <summary>
    /// Runs <paramref name="program"/> with ESP-IDF's environment, its output appended to <paramref name="log"/>; returns
    /// what it wrote to its standard output. A failure says the log's last lines, unless <paramref name="explain"/> has a
    /// plain message for its output.
    /// </summary>
    private static string Run(string program, IReadOnlyList<string> arguments, string folder,
        IReadOnlyDictionary<string, string?> variables, string log, string what, Func<string, string?>? explain = null)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in variables)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        var line = $"> {program} {string.Join(' ', arguments.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a))}";
        File.AppendAllText(log, line + "\n");
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new ChipSharpException($"{what} did not start: {line}");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ChipSharpException($"{what} could not be started ({e.Message}): {line}", e);
        }

        using (process)
        {
            var output = new StringBuilder();
            var errors = new StringBuilder();
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (output)
                    {
                        output.Append(e.Data).Append('\n');
                    }
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (errors)
                    {
                        errors.Append(e.Data).Append('\n');
                    }
                }
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(BuildTime))
            {
                process.Kill(entireProcessTree: true);
                throw new ChipSharpException($"{what} took more than {BuildTime.TotalMinutes} minutes and was stopped: see '{log}'.");
            }

            process.WaitForExit();
            File.AppendAllText(log, output.ToString() + errors);
            if (process.ExitCode != 0)
            {
                if (explain?.Invoke(output.ToString() + errors) is { } plain)
                {
                    throw new ChipSharpException(plain);
                }

                var tail = string.Join("\n  ", (output.ToString() + errors).Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(30));
                throw new ChipSharpException($"{what} failed (exit code {process.ExitCode}): {line}\n  {tail}\nThe whole log: '{log}'.");
            }

            return output.ToString();
        }
    }

    /// <summary>
    /// The lock of a project folder: a file beside it that one build at a time holds open (in this process and others);
    /// another build of the same configuration waits for it.
    /// </summary>
    private static FileStream Lock(string folder)
    {
        var path = folder.TrimEnd(Path.DirectorySeparatorChar) + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < LockWait)
            {
                Thread.Sleep(200);
            }
            catch (IOException e)
            {
                throw new ChipSharpException($"Another build has held the ESP-IDF project '{folder}' for more than " +
                    $"{LockWait.TotalMinutes} minutes ('{path}' is open): {e.Message}", e);
            }
        }
    }

    private static void Copy(string from, string to)
    {
        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"ESP-IDF's build did not leave '{from}', or it cannot be copied to '{to}': {e.Message}", e);
        }
    }

    private static string Embedded(string fileName)
    {
        using var stream = typeof(EspIdfToolchain).Assembly.GetManifestResourceStream(fileName)
            ?? throw new InvalidOperationException($"The resource {fileName} is missing from ChipSharp.Toolchain.EspIdf.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
