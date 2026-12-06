using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using Xunit.Sdk;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// Where Espressif's QEMU (qemu-system-xtensa with the machines esp32 and esp32s3, and the ROM images they boot), esp-clang
/// and esptool are, and why a test cannot run when one is missing. QEMU is the variable CHIPSHARP_ESP_QEMU (the program, or
/// the folder it is in), else qemu-system-xtensa on the PATH, else <see cref="QemuFolder"/>; esp-clang is CHIPSHARP_ESP_CLANG
/// (clang, or its folder), else <see cref="EspClangFolder"/>, its ld.lld the one in <see cref="EspLldFolder"/> or next to
/// clang.
/// </summary>
internal static class QemuTools
{
    public const string QemuVariable = "CHIPSHARP_ESP_QEMU";

    public const string EspClangVariable = "CHIPSHARP_ESP_CLANG";

    /// <summary>Where Espressif's QEMU release is unpacked on the development machines: its bin folder.</summary>
    public const string QemuFolder = @"D:\Tools\esp-qemu\qemu\bin";

    /// <summary>Espressif's LLVM (esp-clang, with the Xtensa targets), and its linker.</summary>
    public const string EspClangFolder = @"D:\Tools\esp-clang\esp-clang\bin";

    public const string EspLldFolder = @"D:\Tools\esp-clang\esp-lld\bin";

    private static readonly Lazy<string?> FoundQemu = new(() => Find(QemuVariable, "qemu-system-xtensa", [QemuFolder], true, "esp-qemu"));

    private static readonly Lazy<string?> FoundClang = new(() => Find(EspClangVariable, "clang", [EspClangFolder], false, "esp-clang"));

    /// <summary>qemu-system-xtensa; null when it is not here.</summary>
    public static string? Qemu => FoundQemu.Value;

    /// <summary>Null when QEMU runs both machines here; otherwise why not.</summary>
    public static readonly Lazy<string?> MissingQemu = new(() =>
    {
        if (Qemu is not { } qemu)
        {
            return $"Espressif's QEMU (qemu-system-xtensa) was not found ({QemuVariable}, the PATH, {QemuFolder}): get it from " +
                "github.com/espressif/qemu/releases (qemu-xtensa-softmmu, for Windows x86_64-w64-mingw32) and unpack it there.";
        }

        // Espressif's fork has the machines; QEMU's own has neither
        var machines = Capture(qemu, "-machine", "help");
        if (!machines.Contains("esp32s3", StringComparison.Ordinal) || !machines.Contains("esp32 ", StringComparison.Ordinal))
        {
            return $"'{qemu}' has no esp32 and esp32s3 machines: ChipSharp needs Espressif's QEMU (github.com/espressif/qemu).";
        }

        var missing = QemuMachine.All.SelectMany(machine => machine.RomFiles).Where(rom => RomPath(rom) is null).ToList();
        return missing.Count == 0
            ? null
            : $"QEMU's ROM images {string.Join(", ", missing)} are not in '{DataFolder}', where QEMU looks for them.";
    });

