using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>
/// The structs and arrays of a function that are values in memory, those of a type <see cref="LlvmTypes.IsInMemory"/>
/// says: where LLVM's own values of such a type (<c>load [4096 x i8]</c>) are one register for each element, such a value
/// here is the address of its bytes, which nothing writes while the value is used. So:
/// <list type="bullet">
/// <item>a load copies the bytes to a place in the frame (<see cref="Places"/>), there and then: TIR's load is a snapshot,
/// and what is written to its source afterwards does not change it. A place is the value's alone from the instruction that
/// makes it to the last that takes it; after that, a value of the same type may have it;</item>
/// <item>except when the write that takes it comes right after (<see cref="IsDirect"/>): then the bytes go straight there, as
/// memmove copies them, since the two may overlap (two spans of the same bytes);</item>
/// <item>a function takes such an argument as the address of the caller's value, reads it and never writes it, and writes
/// such a result where its caller says, a place in the caller's frame that nothing else knows.</item>
/// </list>
/// <para>
/// LLVM drops the places it can do without (its memcpy optimizer), where it can see that nothing is written in between. What it
/// cannot see is another writer: an interrupt handler that fills <c>Items[0]</c> again as soon as Main has copied it. So a copy
/// from or to memory that others can reach (<see cref="IsShared(TirValue)"/>) is a copy LLVM must make, there and then: the
/// code generator puts a fence on both sides of it (LlvmFunctionWriter's CopyInto). Without, a function that only reads its
/// argument got <c>Items[0]</c> itself in place of the caller's copy, and 64 of 1500 packets of 40 bytes changed under it on
/// the Uno. A value of LLVM's own needs none: a load gives it once.
/// </para>
/// </summary>
internal sealed class LlvmMemoryValues
{
    private readonly HashSet<TirInstruction> _direct = [];
    private readonly List<TirType> _places = [];
    private readonly Dictionary<TirInstruction, int> _placeOf = [];

    /// <summary>The places of values another block takes: no other value has them.</summary>
    private readonly HashSet<int> _kept = [];

    /// <summary>The slots whose address goes somewhere: to a call, into memory, into a number.</summary>
    private readonly HashSet<TirSlot> _shared = [];

    public LlvmMemoryValues(TirFunction function, LlvmTypes types)
    {
        var instructions = function.Blocks.SelectMany(block => block.Instructions);
        IsUsed = types.IsInMemory(function.ReturnType) || function.Parameters.Any(parameter => types.IsInMemory(parameter.Type))
            || instructions.Any(instruction => instruction is not TirZero && types.IsInMemory(instruction.Type));
        if (!instructions.Any(instruction => types.IsInMemory(instruction.Type)))
        {
            return;
        }

        foreach (var instruction in instructions)
        {
            foreach (var operand in instruction.Operands)
            {
                if (SlotOf(operand) is { } slot && !(instruction switch
                {
                    TirFieldAddress or TirPointerLoad => true,
                    TirElementAddress element => element.Address == operand,
                    TirPointerStore store => store.Address == operand && store.Value != operand,
                    _ => false,
                }))
                {
                    _shared.Add(slot);
                }
            }
        }

        var uses = instructions.SelectMany(instruction => instruction.Operands).OfType<TirInstruction>()
            .Where(value => types.IsInMemory(value.Type)).CountBy(value => value).ToDictionary();
        var zeros = instructions.Where(instruction => instruction is TirCall or TirCallIndirect)
            .SelectMany(call => call.Operands).OfType<TirZero>().ToHashSet();
        foreach (var block in function.Blocks)
        {
            // the values of the block that have a place, each with its last use: the end, for one another block takes too
            var alive = new List<(int Place, int Last)>();
            for (var i = 0; i < block.Instructions.Count; i++)
            {
                var instruction = block.Instructions[i];
                if (!types.IsInMemory(instruction.Type))
                {
                    continue;
                }

                if (uses.GetValueOrDefault(instruction) == 1 && TakenNext(block.Instructions, i))
                {
                    _direct.Add(instruction);
                }
                else if (instruction is not TirZero zero || zeros.Contains(zero))
                {
                    // a call writes its result while it reads its arguments, so what this instruction takes is alive still
                    alive.RemoveAll(value => value.Last < i);
                    var inBlock = block.Instructions.Skip(i + 1).Count(user => user.Operands.Contains(instruction));
                    var isLocal = inBlock == function.Blocks.SelectMany(other => other.Instructions)
                        .Count(user => user.Operands.Contains(instruction));
                    var place = isLocal
                        ? Enumerable.Range(0, _places.Count).FirstOrDefault(free => _places[free] == instruction.Type
                            && !_kept.Contains(free) && alive.All(value => value.Place != free), -1)
                        : -1;
                    if (place < 0)
                    {
                        place = _places.Count;
                        _places.Add(instruction.Type);
                    }

                    if (!isLocal)
                    {
                        _kept.Add(place);
                    }

                    _placeOf.Add(instruction, place);
                    alive.Add((place, block.Instructions.ToList().FindLastIndex(user => user.Operands.Contains(instruction))));
                }
            }
        }
    }

