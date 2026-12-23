using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend;

/// <summary>
/// try/catch: exceptions a program catches and goes on from, setjmp's way. A program with a <c>catch</c> (or a
/// <c>when</c> filter) is compiled in catch mode (<see cref="Catches"/>, which the whole-program pass decides and the
/// translation follows), and every method of it with exception regions is folded by <see cref="Fold"/> instead of
/// <see cref="TryFinally"/>: its regions become plain IL plus handler frames (<see cref="IlMethodBody.Frames"/>), which the
/// translation and the runtime (src/ChipSharp.Runtime.Shared/chipsharp_catch.c) make work. A program without a catch is
/// folded and compiled exactly as before (no frame, no runtime part), so that its image is the same, byte for byte.
/// <list type="bullet">
/// <item>A frame per try block with a catch or a filter, and per finally or fault whose handler does something (a
/// <c>using</c>, a <c>foreach</c> over an enumerator whose Dispose has code, an iterator's): an exception may pass through
/// those, and they run on its way. A finally that does nothing (the Dispose of <c>List&lt;T&gt;.Enumerator</c>, which is
/// empty) gets none and is folded as <see cref="TryFinally"/> folds it.</item>
/// <item>Where the try block starts, the translation sets the frame up (MethodLowering.Frames: the runtime's
/// <c>chipsharp_try_enter</c>, which returns a second time when an exception comes); a <c>leave</c> out of it takes the
/// frame off the chain first (<see cref="IlFrames.Pops"/>, after the method's IL), then runs the finally blocks it leaves,
/// as <see cref="TryFinally"/> does.</item>
/// <item>The landing, IL after the method's own: the exception is in a local of its own; the catch clauses' types are
/// tested in their order (<c>isinst</c>; a catch with no type or of Exception takes any), a filter runs its code (its
/// <c>endfilter</c> goes on to the next test when it says false), and a catch's handler starts with the exception on the
/// stack, as IL has it; when none takes it, it is thrown on (<c>throw</c>), to the next frame out. A finally's or a fault's
/// landing runs it, then throws the exception on: its <c>endfinally</c> goes on to that too.</item>
/// <item><c>rethrow</c> (C#'s <c>throw;</c>) throws the local of the catch it is in.</item>
/// </list>
/// The runtime searches the frames for one that takes an exception before it goes anywhere (by the types of
/// <see cref="IlFrame.Catches"/>, a filter as one that may): one nothing takes stops the program at once, saying what
/// .NET says, without running a finally block, as a program without a catch does. A filter then runs after the finally
/// blocks inside it, where .NET runs it before them; an exception thrown in a filter goes on as one thrown anywhere,
/// where .NET takes it for false.
/// </summary>
internal static class ExceptionFrames
{
    /// <summary>
    /// The size of a frame, in pointers: a slot of the function that sets it up, which the runtime's chipsharp_frame
    /// fills (FRAME_WORDS there, which checks that the largest processor's fits: the PC's, 33).
    /// </summary>
    public const int FrameWords = 34;

    /// <summary>
    /// The types of the runtime's failures a catch can take, in the order of failure_types in chipsharp_catch.c: the
    /// runtime gives a failure's type by its place here to the program's chipsharp_failure_exception, which makes it with
    /// ChipSharp.Library's Exceptions.Failures, the method of the same name. Each with the .NET types it is (its bases).
    /// </summary>
    public static IReadOnlyList<(string Name, string[] Is)> FailureTypes { get; } =
    [
        ("IndexOutOfRange", ["System.IndexOutOfRangeException", "System.SystemException"]),
        ("NullReference", ["System.NullReferenceException", "System.SystemException"]),
        ("DivideByZero", ["System.DivideByZeroException", "System.ArithmeticException", "System.SystemException"]),
        ("Overflow", ["System.OverflowException", "System.ArithmeticException", "System.SystemException"]),
        ("Arithmetic", ["System.ArithmeticException", "System.SystemException"]),
        ("InvalidCast", ["System.InvalidCastException", "System.SystemException"]),
        ("InvalidOperation", ["System.InvalidOperationException", "System.SystemException"]),
        ("Format", ["System.FormatException", "System.SystemException"]),
        ("OutOfMemory", ["System.OutOfMemoryException", "System.SystemException"]),
        ("DataMisaligned", ["System.DataMisalignedException", "System.SystemException"]),
        ("PlatformNotSupported", ["System.PlatformNotSupportedException", "System.NotSupportedException", "System.SystemException"]),
        ("Argument", ["System.ArgumentException", "System.SystemException"]),
        ("ArgumentNull", ["System.ArgumentNullException", "System.ArgumentException", "System.SystemException"]),
        ("ArgumentOutOfRange", ["System.ArgumentOutOfRangeException", "System.ArgumentException", "System.SystemException"]),
    ];

