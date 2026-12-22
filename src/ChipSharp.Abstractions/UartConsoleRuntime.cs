using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The sign of a program that asks for the console's input without waiting (Console.KeyAvailable or
/// ChipSharp.Hardware.ConsolePort) and does not receive with ChipSharp.Hardware.Uart: one header,
/// src/ChipSharp.Runtime.Shared's chipsharp_uart_console.h, which declares nothing. The llvm code generator adds it to the
/// code of such a module (<see cref="UsedBy"/>), as it adds <see cref="ConsolePortRuntime"/>'s. The ESP32's, the ESP32-S3's
/// and the ESP32-C3's UART files ask whether it is there (<c>__has_include</c>) and then give the console their buffer's
/// functions under the names Uart's have, so that the program is built as before Uart.ReadByte and Uart.Available took the
/// UART's FIFO too, to the byte (an Espressif image has the hash of its ELF file, names and all).
/// </summary>
public static class UartConsoleRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_uart_console.h";

    /// <summary>The TIR names of the runtime functions a program receives with: Uart.ReadByte's and Read's, Available's, BreakReceived's.</summary>
    public static IReadOnlyList<string> ReceiveFunctions { get; } =
        ["ChipSharp.Runtime.UartReadByte", "ChipSharp.Runtime.UartAvailable", UartLineRuntime.BreakReceived];

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() => [new GeneratedFile(HeaderFileName, Text())]);

    /// <summary>The header, as a build writes it next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    /// <summary>
    /// True when <paramref name="module"/> calls Console.KeyAvailable's runtime function or one of ConsolePort's, and none of
    /// <see cref="ReceiveFunctions"/>.
    /// </summary>
    public static bool UsedBy(TirModule module) =>
        (ConsoleKeyRuntime.UsedBy(module) || ConsolePortRuntime.UsedBy(module))
        && !module.Functions.Any(function => function.Kind == TirFunctionKind.External
            && ReceiveFunctions.Contains(function.Name, StringComparer.Ordinal));

    private static string Text()
    {
        using var stream = typeof(UartConsoleRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
