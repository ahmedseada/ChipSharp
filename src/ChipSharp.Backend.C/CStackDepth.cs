using ChipSharp.Ir;

namespace ChipSharp.Backend.C;

/// <summary>
/// How much of a stack that grows up (SDCC's Padauk ports) a function still takes past its own frame: what its calls push,
/// and what the functions it calls take, down to one that checks the stack itself. The check of a function compares the
/// stack pointer with the end of RAM less this (<see cref="CStackChecks"/>), so it has to be at least what SDCC's code
/// takes. A function that is not <c>__reentrant</c> has its parameters and locals at fixed addresses: a call of it takes
/// its return address, and the address of a result of more than 2 bytes.
/// </summary>
/// <param name="module">The program.</param>
/// <param name="types">The C types.</param>
/// <param name="copies">The functions that are written.</param>
/// <param name="reentrant">Those with a frame on the stack; null for all of them.</param>
/// <param name="checking">Those that check the stack: every one that can call itself again, so what is left has no cycle.</param>
/// <param name="limit">What they check against.</param>
internal sealed class CStackDepth(TirModule module, CTypes types, IReadOnlyDictionary<TirFunction, CCopies> copies,
    IReadOnlySet<TirFunction>? reentrant, IReadOnlySet<TirFunction> checking, CStackChecks.Limit limit)
{
    /// <summary>A return address, which a call and the interrupt push.</summary>
    private const long ReturnAddress = 2;

    /// <summary>What a call of <see cref="CNeeds.Clear"/> takes: its two arguments, its return address and its frame.</summary>
    private const long ClearBytes = 10;

    /// <summary>
    /// What an interrupt takes before the program's handler runs: its return address, what the runtime saves (A, FLAG and
    /// SDCC's pseudo-register p: 6 bytes, pdk14_interrupt.s), the calls of the source's part and of the handler's entry.
    /// </summary>
    private const long InterruptEntry = ReturnAddress + 6 + 2 * ReturnAddress;

    /// <summary>What the runtime's functions push on their own: a few calls deep.</summary>
    private const long RuntimeCalls = 6;

    /// <summary>What SDCC keeps in a frame besides: the byte that keeps SP even, an address it works out.</summary>
    private const long SpareBytes = 4;

    private readonly Dictionary<TirFunction, long> _below = [];
    private readonly HashSet<TirFunction> _addressed = CCallGraph.Addressed(module);

    /// <summary>What the program's interrupt handlers take on top of any function past the margin, the deepest; 0 when it has none.</summary>
    public long Interrupts => module.Functions.Where(function => function.ExportName is not null && copies.ContainsKey(function))
        .Select(handler => InterruptEntry + Entered(handler) + RuntimeCalls - (long)limit.Margin).Append(0).Max();

    /// <summary>
    /// Whether the frame of <paramref name="function"/> could end past 255, where the stack pointer's 8 bits go round to 0,
    /// when it is called from the limit.
    /// </summary>
    public bool CouldGoRound(TirFunction function) => (long)(limit.Address + limit.Margin) + Frame(function)
        + Pushed(function, function.ReturnType, function.Parameters.Select(parameter => parameter.Type), place: 2) > byte.MaxValue;

    /// <summary>
    /// Whether <paramref name="function"/> takes a byte its callers push for nothing but its address
    /// (<see cref="CStackChecks.PlaceName"/>): it checks, its stack pointer could go round, and it has no parameter, whose
    /// address would show that. Only one the C calls by name can.
    /// </summary>
    public bool TakesPlace(TirFunction function) => function.Parameters.Count == 0 && checking.Contains(function)
        && function.ExportName is null && function != module.EntryPoint && !_addressed.Contains(function) && CouldGoRound(function);

    /// <summary>What <paramref name="function"/> takes of the stack past its frame, at the most.</summary>
    public long Below(TirFunction function)
    {
        if (_below.TryGetValue(function, out var known))
        {
            return known;
        }

        var written = copies[function];
        var most = written.ClearsInPlace && (function.Slots.Any(slot => written.IsLarge(slot.Type))
            || written.Liveness.Live.OfType<TirZero>().Any(written.IsMadeInPlace)) ? ClearBytes : 0;
        foreach (var instruction in written.Liveness.Live)
        {
            most = Math.Max(most, instruction switch
            {
                TirCall call => Called(call.Callee, call.Type, call.Arguments),
                TirCallIndirect call => _addressed.Where(copies.ContainsKey)
                    .Select(callee => Called(callee, call.Type, call.Arguments)).DefaultIfEmpty(ReturnAddress).Max(),
                _ => 0,
            });
        }

        return _below[function] = most;
    }

    /// <summary>
    /// The frame of <paramref name="function"/>, about, and seldom less than SDCC's: its slots, and in the block that has
    /// the most the values it works out (one accumulator holds few of them; the blocks share their room). A struct that a
    /// call returns counts twice, as SDCC keeps it in a place of its own before it copies it, unless it goes to a slot.
    /// </summary>
    public long Frame(TirFunction function)
    {
        var written = copies[function];
        long Bytes(TirInstruction instruction) => types.Layout.SizeOf(instruction.Type)
            * (instruction is TirCall or TirCallIndirect && instruction.Type.IsAggregate && !written.Forwarded(instruction) ? 2 : 1);

        return function.Slots.Sum(slot => types.Layout.SizeOf(slot.Type)) + SpareBytes
            + written.Liveness.Blocks.Select(block => block.Instructions
                .Where(instruction => instruction.HasResult && instruction is not TirConst && written.Liveness.Live.Contains(instruction))
                .Sum(Bytes)).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// What a call pushes: the arguments of a function that has them on the stack, two bytes at a time, the address of a
    /// result, the return address, and <paramref name="place"/>.
    /// </summary>
    private long Pushed(TirFunction callee, TirType result, IEnumerable<TirType> arguments, long place) => ReturnAddress
        + (result != TirType.Void && types.Layout.SizeOf(result) > 2 ? types.Layout.PointerSize : 0)
        + (HasFrame(callee) ? arguments.Sum(argument => (types.Layout.SizeOf(argument) + 1) / 2 * 2) : 0)
        + place;

    private long Called(TirFunction callee, TirType result, IEnumerable<TirValue> arguments) =>
        Pushed(callee, result, arguments.Select(argument => argument.Type), TakesPlace(callee) ? 2 : 0) + Entered(callee);

    /// <summary>
    /// What a function takes once it runs, its frame included: nothing for the runtime's, which the margin is for, nor for
    /// one that checks, but for one that could not see its stack pointer go round (it has no parameter and takes no place):
    /// then its callers leave room for its frame.
    /// </summary>
    private long Entered(TirFunction callee) => !copies.ContainsKey(callee) ? 0
        : checking.Contains(callee) ? (callee.Parameters.Count == 0 && !TakesPlace(callee) && CouldGoRound(callee) ? Frame(callee) : 0)
        : (HasFrame(callee) ? Frame(callee) : 0) + Below(callee);

    private bool HasFrame(TirFunction function) => function.Kind == TirFunctionKind.External
        || reentrant is null || reentrant.Contains(function);
}
