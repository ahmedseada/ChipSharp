using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime's part for a program that closes a serial port or finds its speed (ChipSharp.Hardware.Uart's Close and
/// DetectBaud): one header, src/ChipSharp.Runtime.Shared's chipsharp_uart_control.h, with the part of DetectBaud every
/// chip shares (a character's bit time from its edges, the standard speeds). A code generator adds it to the code of a
/// module that calls either of their runtime functions (<see cref="UsedBy"/>), as it adds
/// <see cref="ConsolePortRuntime"/>'s; each chip's UART file asks whether it is there (<c>__has_include</c>) and only
/// then compiles the two. A program without them is built as before, without it, to the byte.
/// </summary>
public static class UartControlRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_uart_control.h";

    /// <summary>The TIR names of the runtime functions that need it: Uart.Close's and Uart.DetectBaud's.</summary>
    public static IReadOnlyList<string> FunctionNames { get; } = ["ChipSharp.Runtime.UartClose", "ChipSharp.Runtime.UartDetectBaud"];

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() => [new GeneratedFile(HeaderFileName, Text())]);

    /// <summary>The header, as a build writes it next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    /// <summary>True when <paramref name="module"/> calls Uart.Close's or Uart.DetectBaud's runtime function.</summary>
    public static bool UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && FunctionNames.Contains(function.Name, StringComparer.Ordinal));
    }

    private static string Text()
    {
        using var stream = typeof(UartControlRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
