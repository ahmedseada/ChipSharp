using ChipSharp.Ir;

namespace ChipSharp.Backend.C;

/// <summary>
/// Where the C of a function copies a struct or an array (TIR's aggregate values): the values written straight where they
/// go (<see cref="Forwarded"/>), the zeros made in place (<see cref="IsMadeInPlace"/>), and what the others take of the
/// stack (<see cref="StackBytes"/>). A value of its own is a temporary of the C, a second copy: SDCC gives it a place in
/// the frame (or, on a Padauk, in RAM of its own), as big as the slot it is on its way to, so a zero of a big array would
/// take the array's room twice, and a program that clears its arrays needs no copy at all.
/// </summary>
internal sealed class CCopies
{
    /// <summary>
    /// The bytes from which a struct or an array counts as large. On the STM8 a zero of 16 bytes made in place takes 9
    /// bytes of code (and <see cref="CNeeds.Clear"/> 13, once), an initializer 2 bytes for every byte it clears. A smaller
    /// value (a span has 6 bytes) is among those the margin of the stack checks takes.
    /// </summary>
    public const long Large = 16;

    private readonly CTypes _types;
    private readonly bool _returnsThroughPointer;

    /// <summary>Where each instruction is in its block.</summary>
    private readonly Dictionary<TirInstruction, int> _positions = [];
    private readonly HashSet<TirZero> _madeInPlace = [];

    /// <param name="function">The function.</param>
    /// <param name="types">The C types.</param>
    /// <param name="liveness">The function's written instructions.</param>
    /// <param name="returnsThroughPointer">Whether it gives its result through a pointer (<see cref="CFunctionWriter.ResultName"/>).</param>
    /// <param name="clearsInPlace">Whether a large zero is made where it goes (<see cref="CNeeds.Clear"/>).</param>
    public CCopies(TirFunction function, CTypes types, CLiveness liveness, bool returnsThroughPointer, bool clearsInPlace)
    {
        _types = types;
        Liveness = liveness;
        _returnsThroughPointer = returnsThroughPointer;
        ClearsInPlace = clearsInPlace;
        foreach (var block in function.Blocks)
        {
            for (var i = 0; i < block.Instructions.Count; i++)
            {
                _positions[block.Instructions[i]] = i;
            }

            foreach (var zero in block.Instructions.OfType<TirZero>())
            {
                if (clearsInPlace && IsLarge(zero.Type) && liveness.Live.Contains(zero) && OnlyMakesMemoryZero(zero))
                {
                    _madeInPlace.Add(zero);
                }
            }
        }
    }

    /// <summary>The function's written instructions.</summary>
    public CLiveness Liveness { get; }

    /// <summary>Whether a large zero, a slot's at the start too, is made where it goes.</summary>
    public bool ClearsInPlace { get; }

    /// <summary>True for a struct or an array of <see cref="Large"/> bytes or more.</summary>
    public bool IsLarge(TirType type) => IsLarge(type, _types);

    /// <inheritdoc cref="IsLarge(TirType)"/>
    public static bool IsLarge(TirType type, CTypes types) => type.IsAggregate && types.Layout.SizeOf(type) >= Large;

    /// <summary>
    /// True for a large zero (a new array's, a <c>stackalloc</c>'s, C#'s <c>default</c>) that only makes slots and memory
    /// zero: each store of it clears the bytes where they are, and it is no value of its own.
    /// </summary>
    public bool IsMadeInPlace(TirValue value) => value is TirZero zero && _madeInPlace.Contains(zero);

    /// <summary>The instruction right after <paramref name="instruction"/> in its block.</summary>
    public TirInstruction Next(TirInstruction instruction) => instruction.Block!.Instructions[_positions[instruction] + 1];

