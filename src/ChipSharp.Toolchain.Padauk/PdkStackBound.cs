using ChipSharp.Abstractions;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>
/// How deep a linked Padauk program's stack can go, found from its words before it runs (docs/contributing/padauk-backend.md,
/// "What own refuses, for now"). Without recursion, the stack holds only what the code itself pushes: a call's return
/// address (2 bytes), <c>push af</c>'s A and flags (2 bytes), the room a caller makes for a reentrant runtime function's
/// arguments by moving sp, and the interrupt's return address and what its code saves. So its deepest point is known:
/// <list type="bullet">
/// <item><see cref="Main"/>: the deepest the code from word 0 (the start-up, then Main) takes it, from the stack's start,
/// which the start-up writes to sp first.</item>
/// <item><see cref="Interrupt"/>: the interrupt's own (2 bytes the core pushes, then the code from word 0x10 to its
/// <c>reti</c>), on top of any point of Main's, since an interrupt may come anywhere while interrupts are on; 0 when word
/// 0x10 is a lone <c>reti</c> (no interrupt code).</item>
/// </list>
/// The walk follows every path of each function: goto, both ways of a skip instruction, a <c>pcadd</c>'s table (the
/// goto or ret k words after it), into each call (each function once, its depth from its entry), and a ret over one
/// pushed pair right after <c>idxm p, a</c> as the table read's jump into a ret k that returns from the function. It
/// assumes what holds of every table today: a pcadd's entries that are not goto or ret k words take no stack (the
/// Registers tables' <c>mov a, p</c>, <c>mov.io k, a</c>, <c>ret</c>: PadaukBackendParityTests checks their shape),
/// interrupts do not nest (an <c>Interrupts.Restore</c> inside an [Interrupt] method would let them), and a program does
/// not move its own stack pointer (Registers.Write of sp's address). It tracks what A holds
/// as far as sp needs it (a constant, or sp plus a constant: <c>mov a, sp</c>, <c>add a, #k</c>, <c>mov sp, a</c>, the
/// way a caller moves sp around a call). It refuses, rather than guess: a function that calls itself (the check refuses
/// recursion before), a loop that grows the stack, a function that returns with the stack not as it found it, sp written
/// from a value it cannot follow, and a jump into a word that is not code.
/// </summary>
public sealed class PdkStackBound
{
    /// <summary>The I/O address of sp on every core (free-pdk's instruction set tables: SP at 0x02).</summary>
    public const int SpAddress = 0x02;

    private readonly PdkCore _core;
    private readonly IReadOnlyList<ushort?> _image;
    private readonly int _reservedFrom;
    private readonly Dictionary<int, int> _depths = [];
    private readonly HashSet<int> _walking = [];

    private PdkStackBound(PdkCore core, IReadOnlyList<ushort?> image, int reservedFrom)
    {
        _core = core;
        _image = image;
        _reservedFrom = reservedFrom;
    }

    /// <summary>The deepest the code from word 0 takes the stack, in bytes from its start.</summary>
    public int Main { get; private set; }

    /// <summary>The interrupt's own depth: its return address and its code's, in bytes; 0 with no interrupt code.</summary>
    public int Interrupt { get; private set; }

    /// <summary>The stack's bound: <see cref="Main"/> and <see cref="Interrupt"/> on top of it.</summary>
    public int Total => Main + Interrupt;

    /// <summary>
    /// The bound of the program whose words are <paramref name="image"/> (word n at index n; null where none).
    /// <paramref name="reservedFrom"/>: the first of the chip's own words at the end of its program memory (the target's
    /// program words; null: none), where a call finds a <c>ret k</c> the factory or the programmer wrote there, a
    /// calibration value the program reads (free-pdk, "Reserved Area Last 8 Words Of Codemem"): such a call takes only its
    /// return address.
    /// </summary>
    /// <exception cref="ChipSharpException">The stack cannot be bounded (see <see cref="PdkStackBound"/>).</exception>
    public static PdkStackBound Of(PdkCore core, IReadOnlyList<ushort?> image, int? reservedFrom = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(image);
        var bound = new PdkStackBound(core, image, reservedFrom ?? int.MaxValue);
        if (image.Count > 0 && image[0] is not null)
        {
            bound.Main = bound.Walk(0, isStart: true);
        }

        if (image.Count > PdkLinker.InterruptVector && image[PdkLinker.InterruptVector] is { } vector
            && core.Decode(vector).Op != PdkOp.Reti)
        {
            bound.Interrupt = 2 + bound.Walk(PdkLinker.InterruptVector, isStart: false);
        }

        return bound;
    }

