using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Ir;
using ChipSharp.Ir.Optimizations;

namespace ChipSharp.Backend.Padauk;

/// <summary>Where a function runs: from Main, or in the interrupt handler.</summary>
internal enum PadaukContext
{
    Main,
    Interrupt,
}

/// <summary>Where a parameter is: its first <see cref="Stored"/> bytes at <see cref="Offset"/> in the callee's frame, the
/// rest made by <see cref="Extension"/>; or no cell at all when every caller passes the same <see cref="Constant"/>.</summary>
internal sealed record ParameterPlace(int Offset, int Stored, Extension Extension, long? Constant);

/// <summary>How a function gives its result back.</summary>
internal enum ResultKind
{
    /// <summary>It returns nothing.</summary>
    None,

    /// <summary>It always returns the same constant: nothing is passed.</summary>
    Constant,

    /// <summary>One byte, in A.</summary>
    A,

    /// <summary>In cells of its frame, which the caller reads after the call.</summary>
    Cells,
}

/// <summary>Where a function's result is (see <see cref="ResultKind"/>), as <see cref="ParameterPlace"/> says it for a parameter.</summary>
internal sealed record ResultPlace(ResultKind Kind, int Offset, int Stored, Extension Extension, long Constant);

/// <summary>
/// One function of the program in one context: its code and its frame. A function that both Main and an interrupt
/// handler can reach is two units, one in each context, with frames apart (see <see cref="PadaukProgram"/>).
/// </summary>
internal sealed class PadaukUnit(TirFunction function, PadaukContext context, int index)
{
    public TirFunction Function { get; } = function;

    public PadaukContext Context { get; } = context;

    /// <summary>The label of its code, local to the file.</summary>
    public string Symbol { get; set; } = "";

    public int Index { get; } = index;

    public FrameBase Frame => _frame ??= new FrameBase(this);

    private FrameBase? _frame;

    /// <summary>The global label the runtime calls it by: the entry's or an interrupt handler's; null for others.</summary>
    public string? Export { get; set; }

    public IReadOnlyList<ParameterPlace> Parameters { get; set; } = [];

    public ResultPlace Result { get; set; } = new(ResultKind.None, 0, 0, Extension.Zero, 0);

    /// <summary>The bytes of its parameters and result cells, from the frame's start: where its slots begin.</summary>
    public int FixedSize { get; set; }

    /// <summary>The bytes of its frame, known once its code is written.</summary>
    public int FrameSize { get; set; }

    /// <summary>Where its frame starts in the overlay (see <see cref="PadaukFrames"/>).</summary>
    public int FrameOffset { get; set; }

    public List<Ins> Code { get; set; } = [];

    /// <summary>True when its code calls an arithmetic helper (<c>__cs_mul16</c>, ...).</summary>
    public bool UsesHelpers => HelperBytes > 0;

    /// <summary>The bytes of the widest arithmetic helper its code calls (2 for <c>__cs_mul16</c>); 0 for none.</summary>
    public int HelperBytes { get; set; }

    /// <summary>The units it calls.</summary>
    public HashSet<PadaukUnit> Callees { get; } = [];

    public override string ToString() => Symbol;
}

/// <summary>
/// The whole program as the padauk code generator sees it: the functions Main and the interrupt handlers reach, each
/// made a unit per context (<see cref="PadaukUnit"/>), the fields and constants they use, the symbols of all of them,
/// and what TIR's range analysis says of the parameters and results, from which each parameter and result takes no more
/// bytes than its values need (a pin is one byte, a constant none). It refuses what the generator does not compile:
/// recursion, a function's address, float, objects on the heap and a catch, each with a message that names
/// <c>--backend sdcc</c>.
/// </summary>
internal sealed class PadaukProgram
{
    /// <summary>What every refusal ends with: the back end that builds the program as before.</summary>
    public const string SdccAdvice = "Build it with --backend sdcc, which compiles it through C as before.";

    private readonly Dictionary<(TirFunction, PadaukContext), PadaukUnit> _units = [];

    public PadaukProgram(TirModule module, TirLayout layout, int core)
    {
        Module = module;
        Layout = layout;
        Core = core;
        Find();
        Refuse();
        Name();
        Ranges = Analyze(module);
        foreach (var unit in Units)
        {
            Place(unit);
        }

        WrittenByInterrupt = FieldsWrittenIn(PadaukContext.Interrupt);
    }

    public TirModule Module { get; }

    public TirLayout Layout { get; }

    /// <summary>The core: 13, 14 or 15.</summary>
    public int Core { get; }

    public List<PadaukUnit> Units { get; } = [];

    /// <summary>The defined functions reached, in module order.</summary>
    public List<TirFunction> Defined { get; } = [];

