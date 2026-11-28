using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Sdcc;

/// <summary>
/// ChipSharp's float routines for SDCC (sdcc_float.c): IEEE 754 single precision, bit for bit as .NET computes on a PC,
/// in place of SDCC's own, which are not IEEE 754's (they do not round to nearest, flush subnormal numbers to zero and
/// lose NaN and infinity). They have the names SDCC calls for C's float operators and conversions (__fsadd, __fssub,
/// __fsmul, __fsdiv, __fslt, __fseq, __fsneq, __fs2slong, __slong2fs, ... for every integer type), and the C code
/// generator calls them by name (and <see cref="CompareFunction"/> for every float comparison) where a target keeps
/// the default <c>"c": { "floatRoutines": "ieee" }</c>; <c>"sdcc"</c> keeps SDCC's own (<see cref="SdccSettings.IeeeFloat"/>).
/// </summary>
/// <remarks>
/// The file is cut into modules, one for each function: the part from a line <c>//@module &lt;function&gt;</c> to the
/// next, with the text before the first such line (the types, macros and declarations they share), each in a file of
/// its own, <c>sdcc_float_&lt;function&gt;.c</c>. The toolchain compiles those the program's objects refer to (SDCC
/// lists a symbol an object uses as <c>S _&lt;name&gt; Ref...</c>), then those they refer to, and puts them in the
/// program's library, which the linker searches before SDCC's: so a program that uses no float compiles none of them,
/// and links only the operations it uses (a sum takes __fsadd and the three routines it shares with the others:
/// chipsharp_float_nan, chipsharp_float_unpack and chipsharp_float_round).
/// </remarks>
public static partial class SdccFloat
{
    /// <summary>The C file of the routines, an embedded resource of this assembly.</summary>
    public const string FileName = "sdcc_float.c";

    /// <summary>What a line that starts a module starts with, then the function's name.</summary>
    public const string ModuleMarker = "//@module ";

    /// <summary>
    /// The function the C code generator calls for each float comparison: <c>uint8_t chipsharp_float_compare(float a,
    /// float b)</c> gives 1 when a &lt; b, 2 when equal (+0 and -0 too), 4 when a &gt; b, 8 when either is NaN.
    /// </summary>
    public const string CompareFunction = "chipsharp_float_compare";

    /// <summary>The text of <see cref="FileName"/>.</summary>
    public static string Source { get; } = Read();

    /// <summary>The modules, by the name of the C function each defines, e.g. "__fsadd".</summary>
    public static IReadOnlyDictionary<string, GeneratedFile> Modules { get; } = Cut(Source);

    /// <summary>The name of the module file of <paramref name="function"/>, e.g. sdcc_float___fsadd.c.</summary>
    public static string ModuleFileName(string function) => "sdcc_float_" + function + ".c";

    /// <summary>
    /// The functions of <see cref="Modules"/> an object SDCC made refers to (<paramref name="rel"/>, the text of its
    /// .rel), in the order it lists them.
    /// </summary>
    public static IEnumerable<string> Referenced(string rel)
    {
        ArgumentNullException.ThrowIfNull(rel);
        return Reference().Matches(rel).Select(match => match.Groups[1].Value).Where(Modules.ContainsKey);
    }

    private static string Read()
    {
        using var stream = typeof(SdccFloat).Assembly.GetManifestResourceStream(FileName)
            ?? throw new InvalidOperationException($"The resource {FileName} is missing from {typeof(SdccFloat).Assembly}.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static Dictionary<string, GeneratedFile> Cut(string source)
    {
        var lines = source.Split('\n');
        var first = Array.FindIndex(lines, line => line.StartsWith(ModuleMarker, StringComparison.Ordinal));
        var prelude = string.Join('\n', lines[..first]);
        var modules = new Dictionary<string, GeneratedFile>(StringComparer.Ordinal);
        for (var start = first; start < lines.Length;)
        {
            var function = lines[start][ModuleMarker.Length..].Trim();
            var end = Array.FindIndex(lines, start + 1, line => line.StartsWith(ModuleMarker, StringComparison.Ordinal));
            end = end < 0 ? lines.Length : end;
            var text = new StringBuilder()
                .Append("// The module of ").Append(function).Append(" of ").Append(FileName)
                .Append(", which the toolchain cuts into modules.\n\n")
                .Append(prelude).Append('\n')
                .Append(string.Join('\n', lines[(start + 1)..end]).TrimEnd()).Append('\n');
            modules.Add(function, new GeneratedFile(ModuleFileName(function), text.ToString()) { Library = true });
            start = end;
        }

        return modules;
    }

    /// <summary>A symbol an object of SDCC's uses: <c>S ___fsadd Ref000000</c> (C's names with a '_' before them).</summary>
    [GeneratedRegex(@"^S _(\w+) Ref[0-9A-Fa-f]+\s*$", RegexOptions.Multiline)]
    private static partial Regex Reference();
}