    /// <summary>What A holds, as far as sp needs it.</summary>
    private readonly record struct Accumulator(AccumulatorKind Kind, int Value)
    {
        public static Accumulator Unknown => new(AccumulatorKind.Unknown, 0);
    }

    private enum AccumulatorKind : byte
    {
        Unknown,
        Constant,

        /// <summary>sp as it was at the function's entry, plus <see cref="Accumulator.Value"/>.</summary>
        StackOffset,
    }

    /// <summary>
    /// The deepest the function at <paramref name="entry"/> takes the stack, in bytes past where it was at its entry (its
    /// caller's call adds the 2 bytes of the return address). <paramref name="isStart"/>: the code from word 0, where a
    /// constant written to sp is the stack's start (the start-up's), which sets the depth to 0.
    /// </summary>
    private int Walk(int entry, bool isStart)
    {
        if (_depths.TryGetValue(entry, out var known))
        {
            return known;
        }

        if (!_walking.Add(entry))
        {
            throw Error($"the function at word 0x{entry:x3} calls itself, through others or not");
        }

        var deepest = 0;
        var seen = new Dictionary<int, (int Depth, Accumulator A)>();
        var work = new Stack<(int Pc, int Depth, Accumulator A)>();
        work.Push((entry, 0, Accumulator.Unknown));
        while (work.Count > 0)
        {
            var (pc, depth, a) = work.Pop();
            if (seen.TryGetValue(pc, out var before))
            {
                if (before.Depth != depth)
                {
                    throw Error($"the stack is {before.Depth} bytes deep at word 0x{pc:x3} on one way there and {depth} on " +
                        "another: a loop that grows the stack, or ways that leave it unlike");
                }

                if (before.A == a || before.A.Kind == AccumulatorKind.Unknown)
                {
                    continue;
                }

                a = Accumulator.Unknown; // two ways with A unlike: what A holds there is not known
            }

            seen[pc] = (depth, a);
            deepest = Math.Max(deepest, depth);
            var instruction = Decode(pc);
            switch (instruction.Op)
            {
                case PdkOp.Ret when depth == 2 && !isStart && pc > 0 && _image[pc - 1] is { } previous
                    && _core.Decode(previous) is { Op: PdkOp.IdxmMA, Operand: 0 }:
                    // a ret over one pushed pair, after idxm p, a: the jump into program memory a table read makes (the
                    // word's address pushed as if a call's, its high byte written below sp through p: padauk_console.s's
                    // _padauk_console_read, the code generator's cs_gread), to a ret k, which returns from this function
                    // to its caller with the byte in A
                    continue;
                case PdkOp.Ret or PdkOp.RetK or PdkOp.Reti:
                    if (depth != 0 && !isStart)
                    {
                        throw Error($"the function at word 0x{entry:x3} returns at word 0x{pc:x3} with the stack {depth} " +
                            "bytes away from where it found it");
                    }

                    continue;
                case PdkOp.Reset:
                    continue;
                case PdkOp.Goto:
                    work.Push((instruction.Operand, depth, a));
                    continue;
                case PdkOp.Call:
                    // a call of the chip's own words (a calibration value's ret k) takes its return address alone
                    var callee = instruction.Operand >= _reservedFrom
                        && (instruction.Operand >= _image.Count || _image[instruction.Operand] is null)
                            ? 0
                            : Walk(instruction.Operand, isStart: false);
                    deepest = Math.Max(deepest, depth + 2 + callee);
                    work.Push((pc + 1, depth, Accumulator.Unknown)); // the callee may change A
                    continue;
                case PdkOp.PcaddA:
                    // a table: the goto and ret k words after it, each one the jump may land on
                    work.Push((pc + 1, depth, Accumulator.Unknown));
                    for (var next = pc + 1; next < _image.Count && _image[next] is { } word
                        && _core.Decode(word).Op is PdkOp.Goto or PdkOp.RetK; next++)
                    {
                        work.Push((next, depth, Accumulator.Unknown));
                    }

                    continue;
                case PdkOp.Pushaf:
                    work.Push((pc + 1, depth + 2, a));
                    continue;
                case PdkOp.Popaf:
                    work.Push((pc + 1, depth - 2, Accumulator.Unknown));
                    continue;
                case PdkOp.XorIoA or PdkOp.Set0Io or PdkOp.Set1Io or PdkOp.SwapcIo when instruction.Operand == SpAddress:
                    throw Error($"word 0x{pc:x3} changes sp's bits, which the bound cannot follow");
                case PdkOp.MovIoA when instruction.Operand == SpAddress:
                    depth = a.Kind switch
                    {
                        AccumulatorKind.StackOffset => a.Value,
                        AccumulatorKind.Constant when isStart => 0,
                        _ => throw Error($"word 0x{pc:x3} writes sp from a value the bound cannot follow"),
                    };
                    work.Push((pc + 1, depth, a));
                    continue;
            }

            var after = Next(instruction, a, depth);
            work.Push((pc + 1, depth, after));
            if (IsSkip(instruction.Op))
            {
                work.Push((pc + 2, depth, after));
            }
        }

        _walking.Remove(entry);
        _depths[entry] = deepest;
        return deepest;
    }

