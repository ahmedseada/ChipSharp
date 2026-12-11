namespace ChipSharp.Frontend.Analysis;

/// <summary>What a program cannot do with the console's port (see <see cref="ConsolePortRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>A call of ChipSharp.Hardware.ConsolePort on a target without a console (no <c>"console": true</c>).</summary>
    public static Unsupported NoConsolePort(string target) => Rule(
        $"ChipSharp.Hardware.ConsolePort needs a console, and the target '{target}' has none",
        "Build the program for a board with a console: every chip ChipSharp has one, but a board file can turn it off " +
        "(\"console\": false).");

    /// <summary>A call of ChipSharp.Hardware.ConsolePort in a build for the interpreter, which has no such part.</summary>
    public static Unsupported ConsolePortInterpreted(string target) => Rule(
        $"ChipSharp.Hardware.ConsolePort is the native code's only, and this build of the target '{target}' is for the " +
        "interpreter",
        "Build the program to native code (--engine native, the default): only that build keeps the runtime's own text " +
        "off the console's port.");

    /// <summary>
    /// A call of System.Console in a program that calls ChipSharp.Hardware.ConsolePort, which owns the console's port:
    /// text and bytes would mix on it.
    /// </summary>
    public static Unsupported ConsoleWithConsolePort { get; } = Rule(
        "Console cannot be used in a program that owns the console's port with ChipSharp.Hardware.ConsolePort: its text " +
        "and the program's bytes would mix on the one port",
        "Send everything through ConsolePort: text as its bytes (\"ok\\n\"u8), numbers as bytes of your protocol; or " +
        "write the text on another serial port with ChipSharp.Hardware.Uart.");
}