    /// <summary>QEMU's data folder (the ROM images): share\qemu next to its bin folder.</summary>
    public static string DataFolder => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Qemu ?? QemuFolder)!, "..", "share", "qemu"));

    private static readonly Lazy<string?> FoundRiscvQemu = new(() => FindNextTo(QemuVariable, "qemu-system-riscv32", [QemuFolder]));

    /// <summary>
    /// qemu-system-riscv32, Espressif's (the esp32c6 machine); null when it is not here. CHIPSHARP_ESP_QEMU names it, or
    /// the folder it is in, or qemu-system-xtensa next to it (Espressif's releases unpack into the same bin folder); else the
    /// PATH, else <see cref="QemuFolder"/>.
    /// </summary>
    public static string? RiscvQemu => FoundRiscvQemu.Value;

    /// <summary>Null when qemu-system-riscv32 runs the esp32c6 machine here; otherwise why not.</summary>
    public static readonly Lazy<string?> MissingRiscvQemu = new(() =>
    {
        if (RiscvQemu is not { } qemu)
        {
            return $"Espressif's QEMU for RISC-V (qemu-system-riscv32) was not found ({QemuVariable}, the PATH, {QemuFolder}): " +
                "get it from github.com/espressif/qemu/releases (qemu-riscv32-softmmu, for Windows x86_64-w64-mingw32) and " +
                "unpack it there.";
        }

        if (!Capture(qemu, "-machine", "help").Contains("esp32c6", StringComparison.Ordinal))
        {
            return $"'{qemu}' has no esp32c6 machine: ChipSharp needs Espressif's QEMU (github.com/espressif/qemu).";
        }

        var data = DataFolderOf(qemu);
        var missing = QemuMachine.Esp32c6.RomFiles.Where(rom => !File.Exists(Path.Combine(data, rom))).ToList();
        return missing.Count == 0 ? null : $"QEMU's ROM images {string.Join(", ", missing)} are not in '{data}', where QEMU looks for them.";
    });

    /// <summary>The QEMU program of <paramref name="machine"/>; null when it is not here.</summary>
    public static string? QemuFor(QemuMachine machine) =>
        machine.Architecture == QemuArchitecture.RiscV32 ? RiscvQemu : Qemu;

    /// <summary>Null when <paramref name="machine"/> runs here (its QEMU and its ROM images); otherwise why not.</summary>
    public static string? MissingFor(QemuMachine machine) =>
        machine.Architecture == QemuArchitecture.RiscV32 ? MissingRiscvQemu.Value ?? MissingRiscvMachine(machine) : MissingQemu.Value;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> RiscvMachines = new();

    /// <summary>
    /// Null when qemu-system-riscv32 (which <see cref="MissingRiscvQemu"/> found with its esp32c6 machine) has
    /// <paramref name="machine"/> too, the ESP32-C3's, and its ROM images are in QEMU's data folder; otherwise why not.
    /// </summary>
    private static string? MissingRiscvMachine(QemuMachine machine) => RiscvMachines.GetOrAdd(machine.Name, _ =>
    {
        var qemu = RiscvQemu!;
        if (!Capture(qemu, "-machine", "help").Contains(machine.Name, StringComparison.Ordinal))
        {
            return $"'{qemu}' has no {machine.Name} machine: ChipSharp needs Espressif's QEMU (github.com/espressif/qemu).";
        }

        var data = DataFolderOf(qemu);
        var missing = machine.RomFiles.Where(rom => !File.Exists(Path.Combine(data, rom))).ToList();
        return missing.Count == 0 ? null : $"QEMU's ROM images {string.Join(", ", missing)} are not in '{data}', where QEMU looks for them.";
    });

    /// <summary>The data folder (the ROM images) of the QEMU program <paramref name="qemu"/>: share\qemu next to its bin folder.</summary>
    public static string DataFolderOf(string qemu) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(qemu)!, "..", "share", "qemu"));

    /// <summary>A ROM image QEMU loads, in its data folder; null when it is not there.</summary>
    public static string? RomPath(string name) => File.Exists(Path.Combine(DataFolder, name)) ? Path.Combine(DataFolder, name) : null;

    /// <summary>esp-clang; null when it is not here.</summary>
    public static string? EspClang => FoundClang.Value;

    /// <summary>esp-clang's ld.lld (esp-lld's, else the one next to clang).</summary>
    public static string EspLld
    {
        get
        {
            var lld = Path.Combine(EspLldFolder, Exe("ld.lld"));
            return File.Exists(lld) ? lld : Path.Combine(Path.GetDirectoryName(EspClang ?? EspClangFolder)!, Exe("ld.lld"));
        }
    }

    /// <summary>Null when esp-clang builds for Xtensa here; otherwise why not.</summary>
    public static readonly Lazy<string?> MissingEspClang = new(() =>
        EspClang is null
            ? $"esp-clang, Espressif's LLVM with the Xtensa targets, was not found ({EspClangVariable}, {EspClangFolder}): get " +
                "it from github.com/espressif/llvm-project/releases (clang-esp-*-x86_64-w64-mingw32) and unpack it there."
            : File.Exists(EspLld) ? null : $"ld.lld was found neither in {EspLldFolder} nor next to esp-clang ('{EspClang}').");

    /// <summary>Null when the QEMU tests can build and run their programs here; otherwise why not.</summary>
    public static string? Missing => MissingQemu.Value ?? MissingEspClang.Value;

    /// <summary>esptool as found on this machine (the flasher's search); null when there is none.</summary>
    public static EsptoolTool? Esptool => FoundEsptool.Value;

    private static readonly Lazy<EsptoolTool?> FoundEsptool = new(() =>
    {
        try
        {
            return new EsptoolFlasher().FindEsptool();
        }
        catch (ChipSharpException)
        {
            return null;
        }
    });

    /// <summary>Runs esptool (never a write to a board) in <paramref name="folder"/>; the test fails unless it succeeds.</summary>
    public static string RunEsptool(string folder, params string[] arguments)
    {
        var tool = Esptool ?? throw new XunitException("esptool was not found.");
        var start = new ProcessStartInfo(tool.Path)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in tool.Prefix.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"esptool {string.Join(' ', arguments)}: {output}{errors.Result}");
        return output + errors.Result;
    }

    // the program: the variable, else the PATH (when path is true) and the folders, else, last, the one chipsharp setup
    // installed as the tool "tool" (ChipSharp.Abstractions.InstalledTools)
    private static string? Find(string variable, string name, IEnumerable<string> folders, bool path, string tool)
    {
        var file = Exe(name);
        if (variable.Length > 0 && Environment.GetEnvironmentVariable(variable) is { Length: > 0 } set)
        {
            var given = Directory.Exists(set) ? Path.Combine(set, file) : set;
            return File.Exists(given) ? Path.GetFullPath(given) : null;
        }

        var candidates = path
            ? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Concat(folders)
            : folders;
        return candidates.Select(folder => Path.Combine(folder.Trim('"'), file)).FirstOrDefault(File.Exists)
            ?? InstalledTools.Program(tool, file, Environment.GetEnvironmentVariable);
    }

    /// <summary>
    /// <paramref name="name"/> as <see cref="Find"/> looks for it, except that a <paramref name="variable"/> naming another
    /// program (Espressif's QEMU for the other architecture) means the folder that program is in.
    /// </summary>
    private static string? FindNextTo(string variable, string name, IEnumerable<string> folders)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } set)
        {
            var folder = Directory.Exists(set) ? set : Path.GetDirectoryName(Path.GetFullPath(set));
            var given = folder is null ? null : Path.Combine(folder, Exe(name));
            return given is not null && File.Exists(given) ? Path.GetFullPath(given) : null;
        }

        return Find("", name, folders, true, "esp-qemu");
    }

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static string Capture(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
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

        try
        {
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
            }

            return output + errors.Result;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return e.Message;
        }
    }
}

