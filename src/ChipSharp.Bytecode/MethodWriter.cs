using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Bytecode;

/// <summary>
/// A method as <see cref="MethodWriter"/> wrote it: its instructions (not yet encoded, so that <see cref="Inliner"/> can
/// work on them) and what the method table says of it.
/// </summary>
internal sealed class WrittenMethod
{
    public required TirFunction Function { get; init; }

    public required List<Ins> Code { get; set; }

    public required int ParameterCells { get; init; }

    public required int FrameCells { get; init; }

    public required int MaxStack { get; set; }

    public required int ReturnCells { get; init; }
}

/// <summary>
/// Writes one defined function as stack code. Its frame: the parameters' cells, then each slot's (one or two cells for a
/// number or an address, as many as hold it for a struct, 8-byte aligned when it needs it), then the temporaries. A slot
/// whose address is taken and that is narrower than a cell (bool, i8, i16, a 2-byte nint or ptr) is read and written
/// through its address, at its width, so that the program's own stores through the address and the slot's agree.
/// <para>
/// <b>Each block</b> is written in TIR's order, without moving anything that reads or writes memory. A value used once,
/// right where the stack has it, stays on the stack; one used two or three times there is copied with DUP; a constant,
/// a parameter, an address, or a slot not written before the use is made again where it is used; any other value goes
/// to a temporary of the frame (a cell freed after its last use). A store whose address TIR makes after its value takes
/// the address on top (STR_), a commutative operation or a comparison takes its operands either way; a compare that only
/// a branch uses becomes a compare-and-branch.
/// </para>
/// </summary>
internal sealed class MethodWriter
{
    private readonly EmitContext _context;
    private readonly TirFunction _function;
    private readonly List<Ins> _code = [];
    private readonly Dictionary<TirSlot, SlotHome> _slots = [];
    private readonly int[] _parameterCell;
    private readonly int _parameterCells;
    private readonly HashSet<TirSlot> _addressTaken;
    private readonly List<(int Cell, int Cells)> _freeTemps = [];
    private int _frameCells;
    private int _depth;
    private int _maxDepth;

    // the block being written
    private Dictionary<TirValue, Category> _category = [];
    private Dictionary<TirValue, int> _uses = [];
    private Dictionary<TirValue, int> _temps = [];
    private Dictionary<TirValue, int> _lastUse = [];
    private HashSet<TirValue> _rematerialized = [];

    public MethodWriter(EmitContext context, TirFunction function)
    {
        _context = context;
        _function = function;
        _parameterCell = new int[function.Parameters.Count];
        foreach (var parameter in function.Parameters)
        {
            _parameterCell[parameter.Index] = _parameterCells;
            _parameterCells += context.CellsOf(parameter.Type);
        }

        _frameCells = _parameterCells;
        _addressTaken = [.. function.Blocks.SelectMany(b => b.Instructions).OfType<TirSlotAddress>().Select(a => a.Slot)];
        var used = function.Blocks.SelectMany(b => b.Instructions).Select(i => i switch
        {
            TirLoad load => load.Slot,
            TirStore store => store.Slot,
            TirSlotAddress address => address.Slot,
            _ => null,
        }).Where(slot => slot is not null).ToHashSet();
        var aliases = ParameterCopies(function);
        foreach (var slot in function.Slots.Where(used.Contains))
        {
            var cells = context.CellsOf(slot.Type);
            if (aliases.TryGetValue(slot!, out var parameter))
            {
                _slots[slot!] = new SlotHome(_parameterCell[parameter.Index], cells, Narrow: false);
                continue;
            }

            var narrow = _addressTaken.Contains(slot!) && context.RepOf(slot!.Type) == Rep.W && context.Layout.SizeOf(slot.Type) < 4;
            if (context.Layout.AlignmentOf(slot!.Type) >= 8 && _frameCells % 2 != 0)
            {
                _frameCells++;
            }

            _slots[slot] = new SlotHome(_frameCells, cells, narrow);
            _frameCells += cells;
        }

        PropagateCopies();
    }

    /// <summary>
    /// A load of a slot that holds, in its block, a copy of another slot or of a parameter (C# copies an array or a
    /// struct into a local of its own before it uses it) reads that one instead; a slot no load reads any more is never
    /// written. Only slots whose address is not taken take part: nothing else can write them.
    /// </summary>
    private void PropagateCopies()
    {
        bool Plain(TirSlot slot) => !_addressTaken.Contains(slot) && _slots.TryGetValue(slot, out var home) && !home.Narrow;

        foreach (var block in _function.Blocks)
        {
            var copies = new Dictionary<TirSlot, object>();
            var position = new Dictionary<TirInstruction, int>();
            for (var i = 0; i < block.Instructions.Count; i++)
            {
                var instruction = block.Instructions[i];
                position[instruction] = i;
                switch (instruction)
                {
                    case TirLoad load when Plain(load.Slot) && copies.TryGetValue(load.Slot, out var source):
                        _loadSource[load] = source;
                        break;

                    case TirStore store:
                    {
                        foreach (var stale in copies.Where(c => c.Key == store.Slot || Equals(c.Value, store.Slot)).ToList())
                        {
                            copies.Remove(stale.Key);
                        }

                        object? copied = store.Value switch
                        {
                            TirParameter parameter => parameter,
                            TirLoad load when load.Block == block && Plain(load.Slot) =>
                                _loadSource.TryGetValue(load, out var further) ? further : load.Slot,
                            _ => null,
                        };
                        if (copied is TirSlot from && (from == store.Slot || Written(block, from, position[(TirLoad)store.Value], i)))
                        {
                            copied = null;
                        }

                        if (copied is not null && Plain(store.Slot))
                        {
                            copies[store.Slot] = copied;
                        }

                        break;
                    }
                }
            }
        }

        var read = _function.Blocks.SelectMany(b => b.Instructions).OfType<TirLoad>()
            .Where(load => !_loadSource.ContainsKey(load)).Select(load => load.Slot).ToHashSet();
        foreach (var store in _function.Blocks.SelectMany(b => b.Instructions).OfType<TirStore>())
        {
            if (Plain(store.Slot) && !read.Contains(store.Slot))
            {
                _copies.Add(store);
            }
        }
    }

    /// <summary>What a load of a slot holding a copy reads instead: the slot or the parameter copied.</summary>
    private readonly Dictionary<TirLoad, object> _loadSource = [];

    /// <summary>The stores that copy a parameter into the slot that is the parameter itself (see <see cref="ParameterCopies"/>).</summary>
    private readonly HashSet<TirInstruction> _copies = [];

