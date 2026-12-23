using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Micronucleus;
using ChipSharp.Flasher.ProbeRs;
using ChipSharp.Flasher.Stm8Flash;
using ChipSharp.Flasher.WchLink;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// Every place ChipSharp finds an external tool looks in the tools folder last (<see cref="InstalledTools"/>): a tool
/// chipsharp setup installed is found with no variable set and nothing on the PATH, and a "not found" message names the
/// tools folder. Where a finder has a fixed folder of its own that this computer may have (D:\Tools\zig, Program
/// Files\LLVM), that one still comes first.
/// </summary>
public sealed class SetupFinderTests : IDisposable
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public SetupFinderTests()
    {
        Directory.CreateDirectory(Empty);
    }

    private string Root => Path.Combine(_scratch, "tools");

    private string Empty => Path.Combine(_scratch, "empty");

    public void Dispose() => Support.Scratch.Delete(_scratch);

    /// <summary>Only the tools folder (and an empty PATH, and empty Arduino and user folders).</summary>
    private string? Environment(string name) => name switch
    {
        InstalledTools.RootVariable => Root,
        "PATH" => Empty,
        "LOCALAPPDATA" or "USERPROFILE" or "HOME" => Empty,
        _ => null,
    };

    [Fact]
    public void The_tools_folder_is_CHIPSHARP_TOOLS_else_LOCALAPPDATA_and_the_newest_version_there_is_found()
    {
        Assert.Equal(Path.GetFullPath(Root), InstalledTools.Root(Environment));
        Assert.Equal(Path.Combine(_scratch, "local", "ChipSharp", "tools"),
            InstalledTools.Root(name => name == (OperatingSystem.IsWindows() ? "LOCALAPPDATA" : "XDG_DATA_HOME") ? Path.Combine(_scratch, "local") : null));
        Assert.Null(InstalledTools.Root(_ => null));

        SetupScratch.Installed(Root, "zig", "0.9.1", "zig.exe");
        var newest = SetupScratch.Installed(Root, "zig", "0.17.1", "zig.exe");
        Directory.CreateDirectory(Path.Combine(Root, "zig-0.99.0")); // no installed.json: not an install
        Directory.CreateDirectory(Path.Combine(Root, "zig-tools-1.0"));
        Assert.Equal(newest, InstalledTools.Find("zig", Environment)!.Program);
        Assert.Equal("0.17.1", InstalledTools.Find("zig", Environment)!.Version);
        Assert.Null(InstalledTools.Find("llvm", Environment));
        Assert.Equal($"'{Path.Combine(Root, "zig-*")}' (chipsharp setup's)", InstalledTools.Place("zig", Environment));

        // a program it names that is not there: not installed
        File.Delete(newest);
        Assert.Equal("0.9.1", InstalledTools.Find("zig", Environment)!.Version);
    }

    [Fact]
    public void The_flashers_tools_are_found_in_the_tools_folder_last()
    {
        var probeRs = SetupScratch.Installed(Root, "probe-rs", "0.32.0", "probe-rs" + Exe);
        var micronucleus = SetupScratch.Installed(Root, "micronucleus", "2.6", "micronucleus" + Exe);
        var wlink = SetupScratch.Installed(Root, "wlink", "0.1.3", "wlink" + Exe);
        var avrdude = SetupScratch.Installed(Root, "avrdude", "8.3", "avrdude" + Exe);
        var esptool = SetupScratch.Installed(Root, "esptool", "5.7.0", "esptool" + Exe);

        Assert.Equal(probeRs, new ProbeRsFlasher(Environment, () => [], Empty).FindProbeRs());
        Assert.Equal(micronucleus, new MicronucleusFlasher(Environment, Empty).FindMicronucleus());
        Assert.Equal(wlink, new WlinkFlasher(Environment, () => [], () => [], Empty).FindWlink());
        Assert.Equal(avrdude, new AvrdudeFlasher(Environment, () => []).FindAvrdude().Path);
        Assert.Equal(new EsptoolTool(esptool, [], "esptool" + Exe), new EsptoolFlasher(Environment, () => [], _ => false, [Empty]).FindEsptool());

        // the variable still wins, and the PATH comes before the tools folder
        var own = Path.Combine(_scratch, "own", "probe-rs" + Exe);
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.WriteAllText(own, "");
        Assert.Equal(own, new ProbeRsFlasher(name => name == ProbeRsFlasher.ProbeRsVariable ? own : Environment(name), () => [], Empty).FindProbeRs());
        Assert.Equal(own, new ProbeRsFlasher(name => name == "PATH" ? Path.GetDirectoryName(own) : Environment(name), () => [], Empty).FindProbeRs());
    }

    [Fact]
    public void The_SDCC_flashers_tools_are_found_in_the_tools_folder_after_their_own_folders()
    {
        var stm8flash = SetupScratch.Installed(Root, "stm8flash", "2019.02.05", "stm8flash" + Exe);
        var easypdkprog = SetupScratch.Installed(Root, "easypdkprog", "1.3", "easypdkprog" + Exe);

        // D:\Tools\stm8flash and D:\Tools\easypdkprog come first where this computer has them
        var ownStm8flash = Path.Combine(Stm8FlashFlasher.ToolsFolder, "stm8flash" + Exe);
        Assert.Equal(OperatingSystem.IsWindows() && File.Exists(ownStm8flash) ? ownStm8flash : stm8flash,
            new Stm8FlashFlasher(Environment, () => []).FindStm8Flash());
        var ownEasyPdkProg = Path.Combine(EasyPdkProgFlasher.ToolsFolder, "easypdkprog" + Exe);
        Assert.Equal(OperatingSystem.IsWindows() && File.Exists(ownEasyPdkProg) ? ownEasyPdkProg : easypdkprog,
            new EasyPdkProgFlasher(Environment, () => [], (port, _) => throw new InvalidOperationException($"{port} was asked.")).FindEasyPdkProg());
    }

    [Fact]
    public void A_not_found_message_names_the_tools_folder()
    {
        var error = Assert.Throws<ChipSharpException>(() => new ProbeRsFlasher(Environment, () => [], Empty).FindProbeRs());

        var looked = OperatingSystem.IsWindows() ? $"'{Empty}', " : "";
        Assert.StartsWith($"probe-rs was not found (looked on the PATH and in {looked}'{Path.Combine(Root, "probe-rs-*")}' " +
            "(chipsharp setup's)). probe-rs writes", error.Message);
        Assert.Contains($"and in '{Path.Combine(Root, "avrdude-*")}' (chipsharp setup's)). avrdude is the AVR flashing tool",
            Assert.Throws<ChipSharpException>(() => new AvrdudeFlasher(Environment, () => []).FindAvrdude()).Message);
    }

    [Fact]
    public void LLVM_Zig_and_SDCC_are_found_in_the_tools_folder_after_their_usual_places()
    {
        var clang = SetupScratch.Installed(Root, "llvm", "23.1.6", Path.Combine("bin", "clang" + Exe));
        var dlltool = Path.Combine(Path.GetDirectoryName(clang)!, "llvm-dlltool" + Exe);
        File.WriteAllText(dlltool, "");
        var zig = SetupScratch.Installed(Root, "zig", "0.17.1", "zig" + Exe);
        var sdcc = SetupScratch.Installed(Root, "sdcc", "4.6.0", Path.Combine("bin", "sdcc" + Exe));
        var toolchain = new ClangToolchain(null, Environment);

        // Program Files\LLVM, D:\Tools\zig and Program Files\SDCC come first where this computer has them
        var programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
        var installedClang = Path.Combine(programFiles, "LLVM", "bin", "clang" + Exe);
        var foundClang = toolchain.FindClang();
        Assert.Equal(programFiles.Length > 0 && File.Exists(installedClang) ? installedClang : clang, foundClang);
        if (foundClang == clang)
        {
            Assert.Equal(dlltool, toolchain.FindDlltool());
        }

        Assert.Equal(File.Exists(ClangToolchain.DefaultZigPath) ? ClangToolchain.DefaultZigPath : zig, toolchain.FindZig());
        var installedSdcc = SdccTools.InstallFolder is { } folder ? Path.Combine(folder, "sdcc" + Exe) : "";
        Assert.Equal(File.Exists(installedSdcc) ? installedSdcc : sdcc, new SdccToolchain(new SdccToolchainOptions(), Environment).FindSdcc());
    }

    [Fact]
    public void Espressifs_clang_is_found_in_the_tools_folder_as_the_targets_tool()
    {
        var clang = SetupScratch.Installed(Root, "esp-clang", "esp-22.1.4_20260825", Path.Combine("bin", "clang" + Exe));
        var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("esp32-devkitc");
        var settings = board.Settings.DeepClone().AsObject();
        settings["clang"]!["llvm"]!["folder"] = Empty; // not D:\Tools\esp-clang, which this computer may have
        var target = new TargetDescription
        {
            Name = board.Name, InheritanceChain = board.InheritanceChain, Backend = board.Backend, PointerSize = 4,
            Endian = Endianness.Little, Settings = settings,
        };

        Assert.Equal(clang, new ClangToolchain(null, Environment).FindClang(target));
        Assert.Equal($"Espressif's LLVM (esp-clang) was not found (looked in '{Empty}', '{Path.Combine(_scratch, "none", "esp-clang-*")}' " +
            "(chipsharp setup's)).", ChipSharpSetup.FirstSentence(Assert.Throws<ChipSharpException>(() =>
                new ClangToolchain(null, name => name == InstalledTools.RootVariable ? Path.Combine(_scratch, "none") : null)
                    .FindClang(target)).Message));
    }

    [Fact]
    public void A_tool_no_build_runs_is_found_by_its_variable_the_PATH_then_the_tools_folder()
    {
        var entry = new ToolEntry("renode", "Renode", "1.17.1", null, null, true, null, "renode.exe", "CHIPSHARP_RENODE", "renode.exe");
        var renode = SetupScratch.Installed(Root, "renode", "1.17.1", "renode.exe");

        Assert.Equal(renode, ToolLocator.FindAnywhere(entry, Environment));
        var missing = Path.Combine(_scratch, "nowhere", "renode.exe");
        Assert.Equal($"Renode was not found at '{missing}' (set by the environment variable CHIPSHARP_RENODE).",
            Assert.Throws<ChipSharpException>(() => ToolLocator.FindAnywhere(entry, name => name == "CHIPSHARP_RENODE" ? missing : Environment(name))).Message);
        Assert.Equal($"Renode was not found (CHIPSHARP_RENODE is not set; looked for renode.exe on the PATH and in " +
            $"'{Path.Combine(_scratch, "none", "renode-*")}' (chipsharp setup's)).", Assert.Throws<ChipSharpException>(() =>
                ToolLocator.FindAnywhere(entry, name => name == InstalledTools.RootVariable ? Path.Combine(_scratch, "none") : null)).Message);
    }

    [Fact]
    public void A_source_trees_variable_names_its_folder_and_its_file_is_found_at_its_place_in_it()
    {
        // OpenThread's, whose "envPoints" is "": the whole tree
        var entry = ToolManifest.Load(ToolManifest.DefaultPath(AppContext.BaseDirectory)).Tools["openthread"];
        var tree = Path.Combine(_scratch, "openthread");
        string? Environment(string name) => name == "CHIPSHARP_OPENTHREAD" ? tree : null;
        Directory.CreateDirectory(tree);
        Assert.Contains("was not found at", Assert.Throws<ChipSharpException>(() => ToolLocator.FindAnywhere(entry, Environment)).Message);

        var file = Path.Combine([tree, .. entry.Exe.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(ToolLocator.FindAnywhere(entry, Environment)));
    }
}
