using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What the whole-program pass found in an assembly: the methods of the program, and every place they use C# that
/// <see cref="SupportedSubset"/> does not have yet, one by one (<see cref="Problems"/>) and by feature
/// (<see cref="Groups"/>). <see cref="Summary"/> and <see cref="Details"/> are the two ways <c>chipsharp check</c>
/// reports them.
/// </summary>
public sealed class AnalysisResult
{
    internal AnalysisResult(IlAssembly assembly, IReadOnlyList<IlMethod> methods, IReadOnlyList<Problem> problems)
    {
        Assembly = assembly;
        Methods = methods;
        Problems = problems;
        Groups = [.. problems.GroupBy(problem => problem.Unsupported).Select(group => new ProblemGroup([.. group]))];
    }

    public IlAssembly Assembly { get; }

    /// <summary>
    /// Every method of the program the entry point can reach, itself included: the entry point first, then in the
    /// order they are first called. Methods nothing calls are left out, and not checked. The initializers (.cctor) of
    /// the types the program uses are in it too (see <see cref="IlProgram.TypeInitializers"/>), and so are the
    /// interrupt handlers, after the entry point, and what they reach.
    /// </summary>
    public IReadOnlyList<IlMethod> Methods { get; }

    /// <summary>The methods marked <c>[Interrupt(...)]</c> that handle an event (see <see cref="IlProgram.InterruptHandlers"/>).</summary>
    public IReadOnlyList<InterruptHandler> InterruptHandlers { get; internal init; } = [];

    /// <summary>
    /// Every problem, one per place: method by method in the order of <see cref="Methods"/>, then the calls of Console
    /// on a target without a console (see <see cref="TargetRules"/>), then the places that break a rule of interrupt
    /// handlers.
    /// </summary>
    public IReadOnlyList<Problem> Problems { get; }

    /// <summary>
    /// The target the details must be asked for, when its rules (<see cref="TargetRules"/>) found problems: the command
    /// the <see cref="Summary"/> ends with names it (-t), so that the details say what the summary says.
    /// </summary>
    internal string? DetailsTarget { get; init; }

    /// <summary>The engine the details must be asked for too (--engine), when it is not the target's own; null when it is.</summary>
    internal string? DetailsEngine { get; init; }

    /// <summary>Whether the target reads values at any address (see <see cref="IlProgram.UnalignedAccess"/>).</summary>
    internal bool UnalignedAccess { get; init; } = true;

    /// <summary>The order of a number's bytes on the target (see <see cref="IlProgram.Endian"/>).</summary>
    internal Endianness? Endian { get; init; }

    /// <summary>The runtime functions that are constants of the target (see <see cref="IlProgram.Constants"/>).</summary>
    internal IReadOnlyDictionary<string, long> Constants { get; init; } = new Dictionary<string, long>();

    /// <summary>The narrowing the target asks for (see <see cref="IlProgram.Narrowing"/>).</summary>
    internal Ir.Optimizations.TirNarrowingOptions? Narrowing { get; init; }

    /// <summary>The line end the target asks for (see <see cref="IlProgram.LineEnd"/>).</summary>
    internal string LineEnd { get; init; } = LineEnds.CarriageReturnLineFeed;

    /// <summary>True when the program catches exceptions (see <see cref="IlProgram.Catches"/>).</summary>
    public bool Catches { get; internal init; }

    /// <summary>The makers of the runtime's failures a catch can take (see <see cref="IlProgram.Failures"/>).</summary>
    internal IReadOnlyList<(int Kind, IlMethod Maker)> Failures { get; init; } = [];

    /// <summary>The problems by feature, in the order each feature first appears in <see cref="Problems"/>.</summary>
    public IReadOnlyList<ProblemGroup> Groups { get; }

    /// <summary>
    /// Every place whose result in .NET depends on the PC's language settings, where ChipSharp's is the same everywhere
    /// (see <see cref="CultureNotes"/>), method by method in the order of <see cref="Methods"/>; then, on a target that
    /// keeps SDCC's own float routines, the methods that compute with floats (see <see cref="FloatNotes"/>). Notes are
    /// no problems: a program with notes compiles.
    /// </summary>
    public IReadOnlyList<Note> Notes { get; internal init; } = [];

    /// <summary>The notes by difference (one for each library method), in the order each first appears in <see cref="Notes"/>.</summary>
    public IReadOnlyList<NoteGroup> NoteGroups =>
        [.. Notes.GroupBy(note => note.Difference).Select(group => new NoteGroup([.. group]))];

