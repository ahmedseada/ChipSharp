using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.EspIdf;

/// <summary>
/// What an ESP-IDF build runs, found as the build finds each (the Wi-Fi study, section 2.1: ChipSharp sets ESP-IDF's
/// environment itself, as the prototype's idf-env.ps1 does; ESP-IDF's export.ps1 refuses an install with only the
/// chips' own tools, and neither it nor install.ps1 is ever run):
/// <list type="bullet">
/// <item>ESP-IDF itself (<see cref="Idf"/>): the variable the chip file's <c>"espIdf.idf.variable"</c> names
/// (CHIPSHARP_ESP_IDF), else its <c>"espIdf.idf.folder"</c>, else <c>chipsharp setup</c>'s tools folder (the tool
/// <see cref="IdfTool"/>). Its version must be the chip file's <c>"espIdf.version"</c>, the one ChipSharp is built and
/// tested with.</item>
/// <item>Its tools, the chip's GCC (<see cref="CompilerToolOf"/>: the Xtensa one, <see cref="CompilerTool"/>, or the RISC-V
/// one, <see cref="RiscvCompilerTool"/>, the chip file's <c>"espIdf.compiler"</c>), CMake, Ninja: in an ESP-IDF tools folder (IDF_TOOLS_PATH's
/// layout, <c>tools\&lt;name&gt;\&lt;version&gt;\&lt;export path&gt;</c>, the versions and paths ESP-IDF's own tools/tools.json
/// recommends): <see cref="ToolsVariable"/>'s, else the one beside ESP-IDF's folder (D:\Tools\esp-idf\tools beside
/// D:\Tools\esp-idf\esp-idf-v6.1.1); else <c>chipsharp setup</c>'s tools folder.</item>
/// <item>The Python ESP-IDF's build runs (kconfgen, ldgen, esptool's elf2image, esp_idf_size): the tools folder's
/// python_env\idf&lt;major&gt;.&lt;minor&gt;_py*_env (ESP-IDF's install.ps1 makes it), else <c>chipsharp setup</c>'s
/// <see cref="PythonTool"/> (a portable CPython with setup/esp-idf-python.txt's packages in it).</item>
/// <item>For a program that uses Zigbee alone, Espressif's Zigbee stack (<see cref="FindZigbee"/>), which is not part of
/// ESP-IDF: <see cref="ZigbeeVariable"/>'s folder, else <c>chipsharp setup</c>'s (<see cref="ZigbeeTool"/>).</item>
/// </list>
/// </summary>
/// <param name="Idf">ESP-IDF's folder (IDF_PATH): it has tools/idf.py and tools/cmake/project.cmake.</param>
/// <param name="Version">Its version, from its tools/cmake/version.cmake: "6.1.1".</param>
/// <param name="Python">The Python the build runs.</param>
/// <param name="Compiler">
/// The chip's GCC, e.g. ...\xtensa-esp-elf\bin\xtensa-esp32s3-elf-gcc.exe, or ...\riscv32-esp-elf\bin\riscv32-esp-elf-gcc.exe.
/// </param>
/// <param name="Cmake">cmake.exe.</param>
/// <param name="Ninja">ninja.exe.</param>
/// <param name="ToolsFolder">The ESP-IDF tools folder the tools came from (IDF_TOOLS_PATH), or setup's tools folder.</param>
public sealed record EspIdfTools(string Idf, string Version, string Python, string Compiler, string Cmake, string Ninja,
    string ToolsFolder)
{
    /// <summary>ESP-IDF's id in setup/tools.json.</summary>
    public const string IdfTool = "esp-idf";

    /// <summary>
    /// What a program uses for ChipSharp to build it with ESP-IDF, as setup's line and these messages say it: the classes
    /// of ChipSharp.Hardware whose program is an ESP-IDF app (ChipSharp.Abstractions' EspIdfBuild.Features: Wifi and
    /// WifiAccessPoint, Ble and BleSerial, EspNow, ThreadNetwork, Zigbee, the ESP32's Ethernet; Net goes with one of them).
    /// </summary>
    public const string Uses = "Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet";

    /// <summary>The Xtensa GCC's id in setup/tools.json (ESP-IDF's own name of it, xtensa-esp-elf).</summary>
    public const string CompilerTool = "xtensa-esp-elf";

    /// <summary>
    /// The RISC-V GCC's id in setup/tools.json (ESP-IDF's own name of it, riscv32-esp-elf: one riscv32-esp-elf-gcc for every
    /// RISC-V chip, the ESP32-C3's, C5's and C6's: ESP-IDF v6.1.1's tools/tools.json, its "supported_targets", and
    /// tools/cmake/toolchain-esp32c3.cmake's CMAKE_C_COMPILER), which a chip file names as its <c>"espIdf.compiler"</c>.
    /// </summary>
    public const string RiscvCompilerTool = "riscv32-esp-elf";

    /// <summary>CMake's id in setup/tools.json.</summary>
    public const string CmakeTool = "cmake";

    /// <summary>Ninja's id in setup/tools.json.</summary>
    public const string NinjaTool = "ninja";

    /// <summary>The Python's id in setup/tools.json: a portable CPython with the packages ESP-IDF's build imports.</summary>
    public const string PythonTool = "esp-idf-python";

    /// <summary>The Zigbee stack's id in setup/tools.json: the compiled archives and headers a Zigbee program links.</summary>
    public const string ZigbeeTool = EspIdfBuild.ZigbeeComponent;

    /// <summary>The environment variable that names the Zigbee stack's folder, the one with include/esp_zigbee.h.</summary>
    public const string ZigbeeVariable = "CHIPSHARP_ESP_ZIGBEE";

    /// <summary>The environment variable that names an ESP-IDF tools folder (IDF_TOOLS_PATH's layout).</summary>
    public const string ToolsVariable = "CHIPSHARP_ESP_IDF_TOOLS";

    /// <summary>The variable that names ESP-IDF's folder when the chip file does not say: its "espIdf.idf.variable".</summary>
    public const string IdfVariable = "CHIPSHARP_ESP_IDF";

    /// <summary>
    /// The tools an ESP-IDF build runs that this class finds (<see cref="Where"/>), in order: <c>chipsharp setup -t
    /// &lt;board&gt; --with-wifi</c> installs those of them its chip file's <c>"tools.wifi"</c> names (the Xtensa GCC or the
    /// RISC-V one; the Zigbee stack for a chip that has its radio), with esptool.
    /// </summary>
    public static IReadOnlyList<string> SetupTools { get; } =
        [IdfTool, CompilerTool, RiscvCompilerTool, CmakeTool, NinjaTool, PythonTool, ZigbeeTool];

    /// <summary>
    /// The GCC <paramref name="target"/>'s ESP-IDF build compiles and links with: its chip file's <c>"espIdf.compiler"</c>
    /// (<see cref="RiscvCompilerTool"/> for the RISC-V chips), else <see cref="CompilerTool"/> (the Xtensa chips' blocks name
    /// none).
    /// </summary>
    /// <exception cref="ChipSharpException">The block names another.</exception>
    public static string CompilerToolOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var named = target.Setting("espIdf.compiler") ?? CompilerTool;
        return named is CompilerTool or RiscvCompilerTool
            ? named
            : throw new ChipSharpException($"Target '{target.Name}': 'espIdf.compiler' is \"{named}\"; it is {CompilerTool} " +
                $"(the Xtensa chips', the default) or {RiscvCompilerTool} (the RISC-V chips'), ESP-IDF's GCC for the chip.");
    }

    /// <summary>Every tool of <paramref name="target"/>'s ESP-IDF build (a board whose chip file has the block).</summary>
    /// <exception cref="ChipSharpException">One is missing: the message says where it looked and how to get it.</exception>
    public static EspIdfTools Find(TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        var idf = FindIdf(target, environment);
        var version = VersionOf(idf);
        var expected = target.Setting("espIdf.version");
        if (expected is not null && !string.Equals(expected, version, StringComparison.Ordinal))
        {
            throw new ChipSharpException($"ESP-IDF at '{idf}' is version {version}; ChipSharp builds a program that uses {Uses} on " +
                $"'{target.Name}' with ESP-IDF {expected} (its chip file's \"espIdf.version\"): point {Variable(target)} at an " +
                $"ESP-IDF {expected}, or {Setup(target)}.");
        }

        var folders = ToolsFolders(idf, environment);
        return new EspIdfTools(idf, version,
            FindPython(target, version, folders, environment),
            FindTool(CompilerToolOf(target), target, idf, folders, environment),
            FindTool(CmakeTool, target, idf, folders, environment),
            FindTool(NinjaTool, target, idf, folders, environment),
            folders.FirstOrDefault(Directory.Exists) ?? InstalledTools.Root(environment) ?? Path.GetDirectoryName(idf)!);
    }

    /// <summary>
    /// Where the tool <paramref name="id"/> (one of <see cref="SetupTools"/>) of <paramref name="target"/>'s ESP-IDF build is,
    /// for <c>chipsharp setup --check</c>; the error a build would give when it is not.
    /// </summary>
    public static string Where(string id, TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        if (id == ZigbeeTool)
        {
            return FindZigbee(target, environment);
        }

        var idf = FindIdf(target, environment);
        if (id == IdfTool)
        {
            return idf;
        }

        var folders = ToolsFolders(idf, environment);
        return id == PythonTool
            ? FindPython(target, VersionOf(idf), folders, environment)
            : FindTool(id, target, idf, folders, environment);
    }

    /// <summary>
    /// The variables an ESP-IDF build's processes run with, over the process's own: IDF_PATH, IDF_TOOLS_PATH,
    /// ESP_IDF_VERSION, the tools' folders first on PATH (the child processes' PATH only: no PATH is ever changed
    /// anywhere else), IDF_COMPONENT_MANAGER=0 (no component manager: nothing is downloaded, and its Python package is
    /// not needed: tools/cmake/project.cmake reads it), IDF_SKIP_CHECK_SUBMODULES=1 (ESP-IDF's release zip has its
    /// submodules and no .git: tools/cmake/git_submodules.cmake), PYTHONNOUSERSITE=1 and no PYTHONPATH or PYTHONHOME (only
    /// the build's Python's own packages).
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var python = Path.GetDirectoryName(Python)!;
        // a virtual environment's Python is in its Scripts folder on Windows, its bin folder elsewhere
        var venvFolder = OperatingSystem.IsWindows() ? "Scripts" : "bin";
        var venv = string.Equals(Path.GetFileName(python), venvFolder, StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(Path.GetDirectoryName(python)!, "pyvenv.cfg"))
            ? Path.GetDirectoryName(python)
            : null;
        string[] path = [Path.GetDirectoryName(Compiler)!, Path.GetDirectoryName(Cmake)!, Path.GetDirectoryName(Ninja)!, python,
            .. venv is null && Directory.Exists(Path.Combine(python, "Scripts")) ? [Path.Combine(python, "Scripts")] : Array.Empty<string>(),
            .. environment("PATH") is { Length: > 0 } rest ? [rest] : Array.Empty<string>()];
        var parts = Version.Split('.');
        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["IDF_PATH"] = Idf,
            ["IDF_TOOLS_PATH"] = ToolsFolder,
            ["IDF_PYTHON_ENV_PATH"] = venv,
            // where gdbinit's ROM symbols are said to be (components/esp_rom/gen_gdbinit.py stops without it; only a debugger
            // reads them, and no build needs the folder): the tools folder, as the prototype's idf-env.ps1 set it
            ["ESP_ROM_ELF_DIR"] = ToolsFolder,
            ["ESP_IDF_VERSION"] = parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : Version,
            ["IDF_COMPONENT_MANAGER"] = "0",
            ["IDF_SKIP_CHECK_SUBMODULES"] = "1",
            ["PYTHONNOUSERSITE"] = "1",
            ["PYTHONPATH"] = null,
            ["PYTHONHOME"] = null,
            ["PATH"] = string.Join(Path.PathSeparator, path),
        };
    }

    /// <summary>ESP-IDF's folder for <paramref name="target"/>: its variable, its chip file's folder, setup's.</summary>
    public static string FindIdf(TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        var variable = Variable(target);
        if (environment(variable) is { } value && !string.IsNullOrWhiteSpace(value))
        {
            var set = Path.GetFullPath(value.Trim().Trim('"'));
            return IsIdf(set)
                ? set
                : throw new ChipSharpException($"ESP-IDF was not found at '{set}' (set by the environment variable {variable}): " +
                    $"it is ESP-IDF's folder, the one with {Path.Combine("tools", "idf.py")} and " +
                    $"{Path.Combine("tools", "cmake", "project.cmake")}.");
        }

        // the chip file's folder, when it is a path on this computer (esp32s3.json's D:\Tools\... is a Windows one)
        var folder = target.Setting("espIdf.idf.folder") is { } given && (OperatingSystem.IsWindows() || Path.IsPathRooted(given))
            ? given
            : null;
        if (folder is not null && IsIdf(folder))
        {
            return Path.GetFullPath(folder);
        }

        if (InstalledTools.Find(target.Setting("espIdf.idf.tool") ?? IdfTool, environment) is { } installed
            && IsIdf(installed.Folder))
        {
            return installed.Folder;
        }

        var places = new List<string> { $"{variable} is not set" };
        if (folder is not null)
        {
            places.Add($"looked in '{folder}'");
        }

        if (InstalledTools.Place(IdfTool, environment) is { } inTools)
        {
            places.Add($"and in {inTools}");
        }

        throw new ChipSharpException($"ESP-IDF was not found ({string.Join(", ", places)}). A program that uses {Uses} on " +
            $"'{target.Name}' is built with ESP-IDF {target.Setting("espIdf.version")}: {Setup(target)}.");
    }

    /// <summary>
    /// The folder of Espressif's Zigbee stack, which a program that uses Zigbee links: <see cref="ZigbeeVariable"/>'s, else
    /// <c>chipsharp setup</c>'s.
    /// </summary>
    /// <exception cref="ChipSharpException">It is in neither place, or has no archives for <paramref name="target"/>'s chip.</exception>
    public static string FindZigbee(TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        var chip = Required(target, "espIdf.target");
        bool Has(string folder) => File.Exists(Path.Combine(folder, "include", "esp_zigbee.h"))
            && Directory.Exists(Path.Combine(folder, "lib", chip));

        var places = new List<string>();
        if (environment(ZigbeeVariable) is { } value && !string.IsNullOrWhiteSpace(value))
        {
            var set = Path.GetFullPath(value.Trim().Trim('"'));
            return Has(set)
                ? set
                : throw new ChipSharpException($"Espressif's Zigbee stack was not found at '{set}' (set by the environment variable " +
                    $"{ZigbeeVariable}): it is the folder of {ZigbeeTool}, the one with {Path.Combine("include", "esp_zigbee.h")} and " +
                    $"{Path.Combine("lib", chip)}.");
        }

        places.Add($"{ZigbeeVariable} is not set");
        if (InstalledTools.Find(ZigbeeTool, environment) is { } installed)
        {
            if (Has(installed.Folder))
            {
                return installed.Folder;
            }

            places.Add($"'{installed.Folder}' has no {Path.Combine("lib", chip)}");
        }
        else if (InstalledTools.Place(ZigbeeTool, environment) is { } inTools)
        {
            places.Add($"looked in {inTools}");
        }

        throw new ChipSharpException($"{Name(ZigbeeTool)} was not found ({string.Join(", ", places)}). A program that uses Zigbee " +
            $"on '{target.Name}' is built with it: {Setup(target)}.");
    }

    /// <summary>ESP-IDF's version, "6.1.1", from its tools/cmake/version.cmake (IDF_VERSION_MAJOR, _MINOR, _PATCH).</summary>
    public static string VersionOf(string idf)
    {
        var path = Path.Combine(idf, "tools", "cmake", "version.cmake");
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"ESP-IDF at '{idf}' has no readable {Path.Combine("tools", "cmake", "version.cmake")}: {e.Message}", e);
        }

        string Part(string name) => Regex.Match(text, $@"set\(IDF_VERSION_{name}\s+(\d+)\)") is { Success: true } match
            ? match.Groups[1].Value
            : throw new ChipSharpException($"ESP-IDF at '{idf}': its {Path.Combine("tools", "cmake", "version.cmake")} does not say IDF_VERSION_{name}.");
        return $"{Part("MAJOR")}.{Part("MINOR")}.{Part("PATCH")}";
    }

    private static bool IsIdf(string folder) =>
        File.Exists(Path.Combine(folder, "tools", "idf.py")) && File.Exists(Path.Combine(folder, "tools", "cmake", "project.cmake"));

    private static string Variable(TargetDescription target) => target.Setting("espIdf.idf.variable") ?? IdfVariable;

    private static string Setup(TargetDescription target) =>
        $"chipsharp setup -t {target.Name} --with-wifi installs it and its tools";

    /// <summary>The ESP-IDF tools folders to look in, in order: <see cref="ToolsVariable"/>'s, then the one beside ESP-IDF.</summary>
    private static List<string> ToolsFolders(string idf, Func<string, string?> environment)
    {
        var folders = new List<string>();
        if (environment(ToolsVariable) is { } value && !string.IsNullOrWhiteSpace(value))
        {
            folders.Add(Path.GetFullPath(value.Trim().Trim('"')));
        }

        if (Path.GetDirectoryName(Path.GetFullPath(idf)) is { } parent)
        {
            folders.Add(Path.Combine(parent, "tools"));
        }

        return folders;
    }

    /// <summary>
    /// The program of the tool <paramref name="id"/>: in an ESP-IDF tools folder, as ESP-IDF's tools/tools.json places its
    /// recommended version, else setup's.
    /// </summary>
    private static string FindTool(string id, TargetDescription target, string idf, IReadOnlyList<string> folders,
        Func<string, string?> environment)
    {
        var exe = id switch
        {
            CompilerTool => $"xtensa-{Required(target, "espIdf.target")}-elf-gcc",
            RiscvCompilerTool => "riscv32-esp-elf-gcc",
            CmakeTool => "cmake",
            NinjaTool => "ninja",
            _ => throw new ArgumentException($"'{id}' is not a tool of an ESP-IDF build.", nameof(id)),
        } + (OperatingSystem.IsWindows() ? ".exe" : "");
        var looked = new List<string>();
        if (IdfToolPath(idf, id) is { } relative)
        {
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, "tools", id, relative.Version, relative.Export, exe);
                if (File.Exists(path))
                {
                    return path;
                }

                looked.Add($"'{Path.GetDirectoryName(path)}'");
            }
        }

        if (InstalledTools.Find(id, environment) is { } installed)
        {
            var found = Directory.EnumerateFiles(installed.Folder, exe, SearchOption.AllDirectories)
                .OrderBy(path => path.Length).FirstOrDefault();
            if (found is not null)
            {
                return found;
            }
        }

        if (InstalledTools.Place(id, environment) is { } inTools)
        {
            looked.Add(inTools);
        }

        throw new ChipSharpException($"{Name(id)} ({exe}) was not found (looked in {(looked.Count == 0 ? "no folder" : string.Join(" and in ", looked))}). " +
            $"A program that uses {Uses} on '{target.Name}' is built with it: {Setup(target)}.");
    }

    /// <summary>The Python: an ESP-IDF tools folder's python_env, else setup's portable one.</summary>
    private static string FindPython(TargetDescription target, string version, IReadOnlyList<string> folders,
        Func<string, string?> environment)
    {
        var parts = version.Split('.');
        var looked = new List<string>();
        foreach (var folder in folders)
        {
            var envs = Path.Combine(folder, "python_env");
            if (Directory.Exists(envs))
            {
                var found = Directory.GetDirectories(envs, $"idf{parts[0]}.{parts[1]}_py*_env").OrderDescending(StringComparer.Ordinal)
                    .Select(env => Path.Combine(env, OperatingSystem.IsWindows() ? Path.Combine("Scripts", "python.exe") : Path.Combine("bin", "python")))
                    .FirstOrDefault(File.Exists);
                if (found is not null)
                {
                    return found;
                }
            }

            looked.Add($"'{Path.Combine(envs, $"idf{parts[0]}.{parts[1]}_py*_env")}'");
        }

        if (InstalledTools.Find(PythonTool, environment) is { } installed)
        {
            return installed.Program;
        }

        if (InstalledTools.Place(PythonTool, environment) is { } inTools)
        {
            looked.Add(inTools);
        }

        throw new ChipSharpException($"The Python ESP-IDF's build runs was not found (looked in {string.Join(" and in ", looked)}). " +
            $"A program that uses {Uses} on '{target.Name}' is built with it: {Setup(target)}.");
    }

    /// <summary>The recommended version of ESP-IDF's tool <paramref name="name"/> and its export path, from its tools/tools.json.</summary>
    private static (string Version, string Export)? IdfToolPath(string idf, string name)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(idf, "tools", "tools.json")))?["tools"] is not JsonArray tools)
            {
                return null;
            }

            var tool = tools.OfType<JsonObject>().FirstOrDefault(t => (string?)t["name"] == name);
            var version = (tool?["versions"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(v => (string?)v["status"] == "recommended")?["name"]?.GetValue<string>();
            var export = (tool?["export_paths"] as JsonArray)?.FirstOrDefault() as JsonArray;
            return version is null || export is null
                ? null
                : (version, Path.Combine([.. export.Select(part => part?.GetValue<string>() ?? "")]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string Name(string id) => id switch
    {
        CompilerTool => "Espressif's GCC for Xtensa (xtensa-esp-elf)",
        RiscvCompilerTool => "Espressif's GCC for RISC-V (riscv32-esp-elf)",
        CmakeTool => "CMake",
        NinjaTool => "Ninja",
        ZigbeeTool => "Espressif's Zigbee stack (esp-zigbee-lib)",
        _ => id,
    };

    private static string Required(TargetDescription target, string path) =>
        target.Setting(path) ?? throw new ChipSharpException($"Target '{target.Name}': '{path}' is missing, which an ESP-IDF build needs.");
}