    /// <summary>
    /// The slots that only hold a copy of a parameter, made when the method starts (C# copies a struct parameter to take
    /// its address): the parameter's own cells, with no copy, when nothing else reads the parameter, nothing else writes
    /// the slot, and nothing jumps back to the start. A slot narrower than a cell whose address is taken, or that needs an
    /// 8-byte alignment its parameter's cell has not, keeps a copy.
    /// </summary>
    private Dictionary<TirSlot, TirParameter> ParameterCopies(TirFunction function)
    {
        var aliases = new Dictionary<TirSlot, TirParameter>();
        var entry = function.EntryBlock;
        if (entry is null || function.Blocks.Any(b => b.Terminator?.Targets.Contains(entry) == true))
        {
            return aliases;
        }

        var instructions = function.Blocks.SelectMany(b => b.Instructions).ToList();
        var stores = instructions.OfType<TirStore>().GroupBy(s => s.Slot).ToDictionary(g => g.Key, g => g.Count());
        var uses = new Dictionary<TirParameter, int>();
        foreach (var operand in instructions.SelectMany(i => i.Operands).OfType<TirParameter>())
        {
            uses[operand] = uses.GetValueOrDefault(operand) + 1;
        }

        var seen = new HashSet<TirSlot>();
        foreach (var instruction in entry.Instructions)
        {
            if (instruction is TirStore { Value: TirParameter parameter } store && !seen.Contains(store.Slot)
                && stores[store.Slot] == 1 && uses[parameter] == 1 && !aliases.ContainsValue(parameter)
                && !(_addressTaken.Contains(store.Slot) && _context.RepOf(store.Slot.Type) == Rep.W
                    && _context.Layout.SizeOf(store.Slot.Type) < 4)
                && (_context.Layout.AlignmentOf(store.Slot.Type) < 8 || _parameterCell[parameter.Index] % 2 == 0))
            {
                aliases[store.Slot] = parameter;
                _copies.Add(store);
            }

            switch (instruction)
            {
                case TirLoad load:
                    seen.Add(load.Slot);
                    break;
                case TirSlotAddress address:
                    seen.Add(address.Slot);
                    break;
                case TirStore written:
                    seen.Add(written.Slot);
                    break;
            }
        }

        return aliases;
    }

    private int PointerSize => _context.PointerSize;

    private int PointerCells => PointerSize == 8 ? 2 : 1;

    public WrittenMethod Write()
    {
        var blocks = ReachableBlocks();
        for (var i = 0; i < blocks.Count; i++)
        {
            _code.Add(new Ins { Kind = InsKind.Label, Target = blocks[i] });
            WriteBlock(blocks[i], i + 1 < blocks.Count ? blocks[i + 1] : null);
        }

        return new WrittenMethod
        {
            Function = _function, Code = CodeEncoder.Peephole(_code, PointerSize), ParameterCells = _parameterCells,
            FrameCells = _frameCells, MaxStack = _maxDepth, ReturnCells = _context.CellsOf(_function.ReturnType),
        };
    }

    /// <summary>
    /// The blocks the method reaches, in the function's order: a branch on a constant goes one way only, and the code of
    /// the other way is not written (<see cref="TirConstantBranches"/>), as the C code generator leaves it out.
    /// </summary>
    private List<TirBlock> ReachableBlocks()
    {
        var reached = TirConstantBranches.ReachableBlocks(_function);
        return [.. _function.Blocks.Where(reached.Contains)];
    }

    // ---- one block ----

    private enum Category
    {
        /// <summary>Kept on the stack where it is made, copied with DUP for each use but the last.</summary>
        Stack,

        /// <summary>Stored in a temporary when it is made, loaded at each use.</summary>
        Spill,

        /// <summary>Made again at each use (constants, parameters, addresses, slots not written in between).</summary>
        Remat,
    }

    /// <summary>One instruction to write: the values it takes from the stack, in order, and how it is written.</summary>
    private sealed class Node
    {
        public required TirInstruction Instruction { get; init; }

        public required TirValue[] Operands { get; init; }

        /// <summary>The operands may be taken the other way round (two operands: the reversed form).</summary>
        public bool Reversible { get; init; }

        /// <summary>A nullcheck: the value it looks at, which stays.</summary>
        public TirValue? Peek { get; init; }

        /// <summary>The conversion each operand needs once it is pushed (unsigned operations on i8 and i16).</summary>
        public Opcode[]?[]? Adapters { get; init; }

        /// <summary>The compare a branch takes the place of, or the value it tests for zero.</summary>
        public BranchForm? Branch { get; init; }

        public bool Reversed { get; set; }
    }

    private sealed record BranchForm(Opcode WhenTrue);

    private void WriteBlock(TirBlock block, TirBlock? next)
    {
        var needed = Needed(block, _copies);
        var nodes = Nodes(block, needed);
        _rematerialized = Rematerialized(block, needed, nodes);
        nodes.RemoveAll(node => _rematerialized.Contains(node.Instruction));

        // the uses of each value made in the block (a nullcheck's look is no use)
        _uses = [];
        _lastUse = [];
        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var operand in nodes[i].Operands)
            {
                _uses[operand] = _uses.GetValueOrDefault(operand) + 1;
                _lastUse[operand] = i;
            }