    /// <summary>The runtime's functions called, in module order.</summary>
    public List<TirFunction> Externals { get; } = [];

    /// <summary>The globals the reached code uses, with those their values hold the address of.</summary>
    public HashSet<TirGlobal> Globals { get; } = [];

    /// <summary>The symbol of each external function as C has it (SDCC puts an underscore in front).</summary>
    public Dictionary<TirFunction, string> ExternalSymbols { get; } = [];

    /// <summary>The symbol of each global: a field's is global (<c>_cs_counter</c>), a constant's local (<c>cs_k_text_0</c>).</summary>
    public Dictionary<TirGlobal, string> GlobalSymbols { get; } = [];

    /// <summary>The fields the interrupt handler's code stores to: Main reads them where it uses them, never earlier.</summary>
    public HashSet<TirGlobal> WrittenByInterrupt { get; }

    public TirRangeAnalysis? Ranges { get; }

    public PadaukUnit Unit(TirFunction function, PadaukContext context) => _units[(function, context)];

    /// <summary>The bytes a value of <paramref name="type"/> takes.</summary>
    public int SizeOf(TirType type) => type.Kind == TirTypeKind.Void ? 0 : checked((int)Layout.SizeOf(type));

    /// <summary>The functions Main reaches and those the exported functions (the interrupt handlers) reach.</summary>
    private void Find()
    {
        var reached = new Dictionary<TirFunction, HashSet<PadaukContext>>();
        var work = new Stack<(TirFunction, PadaukContext)>();
        if (Module.EntryPoint is { } entry)
        {
            work.Push((entry, PadaukContext.Main));
        }

        foreach (var exported in Module.Functions.Where(f => f is { Kind: TirFunctionKind.Defined, ExportName: not null }))
        {
            work.Push((exported, PadaukContext.Interrupt));
        }

        var externals = new HashSet<TirFunction>();
        while (work.TryPop(out var item))
        {
            var (function, context) = item;
            if (!reached.TryGetValue(function, out var contexts))
            {
                reached[function] = contexts = [];
            }

            if (!contexts.Add(context))
            {
                continue;
            }

            foreach (var instruction in function.Blocks.SelectMany(block => block.Instructions))
            {
                switch (instruction)
                {
                    case TirCall { Callee: { Kind: TirFunctionKind.Defined } callee }:
                        work.Push((callee, context));
                        break;
                    case TirCall { Callee: var callee }:
                        externals.Add(callee);
                        break;
                    case TirGlobalAddress address:
                        AddGlobal(address.Global);
                        break;
                }
            }
        }

        foreach (var function in Module.Functions)
        {
            if (function.Kind == TirFunctionKind.External && externals.Contains(function))
            {
                Externals.Add(function);
            }
            else if (function.Kind == TirFunctionKind.Defined && reached.TryGetValue(function, out var contexts))
            {
                Defined.Add(function);
                foreach (var context in new[] { PadaukContext.Main, PadaukContext.Interrupt }.Where(contexts.Contains))
                {
                    var unit = new PadaukUnit(function, context, Units.Count);
                    Units.Add(unit);
                    _units[(function, context)] = unit;
                }
            }
        }
    }

    private void AddGlobal(TirGlobal global)
    {
        if (!Globals.Add(global))
        {
            return;
        }

        foreach (var value in global.FieldValues ?? [])
        {
            if (value is TirGlobalAddress address)
            {
                AddGlobal(address.Global);
            }
        }
    }

    /// <summary>Throws for what the generator does not compile.</summary>
    private void Refuse()
    {
        if (Module.CatchesExceptions)
        {
            throw new ChipSharpException("The program catches exceptions: ChipSharp's own Padauk back end does not " +
                "compile a catch. " + SdccAdvice);
        }

        foreach (var global in Globals.Where(global => HoldsFloat(global.Type)))
        {
            throw Float($"The global {global.Name}");
        }

        foreach (var function in Defined.Concat(Externals))
        {
            if (HoldsFloat(function.ReturnType) || function.Parameters.Any(p => HoldsFloat(p.Type)))
            {
                throw Float($"The function {function.Name}");
            }

            if (function.ReturnsTwice)
            {
                throw new ChipSharpException($"The program calls {function.Name}, which returns twice (a catch): " +
                    "ChipSharp's own Padauk back end does not compile it. " + SdccAdvice);
            }
        }

        foreach (var function in Defined)
        {
            if (function.Slots.FirstOrDefault(slot => HoldsFloat(slot.Type)) is { } slot)
            {
                throw Float($"{function.Name} (its local {slot.Name})");
            }

            foreach (var instruction in function.Blocks.SelectMany(block => block.Instructions))
            {
                var where = $"{function.Name} ('{TirPrinter.Print(instruction)}')";
                switch (instruction)
                {
                    case TirFunctionAddress or TirCallIndirect:
                        throw new ChipSharpException($"{where} takes or calls a function's address: ChipSharp's own " +
                            "Padauk back end does not compile calls through an address. " + SdccAdvice);
                    case TirNewObject or TirNewArray:
                        throw new ChipSharpException($"{where} makes an object on the heap, which a Padauk chip has " +
                            "not.");
                }

                if (HoldsFloat(instruction.Type) || instruction.Operands.Any(operand => HoldsFloat(operand.Type))
                    || instruction is TirPointerLoad { Type: var loaded } && HoldsFloat(loaded)
                    || instruction is TirElementAddress { ElementType: var element } && HoldsFloat(element))
                {
                    throw Float(where);
                }
            }
        }

        if (Recursive() is { } cycle)
        {
            throw new ChipSharpException($"{cycle.Name} may call itself, directly or through others: ChipSharp's own " +
                "Padauk back end gives each function fixed cells in RAM, so it does not compile recursion. " + SdccAdvice);
        }
    }

