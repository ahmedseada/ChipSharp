using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime's part for a program that uses a serial port's line control (ChipSharp.Hardware.Uart's Open with a frame
/// format, WaitSent, Sending, SendBreak, BreakReceived and DriverEnable): one header, src/ChipSharp.Runtime.Shared's
/// chipsharp_uart_line.h, with what every chip shares of them (UartParity's values, a character's bits, a time in
/// microseconds), and two lines this writes into it for the program: <c>CHIPSHARP_UART_BREAKS</c> when it calls
/// BreakReceived's runtime function, <c>CHIPSHARP_UART_DRIVER_ENABLE</c> when it calls DriverEnable's. A code generator adds
/// it to the code of a module that calls any of their runtime functions (<see cref="UsedBy"/>), as it adds
/// <see cref="UartControlRuntime"/>'s; each chip's UART file asks whether it is there (<c>__has_include</c>) and only then
/// compiles them, and watches for breaks in its receive interrupt, or switches the driver-enable pin in its sends, only
/// with those lines. A program without them is built as before, without it, to the byte.
/// </summary>
public static class UartLineRuntime
{
    /// <summary>The header a chip's runtime looks for.</summary>
    public const string HeaderFileName = "chipsharp_uart_line.h";

    /// <summary>The TIR name of Uart.BreakReceived's runtime function, whose program's receive interrupt watches for breaks.</summary>
    public const string BreakReceived = "ChipSharp.Runtime.UartBreakReceived";

    /// <summary>The TIR name of Uart.DriverEnable's runtime function, whose program's sends switch the pin.</summary>
    public const string DriverEnable = "ChipSharp.Runtime.UartDriverEnable";

    /// <summary>
    /// The TIR names of the runtime functions that need it: Uart.Open's frame format's, WaitSent's, Sending's,
    /// SendBreak's, BreakReceived's and DriverEnable's.
    /// </summary>
    public static IReadOnlyList<string> FunctionNames { get; } =
    [
        "ChipSharp.Runtime.UartFormat", "ChipSharp.Runtime.UartWaitSent", "ChipSharp.Runtime.UartSending",
        "ChipSharp.Runtime.UartSendBreak", BreakReceived, DriverEnable,
    ];

    /// <summary>Where the header has the program's lines.</summary>
    private const string UsesMarker = "/* the program's uses */";

    private static readonly Lazy<string> Text = new(Read);

    /// <summary>True when <paramref name="module"/> calls one of <see cref="FunctionNames"/>.</summary>
    public static bool UsedBy(TirModule module) => Called(module).Count > 0;

    /// <summary>The header, as a build writes it next to <paramref name="module"/>'s code, with the program's lines.</summary>
    public static IReadOnlyList<GeneratedFile> FilesFor(TirModule module)
    {
        var called = Called(module);
        return With(called.Contains(BreakReceived), called.Contains(DriverEnable));
    }

    /// <summary>
    /// The header with both lines, as for a program that calls every function (BreakReceived and DriverEnable among them):
    /// for a build that links every function of the contract with a chip's runtime, all of their code compiled.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files => With(breaks: true, driverEnable: true);

    private static IReadOnlyList<GeneratedFile> With(bool breaks, bool driverEnable)
    {
        var uses = "/* the program's uses (ChipSharp.Abstractions' UartLineRuntime) */\n"
            + (breaks ? "#define CHIPSHARP_UART_BREAKS 1\n" : "")
            + (driverEnable ? "#define CHIPSHARP_UART_DRIVER_ENABLE 1\n" : "");
        return [new GeneratedFile(HeaderFileName, Text.Value.Replace(UsesMarker, uses.TrimEnd('\n'), StringComparison.Ordinal))];
    }

    /// <summary>The runtime functions of <see cref="FunctionNames"/> that <paramref name="module"/> calls.</summary>
    private static HashSet<string> Called(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return
        [
            .. module.Functions.Where(function => function.Kind == TirFunctionKind.External
                && FunctionNames.Contains(function.Name, StringComparer.Ordinal)).Select(function => function.Name),
        ];
    }

    private static string Read()
    {
        using var stream = typeof(UartLineRuntime).Assembly.GetManifestResourceStream(HeaderFileName)
            ?? throw new ChipSharpException($"The runtime file '{HeaderFileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd().ReplaceLineEndings("\n");
        return text.Contains(UsesMarker, StringComparison.Ordinal)
            ? text
            : throw new ChipSharpException($"The runtime file '{HeaderFileName}' has no '{UsesMarker}' line.");
    }
}
