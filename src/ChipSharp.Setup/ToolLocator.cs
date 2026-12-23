using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Micronucleus;
using ChipSharp.Flasher.ProbeRs;
using ChipSharp.Flasher.Stm8Flash;
using ChipSharp.Flasher.WchLink;
using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.EspIdf;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Setup;

/// <summary>Where a tool is: <c>chipsharp setup</c> skips one that is found, and <c>--check</c> says where.</summary>
public interface IToolLocator
{
    /// <summary>
    /// Where <paramref name="entry"/> is, as a build or a flash would take it (its program, or what runs it: "py -m
    /// esptool"); a <see cref="ChipSharpException"/> that says where it looked when it is not.
    /// <paramref name="target"/> is a target that needs it, for a tool its target names (esp-clang).
    /// </summary>
    string Find(ToolEntry entry, TargetDescription? target);
}

/// <summary>
/// The places ChipSharp itself finds each tool, in its order: LLVM, Zig and esp-clang as the clang toolchain does, SDCC
/// as its toolchain does, each flasher's tool as that flasher does (each its variable, the PATH, the folders it is usually
/// in, then the tools folder last). A tool no build or flash runs (Node.js, QEMU, Renode, 7-Zip) is found by
/// <see cref="FindAnywhere"/>. The tools folder is the process's (<see cref="InstalledTools.RootVariable"/>, which
/// <c>--tools-dir</c> sets for the run).
/// </summary>
public sealed class ToolLocator : IToolLocator
{
    public string Find(ToolEntry entry, TargetDescription? target)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Id switch
        {
            ClangToolchain.LlvmTool => new ClangToolchain().FindClang(),
            ClangToolchain.ZigTool => new ClangToolchain(new ClangToolchainOptions { Driver = ClangDriver.Zig }).FindZig(),
            "esp-clang" when target is not null && TargetLlvm.Read(target) is not null => new ClangToolchain().FindClang(target),
            SdccToolchain.SdccTool => new SdccToolchain().FindSdcc(),
            AvrdudeFlasher.ToolId => new AvrdudeFlasher().FindAvrdude().Path,
            EsptoolFlasher.ToolId => new EsptoolFlasher().FindEsptool() is var esptool && esptool.Prefix.Count > 0
                ? $"{esptool.Path} {string.Join(' ', esptool.Prefix)}"
                : esptool.Path,
            ProbeRsFlasher.ToolId => new ProbeRsFlasher().FindProbeRs(),
            WlinkFlasher.ToolId => new WlinkFlasher().FindWlink(),
            MicronucleusFlasher.ToolId => new MicronucleusFlasher().FindMicronucleus(),
            Stm8FlashFlasher.ToolId => new Stm8FlashFlasher().FindStm8Flash(),
            EasyPdkProgFlasher.ToolId => new EasyPdkProgFlasher().FindEasyPdkProg(),
            // what a program that uses Wifi builds with: found as the ESP-IDF build finds each, for the board that needs it
            _ when target is not null && EspIdfBuild.Available(target) && EspIdfTools.SetupTools.Contains(entry.Id)
                => EspIdfTools.Where(entry.Id, target, Environment.GetEnvironmentVariable),
            _ => FindAnywhere(entry, Environment.GetEnvironmentVariable),
        };
    }

    /// <summary>
    /// A tool no build or flash runs: its variable ("env", the program or what "envPoints" names: the folder with it),
    /// which must hold it when it is set; else its program ("exe"'s file name) on the PATH; else the tools folder.
    /// </summary>
    public static string FindAnywhere(ToolEntry entry, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(environment);

        var file = Path.GetFileName(entry.Exe);
        if (entry.Variable is { } variable && environment(variable) is { } value && !string.IsNullOrWhiteSpace(value))
        {
            var set = Path.GetFullPath(value.Trim().Trim('"'));
            // the folder with the file; or, where "envPoints" is "", the tool's own folder, with the file at its place in it (a
            // source tree: OpenThread's src/core/instance/instance.cpp)
            var path = !Directory.Exists(set) ? set : Path.GetFullPath(Path.Combine(set, entry.VariablePoints == "" ? entry.Exe : file));
            return File.Exists(path)
                ? path
                : throw new ChipSharpException($"{entry.Name} was not found at '{path}' (set by the environment variable " +
                    $"{variable}).");
        }

        var onPath = (environment("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), file)).FirstOrDefault(File.Exists);
        if (onPath is not null)
        {
            return Path.GetFullPath(onPath);
        }

        if (InstalledTools.Program(entry.Id, file, environment) is { } installed)
        {
            return installed;
        }

        var place = InstalledTools.Place(entry.Id, environment) is { } inTools ? $" and in {inTools}" : "";
        var where = entry.Variable is null ? "" : $"{entry.Variable} is not set; ";
        throw new ChipSharpException($"{entry.Name} was not found ({where}looked for {file} on the PATH{place}).");
    }
}
