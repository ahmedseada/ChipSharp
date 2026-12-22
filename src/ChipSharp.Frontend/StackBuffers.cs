using ChipSharp.Ir;

namespace ChipSharp.Frontend;

/// <summary>
/// How much stack a program's buffers take at most, for <c>chipsharp build</c>'s memory report: the inline arrays
/// (<see cref="InlineArrays"/>: collection expressions as spans, the arguments of <c>params</c> spans, ChipSharp.Hardware's
/// <c>Bytes16</c>, the program's own <c>[InlineArray]</c> structs) and the <c>stackalloc</c>s its functions keep in
/// their frames. Each is a constant size, so a function's own buffers are a constant number of bytes; the most the
/// program has at one time is the most along a chain of calls (from Main, and from an interrupt handler on top of it).
/// </summary>
/// <remarks>
/// It reads the program's TIR (<see cref="IlToTir.Lower"/>'s module): a slot whose type is an inline array's struct, or
/// holds one (a struct with such a field), counts that struct's bytes; a slot a stackalloc made (<c>$stackalloc_IL_...</c>)
/// counts its own. The calls are the direct ones, and for a call through a delegate or a virtual call each function whose
/// address the program takes: an upper bound, not the code generator's own frame sizes (which also hold the other
/// locals, the saved registers and the spills). A function with buffers that can call itself again (recursion) has no
/// bound: the report says which.
/// </remarks>
public static class StackBuffers
{
    /// <summary>
    /// The buffers of <paramref name="module"/>, laid out for a target whose pointers have <paramref name="pointerSize"/>
    /// bytes; null when it has no inline array at all (a program built as before, whose report says nothing new).
    /// </summary>
    public static StackBufferUse? Measure(TirModule module, int pointerSize)
    {
        ArgumentNullException.ThrowIfNull(module);
        var layout = new TirLayout(pointerSize, pointerSize == 2 ? 1 : null);
        var own = new Dictionary<TirFunction, long>();
        var inlineArrays = false;
        foreach (var function in module.Functions.Where(f => f.Kind == TirFunctionKind.Defined))
        {
            long bytes = 0;
            foreach (var slot in function.Slots)
            {
                var buffer = InlineArrayBytes(slot.Type, layout, 0);
                inlineArrays |= buffer > 0;
                if (buffer == 0 && slot.Type is TirArrayType && slot.Name.StartsWith("stackalloc_", StringComparison.Ordinal))
                {
                    buffer = layout.SizeOf(slot.Type);
                }

                bytes += buffer;
            }

            own[function] = bytes;
        }

        if (!inlineArrays)
        {
            return null;
        }

        // a call through a delegate or a virtual slot may reach any function whose address the program takes
        var addressed = module.Functions.SelectMany(Instructions).OfType<TirFunctionAddress>()
            .Select(address => address.Function).Where(own.ContainsKey).Distinct().ToList();
        var callees = own.Keys.ToDictionary(function => function, function => Instructions(function)
            .SelectMany(instruction => instruction switch
            {
                TirCall { Callee: var callee } when own.ContainsKey(callee) => [callee],
                TirCallIndirect => addressed,
                _ => (IEnumerable<TirFunction>)[],
            }).Distinct().ToList());

        var deepest = new Dictionary<TirFunction, long>();
        var open = new HashSet<TirFunction>();
        TirFunction? recursive = null;
        long Deepest(TirFunction function)
        {
            if (deepest.TryGetValue(function, out var known))
            {
                return known;
            }

            if (!open.Add(function))
            {
                // a cycle: unbounded only when a function on it keeps a buffer (see Measure's caller)
                return 0;
            }

            var most = callees[function].Select(Deepest).DefaultIfEmpty(0).Max();
            open.Remove(function);
            if (own[function] > 0 && Reaches(function, function, callees))
            {
                recursive ??= function;
            }

            return deepest[function] = own[function] + most;
        }

        var entry = module.EntryPoint is { } main && own.ContainsKey(main) ? Deepest(main) : 0;
        var handlers = own.Keys.Where(function => function.ExportName is not null && function != module.EntryPoint)
            .Select(Deepest).DefaultIfEmpty(0).Max();
        foreach (var function in own.Keys)
        {
            Deepest(function);
        }

        var largest = own.Where(pair => pair.Value > 0).OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Name,
            StringComparer.Ordinal).First();
        return new StackBufferUse(entry + handlers, largest.Key.Name, largest.Value, recursive?.Name,
            recursive is null ? 0 : own[recursive]);
    }

    /// <summary>The bytes of the inline arrays in a value of <paramref name="type"/>: its own, or those of its fields.</summary>
    private static long InlineArrayBytes(TirType type, TirLayout layout, int depth) => type switch
    {
        TirStructType structType when InlineArrays.IsStructOfInlineArray(structType) => layout.SizeOf(structType),
        TirStructType structType when depth < 8 => structType.Fields.Sum(field => InlineArrayBytes(field.Type, layout, depth + 1)),
        TirArrayType array when depth < 8 => array.Count * InlineArrayBytes(array.Element, layout, depth + 1),
        _ => 0,
    };

    private static IEnumerable<TirInstruction> Instructions(TirFunction function) =>
        function.Blocks.SelectMany(block => block.Instructions);

    /// <summary>True when <paramref name="from"/> calls <paramref name="to"/>, directly or through others.</summary>
    private static bool Reaches(TirFunction from, TirFunction to, Dictionary<TirFunction, List<TirFunction>> callees)
    {
        var seen = new HashSet<TirFunction>();
        var work = new Stack<TirFunction>(callees[from]);
        while (work.TryPop(out var next))
        {
            if (next == to)
            {
                return true;
            }

            if (seen.Add(next))
            {
                foreach (var callee in callees[next])
                {
                    work.Push(callee);
                }
            }
        }

        return false;
    }
}

/// <summary>
/// A program's stack buffers (see <see cref="StackBuffers"/>): <paramref name="Most"/> bytes at most at one time (along
/// the deepest chain of calls from Main, with an interrupt handler's on top), the function with the most of its own,
/// <paramref name="Largest"/>, and its <paramref name="LargestBytes"/>; <paramref name="Recursive"/> names a function
/// with buffers that calls itself again, through which they have no bound (null for none), with its own
/// <paramref name="RecursiveBytes"/>.
/// </summary>
public sealed record StackBufferUse(long Most, string Largest, long LargestBytes, string? Recursive, long RecursiveBytes);
