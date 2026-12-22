using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The sign of a program that reads Console.KeyAvailable, for the chips whose C compiler is SDCC: one header,
/// src/ChipSharp.Runtime.Shared's chipsharp_console_key.h, which declares nothing. The c code generator adds it to the
/// code of a module that calls KeyAvailable's runtime function (<see cref="UsedBy"/>), as it adds
/// <see cref="UartControlRuntime"/>'s; the STM8S103's UART file asks whether it is there (<c>__has_include</c>) and only
/// then compiles ChipSharp_Runtime_ConsoleKeyAvailable, as SDCC's linker takes a file's module whole. A program without
/// it is built as before, without it, to the byte. (Clang's chips define the function always: their linker drops it from
/// a program that does not call it.)
/// </summary>
public static class ConsoleKeyRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_console_key.h";

    /// <summary>The TIR name of Console.KeyAvailable's runtime function.</summary>
    public const string FunctionName = "ChipSharp.Runtime.ConsoleKeyAvailable";

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() => [new GeneratedFile(HeaderFileName, Text())]);

    /// <summary>The header, as a build writes it next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    /// <summary>True when <paramref name="module"/> calls Console.KeyAvailable's runtime function.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && string.Equals(function.Name, FunctionName, StringComparison.Ordinal));
    }

    private static string Text()
    {
        using var stream = typeof(ConsoleKeyRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