    /// <summary>
    /// True for a function that has such a value to copy: that loads one, takes one, returns one or gets one from a call. The
    /// zero of a new array is none: it is written where the array is.
    /// </summary>
    public bool IsUsed { get; }

    /// <summary>The types of the places in the frame.</summary>
    public IReadOnlyList<TirType> Places => _places;

    /// <summary>The place of <paramref name="instruction"/>'s value, as an index of <see cref="Places"/>; null for one without.</summary>
    public int? PlaceOf(TirValue instruction) =>
        instruction is TirInstruction value && _placeOf.TryGetValue(value, out var place) ? place : null;

    /// <summary>True for a load whose bytes go from where they are straight to the write that takes them.</summary>
    public bool IsDirect(TirValue value) => value is TirInstruction instruction && _direct.Contains(instruction);

    /// <summary>
    /// True for memory that others than this function can reach, as far as it can tell: all but its own slots whose address goes
    /// nowhere, and constant data, which nobody writes.
    /// </summary>
    public bool IsShared(TirValue address) => address switch
    {
        TirSlotAddress slot => IsShared(slot.Slot),
        TirFieldAddress field => IsShared(field.Address),
        TirElementAddress element => IsShared(element.Address),
        TirGlobalAddress global => !global.Global.IsConstant,
        _ => true,
    };

    /// <summary>True for a slot whose address goes somewhere.</summary>
    public bool IsShared(TirSlot slot) => _shared.Contains(slot);

    /// <summary>The slot <paramref name="address"/> is in, by itself, a field or an element; null for any other address.</summary>
    private static TirSlot? SlotOf(TirValue address) => address switch
    {
        TirSlotAddress slot => slot.Slot,
        TirFieldAddress field => SlotOf(field.Address),
        TirElementAddress element => SlotOf(element.Address),
        _ => null,
    };

    /// <summary>
    /// True when instruction <paramref name="load"/> is a load, and a store or a return takes its value with nothing in between
    /// that writes to memory, calls or may stop the program.
    /// </summary>
    private static bool TakenNext(IReadOnlyList<TirInstruction> instructions, int load)
    {
        if (instructions[load] is not (TirLoad or TirPointerLoad { IsVolatile: false }))
        {
            return false;
        }

        for (var i = load + 1; i < instructions.Count; i++)
        {
            switch (instructions[i])
            {
                case TirStore store:
                    return store.Value == instructions[load];

                case TirPointerStore store:
                    return store.Value == instructions[load] && !store.IsVolatile;

                case TirReturn result:
                    return result.Value == instructions[load];

                case TirConst or TirZero or TirSizeOf or TirSlotAddress or TirGlobalAddress or TirFieldAddress
                    or TirElementAddress or TirPtrToInt or TirIntToPtr or TirTypeAddress or TirFunctionAddress or TirBinary
                    or TirCompare or TirConvert:
                    break;

                default:
                    return false;
            }
        }

        return false;
    }
}