    private static ChipSharpException Float(string where) =>
        new($"{where} uses float: ChipSharp's own Padauk back end does not compile floating point yet. " + SdccAdvice);

    private static bool HoldsFloat(TirType type) => type switch
    {
        TirStructType structType => structType.Fields.Any(field => HoldsFloat(field.Type)),
        TirArrayType array => HoldsFloat(array.Element),
        _ => type.IsFloat,
    };

    /// <summary>A defined function in a cycle of calls, or null when there is none (depth first, without recursion).</summary>
    private TirFunction? Recursive()
    {
        var state = new Dictionary<TirFunction, int>();
        foreach (var root in Defined)
        {
            if (state.ContainsKey(root))
            {
                continue;
            }

            var stack = new Stack<(TirFunction Function, IEnumerator<TirFunction> Callees)>();
            state[root] = 1;
            stack.Push((root, CalleesOf(root).GetEnumerator()));
            while (stack.Count > 0)
            {
                var (function, callees) = stack.Peek();
                if (!callees.MoveNext())
                {
                    state[function] = 2;
                    stack.Pop();
                    continue;
                }

                var callee = callees.Current;
                if (!state.TryGetValue(callee, out var seen))
                {
                    state[callee] = 1;
                    stack.Push((callee, CalleesOf(callee).GetEnumerator()));
                }
                else if (seen == 1)
                {
                    return callee;
                }
            }
        }

        return null;
    }

    private static IEnumerable<TirFunction> CalleesOf(TirFunction function) =>
        function.Blocks.SelectMany(block => block.Instructions).OfType<TirCall>()
            .Where(call => call.Callee.Kind == TirFunctionKind.Defined).Select(call => call.Callee).Distinct();