    /// <summary>
    /// The most bytes of the stack the large copies take at one time: in each block (whose variables share their room with
    /// the other blocks', as C's scopes let SDCC do it), the temporaries of all its large values, and, where a call's
    /// arguments go on the stack (<paramref name="pushesArguments"/>), those of the call that takes the most by value.
    /// </summary>
    public long StackBytes(bool pushesArguments)
    {
        var most = 0L;
        foreach (var block in Liveness.Blocks)
        {
            var (temporaries, arguments) = (0L, 0L);
            foreach (var instruction in block.Instructions.Where(Liveness.Live.Contains))
            {
                if (IsLarge(instruction.Type) && instruction switch
                    {
                        TirZero => !IsMadeInPlace(instruction),
                        TirPointerLoad { IsVolatile: true } => true,
                        _ => !Forwarded(instruction),
                    })
                {
                    temporaries += _types.Layout.SizeOf(instruction.Type);
                }

                if (pushesArguments && instruction is TirCall or TirCallIndirect)
                {
                    var passed = instruction is TirCall call ? call.Arguments : ((TirCallIndirect)instruction).Arguments;
                    arguments = Math.Max(arguments, passed.Where(argument => IsLarge(argument.Type))
                        .Sum(argument => _types.Layout.SizeOf(argument.Type)));
                }
            }

            most = Math.Max(most, temporaries + arguments);
        }

        return most;
    }

    /// <summary>Whether every written use of <paramref name="zero"/> stores it, or returns it through a pointer.</summary>
    private bool OnlyMakesMemoryZero(TirZero zero) => zero.Block!.Instructions.Skip(_positions[zero] + 1)
        .Where(user => Liveness.Live.Contains(user) && user.Operands.Contains(zero))
        .All(user => user switch
        {
            // a volatile one stays an assignment: what a try block's handler reads after setjmp's way back
            TirStore store => !store.Slot.IsVolatile,
            TirPointerStore store => !store.IsVolatile,
            TirReturn => _returnsThroughPointer,
            _ => false,
        });

    /// <summary>
    /// True for a struct or array value (a slot's, memory's, a call's) that only the instruction right after it uses, to
    /// store or return, or a slot's that a call later in the block takes as an argument, with nothing in between that
    /// writes memory or calls: it is written there, <c>s_temp = s_p;</c>, <c>Program_Sum(s_span)</c>,
    /// rather than copied into a temporary first, which SDCC keeps in RAM of its own (scarce on a Padauk; on an STM8 a
    /// frame its 8-bit offsets do not reach). Nothing runs between them that could change what it reads.
    /// </summary>
    public bool Forwarded(TirInstruction instruction)
    {
        if (!instruction.Type.IsAggregate || Liveness.Uses.GetValueOrDefault(instruction) != 1)
        {
            return false;
        }

        var instructions = instruction.Block!.Instructions;
        var at = _positions[instruction];
        if (at + 1 < instructions.Count && instructions[at + 1] switch
            {
                TirStore store => store.Value == instruction,
                // memory to memory: C's struct assignment wants the two not to overlap but exactly, which a temporary keeps
                TirPointerStore store => store.Value == instruction && !store.IsUnaligned && instruction is not TirPointerLoad,
                // return f(...) of a struct: the call writes it where this function's caller wants it (see ResultName)
                TirReturn ret => ret.Value == instruction && (instruction is not (TirCall or TirCallIndirect)
                    || _returnsThroughPointer),
                _ => false,
            })
        {
            return true;
        }

        // a slot's alone: SDCC 4.6 passes *(struct S *)p as an argument wrong on the STM8 (the struct of other bytes)
        if (instruction is not TirLoad)
        {
            return false;
        }

        for (var i = at + 1; i < instructions.Count; i++)
        {
            var next = instructions[i];
            if (next.Operands.Contains(instruction))
            {
                return next is TirCall or TirCallIndirect;
            }

            if (!Reads(next))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>True for an instruction that only computes a value: it writes no memory and calls nothing.</summary>
    public static bool Reads(TirInstruction instruction) => instruction is TirConst or TirZero or TirSizeOf
        or TirSlotAddress or TirGlobalAddress or TirTypeAddress or TirFunctionAddress or TirFieldAddress
        or TirElementAddress or TirArrayData or TirArrayObject or TirConvert or TirBinary or TirCompare or TirLoad
        or TirPointerLoad { IsVolatile: false } or TirPtrToInt or TirIntToPtr or TirArrayLength or TirTypeOf;
}
