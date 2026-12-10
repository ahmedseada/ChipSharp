using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime's part for a program that owns the console's port (ChipSharp.Hardware.ConsolePort): one header,
/// src/ChipSharp.Runtime.Shared's chipsharp_console_port.h, which declares nothing. A code generator adds it to the code
/// of a module that calls ConsolePort's runtime functions (<see cref="UsedBy"/>), for any target, as it adds
/// <see cref="CatchRuntime"/>'s files; each chip's runtime asks whether it is there (<c>__has_include</c>) and then
/// writes none of its own text on the console: its failure messages go nowhere. A program without ConsolePort is built
/// as before, without it.
/// </summary>
public static class ConsolePortRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_console_port.h";

    /// <summary>What the names of ConsolePort's runtime functions start with, as the TIR names them.</summary>
    public const string FunctionPrefix = "ChipSharp.Runtime.ConsolePort";

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() => [new GeneratedFile(HeaderFileName, Text())]);

    /// <summary>The header, as a build writes it next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    /// <summary>True when <paramref name="module"/> calls a function of ConsolePort's (the program owns the port).</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && function.Name.StartsWith(FunctionPrefix, StringComparison.Ordinal));
    }

    private static string Text()
    {
        using var stream = typeof(ConsolePortRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