/// <summary>
/// A test that runs programs ChipSharp builds for the ESP32-C6 in Espressif's QEMU for RISC-V (qemu-system-riscv32, the
/// esp32c6 machine): skipped, with the reason, without it or without LLVM (the programs are C#, built with clang for
/// riscv32), once per case, each case in a collection of its own.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class RiscvQemuTheoryAttribute : TheoryAttribute
{
    public RiscvQemuTheoryAttribute()
    {
        if ((QemuTools.MissingRiscvQemu.Value ?? ChipSharp.Tests.Pico.PicoTools.MissingLlvm.Value) is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="RiscvQemuTheoryAttribute"/>, for a test without cases.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class RiscvQemuFactAttribute : FactAttribute
{
    public RiscvQemuFactAttribute()
    {
        if ((QemuTools.MissingRiscvQemu.Value ?? ChipSharp.Tests.Pico.PicoTools.MissingLlvm.Value) is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A test that runs programs in Espressif's QEMU: skipped, with the reason, without QEMU or esp-clang.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class QemuFactAttribute : FactAttribute
{
    public QemuFactAttribute()
    {
        if (QemuTools.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="QemuFactAttribute"/>, once per case, each case in a collection of its own.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class QemuTheoryAttribute : TheoryAttribute
{
    public QemuTheoryAttribute()
    {
        if (QemuTools.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>
/// A test of programs ChipSharp builds for the Xtensa boards, run in QEMU (the backend suite's corpus): skipped, with the
/// reasons, while none of <see cref="Targets"/> builds and runs here (<see cref="XtensaTargets.Missing"/>); its data names
/// the boards that do.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class QemuBoardsTheoryAttribute : TheoryAttribute
{
    public QemuBoardsTheoryAttribute(params string[] targets)
    {
        Targets = targets;
        var missing = targets.Select(XtensaTargets.Missing).ToList();
        if (missing.All(reason => reason is not null))
        {
            Skip = string.Join(" ", missing.Distinct());
        }
    }

    public IReadOnlyList<string> Targets { get; }
}

/// <summary>Like <see cref="QemuTheoryAttribute"/>, for a case that also needs esptool (it makes the flash images).</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class QemuEsptoolTheoryAttribute : TheoryAttribute
{
    public QemuEsptoolTheoryAttribute()
    {
        if (QemuTools.Missing is { } reason)
        {
            Skip = reason;
        }
        else if (QemuTools.Esptool is null)
        {
            Skip = "esptool was not found (CHIPSHARP_ESPTOOL, the PATH, " + EsptoolFlasher.ToolsFolder + ", py -m esptool).";
        }
    }
}