    private PdkInstruction Decode(int pc)
    {
        if (pc >= _image.Count || _image[pc] is not { } word)
        {
            throw Error($"the code reaches word 0x{pc:x3}, where the program has nothing");
        }

        var instruction = _core.Decode(word);
        return instruction.Op == PdkOp.Unknown
            ? throw Error($"word 0x{pc:x3} (0x{word:x4}) is no instruction of the PDK{_core.Number}")
            : instruction;
    }

    /// <summary>What A holds after <paramref name="instruction"/>, as far as sp needs it.</summary>
    private static Accumulator Next(PdkInstruction instruction, Accumulator a, int depth) => instruction.Op switch
    {
        PdkOp.MovAK => new(AccumulatorKind.Constant, instruction.Operand),
        PdkOp.MovAIo when instruction.Operand == SpAddress => new(AccumulatorKind.StackOffset, depth),
        PdkOp.AddAK or PdkOp.SubAK => a.Kind switch
        {
            AccumulatorKind.Constant => new(AccumulatorKind.Constant,
                (a.Value + (instruction.Op == PdkOp.AddAK ? instruction.Operand : -instruction.Operand)) & 0xFF),
            // sp plus a constant: the constant as a signed byte (add a, #-5 is add a, #0xFB)
            AccumulatorKind.StackOffset => new(AccumulatorKind.StackOffset,
                a.Value + (instruction.Op == PdkOp.AddAK ? (sbyte)instruction.Operand : -(sbyte)instruction.Operand)),
            _ => Accumulator.Unknown,
        },
        _ when KeepsA(instruction.Op) => a,
        _ => Accumulator.Unknown,
    };

    /// <summary>The instructions that leave A as it was (a store, a change of a RAM byte or an I/O register, a test).</summary>
    private static bool KeepsA(PdkOp op) => op is PdkOp.Nop or PdkOp.Wdreset or PdkOp.Engint or PdkOp.Disgint
        or PdkOp.Stopsys or PdkOp.Stopexe or PdkOp.Stt16 or PdkOp.Ldt16 or PdkOp.IdxmMA or PdkOp.MovIoA or PdkOp.XorIoA
        or PdkOp.SwapcIo or PdkOp.MovMA or PdkOp.AddMA or PdkOp.SubMA or PdkOp.AddcMA or PdkOp.SubcMA or PdkOp.AndMA
        or PdkOp.OrMA or PdkOp.XorMA or PdkOp.AddcM or PdkOp.SubcM or PdkOp.IzsnM or PdkOp.DzsnM or PdkOp.IncM
        or PdkOp.DecM or PdkOp.ClearM or PdkOp.NotM or PdkOp.NegM or PdkOp.SrM or PdkOp.SlM or PdkOp.SrcM or PdkOp.SlcM
        or PdkOp.CeqsnAM or PdkOp.CneqsnAM or PdkOp.CeqsnAK or PdkOp.CneqsnAK or PdkOp.T0snIo or PdkOp.T1snIo
        or PdkOp.Set0Io or PdkOp.Set1Io or PdkOp.T0snM or PdkOp.T1snM or PdkOp.Set0M or PdkOp.Set1M or PdkOp.CompAM
        or PdkOp.CompMA or PdkOp.NaddMA or PdkOp.NmovMA or PdkOp.SwapM;

    /// <summary>The instructions that skip the next word when their test holds.</summary>
    private static bool IsSkip(PdkOp op) => op is PdkOp.IzsnA or PdkOp.DzsnA or PdkOp.IzsnM or PdkOp.DzsnM
        or PdkOp.CeqsnAM or PdkOp.CneqsnAM or PdkOp.CeqsnAK or PdkOp.CneqsnAK or PdkOp.T0snIo or PdkOp.T1snIo
        or PdkOp.T0snM or PdkOp.T1snM;

    private static ChipSharpException Error(string what) =>
        new($"The stack's depth cannot be bounded: {what}. ChipSharp's own back end builds a program only with its stack's " +
            $"depth known; build it through C and SDCC, whose stack check runs as it goes: {PadaukBackends.Option} " +
            $"{PadaukBackends.Sdcc}.");
}
