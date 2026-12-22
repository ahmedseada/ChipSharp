using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// Finds clang, llvm-dlltool and Zig. A place someone set (an option or an environment variable) must hold the tool;
/// otherwise the tool is looked for next to clang, in LLVM's install folder and on the PATH (Zig: in
/// <see cref="ClangToolchain.DefaultZigPath"/>, then on the PATH), and last in what <c>chipsharp setup</c> installed
/// (<see cref="InstalledTools"/>: the tools "llvm" and "zig"). A target whose processor the installed LLVM lacks names its
/// own (<see cref="TargetLlvm"/>, Espressif's for Xtensa), whose clang is found another way (see
/// <see cref="Clang(TargetLlvm?)"/>).
/// </summary>
internal sealed class LlvmTools(ClangToolchainOptions options, Func<string, string?> environment)
{
    private static readonly string ExeSuffix = OperatingSystem.IsWindows() ? ".exe" : "";

    public string Clang() => Find("clang", clangFolder: null);

    /// <summary>
    /// The clang of <paramref name="llvm"/>, a target's own LLVM: the ClangPath option when it is given, else the
    /// environment variable the target names (clang itself, or the folder it is in), else the target's folder, else the
    /// one <c>chipsharp setup</c> installed as the target's tool (<see cref="TargetLlvm.Tool"/>); never the installed
    /// LLVM's, which lacks the processor. Null <paramref name="llvm"/> is the installed LLVM's (<see cref="Clang()"/>).
    /// </summary>
    public string Clang(TargetLlvm? llvm)
    {
        if (llvm is null)
        {
            return Clang();
        }

        var file = "clang" + ExeSuffix;
        var (path, setBy) = !string.IsNullOrWhiteSpace(options.ClangPath)
            ? (options.ClangPath, "the ClangPath option")
            : Variable(llvm.Variable) is { } variable
                ? (variable, $"the environment variable {llvm.Variable}")
                : (null, null);
        if (path is not null)
        {
            // a folder is taken to mean the clang in it
            var fullPath = Path.GetFullPath(Directory.Exists(path) ? Path.Combine(path, file) : path);
            return File.Exists(fullPath)
                ? fullPath
                : throw new ChipSharpException($"{llvm.Name}'s clang was not found at '{fullPath}' (set by {setBy}). " +
                    LlvmAdvice(llvm));
        }

        // the target's folder, when it is a path on this computer (xtensa.json's D:\Tools\... is a Windows one)
        var targetFolder = llvm.Folder is { } given && (OperatingSystem.IsWindows() || Path.IsPathRooted(given)) ? given : null;
        if (targetFolder is { } folder && File.Exists(Path.Combine(folder, file)))
        {
            return Path.GetFullPath(Path.Combine(folder, file));
        }

        // last, the one chipsharp setup installed, when the target names its tool (esp-clang)
        if (llvm.Tool is { } tool && InstalledTools.Program(tool, file, environment) is { } installed)
        {
            return installed;
        }

        var places = new List<string>();
        if (targetFolder is not null)
        {
            places.Add($"'{targetFolder}'");
        }

        if (llvm.Tool is not null && InstalledTools.Place(llvm.Tool, environment) is { } place)
        {
            places.Add(place);
        }

        var looked = places.Count == 0 ? "" : $" (looked in {string.Join(", ", places)})";
        throw new ChipSharpException($"{llvm.Name} was not found{looked}. {LlvmAdvice(llvm)}");
    }

    /// <summary>What to do when a target's own LLVM is missing.</summary>
    private static string LlvmAdvice(TargetLlvm llvm) =>
        $"This target's processor is not in LLVM's own releases: it builds with {llvm.Name}" +
        (llvm.Download is null ? "" : $", from {llvm.Download}") +
        $". Unpack it anywhere and set {llvm.Variable} to its clang{ExeSuffix} or to its bin folder" +
        (llvm.Folder is null ? "." : $", or unpack it so that its clang is in '{llvm.Folder}'.");

    public string Dlltool(string clang) => Find("llvm-dlltool", Path.GetDirectoryName(clang));

