using System.Collections.Concurrent;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The tests' ESP-IDF builds of one configuration (a test board, so a network: <see cref="EspIdfTestBuild.BuildDll"/>),
/// one at a time in the order they come, those of one shape after another. They share a build folder (EspIdfToolchain's
/// key leaves the program out) and its lock, a file that one build holds open while the others try again now and then:
/// it takes them in no order, so with dozens waiting at once (the runner's 64 threads; F's corpus beside B's, C's and
/// E1's tests in one run of "espidf:") one could wait past the runner's 900 s. And the programs do not share one
/// generated component: its CMakeLists.txt names the program's objects, which differ by the runtime files the program
/// needs (the heap's, chipsharp_heap.c and chipsharp_string_heap.c, for a program that makes objects; chipsharp_catch.c
/// for one that catches), and its glue's header the heap's size (0 without objects). A build after one of another shape
/// makes Ninja run CMake again (10-30 s measured, "cmake --regenerate-during-build") and ESP-IDF's GCC compile the glue
/// and ldgen write sections.ld again (about 5 s); one after one of the same shape only links again (about 3 s). So the
/// next build is a waiting program of the shape before, for <see cref="Patience"/> from the first of that shape or while
/// none of another waits; then the one that has waited longest, and those of its shape after it. A program waits for at
/// most a run of each other shape and the builds before it of its own. Builds of other configurations (other folders) go
/// at once.
/// </summary>
internal static class EspIdfBuildTurns
{
    /// <summary>How long the builds of one shape go on while programs of another wait.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private static readonly ConcurrentDictionary<string, Turns> Configurations = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="build"/> once it is this program's turn among <paramref name="configuration"/>'s builds
    /// (<paramref name="shape"/>: the runtime files it needs, <see cref="ShapeOf"/>); the next waiting program's after it.
    /// </summary>
    public static T Take<T>(string configuration, string shape, Func<T> build)
    {
        var turns = Configurations.GetOrAdd(configuration, _ => new Turns());
        turns.Enter(shape).GetAwaiter().GetResult();
        try
        {
            return build();
        }
        finally
        {
            turns.Next();
        }
    }

    /// <summary>
    /// The shape of the ESP-IDF build of the program in <paramref name="dll"/> for <paramref name="target"/>: whether it
    /// uses the heap and whether it catches, as ChipSharpBuilder finds them (the whole-program pass, then the lowering's
    /// module: TirModule.UsesHeap, CatchesExceptions); "unknown" for a program the pass refuses (its build says why).
    /// </summary>
    public static string ShapeOf(string dll, TargetDescription target)
    {
        try
        {
            var module = IlToTir.Lower(WholeProgramPass.Check(IlAssembly.Load(dll), target).ToProgram());
            return (module.UsesHeap ? "objects" : "no objects") + (module.CatchesExceptions ? ", a catch" : "");
        }
        catch (Exception e) when (e is ChipSharpException or InvalidOperationException or NotSupportedException
                                      or BadImageFormatException or IOException)
        {
            return "unknown";
        }
    }

    /// <summary>
    /// One configuration's builds: whether one is building, its shape and since when builds of that shape go, and the
    /// programs waiting, each with its shape, in the order they came.
    /// </summary>
    private sealed class Turns
    {
        private readonly Lock _lock = new();
        private readonly List<(string Shape, TaskCompletionSource Turn)> _waiting = [];
        private bool _building;
        private string? _shape;
        private long _shapeSince;

        public Task Enter(string shape)
        {
            lock (_lock)
            {
                if (!_building)
                {
                    _building = true;
                    Become(shape);
                    return Task.CompletedTask;
                }

                var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiting.Add((shape, turn));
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

                // the shape before while its time lasts or no other waits; else the program that has waited longest
                var same = _waiting.FindIndex(waiting => waiting.Shape == _shape);
                var others = _waiting.Exists(waiting => waiting.Shape != _shape);
                var pick = same >= 0 && (!others || Environment.TickCount64 - _shapeSince < (long)Patience.TotalMilliseconds) ? same : 0;
                var (shape, turn) = _waiting[pick];
                _waiting.RemoveAt(pick);
                Become(shape);
                next = turn;
            }

            next.SetResult();
        }

        /// <summary>The next build is of <paramref name="shape"/>: from now on, when it is another than the one before.</summary>
        private void Become(string shape)
        {
            if (shape != _shape)
            {
                _shape = shape;
                _shapeSince = Environment.TickCount64;
            }
        }
    }
}
