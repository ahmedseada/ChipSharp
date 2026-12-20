using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Like <see cref="EspIdfTheoryAttribute"/>, for a theory with a case for each program of a corpus (a hundred and more,
/// each an ESP-IDF build, all of one configuration): its cases go into <see cref="Shares"/> test collections, so that as
/// many run at once, each one case after another. In collections of their own, all of them (64 at once, the runner's
/// "4x" of 16 processors) would wait at once for the one build folder of their configuration, whose lock (a file that
/// one build holds open, the others trying again) takes them in no order: a case could wait past the runner's 900 s
/// (Wi-Fi wave 2 F's first run: Chips/Generics, 15 minutes behind 70 others' builds). In a few collections, a case waits
/// for at most the builds of the others' cases running then (<see cref="EspIdfCorpusBuilds"/> takes them in turn), and
/// the QEMU runs still go side by side with the builds.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.EspIdf.EspIdfCorpusTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfCorpusTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// How many collections the cases go into: how many build and run at once. Builds of one configuration go one at a
    /// time, a few seconds each, and a case's QEMU run takes about as long as two or three builds; the more wait at once,
    /// the more often one of them has the shape of the build before (<see cref="EspIdfCorpusBuilds"/>).
    /// </summary>
    public const int Shares = 12;

    public EspIdfCorpusTheoryAttribute()
    {
        if (EspIdfTestBuild.Missing is { } reason)
        {
            Skip = reason;
        }
    }

    /// <summary>
    /// The collection of a case, by its data row: one of <see cref="Shares"/>, the same every time it is found (a hash of
    /// the row's values, so that a new program in the corpus moves no other case).
    /// </summary>
    public static string ShareOf(object?[]? dataRow)
    {
        var key = OwnCollection.Key(dataRow);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return $" (share {BitConverter.ToUInt32(hash, 0) % Shares + 1} of {Shares})";
    }
}

/// <summary>
/// Finds a corpus theory's cases as xunit does, each in one of <see cref="EspIdfCorpusTheoryAttribute.Shares"/> test
/// collections (<see cref="EspIdfCorpusTheoryAttribute.ShareOf"/>, through <see cref="OwnCollection.For"/>); a theory
/// skipped as a whole is one case in a collection of its own, as <see cref="OwnCollectionTheoryDiscoverer"/> makes it.
/// </summary>
public sealed class EspIdfCorpusTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute, object[] dataRow) =>
        base.CreateTestCasesForDataRow(discoveryOptions, OwnCollection.For(testMethod, EspIdfCorpusTheoryAttribute.ShareOf(dataRow)),
            theoryAttribute, dataRow);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForSkippedDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute,
        object[] dataRow, string skipReason) =>
        base.CreateTestCasesForSkippedDataRow(discoveryOptions,
            OwnCollection.For(testMethod, EspIdfCorpusTheoryAttribute.ShareOf(dataRow)), theoryAttribute, dataRow, skipReason);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute) =>
        base.CreateTestCasesForTheory(discoveryOptions, OwnCollection.For(testMethod, ""), theoryAttribute);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForSkip(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute, string skipReason) =>
        [
            new OwnCollectionTestCase(DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
                discoveryOptions.MethodDisplayOptionsOrDefault(), OwnCollection.For(testMethod, "")),
        ];
}

/// <summary>
/// The corpus's ESP-IDF builds for a board, one at a time, those of one shape after another. Programs of one configuration
/// share a build folder (EspIdfToolchain's key leaves the program out), but not one generated component: its CMakeLists.txt
/// names the program's objects, which differ by the runtime files the program needs (the heap's, chipsharp_heap.c and
/// chipsharp_string_heap.c, for a program that makes objects; chipsharp_catch.c for one that catches), and its glue's
/// header the heap's size (0 without objects). A build after one of another shape makes Ninja run CMake again (10-30 s
/// measured, "cmake --regenerate-during-build") and ESP-IDF's GCC compile the glue and ldgen write sections.ld again
/// (about 5 s); one after one of the same shape only links again (about 3 s). So the next build is a waiting program of
/// the shape before, while one waits that has not waited <see cref="Patience"/> already; else the program that has waited
/// longest. Each board (a configuration, a folder of its own) has its own turns.
/// </summary>
internal static class EspIdfCorpusBuilds
{
    /// <summary>How long a program of another shape waits at most for those of the shape before, the build after aside.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private static readonly ConcurrentDictionary<string, Turns> Boards = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="build"/> once it is this program's turn among <paramref name="board"/>'s (<paramref name="shape"/>:
    /// the runtime files it needs, <see cref="ShapeOf"/>); the next waiting program's turn after it.
    /// </summary>
    public static async Task<T> BuildAsync<T>(string board, string shape, Func<T> build)
    {
        var turns = Boards.GetOrAdd(board, _ => new Turns());
        await turns.EnterAsync(shape);
        try
        {
            return await Task.Run(build);
        }
        finally
        {
            turns.Next();
        }
    }

    /// <summary>
    /// The shape of the ESP-IDF build of the program in <paramref name="dll"/> for <paramref name="target"/>: whether it
    /// uses the heap and whether it catches, as ChipSharpBuilder finds them (the whole-program pass, then the lowering's
    /// module: TirModule.UsesHeap, CatchesExceptions).
    /// </summary>
    public static string ShapeOf(string dll, TargetDescription target)
    {
        var module = IlToTir.Lower(WholeProgramPass.Check(IlAssembly.Load(dll), target).ToProgram());
        return (module.UsesHeap ? "objects" : "no objects") + (module.CatchesExceptions ? ", a catch" : "");
    }

    /// <summary>One board's builds: the one building, its shape, and the programs waiting, each with its shape and since when.</summary>
    private sealed class Turns
    {
        private readonly Lock _lock = new();
        private readonly List<(string Shape, TaskCompletionSource Turn, long Since)> _waiting = [];
        private bool _building;
        private string? _shape;

        public Task EnterAsync(string shape)
        {
            lock (_lock)
            {
                if (!_building)
                {
                    _building = true;
                    _shape = shape;
                    return Task.CompletedTask;
                }

                var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiting.Add((shape, turn, Environment.TickCount64));
                return turn.Task;
            }
        }

        public void Next()
        {
            TaskCompletionSource next;
            lock (_lock)
            {
                if (_waiting.Count == 0)
                {
                    _building = false;
                    return;
                }

                var same = _waiting.FindIndex(waiting => waiting.Shape == _shape);
                var pick = same >= 0 && Environment.TickCount64 - _waiting[0].Since < (long)Patience.TotalMilliseconds ? same : 0;
                (_shape, next, _) = _waiting[pick];
                _waiting.RemoveAt(pick);
            }

            next.SetResult();
        }
    }
}
