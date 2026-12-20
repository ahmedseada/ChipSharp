using ChipSharp.Abstractions;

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

    /// <summary>Reuse esp-clang's objects and ESP-IDF's build folder from builds before (false: --no-cache).</summary>
    public bool UseCache { get; init; } = true;
}

/// <summary>
/// The toolchain "esp-idf" (<see cref="EspIdfBuild.Toolchain"/>): builds a program that reaches an ESP-IDF feature (Wifi)
/// as an ESP-IDF app, for a target <see cref="EspIdfBuild.On"/> made. The steps: esp-clang compiles the program and the
/// runtime's portable files (the clang toolchain's compile step and its object cache, no link); an ESP-IDF project is
/// generated around the objects (<see cref="EspIdfProject"/>) with the runtime's glue and sdkconfig lines
/// (<see cref="IEspIdfRuntime"/>, the target's runtime among <paramref name="runtimes"/>); ESP-IDF builds and links it.
/// The app's ELF is the linked program.
/// </summary>
/// <param name="options">The build's settings.</param>
/// <param name="runtimes">The ESP-IDF runtimes, one of which the target names (its "runtime").</param>
public sealed class EspIdfToolchain(EspIdfToolchainOptions options, IReadOnlyList<IEspIdfRuntime> runtimes) : IToolchain
{
    private readonly EspIdfToolchainOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly IReadOnlyList<IEspIdfRuntime> _runtimes = runtimes ?? throw new ArgumentNullException(nameof(runtimes));

    public string Name => EspIdfBuild.Toolchain;

    /// <summary>The text of <see cref="EspIdfBuild.GlueHeaderFileName"/>, which the generated component's include folder has.</summary>
    public static string GlueHeader { get; } = Embedded(EspIdfBuild.GlueHeaderFileName);

    public LinkedBinary Build(GeneratedCode code, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(target);
        _ = RuntimeFor(target);
        throw new ChipSharpException($"{_options.ProgramName} uses {string.Join(" and ", EspIdfBuild.FeaturesOf(target).Select(f => f.Name))}, " +
            $"so it is built as an ESP-IDF app for '{target.Name}', which this build of ChipSharp cannot do yet.");
    }

    /// <summary>The ESP-IDF runtime <paramref name="target"/> names.</summary>
    /// <exception cref="ChipSharpException">None of <see cref="_runtimes"/> has its name.</exception>
    internal IEspIdfRuntime RuntimeFor(TargetDescription target) =>
        _runtimes.FirstOrDefault(runtime => string.Equals(runtime.Name, target.Runtime, StringComparison.OrdinalIgnoreCase))
        ?? throw new ChipSharpException($"Target '{target.Name}' cannot be built with ESP-IDF: its runtime '{target.Runtime}' " +
            $"is not an ESP-IDF runtime ({(_runtimes.Count == 0 ? "there is none" : string.Join(", ", _runtimes.Select(r => r.Name)))}).");

    private static string Embedded(string fileName)
    {
        using var stream = typeof(EspIdfToolchain).Assembly.GetManifestResourceStream(fileName)
            ?? throw new InvalidOperationException($"The resource {fileName} is missing from ChipSharp.Toolchain.EspIdf.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
