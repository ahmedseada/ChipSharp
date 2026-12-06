namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime's part for a program that catches exceptions (src/ChipSharp.Runtime.Shared): the handler frames, the
/// throw that goes to one, and the runtime's failures made exceptions. A code generator adds these files to the code
/// of a module that catches (<c>TirModule.CatchesExceptions</c>), for any target, as it adds its own: the C has the
/// handler frames' assembly for every processor ChipSharp builds for, chosen by the compiler's own macros, and the
/// header, which only such a build has, makes each chip's failures file keep a failure's text until it knows whether a
/// catch takes it (<c>__has_include("chipsharp_catch.h")</c>). A program without a catch is built as before, without
/// them.
/// </summary>
public static class CatchRuntime
{
    /// <summary>The C file: the frames, the throw, the failures' exceptions.</summary>
    public const string SourceFileName = "chipsharp_catch.c";

    /// <summary>The header the failures files include when a build has it.</summary>
    public const string HeaderFileName = "chipsharp_catch.h";

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> Read = new(() =>
        [new GeneratedFile(SourceFileName, Text(SourceFileName)), new GeneratedFile(HeaderFileName, Text(HeaderFileName))]);

    /// <summary>The C file and the header, as a build writes them next to the program's code.</summary>
    public static IReadOnlyList<GeneratedFile> Files => Read.Value;

    private static string Text(string fileName)
    {
        using var stream = typeof(CatchRuntime).Assembly.GetManifestResourceStream(fileName)
            ?? throw new ChipSharpException($"The runtime file '{fileName}' is missing from ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
