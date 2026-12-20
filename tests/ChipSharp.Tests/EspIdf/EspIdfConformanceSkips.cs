namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The corpus programs a board's ESP-IDF build does not take (<see cref="EspIdfConformanceTests"/>), each with why: what
/// that build has less of than the freestanding build of the same chip, which takes them all (BackendSkips names no QEMU
/// board): the program's task's stack, a static block of the target's "espIdf.stack" (16 KB), where the freestanding
/// stack has "link.stack" (16 KB on the S3) above a heap, and all the RAM the variables leave in a program that makes no
/// object (built with no heap: ChipSharpBuilder); and the managed heap, "espIdf.heap" (64 KB), where the freestanding
/// S3's is 309 KB. The test checks that each program stops exactly as its reason says (<see cref="Stop"/>),
/// so the list can neither grow nor keep a program that runs now without the test saying so.
/// </summary>
internal static class EspIdfConformanceSkips
{
    /// <summary>The program's frames are more than the program's task's stack: the stack check stops it.</summary>
    public const string Stack = "its stack outgrows the program's task's stack (\"espIdf.stack\"): the stack check stops it " +
        "with \"Stack overflow.\"";

    /// <summary>The program's live objects are more than the managed heap, even after a collection.</summary>
    public const string Heap = "its objects outgrow the managed heap (\"espIdf.heap\"): OutOfMemoryException";

    /// <summary>The skips of each board (the test boards' parent), by program.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByBoard { get; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            // a 16 KB task stack and a 64 KB heap
            [EspIdfTestBuild.Parent] = Skips(
            [
                // a frame of 40 KB (an array of 10,000 ints on the stack, SquaresUpTo's, inlined in Main), which the
                // freestanding S3 holds: the program makes no object, so its stack has all the RAM the variables leave.
                // Main's own stack check stops it here, before the program prints anything
                (Stack, ["Arrays/BigArrays"]),
            ]),

            // the ESP32's (Wi-Fi wave 2, D1): the same 16 KB task stack and 64 KB heap ("espIdf" in targets/chip/esp32.json)
            [EspIdfEsp32.DevKitC] = Skips(
            [
                // the same frame of 40 KB, which the freestanding ESP32's stack holds for a program that makes no object:
                // measured in QEMU esp32, "Stack overflow." before the program prints anything
                (Stack, ["Arrays/BigArrays"]),
            ]),
        };

    /// <summary>Why <paramref name="board"/>'s ESP-IDF build does not take <paramref name="program"/>; null when it does.</summary>
    public static string? For(string board, string program) =>
        ByBoard.TryGetValue(board, out var skips) ? skips.GetValueOrDefault(program) : null;

    /// <summary>
    /// The last words a program skipped for <paramref name="reason"/> writes before its failure stop: .NET's for the
    /// failure (espressif_failures.c's).
    /// </summary>
    public static string Stop(string reason) => reason switch
    {
        Stack => "Stack overflow.\r\n",
        Heap => "Unhandled exception. System.OutOfMemoryException: Exception of type 'System.OutOfMemoryException' was thrown.\r\n",
        _ => throw new ArgumentException($"No stop for '{reason}'.", nameof(reason)),
    };

    private static IReadOnlyDictionary<string, string> Skips(IEnumerable<(string Reason, string[] Programs)> lists) =>
        lists.SelectMany(list => list.Programs.Select(program => (program, list.Reason)))
            .ToDictionary(pair => pair.program, pair => pair.Reason, StringComparer.Ordinal);
}
