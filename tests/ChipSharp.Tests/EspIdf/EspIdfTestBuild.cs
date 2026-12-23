using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Sdk;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Builds a program as an ESP-IDF app through the whole pipeline (<see cref="ChipSharpBuilder"/>, the switch of
/// src/ChipSharp.Abstractions/EspIdfBuild.cs, the toolchain and image "esp-idf") and boots it in Espressif's QEMU, the
/// esp32s3 machine, with QEMU's OpenCores Ethernet MAC when asked (<see cref="QemuOptions.Nic"/>): the shared helper of
/// the ESP-IDF tests (the toolchain's, the runtime's, the Wi-Fi glue's). The test boards (<see cref="TargetsFolder"/>)
/// inherit the ESP32-S3-DevKitC-1, one for each network (<see cref="Board"/>), and say <c>"wifi": true</c> themselves, so a
/// program that calls Wifi passes the check on them whatever the DevKitC's own file says.
/// </summary>
internal static class EspIdfTestBuild
{
    /// <summary>The board the test boards inherit.</summary>
    public const string Parent = "esp32s3-devkitc";

    private static readonly Lazy<string> Folder = new(WriteTargets);

    private static readonly Lazy<string?> MissingTools = new(FindMissing);

    /// <summary>
    /// Why ESP-IDF apps cannot be built and run here (QEMU, esp-clang, ESP-IDF or one of its tools missing: the message
    /// says which and where it looked); null when they can.
    /// </summary>
    public static string? Missing => MissingTools.Value;

    /// <summary>
    /// A folder of targets for the tests: the shipped ones, and the test boards (<see cref="Board"/>), written once for the
    /// tests' process.
    /// </summary>
    public static string TargetsFolder => Folder.Value;

    /// <summary>
    /// The test board for <paramref name="network"/> (one of <see cref="EspIdfBuild.Networks"/>): "esp32s3-devkitc-openeth"
    /// (QEMU's OpenCores MAC, <c>-nic user,model=open_eth</c>: DHCP gives 10.0.2.15), "esp32s3-devkitc-none" (no network:
    /// Connect is false), "esp32s3-devkitc-wifi" (the chip's radio: builds, and in QEMU esp_wifi_init runs but the radio's
    /// calibration never ends: the Wi-Fi study, section 2.8).
    /// </summary>
    public static string Board(string network = "openeth") =>
        EspIdfBuild.Networks.Contains(network) ? $"{Parent}-{network}" : throw new ArgumentException($"No network '{network}'.", nameof(network));

    /// <summary>The test board for <paramref name="network"/>, loaded.</summary>
    public static TargetDescription Target(string network = "openeth") => new TargetLoader(TargetsFolder).Load(Board(network));

    /// <summary>
    /// Compiles <paramref name="source"/> (C#, a Main or top-level statements, with ChipSharp.Hardware) as
    /// <paramref name="name"/>.dll in <paramref name="folder"/> and builds it for the test board of <paramref name="network"/>
    /// into <paramref name="folder"/>\out, keeping the ELF beside the images (Name.elf: the QEMU run's symbols). Libraries
    /// (e.g. ChipSharp.Components) are referenced and copied beside the program, where the build finds them.
    /// </summary>
    public static BuildResult Build(string source, string folder, string network = "openeth", string name = "Program",
        bool useCache = true, IReadOnlyList<string>? libraries = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(folder);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, Support.CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, .. libraries ?? []], name));
        CopyBeside(folder, libraries);
        return BuildDll(dll, folder, network, useCache);
    }

    /// <summary>Copies <paramref name="libraries"/> into <paramref name="folder"/>, beside a program that references them.</summary>
    public static void CopyBeside(string folder, IReadOnlyList<string>? libraries)
    {
        foreach (var library in libraries ?? [])
        {
            File.Copy(library, Path.Combine(folder, Path.GetFileName(library)), overwrite: true);
        }
    }

    /// <summary>
    /// Builds the program in <paramref name="dll"/> as <see cref="Build"/> does: in its turn among the builds of the test
    /// board's kept folder (<see cref="EspIdfBuildTurns"/>), when it uses one.
    /// </summary>
    public static BuildResult BuildDll(string dll, string folder, string network = "openeth", bool useCache = true)
    {
        BuildResult Run() => ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = Board(network),
            TargetsFolder = TargetsFolder,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
            UseCache = useCache,
        });

        return useCache ? EspIdfBuildTurns.Take(Board(network), EspIdfBuildTurns.ShapeOf(dll, Target(network)), Run) : Run();
    }

    /// <summary>The merged image (Name.merged.bin) a build wrote: what QEMU's flash is made of.</summary>
    public static string MergedImage(BuildResult result) =>
        result.Variants.Single(v => v.Variant.Suffix == EspIdfImageFormat.MergedSuffix).Path;

    /// <summary>The app's ELF the build kept beside its images (Name.elf).</summary>
    public static string Elf(BuildResult result) => Path.ChangeExtension(result.OutputPath, ".elf");

    /// <summary>
    /// How to boot <paramref name="result"/> in QEMU's esp32s3 machine: its merged image as the flash, its ELF for the
    /// stops (<see cref="QemuOptions.EspIdf"/>: the glue's chipsharp_halt and chipsharp_halt_failure), the NIC when
    /// <paramref name="nic"/>; the run's other options as QEMU's defaults are, to be changed with <c>with</c>.
    /// </summary>
    public static QemuOptions Options(BuildResult result, bool nic = true, double milliseconds = 20_000) => new()
    {
        Machine = QemuMachine.Esp32s3,
        Flash = MergedImage(result),
        Symbols = Elf(result),
        EspIdf = true,
        Nic = nic,
        Milliseconds = milliseconds,
        BootMilliseconds = 5_000,
        WallClock = TimeSpan.FromMinutes(5),
    };

    /// <summary>Boots <paramref name="result"/> in QEMU (<see cref="Options"/>) until it stops, or <paramref name="until"/>'s text.</summary>
    public static Task<QemuRun> RunAsync(BuildResult result, bool nic = true, double milliseconds = 20_000,
        IReadOnlyList<string>? until = null) =>
        EspQemu.RunAsync(Options(result, nic, milliseconds) with { Until = until ?? [] });

    private static string WriteTargets()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "esp-idf-targets-" + Guid.NewGuid().ToString("N"));
        return TargetFiles.WithShipped(folder, [.. EspIdfBuild.Networks.Select(network => (Board(network),
            $$"""{ "inherits": "{{Parent}}", "capabilities": { "wifi": true }, "espIdf": { "network": "{{network}}" } }"""))]);
    }

    private static string? FindMissing()
    {
        if (QemuTools.Missing is { } qemu)
        {
            return qemu;
        }

        try
        {
            EspIdfTools.Find(EspIdfBuild.On(Target(), [EspIdfBuild.Wifi]), Environment.GetEnvironmentVariable);
            return null;
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    }
}