            if (nodes[i].Peek is { } peek)
            {
                _lastUse[peek] = Math.Max(_lastUse.GetValueOrDefault(peek), i);
            }
        }

        _category = [];
        foreach (var node in nodes)
        {
            if (node.Instruction.HasResult && !_rematerialized.Contains(node.Instruction))
            {
                var uses = _uses.GetValueOrDefault(node.Instruction);
                var rep = _context.RepOf(node.Instruction.Type);
                _category[node.Instruction] = uses == 0 ? Category.Spill
                    : rep == Rep.Agg && _context.CellsOf(node.Instruction.Type) > 2
                        ? (uses == 1 ? Category.Stack : Category.Spill)
                    : uses <= 3 ? Category.Stack : Category.Spill;
            }
        }

        foreach (var value in _rematerialized)
        {
            _category[value] = Category.Remat;
        }

        // an operand that needs a conversion and is not the last cannot wait on the stack
        foreach (var node in nodes.Where(n => n.Adapters is not null))
        {
            for (var i = 0; i < node.Operands.Length - 1; i++)
            {
                if (node.Adapters![i] is not null && Is(node.Operands[i], Category.Stack))
                {
                    _category[node.Operands[i]] = Category.Spill;
                }
            }
        }

        while (!Schedule(nodes))
        {
        }

        _temps = [];
        _freeTemps.Clear();
        _depth = 0;
        for (var i = 0; i < nodes.Count; i++)
        {
            WriteNode(nodes, i, next);
        }
    }

    private bool Is(TirValue value, Category category) =>
        value is TirInstruction && _category.TryGetValue(value, out var c) && c == category;

    /// <summary>
    /// Runs the block's stack as it would be, each node taking its stack operands from the top; when one cannot, those
    /// operands go to temporaries and it starts again (false).
    /// </summary>
    private bool Schedule(List<Node> nodes)
    {
        var stack = new List<TirValue>();
        foreach (var node in nodes)
        {
            if (node.Peek is { } peek && Is(peek, Category.Stack) && (stack.Count == 0 || stack[^1] != peek))
            {
                _category[peek] = Category.Spill;
                return false;
            }

            node.Reversed = false;
            if (!Fits(stack, node.Operands))
            {
                if (node.Reversible && Fits(stack, [node.Operands[1], node.Operands[0]]))
                {
                    node.Reversed = true;
                }
                else
                {
                    Demote(node.Operands);
                    return false;
                }
            }

            var taken = node.Operands.Count(operand => Is(operand, Category.Stack));
            stack.RemoveRange(stack.Count - taken, taken);
            if (node.Instruction.HasResult && Is(node.Instruction, Category.Stack))
            {
                for (var copy = 0; copy < _uses[node.Instruction]; copy++)
                {
                    stack.Add(node.Instruction);
                }
            }
        }

        return true;
    }

    /// <summary>True when the stack operands lead and are the top of the stack, in order.</summary>
    private bool Fits(List<TirValue> stack, TirValue[] operands)
    {
        var lead = 0;
        while (lead < operands.Length && Is(operands[lead], Category.Stack))
        {
            lead++;
        }

        for (var i = lead; i < operands.Length; i++)
        {
            if (Is(operands[i], Category.Stack))
            {
                return false;
            }
        }

        if (stack.Count < lead)
        {
            return false;
        }

        for (var i = 0; i < lead; i++)
        {
            if (stack[stack.Count - lead + i] != operands[i])
            {
                return false;
            }
        }

        return true;
    }

    private void Demote(TirValue[] operands)
    {
        foreach (var operand in operands.Where(o => Is(o, Category.Stack)))
        {
            _category[operand] = Category.Spill;
        }
    }

    /// <summary>The instructions whose work is needed: what writes, calls, checks or ends, and what those use.</summary>
    private static HashSet<TirInstruction> Needed(TirBlock block, HashSet<TirInstruction> copies)
    {
        var needed = new HashSet<TirInstruction>();
        for (var i = block.Instructions.Count - 1; i >= 0; i--)
        {
            var instruction = block.Instructions[i];
            if (copies.Contains(instruction))
            {
                continue;
            }

            if (needed.Contains(instruction) || !IsPure(instruction))
            {
                needed.Add(instruction);
                if (instruction is TirBranch branch && TirConstantBranches.Taken(branch) is not null)
                {
                    continue; // a jump: its condition is not computed
                }

                foreach (var operand in instruction.Operands.OfType<TirInstruction>())
                {
                    needed.Add(operand);
                }
            }
        }

        return needed;
    }

    private static bool IsPure(TirInstruction instruction) => instruction switch
    {
        TirPointerLoad load => !load.IsVolatile,
        TirConst or TirBinary or TirCompare or TirConvert or TirLoad or TirFieldAddress or TirElementAddress
            or TirSlotAddress or TirGlobalAddress or TirTypeAddress or TirFunctionAddress or TirSizeOf or TirZero
            or TirArrayLength or TirArrayData or TirArrayObject or TirTypeOf or TirPtrToInt or TirIntToPtr => true,
        _ => false,
    };

    /// <summary>The values made again at each use: cheap to make, and the same wherever they are made.</summary>
    private HashSet<TirValue> Rematerialized(TirBlock block, HashSet<TirInstruction> needed, List<Node> nodes)
    {
        var position = new Dictionary<TirInstruction, int>();
        for (var i = 0; i < block.Instructions.Count; i++)
        {
            position[block.Instructions[i]] = i;
        }

        var lastUse = new Dictionary<TirInstruction, int>();
        foreach (var node in nodes)
        {
            foreach (var operand in node.Operands.OfType<TirInstruction>().Append(node.Peek as TirInstruction))
            {
                if (operand is not null)
                {
                    lastUse[operand] = Math.Max(lastUse.GetValueOrDefault(operand), position[node.Instruction]);
                }
            }
        }

        var made = new HashSet<TirValue>();
        bool Cheap(TirValue value) => value switch
        {
            TirParameter => true,
            TirConst or TirSlotAddress or TirGlobalAddress or TirTypeAddress or TirFunctionAddress or TirSizeOf or TirZero => true,
            TirLoad load when _slots[load.Slot] is { Narrow: false } && !_addressTaken.Contains(load.Slot) =>
                (_loadSource.TryGetValue(load, out var source) ? source : load.Slot) is not TirSlot read
                || !Written(block, read, position[load], lastUse.GetValueOrDefault(load, position[load])),
            TirFieldAddress field => CheapBase(field.Address),
            TirArrayData data => CheapBase(data.Array),
            _ => false,
        };

        // a base that is the same wherever it is made, whatever runs in between
        static bool CheapBase(TirValue value) => value is TirParameter or TirSlotAddress or TirGlobalAddress
            || value is TirFieldAddress field && CheapBase(field.Address);

        foreach (var instruction in block.Instructions.Where(needed.Contains))
        {
            if (instruction.HasResult && Cheap(instruction))
            {
                made.Add(instruction);
            }
        }

        return made;
    }

    private static bool Written(TirBlock block, TirSlot slot, int from, int to)
    {
        for (var i = from + 1; i < to; i++)
        {
            if (block.Instructions[i] is TirStore store && store.Slot == slot)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The nodes of the block: each needed instruction that is not made at its uses, in order.</summary>
    private List<Node> Nodes(TirBlock block, HashSet<TirInstruction> needed)
    {
        var nodes = new List<Node>();
        var instructions = block.Instructions.Where(needed.Contains).ToList();
        var fusedCompare = FusedCompare(block, instructions);
        foreach (var instruction in instructions)
        {
            if (instruction == fusedCompare)
            {
                continue;
            }

            nodes.Add(NodeOf(instruction, fusedCompare));
        }

        return nodes;
    }

    /// <summary>A compare that only the block's branch uses, right before it, of one-cell integers: the branch's own.</summary>
    private TirCompare? FusedCompare(TirBlock block, List<TirInstruction> instructions)
    {
        if (block.Terminator is not TirBranch { Condition: TirCompare compare } branch || instructions.Count < 2
            || instructions[^2] != compare || compare.Block != block || TirConstantBranches.Taken(branch) is not null)
        {
            return null;
        }

        var users = instructions.Count(i => i.Operands.Contains(compare));
        if (users != 1 || _context.RepOf(compare.Left.Type) != Rep.W || NeedsZeroExtension(compare.Op, compare.Left.Type))
        {
            return null;
        }

        return compare;
    }

    private Node NodeOf(TirInstruction instruction, TirCompare? fusedCompare)
    {
        switch (instruction)
        {
            case TirBranch branch when TirConstantBranches.Taken(branch) is not null:
                return new Node { Instruction = branch, Operands = [] }; // a jump

            case TirBranch branch when branch.Condition == fusedCompare:
            {
                var compare = fusedCompare!;
                if (ZeroTested(compare) is { } tested)
                {
                    return new Node { Instruction = branch, Operands = [tested.Value], Branch = new BranchForm(tested.Op) };
                }

                return new Node
                {
                    Instruction = branch, Operands = [compare.Left, compare.Right], Reversible = true,
                    Branch = new BranchForm(BranchOf(compare.Op)),
                };
            }

            case TirBranch branch:
                return new Node { Instruction = branch, Operands = [branch.Condition], Branch = new BranchForm(Opcode.BrTrueS8) };

            case TirNullCheck check:
                return new Node { Instruction = check, Operands = [], Peek = check.Reference };

            case TirBinary binary:
                return new Node
                {
                    Instruction = binary, Operands = [binary.Left, binary.Right],
                    Reversible = binary.Op is TirBinaryOp.Add or TirBinaryOp.Mul or TirBinaryOp.And or TirBinaryOp.Or
                        or TirBinaryOp.Xor && !binary.Type.IsFloat,
                    Adapters = BinaryAdapters(binary),
                };

            case TirCompare compare:
            {
                var adapter = NeedsZeroExtension(compare.Op, compare.Left.Type) ? ZeroExtension(compare.Left.Type) : null;
                return new Node
                {
                    Instruction = compare, Operands = [compare.Left, compare.Right], Reversible = adapter is null,
                    Adapters = adapter is null ? null : [adapter, adapter],
                };
            }

            case TirPointerStore store:
                return new Node
                {
                    Instruction = store, Operands = [store.Address, store.Value], Reversible = !store.IsUnaligned,
                };

            case TirElementAddress element when element.Index is TirConst:
                return new Node { Instruction = element, Operands = [element.Address] };

            case TirElementAddress element:
                return new Node
                {
                    Instruction = element, Operands = [element.Address, element.Index],
                    Adapters = _context.RepOf(element.Index.Type) == Rep.L ? [null, [Opcode.L2I]] : null,
                };

            default:
                return new Node { Instruction = instruction, Operands = [.. instruction.Operands] };
        }
    }

    /// <summary>A compare with zero of a one-cell integer, eq, ne, ugt or ule: the value to test, and the branch when true.</summary>
    private static (TirValue Value, Opcode Op)? ZeroTested(TirCompare compare)
    {
        static bool Zero(TirValue value) => value is TirConst { IntegerValue: 0 } constant && !constant.Type.IsFloat
            || value is TirZero;

        if (!Zero(compare.Right))
        {
            return null;
        }

        return compare.Op switch
        {
            TirCompareOp.Eq or TirCompareOp.LeUnsigned => (compare.Left, Opcode.BrFalseS8),
            TirCompareOp.Ne or TirCompareOp.GtUnsigned => (compare.Left, Opcode.BrTrueS8),
            _ => null,
        };
    }

    private Opcode[]?[]? BinaryAdapters(TirBinary binary)
    {
        if (_context.RepOf(binary.Type) != Rep.W || binary.Type == TirType.Bool
            || binary.Op is not (TirBinaryOp.DivUnsigned or TirBinaryOp.RemUnsigned or TirBinaryOp.ShrUnsigned))
        {
            return null;
        }

        var extension = ZeroExtension(binary.Type);
        return extension is null ? null : [extension, binary.Op == TirBinaryOp.ShrUnsigned ? null : extension];
    }

    /// <summary>An unsigned comparison of a sign-extended i8 or i16 (or 2-byte nint), which reads them zero-extended.</summary>
    private bool NeedsZeroExtension(TirCompareOp op, TirType type) =>
        op is TirCompareOp.LtUnsigned or TirCompareOp.LeUnsigned or TirCompareOp.GtUnsigned or TirCompareOp.GeUnsigned
        && ZeroExtension(type) is not null;

    /// <summary>ZEXT8 or ZEXT16 for a sign-extended i8 or i16 (or 2-byte nint); null for any other value.</summary>
    private Opcode[]? ZeroExtension(TirType type) => type.Kind switch
    {
        TirTypeKind.I8 => [Opcode.Zext8],
        TirTypeKind.I16 => [Opcode.Zext16],
        TirTypeKind.NativeInt when PointerSize == 2 => [Opcode.Zext16],
        _ => null,
    };

    // ---- writing ----

    private void WriteNode(List<Node> nodes, int index, TirBlock? next)
    {
        var node = nodes[index];
        if (node.Peek is { } peek)
        {
            if (Is(peek, Category.Stack))
            {
                Emit(Opcode.NullChk, 0, 0);
            }
            else if (!(_nullChecked.Remove(peek)))
            {
                Push(peek);
                Emit(Opcode.NullChk, 0, 0);
                Emit(Opcode.PopN, PointerCells, 0, PointerCells);
            }

            FreeAfter(index, peek);
            return;
        }

        var operands = node.Reversed ? [node.Operands[1], node.Operands[0]] : node.Operands;
        for (var i = 0; i < operands.Length; i++)
        {
            if (!Is(operands[i], Category.Stack))
            {
                Push(operands[i]);
            }

            // an operand's conversion, right after it is pushed (a node with conversions is never reversed)
            if (node.Adapters?[i] is { } adapter && !Is(operands[i], Category.Stack))
            {
                foreach (var op in adapter)
                {
                    Emit(op, 1, 1);
                }
            }
        }

        if (node.Adapters?[^1] is { } last && operands.Length > 0 && Is(operands[^1], Category.Stack))
        {
            foreach (var op in last)
            {
                Emit(op, 1, 1);
            }
        }

        WriteBody(node, next);

        var instruction = node.Instruction;
        if (instruction.HasResult)
        {
            var cells = _context.CellsOf(instruction.Type);
            switch (_category.GetValueOrDefault(instruction, Category.Spill))
            {
                case Category.Stack:
                    for (var copy = 1; copy < _uses[instruction]; copy++)
                    {
                        Emit(Opcode.Dup, cells, 2 * cells);
                        _code[^1].Op = cells == 1 ? Opcode.Dup : Opcode.Dup2;
                    }

                    break;
                case Category.Spill when !_uses.ContainsKey(instruction):
                    Emit(Opcode.PopN, cells, 0, cells);
                    break;
                case Category.Spill:
                    if (index + 1 < nodes.Count && nodes[index + 1].Peek == instruction)
                    {
                        Emit(Opcode.NullChk, 0, 0);
                        _nullChecked.Add(instruction);
                    }

                    var temp = AllocateTemp(cells);
                    _temps[instruction] = temp;
                    StoreCells(temp, cells, instruction.Type);
                    break;
            }
        }

        foreach (var operand in node.Operands.Distinct())
        {
            FreeAfter(index, operand);
        }
    }

    private readonly HashSet<TirValue> _nullChecked = [];

    private void FreeAfter(int index, TirValue value)
    {
        if (_lastUse.GetValueOrDefault(value, -1) == index && _temps.Remove(value, out var temp))
        {
            _freeTemps.Add((temp, _context.CellsOf(value.Type)));
        }
    }

    private int AllocateTemp(int cells)
    {
        var free = _freeTemps.FindIndex(t => t.Cells == cells);
        if (free >= 0)
        {
            var cell = _freeTemps[free].Cell;
            _freeTemps.RemoveAt(free);
            return cell;
        }

        var start = _frameCells;
        _frameCells += cells;
        return start;
    }

    /// <summary>Pushes a value that is not on the stack: made again, or loaded from its temporary or its parameter.</summary>
    private void Push(TirValue value)
    {
        var cells = _context.CellsOf(value.Type);
        switch (value)
        {
            case TirParameter parameter:
                LoadCells(_parameterCell[parameter.Index], cells, parameter.Type);
                return;
            case TirInstruction instruction when _temps.TryGetValue(instruction, out var temp):
                LoadCells(temp, cells, instruction.Type);
                return;
            case TirInstruction instruction when Is(instruction, Category.Remat)
                || instruction is TirConst or TirZero or TirSizeOf or TirSlotAddress or TirGlobalAddress or TirTypeAddress
                    or TirFunctionAddress:
                foreach (var operand in instruction.Operands)
                {
                    Push(operand);
                }

                WriteBody(new Node { Instruction = instruction, Operands = [.. instruction.Operands] }, null);
                return;
            default:
                throw new InvalidOperationException($"{_function.Name}: the value '{value}' is neither on the stack nor kept.");
        }
    }

    private void LoadCells(int cell, int cells, TirType type)
    {
        switch (cells)
        {
            case 1:
                Emit(Opcode.LdL, 0, 1, cell);
                break;
            case 2 when _context.RepOf(type) != Rep.Agg:
                Emit(Opcode.LdLL, 0, 2, cell);
                break;
            default:
                Emit(Opcode.LdLN, 0, cells, cell, cells);
                break;
        }
    }

    private void StoreCells(int cell, int cells, TirType type)
    {
        switch (cells)
        {
            case 1:
                Emit(Opcode.StL, 1, 0, cell);
                break;
            case 2 when _context.RepOf(type) != Rep.Agg:
                Emit(Opcode.StLL, 2, 0, cell);
                break;
            default:
                Emit(Opcode.StLN, cells, 0, cell, cells);
                break;
        }
    }

    private void Emit(Opcode op, int pops, int pushes, long a = 0, long b = 0)
    {
        // a generic instruction the encoder writes as two pushes an address or a number for a moment (see CodeEncoder)
        var transient = op switch
        {
            Opcode.LdLN or Opcode.StLN when a > 255 || b > 255 => PointerCells,
            Opcode.AddrOff or Opcode.AddrIdx when a > 65535 => 1,
            Opcode.AddrSub when a > 255 => 1,
            _ => 0,
        };
        _maxDepth = Math.Max(_maxDepth, _depth + transient);
        _depth -= pops;
        if (_depth < 0)
        {
            throw new InvalidOperationException($"{_function.Name}: the stack went below empty at {op}.");
        }

        _depth += pushes;
        _maxDepth = Math.Max(_maxDepth, _depth);
        _code.Add(new Ins { Kind = InsKind.Op, Op = op, A = a, B = b, Depth = _depth });
    }

    private void Branch(Opcode op, int pops, TirBlock target)
    {
        _depth -= pops;
        _code.Add(new Ins { Kind = InsKind.Branch, Op = op, Target = target, Depth = _depth });
    }

    /// <summary>Writes what an instruction does, its operands already on the stack (or none, for one made again).</summary>
    private void WriteBody(Node node, TirBlock? next)
    {
        var instruction = node.Instruction;
        var cells = instruction.HasResult ? _context.CellsOf(instruction.Type) : 0;
        var operandCells = node.Operands.Sum(o => _context.CellsOf(o.Type));
        switch (instruction)
        {
            case TirConst constant:
                Constant(constant);
                break;

            case TirZero zero:
                switch (_context.RepOf(zero.Type))
                {
                    case Rep.W or Rep.F:
                        Emit(Opcode.LdcI32, 0, 1, 0);
                        break;
                    case Rep.L or Rep.D:
                        Emit(zero.Type.IsAddress ? Opcode.LdNull : Opcode.LdcI64, 0, 2, 0);
                        break;
                    default:
                        Emit(Opcode.ZeroN, 0, cells, cells);
                        break;
                }

                break;

            case TirSizeOf size:
                Emit(Opcode.LdcI32, 0, 1, _context.Layout.SizeOf(size.OfType));
                break;

            case TirSlotAddress address:
                Emit(Opcode.AddrL, 0, PointerCells, _slots[address.Slot].Cell);
                break;

            case TirGlobalAddress address:
            {
                var place = _context.Data.Globals[address.Global];
                Emit(place.Constant ? Opcode.AddrK : Opcode.AddrG, 0, PointerCells, place.Offset);
                break;
            }

            case TirTypeAddress address:
                TypeAddress(address.TypeDescriptor);
                break;

            case TirFunctionAddress address:
                Emit(Opcode.LdFn, 0, PointerCells, _context.MethodIndex[address.Function]);
                break;

            case TirBinary binary:
                Binary(binary);
                break;

            case TirCompare compare:
                Compare(compare.Op, compare.Left.Type, node.Reversed);
                break;

            case TirConvert convert:
                foreach (var op in Conversion(convert.Value.Type, convert.Type, convert.IsUnsigned))
                {
                    EmitConversion(op);
                }

                break;

            case TirPtrToInt toInt:
                foreach (var op in IntegerConversion(toInt.Address.Type, toInt.Type, unsigned: true))
                {
                    EmitConversion(op);
                }

                break;

            case TirIntToPtr toPtr:
                foreach (var op in IntegerConversion(toPtr.Value.Type, TirType.Ptr, unsigned: true))
                {
                    EmitConversion(op);
                }

                break;

            case TirLoad load when _loadSource.TryGetValue(load, out var source):
                LoadCells(source is TirParameter parameter ? _parameterCell[parameter.Index] : _slots[(TirSlot)source].Cell,
                    cells, load.Type);
                break;

            case TirLoad load:
            {
                var home = _slots[load.Slot];
                if (home.Narrow)
                {
                    Emit(Opcode.AddrL, 0, PointerCells, home.Cell);
                    Emit(LoadOp(load.Type, unaligned: false), PointerCells, cells);
                }
                else
                {
                    LoadCells(home.Cell, cells, load.Type);
                }

                break;
            }

            case TirStore store:
            {
                var home = _slots[store.Slot];
                var valueCells = _context.CellsOf(store.Value.Type);
                if (home.Narrow)
                {
                    Emit(Opcode.AddrL, 0, PointerCells, home.Cell);
                    Emit(StoreOp(store.Value.Type, reversed: true), PointerCells + valueCells, 0);
                }
                else
                {
                    StoreCells(home.Cell, valueCells, store.Value.Type);
                }

                break;
            }

            case TirPointerLoad load:
                if (_context.RepOf(load.Type) == Rep.Agg)
                {
                    Emit(Opcode.LdAgg, PointerCells, cells, _context.Layout.SizeOf(load.Type));
                }
                else
                {
                    Emit(LoadOp(load.Type, load.IsUnaligned), PointerCells, cells);
                }

                break;

            case TirPointerStore store:
            {
                var type = store.Value.Type;
                if (_context.RepOf(type) == Rep.Agg)
                {
                    Emit(node.Reversed ? Opcode.StRAgg : Opcode.StAgg, operandCells, 0, _context.Layout.SizeOf(type));
                }
                else
                {
                    Emit(store.IsUnaligned ? UnalignedStoreOp(type) : StoreOp(type, node.Reversed), operandCells, 0);
                }

                break;
            }

            case TirFieldAddress field:
            {
                var offset = _context.Layout.OffsetOf(field.StructType, field.FieldIndex);
                if (offset != 0)
                {
                    Emit(Opcode.AddrOff, PointerCells, PointerCells, offset);
                }

                break;
            }

            case TirElementAddress element when element.Index is TirConst index:
            {
                var offset = index.IntegerValue * _context.Layout.SizeOf(element.ElementType);
                if (offset > 0)
                {
                    Emit(Opcode.AddrOff, PointerCells, PointerCells, offset);
                }
                else if (offset < 0)
                {
                    Emit(Opcode.AddrSub, PointerCells, PointerCells, -offset);
                }

                break;
            }

            case TirElementAddress element:
                Emit(Opcode.AddrIdx, PointerCells + 1, PointerCells, _context.Layout.SizeOf(element.ElementType));
                break;

            case TirArrayLength:
                Emit(Opcode.AddrOff, PointerCells, PointerCells, _context.Layout.ArrayLengthOffset);
                Emit(Opcode.LdI32, PointerCells, 1);
                break;

            case TirArrayData:
                Emit(Opcode.AddrOff, PointerCells, PointerCells, _context.Layout.ArrayDataOffset);
                break;

            case TirArrayObject:
                Emit(Opcode.AddrSub, PointerCells, PointerCells, _context.Layout.ArrayDataOffset);
                break;

            case TirTypeOf:
                Emit(Opcode.LdP, PointerCells, PointerCells);
                break;

            case TirNewObject newObject:
                TypeAddress(newObject.TypeDescriptor);
                Emit(Opcode.NewObj, PointerCells, PointerCells);
                break;

            case TirNewArray newArray:
                TypeAddress(newArray.TypeDescriptor);
                Emit(Opcode.NewArr, 1 + PointerCells, PointerCells);
                break;

            case TirCall call:
                if (_context.Replaced(call.Callee) is { } replaced)
                {
                    if (replaced.Count == 1 && replaced[0] == Opcode.LdcI32)
                    {
                        // ChipSharp.Array.Make with 8-byte pointers: the padding after the length
                        Emit(Opcode.LdcI32, 0, 1, 0);
                    }
                    else if (replaced.Count == 1)
                    {
                        Emit(replaced[0], operandCells, cells);
                    }
                }
                else if (call.Callee.Kind == TirFunctionKind.External)
                {
                    Emit(Opcode.CallExt, operandCells, cells, _context.ExternalIndex[call.Callee]);
                }
                else
                {
                    Emit(Opcode.Call, operandCells, cells, _context.MethodIndex[call.Callee]);
                }

                break;

            case TirCallIndirect call:
            {
                var argumentCells = call.Arguments.Sum(a => _context.CellsOf(a.Type));
                if (argumentCells > 255)
                {
                    throw new ChipSharpException($"{_function.Name} calls through an address with {argumentCells} cells of " +
                        "arguments; bytecode passes at most 255 that way.");
                }

                Emit(Opcode.CallI, operandCells, cells, argumentCells);
                break;
            }

            case TirReturn:
                Emit(Opcode.Ret, operandCells, 0);
                break;

            case TirJump jump:
                if (jump.Target != next)
                {
                    Branch(Opcode.JmpS8, 0, jump.Target);
                }

                break;

            case TirBranch branch when TirConstantBranches.Taken(branch) is { } taken:
                if (taken != next)
                {
                    Branch(Opcode.JmpS8, 0, taken);
                }

                break;

            case TirBranch branch:
                WriteBranch(node, branch, next, operandCells);
                break;

            default:
                throw new ChipSharpException($"{_function.Name}: the bytecode code generator does not write " +
                    $"'{TirPrinter.Print(instruction)}' yet.");
        }
    }

    private void WriteBranch(Node node, TirBranch branch, TirBlock? next, int operandCells)
    {
        var whenTrue = node.Branch!.WhenTrue;
        if (node.Reversed)
        {
            whenTrue = Mirror(whenTrue);
        }

        if (branch.WhenTrue == branch.WhenFalse)
        {
            Emit(Opcode.PopN, operandCells, 0, operandCells);
            if (branch.WhenTrue != next)
            {
                Branch(Opcode.JmpS8, 0, branch.WhenTrue);
            }

            return;
        }

        if (branch.WhenFalse == next)
        {
            Branch(whenTrue, operandCells, branch.WhenTrue);
        }
        else if (branch.WhenTrue == next)
        {
            Branch(Invert(whenTrue), operandCells, branch.WhenFalse);
        }
        else
        {
            Branch(whenTrue, operandCells, branch.WhenTrue);
            Branch(Opcode.JmpS8, 0, branch.WhenFalse);
        }
    }

    private static Opcode BranchOf(TirCompareOp op) => op switch
    {
        TirCompareOp.Eq => Opcode.BeqS8,
        TirCompareOp.Ne => Opcode.BneS8,
        TirCompareOp.Lt => Opcode.BltS8,
        TirCompareOp.Le => Opcode.BleS8,
        TirCompareOp.Gt => Opcode.BgtS8,
        TirCompareOp.Ge => Opcode.BgeS8,
        TirCompareOp.LtUnsigned => Opcode.BltUS8,
        TirCompareOp.LeUnsigned => Opcode.BleUS8,
        TirCompareOp.GtUnsigned => Opcode.BgtUS8,
        _ => Opcode.BgeUS8,
    };

    /// <summary>The branch taken when <paramref name="branch"/>'s is not.</summary>
    private static Opcode Invert(Opcode branch) => branch switch
    {
        Opcode.BrTrueS8 => Opcode.BrFalseS8,
        Opcode.BrFalseS8 => Opcode.BrTrueS8,
        Opcode.BeqS8 => Opcode.BneS8,
        Opcode.BneS8 => Opcode.BeqS8,
        Opcode.BltS8 => Opcode.BgeS8,
        Opcode.BgeS8 => Opcode.BltS8,
        Opcode.BleS8 => Opcode.BgtS8,
        Opcode.BgtS8 => Opcode.BleS8,
        Opcode.BltUS8 => Opcode.BgeUS8,
        Opcode.BgeUS8 => Opcode.BltUS8,
        Opcode.BleUS8 => Opcode.BgtUS8,
        Opcode.BgtUS8 => Opcode.BleUS8,
        _ => throw new ArgumentOutOfRangeException(nameof(branch), branch, null),
    };

    /// <summary>The branch of the same comparison with its operands the other way round.</summary>
    private static Opcode Mirror(Opcode branch) => branch switch
    {
        Opcode.BltS8 => Opcode.BgtS8,
        Opcode.BgtS8 => Opcode.BltS8,
        Opcode.BleS8 => Opcode.BgeS8,
        Opcode.BgeS8 => Opcode.BleS8,
        Opcode.BltUS8 => Opcode.BgtUS8,
        Opcode.BgtUS8 => Opcode.BltUS8,
        Opcode.BleUS8 => Opcode.BgeUS8,
        Opcode.BgeUS8 => Opcode.BleUS8,
        _ => branch,
    };

    private void TypeAddress(TirTypeDescriptor type)
    {
        if (type.ExternalSymbol is { } symbol)
        {
            Emit(Opcode.LdSym, 0, PointerCells, _context.DataSymbolIndex(symbol));
        }
        else
        {
            Emit(Opcode.AddrK, 0, PointerCells, _context.Data.Types[type]);
        }
    }

    private void Constant(TirConst constant)
    {
        switch (_context.RepOf(constant.Type))
        {
            case Rep.W:
                Emit(Opcode.LdcI32, 0, 1, Canonical(constant.IntegerValue, constant.Type));
                break;
            case Rep.L:
                Emit(Opcode.LdcI64, 0, 2, constant.IntegerValue);
                break;
            case Rep.F:
                Emit(Opcode.LdcF32, 0, 1, BitConverter.SingleToInt32Bits((float)constant.FloatValue));
                break;
            case Rep.D:
                var bits = BitConverter.DoubleToInt64Bits(constant.FloatValue);
                Emit(bits == 0 ? Opcode.LdcI64 : Opcode.Ldk64, 0, 2, bits);
                break;
        }

        if (_context.RepOf(constant.Type) == Rep.F && _code[^1].A == 0)
        {
            _code[^1].Op = Opcode.LdcI32;
        }
    }

    /// <summary>A one-cell integer as the stack keeps it: sign-extended from its width (a 2-byte nint as an i16).</summary>
    private long Canonical(long value, TirType type) => type.Kind switch
    {
        TirTypeKind.NativeInt when PointerSize == 2 => (short)value,
        _ => (int)value,
    };

    private void Binary(TirBinary binary)
    {
        var type = binary.Type;
        switch (_context.RepOf(type))
        {
            case Rep.W:
            {
                var op = binary.Op switch
                {
                    TirBinaryOp.Add => Opcode.AddI32,
                    TirBinaryOp.Sub => Opcode.SubI32,
                    TirBinaryOp.Mul => Opcode.MulI32,
                    TirBinaryOp.Div => Opcode.DivI32,
                    TirBinaryOp.DivUnsigned => Opcode.DivUI32,
                    TirBinaryOp.Rem => Opcode.RemI32,
                    TirBinaryOp.RemUnsigned => Opcode.RemUI32,
                    TirBinaryOp.And => Opcode.AndI32,
                    TirBinaryOp.Or => Opcode.OrI32,
                    TirBinaryOp.Xor => Opcode.XorI32,
                    TirBinaryOp.Shl => Opcode.ShlI32,
                    TirBinaryOp.Shr => Opcode.ShrI32,
                    _ => Opcode.ShrUI32,
                };
                Emit(op, 2, 1);
                var bits = type == TirType.Bool ? 32 : _context.BitsOf(type);
                if (bits < 32 && binary.Op is not (TirBinaryOp.And or TirBinaryOp.Or or TirBinaryOp.Xor or TirBinaryOp.Shr))
                {
                    Emit(bits == 8 ? Opcode.Sext8 : Opcode.Sext16, 1, 1);
                }

                break;
            }

            case Rep.L:
                Emit(binary.Op switch
                {
                    TirBinaryOp.Add => Opcode.AddI64,
                    TirBinaryOp.Sub => Opcode.SubI64,
                    TirBinaryOp.Mul => Opcode.MulI64,
                    TirBinaryOp.Div => Opcode.DivI64,
                    TirBinaryOp.DivUnsigned => Opcode.DivUI64,
                    TirBinaryOp.Rem => Opcode.RemI64,
                    TirBinaryOp.RemUnsigned => Opcode.RemUI64,
                    TirBinaryOp.And => Opcode.AndI64,
                    TirBinaryOp.Or => Opcode.OrI64,
                    TirBinaryOp.Xor => Opcode.XorI64,
                    TirBinaryOp.Shl => Opcode.ShlI64,
                    TirBinaryOp.Shr => Opcode.ShrI64,
                    _ => Opcode.ShrUI64,
                }, 4, 2);
                break;

            case Rep.F:
                Emit(binary.Op switch
                {
                    TirBinaryOp.Add => Opcode.AddF32,
                    TirBinaryOp.Sub => Opcode.SubF32,
                    TirBinaryOp.Mul => Opcode.MulF32,
                    TirBinaryOp.Div => Opcode.DivF32,
                    TirBinaryOp.Rem => Opcode.RemF32,
                    _ => throw Unsupported(binary),
                }, 2, 1);
                break;

            case Rep.D:
                Emit(binary.Op switch
                {
                    TirBinaryOp.Add => Opcode.AddF64,
                    TirBinaryOp.Sub => Opcode.SubF64,
                    TirBinaryOp.Mul => Opcode.MulF64,
                    TirBinaryOp.Div => Opcode.DivF64,
                    TirBinaryOp.Rem => Opcode.RemF64,
                    _ => throw Unsupported(binary),
                }, 4, 2);
                break;

            default:
                throw Unsupported(binary);
        }
    }

    private void Compare(TirCompareOp op, TirType type, bool reversed)
    {
        if (reversed)
        {
            op = op switch
            {
                TirCompareOp.Lt => TirCompareOp.Gt,
                TirCompareOp.Gt => TirCompareOp.Lt,
                TirCompareOp.Le => TirCompareOp.Ge,
                TirCompareOp.Ge => TirCompareOp.Le,
                TirCompareOp.LtUnsigned => TirCompareOp.GtUnsigned,
                TirCompareOp.GtUnsigned => TirCompareOp.LtUnsigned,
                TirCompareOp.LeUnsigned => TirCompareOp.GeUnsigned,
                TirCompareOp.GeUnsigned => TirCompareOp.LeUnsigned,
                _ => op,
            };
        }

        var rep = _context.RepOf(type);
        var cells = rep is Rep.L or Rep.D ? 4 : 2;
        if (rep is Rep.W or Rep.L)
        {
            Emit((Opcode)((int)(rep == Rep.W ? Opcode.EqI32 : Opcode.EqI64) + (int)op), cells, 1);
            return;
        }

        var first = rep == Rep.F ? Opcode.EqF32 : Opcode.EqF64;
        var (ordered, negate) = op switch
        {
            TirCompareOp.LtUnsigned => (TirCompareOp.Ge, true),
            TirCompareOp.LeUnsigned => (TirCompareOp.Gt, true),
            TirCompareOp.GtUnsigned => (TirCompareOp.Le, true),
            TirCompareOp.GeUnsigned => (TirCompareOp.Lt, true),
            _ => (op, false),
        };
        Emit((Opcode)((int)first + (int)ordered), cells, 1);
        if (negate)
        {
            Emit(Opcode.EqzI32, 1, 1);
        }
    }

    private void EmitConversion(Opcode op)
    {
        var info = OpcodeTable.Of(op);
        Emit(op, Cells(info.Pops), Cells(info.Pushes));
    }

    private static int Cells(string kind) => kind is "l" or "d" ? 2 : 1;

    /// <summary>The opcodes that turn a value of <paramref name="from"/> into one of <paramref name="to"/>, as TIR's convert does.</summary>
    private List<Opcode> Conversion(TirType from, TirType to, bool unsigned)
    {
        if (from == to)
        {
            return [];
        }

        if (from.IsFloat && to.IsFloat)
        {
            return [from == TirType.F32 ? Opcode.F2D : Opcode.D2F];
        }

        if (to.IsFloat)
        {
            var single = to == TirType.F32;
            if (_context.RepOf(from) == Rep.L)
            {
                return [unsigned ? (single ? Opcode.UL2F : Opcode.UL2D) : (single ? Opcode.L2F : Opcode.L2D)];
            }

            var widen = unsigned && ZeroExtension(from) is { } zero ? zero.ToList() : [];
            var signed = !unsigned || widen.Count > 0 || from == TirType.Bool;
            widen.Add(signed ? (single ? Opcode.I2F : Opcode.I2D) : (single ? Opcode.U2F : Opcode.U2D));
            return widen;
        }

        if (from.IsFloat)
        {
            var single = from == TirType.F32;
            var bits = _context.BitsOf(to);
            return bits switch
            {
                64 => [unsigned ? (single ? Opcode.F2UL : Opcode.D2UL) : (single ? Opcode.F2L : Opcode.D2L)],
                32 => [unsigned ? (single ? Opcode.F2U : Opcode.D2U) : (single ? Opcode.F2I : Opcode.D2I)],
                16 => [single ? Opcode.F2I : Opcode.D2I, unsigned ? Opcode.SatU16 : Opcode.SatI16],
                _ => [single ? Opcode.F2I : Opcode.D2I, unsigned ? Opcode.SatU8 : Opcode.SatI8],
            };
        }

        return IntegerConversion(from, to, unsigned);
    }

    /// <summary>
    /// Between integers, bools and addresses: narrowing keeps the low bits (sign-extended as the stack keeps an i8 or
    /// i16, zero-extended for a 2-byte ptr); widening reads the source as unsigned when <paramref name="unsigned"/>.
    /// </summary>
    private List<Opcode> IntegerConversion(TirType from, TirType to, bool unsigned)
    {
        var fromBits = from == TirType.Bool ? 1 : _context.BitsOf(from);
        var toBits = _context.BitsOf(to);
        var toAddress = to.IsAddress;
        var fromZeroExtended = from == TirType.Bool || from.IsAddress;
        var ops = new List<Opcode>();
        if (fromBits == 64)
        {
            if (toBits < 64)
            {
                ops.Add(Opcode.L2I);
                ops.AddRange(Narrow(toBits, toAddress));
            }

            return ops;
        }

        if (toBits == 64)
        {
            if (unsigned && !fromZeroExtended && fromBits < 32)
            {
                ops.Add(fromBits == 8 ? Opcode.Zext8 : Opcode.Zext16);
            }

            ops.Add(unsigned || fromZeroExtended ? Opcode.U2L : Opcode.I2L);
            return ops;
        }

        if (toBits >= fromBits)
        {
            if (unsigned && !fromZeroExtended && fromBits < 32)
            {
                ops.Add(fromBits == 8 ? Opcode.Zext8 : Opcode.Zext16);
            }
            else if (toAddress && toBits < 32 && !fromZeroExtended)
            {
                ops.Add(Opcode.Zext16);
            }
            else if (!toAddress && toBits < 32 && fromZeroExtended && fromBits == toBits)
            {
                ops.Add(Opcode.Sext16);
            }

            return ops;
        }

        ops.AddRange(Narrow(toBits, toAddress));
        return ops;
    }

    private static List<Opcode> Narrow(int bits, bool address) => bits switch
    {
        32 => [],
        16 => [address ? Opcode.Zext16 : Opcode.Sext16],
        _ => [Opcode.Sext8],
    };

    private Opcode LoadOp(TirType type, bool unaligned) => type.Kind switch
    {
        TirTypeKind.Bool => Opcode.LdU8,
        TirTypeKind.I8 => Opcode.LdI8,
        TirTypeKind.I16 => unaligned ? Opcode.LdUI16 : Opcode.LdI16,
        TirTypeKind.I32 or TirTypeKind.F32 => unaligned ? Opcode.LdUI32 : Opcode.LdI32,
        TirTypeKind.I64 or TirTypeKind.F64 => unaligned ? Opcode.LdUI64 : Opcode.LdI64,
        TirTypeKind.NativeInt => PointerSize switch
        {
            2 => unaligned ? Opcode.LdUI16 : Opcode.LdI16,
            4 => unaligned ? Opcode.LdUI32 : Opcode.LdI32,
            _ => unaligned ? Opcode.LdUI64 : Opcode.LdI64,
        },
        TirTypeKind.Ptr or TirTypeKind.Ref => unaligned ? Opcode.LdUP : Opcode.LdP,
        _ => throw new InvalidOperationException($"No load of {type}."),
    };

    private Opcode StoreOp(TirType type, bool reversed) => type.Kind switch
    {
        TirTypeKind.Bool or TirTypeKind.I8 => reversed ? Opcode.StRI8 : Opcode.StI8,
        TirTypeKind.I16 => reversed ? Opcode.StRI16 : Opcode.StI16,
        TirTypeKind.I32 or TirTypeKind.F32 => reversed ? Opcode.StRI32 : Opcode.StI32,
        TirTypeKind.I64 or TirTypeKind.F64 => reversed ? Opcode.StRI64 : Opcode.StI64,
        TirTypeKind.NativeInt => PointerSize switch
        {
            2 => reversed ? Opcode.StRI16 : Opcode.StI16,
            4 => reversed ? Opcode.StRI32 : Opcode.StI32,
            _ => reversed ? Opcode.StRI64 : Opcode.StI64,
        },
        TirTypeKind.Ptr or TirTypeKind.Ref => reversed ? Opcode.StRP : Opcode.StP,
        _ => throw new InvalidOperationException($"No store of {type}."),
    };

    private Opcode UnalignedStoreOp(TirType type) => type.Kind switch
    {
        TirTypeKind.Bool or TirTypeKind.I8 => Opcode.StI8,
        TirTypeKind.I16 => Opcode.StUI16,
        TirTypeKind.I32 or TirTypeKind.F32 => Opcode.StUI32,
        TirTypeKind.I64 or TirTypeKind.F64 => Opcode.StUI64,
        TirTypeKind.NativeInt => PointerSize switch { 2 => Opcode.StUI16, 4 => Opcode.StUI32, _ => Opcode.StUI64 },
        TirTypeKind.Ptr or TirTypeKind.Ref => Opcode.StUP,
        _ => throw new InvalidOperationException($"No store of {type}."),
    };

    private ChipSharpException Unsupported(TirInstruction instruction) =>
        new($"{_function.Name}: the bytecode code generator cannot write '{TirPrinter.Print(instruction)}'.");

    /// <summary>Where a slot is in the frame: its first cell and how many; narrow: read and written through its address.</summary>
    private sealed record SlotHome(int Cell, int Cells, bool Narrow);
}
