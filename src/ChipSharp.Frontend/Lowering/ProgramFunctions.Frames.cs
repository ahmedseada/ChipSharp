using ChipSharp.Frontend.Il;
using ChipSharp.Ir;

namespace ChipSharp.Frontend.Lowering;

/// <summary>
/// The handler frames of a program that catches exceptions (see <see cref="ExceptionFrames"/> and
/// src/ChipSharp.Runtime.Shared/chipsharp_catch.c): the runtime's functions a try block calls, the tables of what each
/// frame's catch clauses take, the function that makes the exceptions of the runtime's failures, and the interrupts'
/// entries, which put the frames of the code an interrupt stops aside while its handler runs.
/// </summary>
internal sealed partial class ProgramFunctions
{
    /// <summary>The symbol of the function the runtime makes a failure's exception with (chipsharp_catch.c).</summary>
    public const string FailureExceptionSymbol = "chipsharp_failure_exception";

    private readonly Dictionary<string, TirGlobal> _catchTables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, TirStructType> _catchTableTypes = [];
    private TirFunction? _tryEnter;
    private TirFunction? _tryLeave;
    private TirFunction? _tryCaught;

    /// <summary>True when the program catches exceptions (<see cref="IlProgram.Catches"/>).</summary>
    public bool Catches { get; init; }

    /// <summary>
    /// <c>int chipsharp_try_enter(frame, catches)</c>: links the frame and keeps the registers; 0, and 1 again when an
    /// exception comes to it (<see cref="TirFunction.ReturnsTwice"/>).
    /// </summary>
    public TirFunction TryEnter => _tryEnter ??= Runtime("chipsharp_try_enter", TirType.I32,
        [("frame", TirType.Ptr), ("catches", TirType.Ref)], returnsTwice: true);

    /// <summary><c>void chipsharp_try_leave(frame)</c>: the frame off the chain, its try block left the normal way.</summary>
    public TirFunction TryLeave => _tryLeave ??= Runtime("chipsharp_try_leave", TirType.Void, [("frame", TirType.Ptr)]);

    /// <summary><c>void *chipsharp_try_caught(frame)</c>: the exception that came to the frame.</summary>
    public TirFunction TryCaught => _tryCaught ??= Runtime("chipsharp_try_caught", TirType.Ref, [("frame", TirType.Ptr)]);

    /// <summary>
    /// What the runtime's search of a frame that takes an exception reads of <paramref name="frame"/>: null for a frame
    /// that takes none (a finally's); else a constant table of the descriptors of the classes its catch clauses take,
    /// null after the last (laid out as a constant object of those ptrs, the first where an object's header is), of the
    /// classes the program makes objects of or of their bases (System.Exception's for a catch of anything). A frame no
    /// class of the program can be taken by gets none.
    /// </summary>
    public TirValue CatchTable(IlFrame frame, IlAssembly assembly, TirBuilder ir)
    {
        if (frame.Catches is null)
        {
            return ir.Zero(TirType.Ref);
        }

        var descriptors = new List<TirTypeDescriptor>();
        foreach (var type in frame.Catches)
        {
            var taken = type is null
                ? LibrarySubstitutes.FindType(new IlNamedType("System", "Exception", null, "System.Private.CoreLib"))
                : ObjectTypes.Class(ValueTypes.WithoutModifiers(type), assembly);
            if (taken is null || !VirtualTables.Dispatch.Created.Any(created => VirtualMethods.IsDerived(created, taken)))
            {
                continue; // no object the program makes is one
            }

            var descriptor = ClassDescriptor(taken);
            if (!descriptors.Contains(descriptor))
            {
                descriptors.Add(descriptor);
            }
        }

        if (descriptors.Count == 0)
        {
            return ir.Zero(TirType.Ref);
        }

        var key = string.Join("|", descriptors.Select(descriptor => descriptor.Name));
        if (!_catchTables.TryGetValue(key, out var table))
        {
            if (!_catchTableTypes.TryGetValue(descriptors.Count, out var tableType))
            {
                tableType = TirTypeDescriptor.ObjectStruct($"<catches {descriptors.Count}>",
                    [.. Enumerable.Range(1, descriptors.Count).Select(i => ($"type{i}", TirType.Ptr))]);
                _catchTableTypes.Add(descriptors.Count, tableType);
            }

            table = module.AddObject($"<catches {_catchTables.Count}>", tableType, descriptors[0],
                [.. descriptors.Skip(1).Select(descriptor => (TirValue?)new TirTypeAddress(descriptor)), null]);
            _catchTables.Add(key, table);
        }

        return ir.AddressOf(table);
    }

    /// <summary>
    /// <c>void *chipsharp_failure_exception(int kind, void *message, void *parameter, void *actual)</c>, which the runtime
    /// calls with one of its failures (chipsharp_catch.c): the exception of the failure type <c>kind</c> (its place in
    /// <see cref="ExceptionFrames.FailureTypes"/>), with its message (a string) and, for an argument exception, the
    /// parameter's name and the actual value its message gave (strings, or null), made by ChipSharp.Library's
    /// Exceptions.Failures; null for a type no catch of the program takes (the failure then stops the program as it always
    /// did). Exported under <see cref="FailureExceptionSymbol"/>.
    /// </summary>
    public void AddFailureExceptions(IlProgram program)
    {
        var function = module.AddFunction("<Failure exception>", TirType.Ref,
            ("kind", TirType.I32), ("message", TirType.Ref), ("parameter", TirType.Ref), ("actual", TirType.Ref));
        function.ExportName = FailureExceptionSymbol;
        var kind = function.Parameters[0];
        var ir = new TirBuilder(function.AddBlock("entry"));
        var none = function.AddBlock("none");
        for (var i = 0; i < program.Failures.Count; i++)
        {
            var (number, maker) = program.Failures[i];
            var made = function.AddBlock($"kind{number}");
            var next = i + 1 < program.Failures.Count ? function.AddBlock($"test{i + 1}") : none;
            ir.Branch(ir.Compare(TirCompareOp.Eq, kind, ir.Const(TirType.I32, number)), made, next);
            ir.Block = made;
            var callee = Get(maker).Function;
            ir.Return(ir.Call(callee, function.Parameters.Skip(1).Take(callee.Parameters.Count)));
            ir.Block = next;
        }

        if (program.Failures.Count == 0)
        {
            ir.Jump(none);
            ir.Block = none;
        }

        ir.Return(ir.Zero(TirType.Ref));
    }

    /// <summary>
    /// In a program that catches, the call around an interrupt's handler that puts the frames of the code the interrupt
    /// stopped aside (<c>chipsharp_catch_isolate</c>), and the one that puts them back (<c>chipsharp_catch_restore</c>):
    /// an exception in the handler never goes back into that code. Null in any other program.
    /// </summary>
    private (TirFunction Isolate, TirFunction Restore)? FramesAside => Catches
        ? (Runtime("chipsharp_catch_isolate", TirType.Ptr, []), Runtime("chipsharp_catch_restore", TirType.Void, [("frames", TirType.Ptr)]))
        : null;

    /// <summary>The runtime's function named <paramref name="symbol"/>, declared once.</summary>
    private TirFunction Runtime(string symbol, TirType returns, (string Name, TirType Type)[] parameters,
        bool returnsTwice = false)
    {
        var function = module.Functions.FirstOrDefault(f => f.Kind == TirFunctionKind.External && f.Name == symbol)
            ?? module.AddExternalFunction(symbol, returns, parameters);
        function.ReturnsTwice = returnsTwice;
        return function;
    }
}