/// <summary>
/// A test that builds ESP-IDF apps and runs them in QEMU (<see cref="EspIdfTestBuild"/>), in a collection of its own (its
/// builds and runs go side by side with the others'): skipped, with the reason, without QEMU, esp-clang, ESP-IDF or its tools.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfFactAttribute : FactAttribute
{
    public EspIdfFactAttribute()
    {
        if (EspIdfTestBuild.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="EspIdfFactAttribute"/>, once per case, each case in a collection of its own.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfTheoryAttribute : TheoryAttribute
{
    public EspIdfTheoryAttribute()
    {
        if (EspIdfTestBuild.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>
/// Like <see cref="EspIdfFactAttribute"/>, for an app of a RISC-V chip (the ESP32-C3, C5 and C6): skipped, with the build's
/// reason, without Espressif's GCC for RISC-V too (<see cref="EspIdfRiscv.Missing"/>; chipsharp setup -t esp32c3-supermini
/// --with-wifi installs it).
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfRiscvFactAttribute : FactAttribute
{
    public EspIdfRiscvFactAttribute()
    {
        if (EspIdfRiscv.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="EspIdfRiscvFactAttribute"/>, once per case, each case in a collection of its own.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfRiscvTheoryAttribute : TheoryAttribute
{
    public EspIdfRiscvTheoryAttribute()
    {
        if (EspIdfRiscv.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}