    /// <summary>
    /// Zig: the ZigPath option, else the environment variable CHIPSHARP_ZIG (either must hold it), else
    /// <see cref="ClangToolchain.DefaultZigPath"/>, else zig on the PATH, else the one <c>chipsharp setup</c> installed.
    /// </summary>
    public string Zig()
    {
        var file = "zig" + ExeSuffix;
        var (path, setBy) = !string.IsNullOrWhiteSpace(options.ZigPath)
            ? (options.ZigPath, "the ZigPath option")
            : Variable(ClangToolchain.ZigVariable) is { } variable
                ? (variable, $"the environment variable {ClangToolchain.ZigVariable}")
                : (null, null);
        if (path is not null)
        {
            // a folder is taken to mean the zig in it
            var fullPath = Path.GetFullPath(Directory.Exists(path) ? Path.Combine(path, file) : path);
            return File.Exists(fullPath)
                ? fullPath
                : throw new ChipSharpException($"Zig was not found at '{fullPath}' (set by {setBy}). {ZigAdvice}");
        }

        var searchPath = (environment("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), file));
        // the usual folder is a Windows one (D:\Tools\zig): looked at on Windows only
        var usual = OperatingSystem.IsWindows() ? [ClangToolchain.DefaultZigPath] : Array.Empty<string>();
        foreach (var candidate in usual.Concat(searchPath))
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        if (InstalledTools.Program(ClangToolchain.ZigTool, file, environment) is { } installed)
        {
            return installed;
        }

        var setUp = InstalledTools.Place(ClangToolchain.ZigTool, environment) is { } place ? $", and in {place}" : "";
        var lookedAt = OperatingSystem.IsWindows() ? $"looked at '{ClangToolchain.DefaultZigPath}' and on the PATH" : "looked on the PATH";
        throw new ChipSharpException($"Zig was not found ({lookedAt}{setUp}). {ZigAdvice}");
    }

    /// <summary>What to do when Zig is missing.</summary>
    private static string ZigAdvice =>
        "The toolchain \"zig\" (for AVR chips such as the Arduino Uno's ATmega328P: the installed LLVM has no AVR) " +
        "compiles and links with the clang and ld.lld inside Zig. Install Zig 0.17 or later " +
        "(https://ziglang.org/download/, unpack it anywhere) and set " +
        $"{ClangToolchain.ZigVariable} to its zig{ExeSuffix}, or put its folder on the PATH.";

    private string Find(string tool, string? clangFolder)
    {
        var file = tool + ExeSuffix;
        var isClang = clangFolder is null;

        var configured = new List<(string Path, string SetBy)>();
        if (isClang && !string.IsNullOrWhiteSpace(options.ClangPath))
        {
            configured.Add((options.ClangPath, "the ClangPath option"));
        }

        if (!string.IsNullOrWhiteSpace(options.LlvmBinFolder))
        {
            configured.Add((Path.Combine(options.LlvmBinFolder, file), "the LlvmBinFolder option"));
        }

        if (isClang && Variable(ClangToolchain.ClangVariable) is { } clangVariable)
        {
            configured.Add((clangVariable, $"the environment variable {ClangToolchain.ClangVariable}"));
        }

        if (Variable(ClangToolchain.LlvmBinVariable) is { } binVariable)
        {
            configured.Add(
                (Path.Combine(binVariable, file), $"the environment variable {ClangToolchain.LlvmBinVariable}"));
        }

        if (configured.Count > 0)
        {
            var (path, setBy) = configured[0];
            var fullPath = Path.GetFullPath(path);
            return File.Exists(fullPath)
                ? fullPath
                : throw new ChipSharpException($"{tool} was not found at '{fullPath}' (set by {setBy}).");
        }

        var folders = new List<string>();
        if (clangFolder is not null)
        {
            folders.Add(clangFolder);
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFiles.Length > 0)
        {
            folders.Add(Path.Combine(programFiles, "LLVM", "bin"));
        }

        var searchPath = (environment("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => folder.Trim('"'));
        foreach (var folder in folders.Concat(searchPath))
        {
            var path = Path.Combine(folder, file);
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }
        }

        // last, the LLVM chipsharp setup installed
        if (InstalledTools.Program(ClangToolchain.LlvmTool, file, environment) is { } installed)
        {
            return installed;
        }

        var clangHint = isClang ? $", {ClangToolchain.ClangVariable} to clang itself," : "";
        var setUp = InstalledTools.Place(ClangToolchain.LlvmTool, environment) is { } place ? $", then {place}" : "";
        throw new ChipSharpException(
            $"{tool} was not found. Install LLVM (https://github.com/llvm/llvm-project/releases), or set " +
            $"{ClangToolchain.LlvmBinVariable} to the folder with LLVM's tools{clangHint} " +
            "or put that folder on the PATH. " +
            $"Looked in: {string.Join(", ", folders.Select(f => $"'{f}'"))} and the PATH{setUp}.");
    }

    private string? Variable(string name) =>
        environment(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim().Trim('"') : null;
}