    private static readonly AsyncLocal<bool> Mode = new();

    /// <summary>
    /// True while a program that catches exceptions is checked and translated: <see cref="IlMethod.Body"/> is then its
    /// folding with frames (<see cref="Fold"/>), and a throw goes to Thrown.Throw (<see cref="Exceptions"/>).
    /// </summary>
    public static bool Catches => Mode.Value;

    /// <summary>Catch mode as <paramref name="catches"/> says, until the scope is disposed.</summary>
    public static Scope Enter(bool catches)
    {
        var outer = Mode.Value;
        Mode.Value = catches;
        return new Scope(outer);
    }

    /// <summary>The mode before <see cref="Enter"/>, which disposing puts back.</summary>
    public readonly struct Scope(bool outer) : IDisposable
    {
        public void Dispose() => Mode.Value = outer;
    }

    /// <summary>
    /// True when the code generator <paramref name="target"/> names compiles a catch: the native ones (llvm, c), not
    /// the interpreter's bytecode (<paramref name="engine"/> "interpreter", or the target's own "engine" or "backend"),
    /// for which a catch stays what it was: one that arrives later. Any code generator for no target.
    /// </summary>
    public static bool Compiles(TargetDescription? target, string? engine)
    {
        if (target is null)
        {
            return true;
        }

        var interpreted = string.Equals((engine ?? target.Setting("engine"))?.Trim(), "interpreter",
            StringComparison.OrdinalIgnoreCase);
        // the native code generators: LLVM's, C's, and ChipSharp's own Padauk one (--backend own), whose chips have no heap,
        // so that a catch there is the problem a catch without a heap is, as on the SDCC route
        return !interpreted && (string.Equals(target.Backend, "llvm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.Backend, "c", StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.Backend, PadaukBackends.OwnName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when <paramref name="method"/>'s own IL has a catch or a filter.</summary>
    public static bool HasCatch(IlMethod method)
    {
        ArgumentNullException.ThrowIfNull(method);
        var read = (method.GenericDefinition ?? method).BodyAsRead;
        return read is not null && read.ExceptionRegions.Any(region =>
            region.Kind is IlExceptionRegionKind.Catch or IlExceptionRegionKind.Filter);
    }

    /// <summary>
    /// The failures a catch of <paramref name="methods"/> can take (their places in <see cref="FailureTypes"/>): of the
    /// types its frames' catch clauses name and of those derived from them; every one for a catch of anything.
    /// </summary>
    public static IReadOnlyList<int> CaughtFailures(IEnumerable<IlMethod> methods)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var anything = false;
        foreach (var frame in methods.SelectMany(method => method.Body?.Frames.List ?? []))
        {
            foreach (var type in frame.Catches ?? [])
            {
                if (type is IlNamedType named)
                {
                    names.Add(named.FullName);
                }
                else
                {
                    anything = true;
                }
            }
        }

        return [.. Enumerable.Range(0, FailureTypes.Count).Where(kind => anything || FailureTypes[kind].Is.Any(names.Contains))];
    }

    /// <summary>
    /// The IL of <paramref name="body"/> with its exception regions made plain IL and handler frames (see the summary);
    /// null when it needs no frame (no regions, or only finally blocks that do nothing), whose folding is then
    /// <see cref="TryFinally.Fold"/>'s.
    /// </summary>
    public static IlMethodBody? Fold(IlMethodBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var regions = body.ExceptionRegions;
        var framed = regions.Select(region => region.Kind is IlExceptionRegionKind.Catch or IlExceptionRegionKind.Filter
            || !DoesNothing(body, region)).ToArray();
        return framed.Any(f => f) ? new Folding(body, framed).Run() : null;
    }

    /// <summary>
    /// True for a finally (or fault) whose handler does nothing an exception's way through it could show: it only loads
    /// locals and arguments and calls methods whose bodies are empty (a struct enumerator's Dispose).
    /// </summary>
    private static bool DoesNothing(IlMethodBody body, IlExceptionRegion region)
    {
        var instructions = body.Instructions;
        for (var i = body.IndexOf(region.HandlerOffset); i >= 0 && i < instructions.Count
            && instructions[i].Offset < region.HandlerEnd; i++)
        {
            var instruction = instructions[i];
            switch (instruction.OpCode)
            {
                case IlOpCode.Nop or IlOpCode.Endfinally:
                case >= IlOpCode.Ldarg_0 and <= IlOpCode.Ldloc_3:
                case IlOpCode.Ldarg_S or IlOpCode.Ldarga_S or IlOpCode.Ldloc_S or IlOpCode.Ldloca_S:
                case IlOpCode.Ldarg or IlOpCode.Ldarga or IlOpCode.Ldloc or IlOpCode.Ldloca:
                    break;

                case IlOpCode.Constrained when i + 1 < instructions.Count && TryFinally.Folding.IsDispose(instructions[i + 1])
                    && TryFinally.Folding.StructDispose(body, ((IlTypeOperand)instruction.Operand!).Type, instructions[i + 1])
                        is { Definition: { } dispose } && IsEmpty(dispose):
                    i++;
                    break;

                case IlOpCode.Call when instruction.Operand is IlMethodOperand { Method.Definition: { } callee } && IsEmpty(callee):
                    break;

                default:
                    return false;
            }
        }

        return true;
    }

    private static bool IsEmpty(IlMethod method) =>
        method.Body is { } body && body.Instructions.All(instruction => instruction.OpCode is IlOpCode.Nop or IlOpCode.Ret);

    /// <summary>True for a catch type that takes anything: none, object, Exception (C# throws only Exceptions).</summary>
    private static bool TakesAnything(IlType? type) => type switch
    {
        null => true,
        IlPrimitiveType { Kind: IlPrimitiveKind.Object } => true,
        IlNamedType { IsDefinedInThisAssembly: false, FullName: "System.Object" or "System.Exception" } => true,
        _ => false,
    };

    /// <summary>Where control goes after a leave or a finally.</summary>
    private abstract record Continuation;

    /// <summary>The leave's target, inside <paramref name="Inside"/> of the frames that start there (its try blocks).</summary>
    private sealed record ToOffset(int Offset, int Inside) : Continuation;

    /// <summary>The finally of region <paramref name="Region"/>, then <paramref name="Then"/>.</summary>
    private sealed record Through(int Region, Continuation Then) : Continuation;

    /// <summary>The frame <paramref name="Frame"/> off the chain, then <paramref name="Then"/>.</summary>
    private sealed record Pop(int Frame, Continuation Then) : Continuation;

    /// <summary>The exception of frame <paramref name="Frame"/> thrown on: the end of a finally's or a fault's landing.</summary>
    private sealed record Rethrow(int Frame) : Continuation;

    /// <summary>A frame being folded: its try block and its regions (one finally or fault, or catches and filters).</summary>
    private sealed record Frame(int Index, int TryOffset, int TryEnd, List<int> Regions, int ExceptionLocal);

    private sealed class Folding
    {
        private const int LdcI4Size = 5;
        private const int StlocSize = 4;
        private const int LdlocSize = 4;
        private const int BrSize = 5;
        private const int IsinstSize = 5;
        private const int ThrowSize = 1;

        private readonly IlMethodBody _body;
        private readonly IReadOnlyList<IlExceptionRegion> _regions;
        private readonly int[] _frameOf;
        private readonly List<Frame> _frames = [];
        private readonly List<IlLocal> _locals;
        private readonly List<IlInstruction> _added = [];
        private int _end;

        private readonly Dictionary<int, IReadOnlyList<int>> _pops = [];
        private readonly Dictionary<int, int> _origins = [];

        /// <summary>The continuation of each leave, by instruction index.</summary>
        private readonly Dictionary<int, Continuation> _leaves = [];

        /// <summary>For each finally (or fault) region, where control can go after it, in the order first seen.</summary>
        private readonly List<Continuation>[] _exits;

        /// <summary>The offset of each stub made so far, by what it is.</summary>
        private readonly Dictionary<object, int> _stubs = [];

        /// <summary>The first offset seen inside each count of frames that start at a leave's target.</summary>
        private readonly Dictionary<(int Offset, int Inside), int> _insideAt = [];

        private readonly Dictionary<int, int> _continuationLocals = [];
        private readonly Dictionary<int, int> _endFilters = [];

        /// <summary>The first instruction of each catch's handler and filter, which takes the exception: its frame's local.</summary>
        private readonly Dictionary<int, int> _takers = [];
        private readonly Dictionary<int, int> _landings = [];
        private readonly Dictionary<int, IReadOnlyList<IlType?>?> _catches = [];

        public Folding(IlMethodBody body, bool[] framed)
        {
            _body = body;
            _regions = body.ExceptionRegions;
            _locals = [.. body.Locals];
            _end = body.CodeSize;
            _exits = [.. _regions.Select(_ => new List<Continuation>())];
            _frameOf = new int[_regions.Count];
            for (var r = 0; r < _regions.Count; r++)
            {
                _frameOf[r] = -1;
                if (!framed[r])
                {
                    continue;
                }

                var region = _regions[r];
                var frame = _frames.FirstOrDefault(f => f.TryOffset == region.TryOffset && f.TryEnd == region.TryEnd
                    && region.Kind is IlExceptionRegionKind.Catch or IlExceptionRegionKind.Filter
                    && f.Regions.All(other => _regions[other].Kind is IlExceptionRegionKind.Catch or IlExceptionRegionKind.Filter));
                if (frame is null)
                {
                    frame = new Frame(_frames.Count, region.TryOffset, region.TryEnd, [], _locals.Count);
                    _locals.Add(new IlLocal(_locals.Count, IlType.Object));
                    _frames.Add(frame);
                }

                frame.Regions.Add(r);
                _frameOf[r] = frame.Index;
            }
        }

        public IlMethodBody Run()
        {
            var instructions = _body.Instructions;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is { OpCode: IlOpCode.Leave or IlOpCode.Leave_S, Operand: IlBranchOperand { Target: var target } } leave)
                {
                    var continuation = ContinuationOf(leave.Offset, target);
                    _leaves.Add(i, continuation);
                    for (var step = continuation; step is not ToOffset;)
                    {
                        switch (step)
                        {
                            case Through through:
                                if (!_exits[through.Region].Contains(through.Then))
                                {
                                    _exits[through.Region].Add(through.Then);
                                }

                                step = through.Then;
                                break;

                            case Pop pop:
                                step = pop.Then;
                                break;
                        }
                    }
                }
            }

            // a finally or fault with a frame also goes on, after an exception's landing, by throwing it on
            for (var r = 0; r < _regions.Count; r++)
            {
                if (_frameOf[r] >= 0 && _regions[r].Kind is IlExceptionRegionKind.Finally or IlExceptionRegionKind.Fault)
                {
                    _exits[r].Add(new Rethrow(_frameOf[r]));
                }

                if (_exits[r].Count > 1)
                {
                    _continuationLocals.Add(r, _locals.Count);
                    _locals.Add(new IlLocal(_locals.Count, IlType.Int32));
                }
            }

            // the landings first: the catches' tests only need the method's own offsets
            foreach (var frame in _frames)
            {
                _landings[frame.Index] = Landing(frame);
            }

            var folded = new List<IlInstruction>(instructions.Count + _added.Count);
            var targets = BranchTargets();
            for (var i = 0; i < instructions.Count; i++)
            {
                if (_takers.TryGetValue(instructions[i].Offset, out var exceptionLocal))
                {
                    var (taking, count) = Taking(instructions, i, exceptionLocal, targets);
                    folded.AddRange(taking);
                    i += count - 1;
                }
                else
                {
                    folded.Add(Folded(instructions, i));
                }
            }

            folded.AddRange(_added);
            IlFrame[] frames =
            [
                .. _frames.Select(frame => new IlFrame(frame.Index, frame.TryOffset, frame.TryEnd, _landings[frame.Index],
                    frame.ExceptionLocal, _catches[frame.Index])),
            ];
            return new IlMethodBody(_body.Method, Math.Max(_body.MaxStack, 2), _body.InitLocals, _end, _locals, folded, [],
                new IlFrames(frames, _pops, _origins));
        }

        private bool InTry(int region, int offset) =>
            offset >= _regions[region].TryOffset && offset < _regions[region].TryEnd;

        private static bool In(int offset, int start, int end) => offset >= start && offset < end;

        /// <summary>
        /// Where a leave at <paramref name="offset"/> to <paramref name="target"/> goes: for each region it leaves, the
        /// innermost first, its frame off the chain and its finally, then the target.
        /// </summary>
        private Continuation ContinuationOf(int offset, int target)
        {
            var left = Enumerable.Range(0, _regions.Count)
                .Where(r => InTry(r, offset) && !InTry(r, target)
                    && (_regions[r].Kind == IlExceptionRegionKind.Finally || _frameOf[r] >= 0))
                .OrderBy(r => _regions[r].TryLength)
                .ThenBy(r => r)
                .ToList();
            var steps = new List<(bool IsPop, int Value)>();
            var popped = new HashSet<int>();
            foreach (var r in left)
            {
                if (_frameOf[r] >= 0 && popped.Add(_frameOf[r]))
                {
                    steps.Add((true, _frameOf[r]));
                }

                if (_regions[r].Kind == IlExceptionRegionKind.Finally)
                {
                    steps.Add((false, r));
                }
            }

            // the target may start try blocks the leave is in (a loop back to its own try block's start)
            var inside = _frames.Count(frame => frame.TryOffset == target && In(offset, frame.TryOffset, frame.TryEnd));
            _insideAt.TryAdd((target, inside), offset);
            Continuation continuation = new ToOffset(target, inside);
            for (var k = steps.Count - 1; k >= 0; k--)
            {
                continuation = steps[k].IsPop ? new Pop(steps[k].Value, continuation) : new Through(steps[k].Value, continuation);
            }

            return continuation;
        }

        /// <summary>The offset control goes to for <paramref name="continuation"/>, its stub made when it needs one.</summary>
        private int OffsetOf(Continuation continuation) => continuation switch
        {
            ToOffset { Inside: 0 } to => to.Offset,
            ToOffset to => Stub(to, () =>
            {
                // a jump to the start of try blocks it is inside: from their inside, so that their frames are not set up again
                var at = Append((IlOpCode.Br, new IlBranchOperand(to.Offset), BrSize));
                _origins[at] = _insideAt[(to.Offset, to.Inside)];
                return at;
            }),
            Through through when _exits[through.Region].Count > 1 =>
                Entry(through.Region, _exits[through.Region].IndexOf(through.Then)),
            Through through => _regions[through.Region].HandlerOffset,
            Pop pop => Stub(pop, () =>
            {
                var frames = new List<int>();
                Continuation next = pop;
                while (next is Pop more)
                {
                    frames.Add(more.Frame);
                    next = more.Then;
                }

                var target = OffsetOf(next);
                var at = Append((IlOpCode.Br, new IlBranchOperand(target), BrSize));
                _pops[at] = frames;
                return at;
            }),
            Rethrow rethrow => RethrowOf(rethrow.Frame),
            _ => throw new InvalidOperationException($"Unknown continuation {continuation}."),
        };

        /// <summary>The way into the finally of <paramref name="region"/> that goes on to its exit number <paramref name="exit"/>.</summary>
        private int Entry(int region, int exit) => Stub(("entry", region, exit), () => Append(
            (IlOpCode.Ldc_I4, new IlInt32Operand(exit), LdcI4Size),
            (IlOpCode.Stloc, new IlLocalOperand(_continuationLocals[region]), StlocSize),
            (IlOpCode.Br, new IlBranchOperand(_regions[region].HandlerOffset), BrSize)));

        /// <summary>The switch after the finally of <paramref name="region"/>, on its continuation local.</summary>
        private int Dispatch(int region) => Stub(("dispatch", region), () =>
        {
            var exits = _exits[region];
            var cases = exits.Take(exits.Count - 1).Select(OffsetOf).ToList();
            var last = OffsetOf(exits[^1]);
            return Append(
                (IlOpCode.Ldloc, new IlLocalOperand(_continuationLocals[region]), LdlocSize),
                (IlOpCode.Switch, new IlSwitchOperand(cases), 1 + 4 + (4 * cases.Count)),
                (IlOpCode.Br, new IlBranchOperand(last), BrSize));
        });

        /// <summary>The exception of <paramref name="frame"/> thrown on.</summary>
        private int RethrowOf(int frame) => Stub(("rethrow", frame), () => Append(
            (IlOpCode.Ldloc, new IlLocalOperand(_frames[frame].ExceptionLocal), LdlocSize),
            (IlOpCode.Throw, null, ThrowSize)));

        /// <summary>
        /// Where the exception that came to <paramref name="frame"/> goes on: a finally's or a fault's handler, its way
        /// out the throw on; or the tests of the catch clauses in their order, each a test of the exception's type (a
        /// catch of anything none, a filter its code), which goes to the clause's handler, and after the last the throw
        /// on. Every handler and filter is entered with nothing on the stack, as the flow of the method's IL (the
        /// analyses that follow it) has it; where it first takes the exception (the stloc, the pop or the isinst the
        /// compiler puts first), the exception is loaded from the frame's local (see <see cref="Folded"/>).
        /// </summary>
        private int Landing(Frame frame)
        {
            var first = _regions[frame.Regions[0]];
            if (first.Kind is IlExceptionRegionKind.Finally or IlExceptionRegionKind.Fault)
            {
                _catches[frame.Index] = null;
                var exits = _exits[frame.Regions[0]];
                return exits.Count > 1 ? Entry(frame.Regions[0], exits.IndexOf(new Rethrow(frame.Index))) : first.HandlerOffset;
            }

            // the layout: the tests, the throw on, the filters' ends
            var handlers = new List<int>();
            var catches = new List<IlType?>();
            var tests = new List<int>();
            var position = _end;
            foreach (var r in frame.Regions)
            {
                var region = _regions[r];
                var anything = region.Kind == IlExceptionRegionKind.Filter || TakesAnything(region.CatchType);
                handlers.Add(r);
                catches.Add(anything ? null : region.CatchType);
                tests.Add(position);
                position += region.Kind == IlExceptionRegionKind.Catch && !anything ? LdlocSize + IsinstSize + BrSize : BrSize;
                _takers[region.HandlerOffset] = frame.ExceptionLocal;
                if (region.Kind == IlExceptionRegionKind.Filter)
                {
                    _takers[region.FilterOffset!.Value] = frame.ExceptionLocal;
                }
                else if (anything)
                {
                    break; // a catch of anything takes every exception: the clauses after it never run
                }
            }

            var rethrow = position;
            position += LdlocSize + ThrowSize;
            for (var k = 0; k < handlers.Count; k++)
            {
                if (_regions[handlers[k]].Kind == IlExceptionRegionKind.Filter)
                {
                    _endFilters[handlers[k]] = position;
                    position += BrSize + BrSize;
                }
            }

            var exception = new IlLocalOperand(frame.ExceptionLocal);
            for (var k = 0; k < handlers.Count; k++)
            {
                var region = _regions[handlers[k]];
                if (region.Kind == IlExceptionRegionKind.Filter)
                {
                    Append((IlOpCode.Br, new IlBranchOperand(region.FilterOffset!.Value), BrSize));
                }
                else if (catches[k] is { } type)
                {
                    Append((IlOpCode.Ldloc, exception, LdlocSize), (IlOpCode.Isinst, new IlTypeOperand(type), IsinstSize),
                        (IlOpCode.Brtrue, new IlBranchOperand(region.HandlerOffset), BrSize));
                }
                else
                {
                    Append((IlOpCode.Br, new IlBranchOperand(region.HandlerOffset), BrSize));
                }
            }

            _stubs[("rethrow", frame.Index)] = Append((IlOpCode.Ldloc, exception, LdlocSize), (IlOpCode.Throw, null, ThrowSize));

            // a filter's endfilter: to its handler when it says true, else to the next test
            for (var k = 0; k < handlers.Count; k++)
            {
                if (_regions[handlers[k]].Kind == IlExceptionRegionKind.Filter)
                {
                    var next = k + 1 < handlers.Count ? tests[k + 1] : rethrow;
                    Append((IlOpCode.Brtrue, new IlBranchOperand(_regions[handlers[k]].HandlerOffset), BrSize),
                        (IlOpCode.Br, new IlBranchOperand(next), BrSize));
                }
            }

            if (_end != position)
            {
                throw new InvalidOperationException("The landing's layout went wrong.");
            }

            _catches[frame.Index] = catches;
            return tests[0];
        }

        /// <summary>The stub <paramref name="key"/> stands for, made by <paramref name="make"/> the first time.</summary>
        private int Stub(object key, Func<int> make)
        {
            if (!_stubs.TryGetValue(key, out var at))
            {
                at = make();
                _stubs[key] = at;
            }

            return at;
        }

        /// <summary>Adds instructions after the method's IL, one after another; returns where the first starts.</summary>
        private int Append(params (IlOpCode OpCode, IlOperand? Operand, int Size)[] code)
        {
            var at = _end;
            foreach (var (opCode, operand, size) in code)
            {
                _added.Add(new IlInstruction(_end, opCode, operand, size));
                _end += size;
            }

            return at;
        }

        /// <summary>
        /// The first instruction of a catch's handler or of a filter, which takes the exception IL gives it on the stack
        /// (<paramref name="instruction"/>: the compiler's stloc, pop or isinst), with the exception loaded from the
        /// frame's local <paramref name="exceptionLocal"/> first: a pop becomes a nop; an instruction of two bytes or more
        /// is cut in two in its own bytes, the load in the first; a one-byte stloc goes through a stub after the method's
        /// IL, which loads, stores and comes back, nothing left on the stack.
        /// </summary>
        private (IEnumerable<IlInstruction> Instructions, int Count) Taking(IReadOnlyList<IlInstruction> instructions,
            int index, int exceptionLocal, HashSet<int> targets)
        {
            var instruction = instructions[index];
            if (instruction.OpCode == IlOpCode.Pop)
            {
                return ([new IlInstruction(instruction.Offset, IlOpCode.Nop, null, instruction.Size)], 1);
            }

            // the load at the instruction's offset, the instructions after it each a byte further on, in their own bytes,
            // until one of two bytes or more makes up for it (no branch goes to one of those moved)
            var load = new IlInstruction(instruction.Offset, IlOpCode.Ldloc, new IlLocalOperand(exceptionLocal), 1);
            var taken = new List<IlInstruction> { load };
            for (var k = index; k < instructions.Count; k++)
            {
                if (k > index && targets.Contains(instructions[k].Offset))
                {
                    break;
                }

                var folded = Folded(instructions, k);
                if (folded.Size >= 2)
                {
                    taken.Add(new IlInstruction(folded.Offset + 1, folded.OpCode, folded.Operand, folded.Size - 1));
                    return (taken, k - index + 1);
                }

                if (k + 1 >= instructions.Count)
                {
                    break;
                }

                taken.Add(new IlInstruction(folded.Offset + 1, folded.OpCode, folded.Operand, folded.Size));
            }

            // no room (never seen): the instruction through a stub after the method's IL, when it leaves nothing on the stack
            if (instruction.OpCode is not (>= IlOpCode.Stloc_0 and <= IlOpCode.Stloc_3))
            {
                throw new InvalidOperationException(
                    $"{_body.Method} at {IlPrinter.Label(instruction.Offset)}: a handler that starts with {instruction.Name}.");
            }

            var stub = Append((IlOpCode.Ldloc, new IlLocalOperand(exceptionLocal), LdlocSize),
                (instruction.OpCode, instruction.Operand, instruction.Size),
                (IlOpCode.Br, new IlBranchOperand(instruction.NextOffset), BrSize));
            return ([new IlInstruction(instruction.Offset, IlOpCode.Br, new IlBranchOperand(stub), instruction.Size)], 1);
        }

        /// <summary>The offsets the method's IL branches to, and where its regions start and end.</summary>
        private HashSet<int> BranchTargets()
        {
            var targets = _body.Instructions.SelectMany(instruction => instruction.Operand switch
            {
                IlBranchOperand branch => [branch.Target],
                IlSwitchOperand table => table.Targets,
                _ => Array.Empty<int>(),
            }).ToHashSet();
            foreach (var region in _regions)
            {
                targets.UnionWith([region.TryOffset, region.TryEnd, region.HandlerOffset, region.HandlerEnd]);
                if (region.FilterOffset is { } filter)
                {
                    targets.Add(filter);
                }
            }

            return targets;
        }

        /// <summary>
        /// The instruction at <paramref name="index"/>, folded: a leave, an endfinally, an endfilter and a rethrow
        /// become a br, a struct's Dispose through IDisposable a call of its own.
        /// </summary>
        private IlInstruction Folded(IReadOnlyList<IlInstruction> instructions, int index)
        {
            var instruction = instructions[index];
            int Innermost(Func<IlExceptionRegion, bool> holds) => Enumerable.Range(0, _regions.Count)
                .Where(r => holds(_regions[r]))
                .OrderBy(r => _regions[r].HandlerLength)
                .First();

            IlInstruction Br(int target) => new(instruction.Offset, IlOpCode.Br, new IlBranchOperand(target), instruction.Size);

            switch (instruction.OpCode)
            {
                case IlOpCode.Leave or IlOpCode.Leave_S:
                    return Br(OffsetOf(_leaves[index]));

                case IlOpCode.Endfinally:
                    // the innermost finally (or fault) it ends
                    var region = Innermost(r => r.Kind is IlExceptionRegionKind.Finally or IlExceptionRegionKind.Fault
                        && In(instruction.Offset, r.HandlerOffset, r.HandlerEnd));
                    return Br(_exits[region].Count switch
                    {
                        0 => _regions[region].HandlerOffset,
                        1 => OffsetOf(_exits[region][0]),
                        _ => Dispatch(region),
                    });

                case IlOpCode.Endfilter:
                    var filter = Innermost(r => r.Kind == IlExceptionRegionKind.Filter
                        && In(instruction.Offset, r.FilterOffset!.Value, r.HandlerOffset));
                    return Br(_endFilters[filter]);

                case IlOpCode.Rethrow:
                    var caught = Innermost(r => r.Kind is IlExceptionRegionKind.Catch or IlExceptionRegionKind.Filter
                        && In(instruction.Offset, r.HandlerOffset, r.HandlerEnd));
                    return Br(RethrowOf(_frameOf[caught]));

                case IlOpCode.Callvirt when index > 0 && instructions[index - 1] is
                    {
                        OpCode: IlOpCode.Constrained, Operand: IlTypeOperand { Type: var type },
                    } && TryFinally.Folding.IsDispose(instruction)
                    && TryFinally.Folding.StructDispose(_body, type, instruction) is { } dispose:
                    return new IlInstruction(instruction.Offset, IlOpCode.Call, new IlMethodOperand(dispose), instruction.Size);

                case IlOpCode.Constrained when index + 1 < instructions.Count
                    && TryFinally.Folding.IsDispose(instructions[index + 1])
                    && TryFinally.Folding.StructDispose(_body, ((IlTypeOperand)instruction.Operand!).Type,
                        instructions[index + 1]) is not null:
                    return new IlInstruction(instruction.Offset, IlOpCode.Nop, null, instruction.Size);

                default:
                    return instruction;
            }
        }
    }
}