    /// <summary>
    /// Every place that gives a ChipSharp.Hardware call a pin the target allows with a caveat, its file's "pinWarnings"
    /// (see <see cref="PinWarnings"/>), method by method in the order of <see cref="Methods"/>; then every array on the
    /// stack that is too big for the stack the target reserves (see <see cref="StackArrayWarnings"/>), in the same order.
    /// Warnings are no problems: a program with warnings compiles.
    /// </summary>
    public IReadOnlyList<Note> Warnings { get; internal init; } = [];

    /// <summary>The warnings by pin, and by array's size, in the order each first appears in <see cref="Warnings"/>.</summary>
    public IReadOnlyList<NoteGroup> WarningGroups =>
        [.. Warnings.GroupBy(warning => warning.Difference).Select(group => new NoteGroup([.. group]))];

    /// <summary>
    /// Every place that gives a number (or a UUID as text) ChipSharp has a name for, an I2C part's address, a colour, a
    /// Bluetooth company or UUID (see <see cref="NameHints"/>), method by method in the order of <see cref="Methods"/>.
    /// Hints are no problems and change nothing the build makes: <c>chipsharp check</c> prints them, <c>build</c> does not.
    /// </summary>
    public IReadOnlyList<Note> Hints { get; internal init; } = [];

    /// <summary>The hints by value and name, in the order each first appears in <see cref="Hints"/>.</summary>
    public IReadOnlyList<NoteGroup> HintGroups =>
        [.. Hints.GroupBy(hint => hint.Difference).Select(group => new NoteGroup([.. group]))];

    /// <summary>True when ChipSharp compiles the program: there are no problems.</summary>
    public bool IsSupported => Problems.Count == 0;

    /// <summary>
    /// The problems by feature, one line each, then the library calls there are by type (when a library call is a
    /// problem) and how to see every place:
    /// <code>
    /// Demo.dll uses 2 C# features that ChipSharp does not compile yet (3 places):
    ///   the library method System.Math.Abs(int) is not available yet: 1 place in Program.Main() (IL_000e).
    ///   checked arithmetic arrives later: 2 places in Program.Main() (IL_0001 and IL_0014). For now, ...
    /// ChipSharp can call these library methods (--details lists each one with its parameters):
    ///   Console.Write and Console.WriteLine of (nothing), text, int, uint, long, ulong, bool, float, double
    ///   ...
    /// For every place, run: chipsharp check Demo.dll --details
    /// </code>
    /// Empty when the program has no problems.
    /// </summary>
    public string Summary => IsSupported ? "" : Message(
        Groups.Select(group => group.Line),
        LibraryCalls.Summary,
        $"For every place, run: chipsharp check {Quoted(Assembly.FilePath)}" +
        $"{(DetailsTarget is null ? "" : $" -t {Quoted(DetailsTarget)}")}" +
        $"{(DetailsEngine is null ? "" : $" --engine {DetailsEngine}")} --details");

    /// <summary>
    /// The heading of <see cref="Summary"/>, then every problem on a line of its own (<see cref="Problem.Line"/>), then
    /// every library method there is, with its parameters, when a library call is a problem. Empty when the program has
    /// no problems.
    /// </summary>
    public string Details =>
        IsSupported ? "" : Message(Problems.Select(problem => problem.Line), LibraryCalls.Details, null);

    /// <summary>The program, for the IL-to-TIR translation.</summary>
    /// <exception cref="ChipSharpException">The program has problems; the message is the <see cref="Summary"/>.</exception>
    public IlProgram ToProgram() => IsSupported
        ? new IlProgram(Assembly, Methods)
        {
            InterruptHandlers = InterruptHandlers, UnalignedAccess = UnalignedAccess, Narrowing = Narrowing,
            Catches = Catches, Failures = Failures, LineEnd = LineEnd, Endian = Endian,
            Constants = Constants,
        }
        : throw new ChipSharpException(Summary);

    /// <summary>
    /// The heading, the lines indented, <paramref name="libraryCalls"/> if they matter, and <paramref name="last"/>.
    /// </summary>
    private string Message(IEnumerable<string> lines, string libraryCalls, string? last)
    {
        var features = ProblemGroup.Count(Groups.Count, "C# feature");
        var places = ProblemGroup.Count(Problems.Count, "place");
        var message = new List<string>
        {
            $"{Assembly.FilePath} uses {features} that ChipSharp does not compile yet ({places}):",
        };
        message.AddRange(lines.Select(line => $"  {line}"));
        if (Groups.Any(group => group.IsLibraryCall))
        {
            message.Add(libraryCalls);
        }

        if (last is not null)
        {
            message.Add(last);
        }

        return string.Join("\n", message);
    }

    /// <summary>The path as a command line takes it: in quotes when it has a space.</summary>
    private static string Quoted(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;
}