    /// <summary>The symbols: the runtime's as C names them; the program's own made from their C# names.</summary>
    private void Name()
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in Externals)
        {
            ExternalSymbols[function] = Symbol(function.Name);
        }

        foreach (var unit in Units)
        {
            unit.Symbol = Unique(taken, "f_" + Short(unit.Function.Name) + (unit.Context == PadaukContext.Interrupt
                && _units.ContainsKey((unit.Function, PadaukContext.Main)) ? "_i" : ""));
        }

        foreach (var unit in Units)
        {
            if (unit.Function.ExportName is { } export && unit.Context == PadaukContext.Interrupt)
            {
                unit.Export = "_" + export;
            }
            else if (unit.Function == Module.EntryPoint && unit.Context == PadaukContext.Main
                && unit.Function.ReturnType == TirType.Void)
            {
                // a void Main is the entry itself: the startup reads no result (a Main that returns a number gets a few
                // words that give it, PadaukCodeGenerator)
                unit.Export = "_" + PadaukCodeGenerator.EntrySymbol;
            }
        }

        foreach (var global in Module.Globals.Where(Globals.Contains))
        {
            GlobalSymbols[global] = global.IsConstant
                ? Unique(taken, "cs_k_" + Short(global.Name))
                : Unique(taken, "_cs_" + Short(global.Name));
        }
    }

    /// <summary>A C# name as an assembler symbol: letters, digits and _, at most 32 of them.</summary>
    private static string Short(string name)
    {
        var symbol = Symbol(name);
        var text = new StringBuilder();
        foreach (var c in symbol)
        {
            if (c != '_' || text.Length == 0 || text[^1] != '_')
            {
                text.Append(c);
            }
        }

        var shortened = text.ToString().Trim('_');
        return shortened.Length > 32 ? shortened[..32] : shortened.Length == 0 ? "x" : shortened;
    }

    /// <summary>A C# name as C names it (the C code generator's rule): letters, digits and _, each other character a _.</summary>
    public static string Symbol(string name)
    {
        var text = new StringBuilder(name.Length + 1);
        if (name.Length > 0 && char.IsAsciiDigit(name[0]))
        {
            text.Append('_');
        }

        foreach (var c in name)
        {
            text.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return text.ToString();
    }

    private static string Unique(HashSet<string> taken, string name)
    {
        var candidate = name;
        for (var i = 2; !taken.Add(candidate); i++)
        {
            candidate = name + "_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>TIR's ranges of the module's values; null when the analysis cannot take it.</summary>
    private TirRangeAnalysis? Analyze(TirModule module)
    {
        try
        {
            return TirRangeAnalysis.Run(module, new TirNarrowingOptions { MaxLength = 4096 });
        }
        catch (TirException)
        {
            return null;
        }
    }

    /// <summary>The cells of a unit's parameters and result, from the ranges of what its callers pass and it returns.</summary>
    private void Place(PadaukUnit unit)
    {
        var offset = 0;
        var parameters = new List<ParameterPlace>();
        foreach (var parameter in unit.Function.Parameters)
        {
            var size = SizeOf(parameter.Type);
            var range = Ranges is null || unit.Function.ExportName is not null || unit.Function == Module.EntryPoint
                ? (TirRange?)null
                : Ranges.RangeOf(parameter);
            var (stored, extension, constant) = Narrowed(parameter.Type, size, range);
            parameters.Add(new ParameterPlace(offset, stored, extension, constant));
            offset += stored;
        }

        unit.Parameters = parameters;
        var returnSize = SizeOf(unit.Function.ReturnType);
        if (returnSize == 0)
        {
            unit.Result = new ResultPlace(ResultKind.None, offset, 0, Extension.Zero, 0);
        }
        else
        {
            TirRange? range = null;
            if (Ranges is not null && TirRange.BitsOf(unit.Function.ReturnType) > 0)
            {
                var joined = TirRange.Empty;
                foreach (var block in unit.Function.Blocks.Where(Ranges.IsReached))
                {
                    if (block.Terminator is TirReturn { Value: { } value })
                    {
                        joined = joined.Join(Ranges.RangeOf(value));
                    }
                }

                range = joined.IsEmpty ? null : joined;
            }

            // the entry's result goes on to the startup's address whole (see PadaukCodeGenerator.EntrySymbol)
            var (stored, extension, constant) = unit.Function == Module.EntryPoint
                ? (returnSize, Extension.Zero, (long?)null)
                : Narrowed(unit.Function.ReturnType, returnSize, range);
            unit.Result = constant is { } k
                ? new ResultPlace(ResultKind.Constant, offset, 0, extension, k)
                : stored == 1 && unit.Function != Module.EntryPoint
                    ? new ResultPlace(ResultKind.A, offset, 1, extension, 0)
                    : new ResultPlace(ResultKind.Cells, offset, stored, extension, 0);
            offset += unit.Result.Kind == ResultKind.Cells ? stored : 0;
        }

        unit.FixedSize = offset;
    }

    /// <summary>
    /// The bytes a value of <paramref name="type"/> (<paramref name="size"/> bytes) needs for the values of
    /// <paramref name="range"/>: none for one value, else the fewest that hold them all zero- or sign-extended.
    /// </summary>
    private static (int Stored, Extension Extension, long? Constant) Narrowed(TirType type, int size, TirRange? range)
    {
        if (range is not { IsEmpty: false } r || !(type.IsInteger || type == TirType.Bool) || TirRange.BitsOf(type) == 0)
        {
            return (size, Extension.Zero, null);
        }

        if (r.IsConstant)
        {
            return (0, Extension.Zero, r.Min);
        }

        for (var bytes = 1; bytes < size; bytes++)
        {
            if (r.FitsUnsigned(8 * bytes))
            {
                return (bytes, Extension.Zero, null);
            }

            if (r.FitsSigned(8 * bytes))
            {
                return (bytes, Extension.Sign, null);
            }
        }

        return (size, Extension.Zero, null);
    }

    /// <summary>The fields the units of <paramref name="context"/> store to, as far as the addresses show.</summary>
    private HashSet<TirGlobal> FieldsWrittenIn(PadaukContext context)
    {
        var written = new HashSet<TirGlobal>();
        foreach (var unit in Units.Where(unit => unit.Context == context))
        {
            foreach (var store in unit.Function.Blocks.SelectMany(block => block.Instructions).OfType<TirPointerStore>())
            {
                if (TirMemoryOf.Root(store.Address) is TirGlobalAddress address)
                {
                    written.Add(address.Global);
                }
                else
                {
                    // a store through an address the code does not show: any field may be the one
                    written.UnionWith(Globals);
                }
            }
        }

        return written;
    }
}
