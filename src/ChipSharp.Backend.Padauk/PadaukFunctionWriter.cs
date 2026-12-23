using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// Writes one unit's code (a function in one context, see <see cref="PadaukUnit"/>) and lays out its frame:
/// <list type="bullet">
/// <item>The frame: its parameters' and result's cells (placed by <see cref="PadaukProgram"/>), then a cell for each
/// byte of each slot it uses, then its temporaries, which values of one block share as their lives allow (a TIR
/// temporary lives in its block only).</item>
/// <item>A value is where its bytes are (<see cref="Val"/>): a load of a slot is the slot's cells while nothing writes the
/// slot before its last use, a conversion takes some bytes of its operand and makes the others as constants or signs, a
/// parameter is its cells, a call's result the callee's cells until the next call; what an operation works out goes
/// into temporaries of its own, or straight into the slot or field a store puts it in next.</item>
/// <item>Instructions are picked byte by byte, through A, with the forms Padauk has for a constant and for a RAM byte
/// (see the arithmetic's file), and a load of what A already holds is left out (<see cref="Emitter"/>).</item>
/// </list>
/// </summary>
internal sealed partial class PadaukFunctionWriter
{
    /// <summary>FLAG, in the I/O space on every Padauk core: Z in bit 0, C in bit 1 (PFS154 datasheet V1.07, 6.1).</summary>
    public const string Flag = "0x00";

    public const int ZeroBit = 0;
    public const int CarryBit = 1;

    private readonly PadaukProgram _program;
    private readonly PadaukUnit _unit;
    private readonly TirFunction _function;
    private readonly Emitter _e;
    private readonly PadaukNeeds _needs;
    private readonly Dictionary<TirValue, Val> _values = [];
    private readonly Dictionary<TirSlot, Cell> _slots = [];
    private readonly HashSet<TirSlot> _addressTaken;
    private readonly List<bool> _temps = [];
    private readonly List<(int FreeAfter, int Start, int Size)> _owned = [];
    private readonly HashSet<TirInstruction> _done = [];
    private readonly Dictionary<TirBlock, string> _labels = [];
    private int _tempBase;
    private int _tempHigh;
    private int _label;

    // what the block being written knows of its values: where each is last used, counting the values made from it
    // without a copy (a conversion's bytes, an address's root), and how many times it is used
    private Dictionary<TirValue, int> _lastUse = [];
    private Dictionary<TirValue, int> _uses = [];
    private IReadOnlyList<TirInstruction> _block = [];
    private int _index;

    public PadaukFunctionWriter(PadaukProgram program, PadaukUnit unit, PadaukNeeds needs)
    {
        _program = program;
        _unit = unit;
        _function = unit.Function;
        _needs = needs;
        _e = new Emitter(unit.Frame);
        _addressTaken = [.. _function.Blocks.SelectMany(block => block.Instructions).OfType<TirSlotAddress>()
            .Select(address => address.Slot)];
    }

    private int Core => _program.Core;

    /// <summary>Writes the unit's code into <see cref="PadaukUnit.Code"/> and its frame's size into <see cref="PadaukUnit.FrameSize"/>.</summary>
    public void Write()
    {
        var used = _function.Blocks.SelectMany(block => block.Instructions).Select(instruction => instruction switch
        {
            TirLoad load => load.Slot,
            TirStore store => store.Slot,
            TirSlotAddress address => address.Slot,
            _ => null,
        }).OfType<TirSlot>().ToHashSet();
        // a slot stored once, in the first block before anything reads it, with a parameter or a constant, is that
        // value: it needs no cells (the switch's copy of its parameter)
        FindAliases(used);
        used.ExceptWith(_aliases.Keys);
        used.ExceptWith(_parameterSlots.Keys);

        // slots whose lives never meet share cells; one cleared at the start, or whose address is taken, has its own
        var cleared = SlotsToClear(used);
        var alone = new HashSet<TirSlot>(used.Where(slot => cleared.Contains(slot) || _addressTaken.Contains(slot)
            || slot.IsVolatile));
        var (offsets, size) = PadaukSlots.Place(_function, used, alone, Size, LastUses);
        foreach (var slot in _function.Slots.Where(used.Contains))
        {
            _slots[slot] = new Cell(_unit.Frame, _unit.FixedSize + offsets[slot]);
        }

        _tempBase = _unit.FixedSize + size;
        for (var i = 0; i < _function.Blocks.Count; i++)
        {
            _labels[_function.Blocks[i]] = _unit.Symbol + "_" + i.ToString(CultureInfo.InvariantCulture);
        }

        _e.Comment($"{_function.Name}{(_unit.Context == PadaukContext.Interrupt ? ", in the interrupt handler" : "")}");
        if (_unit.Export is { } export)
        {
            _e.Label(export, global: true);
        }

        _e.Label(_unit.Symbol);
        foreach (var slot in _function.Slots.Where(cleared.Contains))
        {
            for (var i = 0; i < Size(slot.Type); i++)
            {
                _e.Op(K.ClearM, _slots[slot].At(i));
            }
        }

        var predecessors = _function.Blocks.ToDictionary(block => block, _ => new HashSet<TirBlock>());
        foreach (var block in _function.Blocks)
        {
            foreach (var target in block.Terminator?.Targets ?? [])
            {
                predecessors[target].Add(block);
            }
        }

        for (var i = 0; i < _function.Blocks.Count; i++)
        {
            var block = _function.Blocks[i];
            if (i > 0 && predecessors[block].Count == 0)
            {
                continue;
            }

            // a block only the one before it reaches, by falling into it, starts with what A held there
            var onlyFromAbove = i > 0 && predecessors[block].Count == 1 && predecessors[block].Contains(_function.Blocks[i - 1])
                && (_function.Blocks[i - 1].Terminator is TirJump
                    || _function.Blocks[i - 1].Terminator is TirBranch branch && branch.WhenTrue != branch.WhenFalse);
            // the entry block's label after the slots' zeros: a loop back to it does not clear them again
            _e.Label(_labels[block], keepA: onlyFromAbove || (i == 0 && predecessors[block].Count == 0));

            WriteBlock(block, i + 1 < _function.Blocks.Count ? _function.Blocks[i + 1] : null);
        }

        _unit.Code = _e.Lines;
        _unit.FrameSize = _tempBase + _tempHigh;

        // the slots and temporaries the peephole pass may drop a write to: not a slot whose address is taken
        var taken = _addressTaken.Where(_slots.ContainsKey)
            .SelectMany(slot => Enumerable.Range(0, Size(slot.Type)).Select(i => _slots[slot].At(i))).ToHashSet();
        for (var i = _unit.FixedSize; i < _unit.FrameSize; i++)
        {
            var cell = new Cell(_unit.Frame, i);
            if (!taken.Contains(cell))
            {
                DeadStoreCandidates.Add(cell);
            }
        }
    }

    /// <summary>The cells whose writes the peephole pass may drop when nothing reads them after (see <see cref="PadaukPeephole"/>).</summary>
    public HashSet<Cell> DeadStoreCandidates { get; } = [];

    /// <summary>
    /// True when the first block's first mention of <paramref name="slot"/> is a store: before its address is taken,
    /// nothing but a load can read it.
    /// </summary>
    private bool StoredFirst(TirSlot slot)
    {
        foreach (var instruction in _function.EntryBlock?.Instructions ?? [])
        {
            switch (instruction)
            {
                case TirStore store when store.Slot == slot:
                    return true;
                case TirLoad load when load.Slot == slot:
                    return false;
                case TirSlotAddress address when address.Slot == slot:
                    return false;
            }
        }

        return false;
    }

    private readonly Dictionary<TirSlot, TirValue> _aliases = [];

    /// <summary>
    /// The slots stored once, with a whole parameter, whose address only reads (a struct parameter's copy that the code
    /// only reads fields of): their cells are the parameter's, which nothing writes.
    /// </summary>
    private readonly Dictionary<TirSlot, Cell> _parameterSlots = [];

    private void FindAliases(HashSet<TirSlot> used)
    {
        var stores = _function.Blocks.SelectMany(block => block.Instructions).OfType<TirStore>()
            .GroupBy(store => store.Slot).ToDictionary(group => group.Key, group => group.ToList());
        foreach (var slot in used.Where(slot => _addressTaken.Contains(slot) && !slot.IsVolatile && StoredFirst(slot)))
        {
            if (stores.TryGetValue(slot, out var list) && list.Count == 1 && list[0].Block == _function.EntryBlock
                && list[0].Value is TirParameter parameter && _unit.Parameters[parameter.Index] is { Constant: null } place
                && place.Stored == Size(parameter.Type) && OnlyRead(slot))
            {
                _parameterSlots[slot] = new Cell(_unit.Frame, place.Offset);
            }
        }

        foreach (var slot in used.Where(slot => !_addressTaken.Contains(slot) && !slot.IsVolatile))
        {
            if (!stores.TryGetValue(slot, out var list) || list.Count != 1 || list[0].Block != _function.EntryBlock
                || list[0].Value is not (TirParameter or TirConst or TirZero))
            {
                continue;
            }

            var entry = _function.EntryBlock!.Instructions;
            var storeAt = entry.ToList().IndexOf(list[0]);
            if (entry.Take(storeAt).Any(instruction => instruction is TirLoad load && load.Slot == slot))
            {
                continue;
            }

            _aliases[slot] = list[0].Value;
        }
    }

    /// <summary>
    /// True when every address of <paramref name="slot"/> (its own, and fields' and elements' of it) is only read
    /// through: never stored through, stored, passed or made a number.
    /// </summary>
    private bool OnlyRead(TirSlot slot)
    {
        var addresses = new HashSet<TirValue>(_function.Blocks.SelectMany(block => block.Instructions)
            .OfType<TirSlotAddress>().Where(address => address.Slot == slot));
        foreach (var block in _function.Blocks)
        {
            foreach (var instruction in block.Instructions)
            {
                if ((instruction is TirFieldAddress field && addresses.Contains(field.Address))
                    || (instruction is TirElementAddress element && addresses.Contains(element.Address)))
                {
                    addresses.Add(instruction);
                }
            }
        }

        foreach (var instruction in _function.Blocks.SelectMany(block => block.Instructions))
        {
            foreach (var operand in instruction.Operands.Where(addresses.Contains))
            {
                var reads = instruction switch
                {
                    TirPointerLoad load => load.Address == operand,
                    TirFieldAddress => true,
                    TirElementAddress element => element.Address == operand && !addresses.Contains(element.Index),
                    _ => false,
                };
                if (!reads)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Zeros the slots a load may read before any store: TIR's slots start at zero, and a frame's cells hold what the
    /// functions it is overlaid with left there. A slot whose address is taken is cleared whole.
    /// </summary>
    private HashSet<TirSlot> SlotsToClear(HashSet<TirSlot> used)
    {
        var tracked = used.Where(slot => !_addressTaken.Contains(slot)).ToList();
        var index = tracked.Select((slot, i) => (slot, i)).ToDictionary(pair => pair.slot, pair => pair.i);
        var all = new bool[tracked.Count];
        Array.Fill(all, true);
        var entryState = _function.Blocks.ToDictionary(block => block, _ => new bool[tracked.Count]);
        if (_function.EntryBlock is { } entry)
        {
            entryState[entry] = (bool[])all.Clone();
        }

        // maybe not stored yet at each block's start: what may come from any block before it
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var block in _function.Blocks)
            {
                var state = (bool[])entryState[block].Clone();
                foreach (var store in block.Instructions.OfType<TirStore>())
                {
                    if (index.TryGetValue(store.Slot, out var i))
                    {
                        state[i] = false;
                    }
                }

                foreach (var target in block.Terminator?.Targets ?? [])
                {
                    var into = entryState[target];
                    for (var i = 0; i < state.Length; i++)
                    {
                        if (state[i] && !into[i])
                        {
                            into[i] = true;
                            changed = true;
                        }
                    }
                }
            }
        }

        // a slot whose address is taken is cleared whole, unless the first block stores it whole before anything
        // else names it (a struct parameter's copy)
        var cleared = new HashSet<TirSlot>(used.Where(slot => _addressTaken.Contains(slot) && !StoredFirst(slot)));
        foreach (var block in _function.Blocks)
        {
            var state = (bool[])entryState[block].Clone();
            foreach (var instruction in block.Instructions)
            {
                if (instruction is TirLoad load && index.TryGetValue(load.Slot, out var i) && state[i])
                {
                    cleared.Add(load.Slot);
                }
                else if (instruction is TirStore store && index.TryGetValue(store.Slot, out var j))
                {
                    state[j] = false;
                }
            }
        }

        return cleared;
    }

    private void WriteBlock(TirBlock block, TirBlock? next)
    {
        _block = block.Instructions;
        Analyze();
        for (_index = 0; _index < _block.Count; _index++)
        {
            var instruction = _block[_index];
            if (!_done.Contains(instruction))
            {
                Write(instruction, next);
            }

            FreeAfter(_index);
        }

        // a temporary lives in its block only
        _owned.Clear();
        for (var i = 0; i < _temps.Count; i++)
        {
            _temps[i] = false;
        }
    }

    /// <summary>
    /// Where each value of the block is last used and how often: a value made from another without a copy (a
    /// conversion, an address from an address) keeps that one's bytes in use as long as it is used itself.
    /// </summary>
    private void Analyze()
    {
        _lastUse = LastUses(_block);
        _uses = [];
        foreach (var operand in _block.SelectMany(instruction => instruction.Operands))
        {
            _uses[operand] = _uses.GetValueOrDefault(operand) + 1;
        }
    }

    /// <summary>Where each value of <paramref name="block"/> is last used, its lazily made values' uses counted.</summary>
    private static Dictionary<TirValue, int> LastUses(IReadOnlyList<TirInstruction> block)
    {
        var lastUse = new Dictionary<TirValue, int>();
        for (var i = 0; i < block.Count; i++)
        {
            var instruction = block[i];
            if (instruction.HasResult)
            {
                lastUse[instruction] = i;
            }

            foreach (var operand in instruction.Operands)
            {
                lastUse[operand] = i;
            }
        }

        for (var i = block.Count - 1; i >= 0; i--)
        {
            var instruction = block[i];
            if (!instruction.HasResult)
            {
                continue;
            }

            foreach (var parent in LazyParents(instruction))
            {
                lastUse[parent] = Math.Max(lastUse.GetValueOrDefault(parent), lastUse[instruction]);
            }
        }

        return lastUse;
    }

    /// <summary>The operands whose bytes a value may be made of without a copy.</summary>
    private static IEnumerable<TirValue> LazyParents(TirInstruction instruction) => instruction switch
    {
        TirConvert convert => [convert.Value],
        TirPtrToInt toInt => [toInt.Address],
        TirIntToPtr toPointer => [toPointer.Value],
        TirFieldAddress field => [field.Address],
        TirElementAddress element => [element.Address, element.Index],
        TirArrayData data => [data.Array],
        TirArrayObject arrayObject => [arrayObject.Data],
        TirCompare compare => [compare.Left, compare.Right],
        _ => [],
    };

    private int LastUse(TirValue value) => _lastUse.GetValueOrDefault(value, _index);

    private void Write(TirInstruction instruction, TirBlock? next)
    {
        switch (instruction)
        {
            case TirConst constant:
                _values[constant] = constant.Type.IsFloat
                    ? throw new ChipSharpException("float") : Val.Constant(constant.IntegerValue, Size(constant.Type));
                break;
            case TirZero zero:
                _values[zero] = Val.Constant(0, Size(zero.Type));
                break;
            case TirSizeOf sizeOf:
                _values[sizeOf] = Val.Constant(_program.SizeOf(sizeOf.OfType), 4);
                break;
            case TirLoad load when _aliases.TryGetValue(load.Slot, out var alias):
                _values[load] = ValueOf(alias);
                break;
            case TirLoad load when _parameterSlots.TryGetValue(load.Slot, out var cells):
                _values[load] = Val.OfCells(cells, Size(load.Slot.Type));
                break;
            case TirStore store when _parameterSlots.ContainsKey(store.Slot):
                break;
            case TirLoad load:
                _values[load] = LoadSlot(load);
                break;
            case TirStore store when _aliases.ContainsKey(store.Slot):
                break;
            case TirStore store:
                Copy(SlotCells(store.Slot), ValueOf(store.Value));
                break;
            case TirBinary binary:
                WriteBinary(binary);
                break;
            case TirCompare compare when FusedWithBranch(compare):
                break;
            case TirCompare compare:
                _values[compare] = MaterializeCompare(compare);
                break;
            case TirConvert convert:
                _values[convert] = Convert(convert);
                break;
            case TirCall call:
                WriteCall(call);
                break;
            case TirReturn ret:
                WriteReturn(ret);
                break;
            case TirJump jump:
                if (jump.Target != next)
                {
                    _e.Goto(_labels[jump.Target]);
                }

                break;
            case TirBranch branch:
                WriteBranch(branch, next);
                break;
            case TirSlotAddress or TirGlobalAddress or TirFieldAddress or TirElementAddress or TirArrayData
                or TirArrayObject or TirTypeAddress or TirPtrToInt or TirIntToPtr:
                _values[instruction] = Address(instruction);
                break;
            case TirPointerLoad load:
                _values[load] = LoadFrom(AddressOf(load.Address), Size(load.Type), load.IsVolatile, load);
                break;
            case TirPointerStore store:
                StoreTo(AddressOf(store.Address), ValueOf(store.Value));
                break;
            case TirArrayLength length:
                _values[length] = LoadFrom(Offset(AddressOf(length.Array), _program.Layout.ArrayLengthOffset), 4, false,
                    length);
                break;
            case TirTypeOf typeOf:
                _values[typeOf] = LoadFrom(AddressOf(typeOf.Reference), 2, false, typeOf);
                break;
            case TirNullCheck check:
                WriteNullCheck(check);
                break;
            default:
                throw new ChipSharpException($"{_function.Name}: ChipSharp's own Padauk back end does not compile " +
                    $"'{TirPrinter.Print(instruction)}'. {PadaukProgram.SdccAdvice}");
        }
    }

    private int Size(TirType type) => _program.SizeOf(type);

    /// <summary>The value of an operand: a temporary of the block, or a parameter.</summary>
    private Val ValueOf(TirValue value)
    {
        if (_values.TryGetValue(value, out var known))
        {
            return known;
        }

        if (value is TirParameter parameter)
        {
            var place = _unit.Parameters[parameter.Index];
            var size = Size(parameter.Type);
            var parameterValue = place.Constant is { } constant
                ? Val.Constant(constant, size)
                : Extend(Val.OfCells(new Cell(_unit.Frame, place.Offset), place.Stored).Bytes, size, place.Extension);
            _values[parameter] = parameterValue;
            return parameterValue;
        }

        throw new InvalidOperationException($"{_function.Name}: '{value}' has no value yet.");
    }

    /// <summary><paramref name="bytes"/> made <paramref name="size"/> bytes long by zeros or by the sign of the last.</summary>
    private static Val Extend(B[] bytes, int size, Extension extension)
    {
        if (bytes.Length >= size)
        {
            return new Val(bytes[..size]);
        }

        var result = new B[size];
        Array.Copy(bytes, result, bytes.Length);
        var fill = bytes.Length == 0 || extension == Extension.Zero ? new BConst(0) : Sign(bytes[^1]);
        for (var i = bytes.Length; i < size; i++)
        {
            result[i] = fill;
        }

        return new Val(result);
    }

    /// <summary>The sign of a byte: a constant when the byte is one.</summary>
    private static B Sign(B of) => of switch
    {
        BConst constant => new BConst((constant.Value & 0x80) != 0 ? 0xff : 0),
        BSign => of,
        _ => new BSign(of),
    };

    private Cell[] SlotCells(TirSlot slot) =>
        [.. Enumerable.Range(0, Size(slot.Type)).Select(i => _slots[slot].At(i))];

    // ---- temporaries ----

    /// <summary><paramref name="size"/> contiguous bytes of temporaries, free after <paramref name="freeAfter"/>.</summary>
    private Cell[] Temp(int size, int freeAfter)
    {
        var start = 0;
        while (true)
        {
            var free = true;
            for (var i = start; i < start + size; i++)
            {
                if (i < _temps.Count && _temps[i])
                {
                    free = false;
                    start = i + 1;
                    break;
                }
            }

            if (free)
            {
                break;
            }
        }

        for (var i = start; i < start + size; i++)
        {
            while (_temps.Count <= i)
            {
                _temps.Add(false);
            }

            _temps[i] = true;
        }

        _tempHigh = Math.Max(_tempHigh, start + size);
        _owned.Add((freeAfter, start, size));
        return [.. Enumerable.Range(start, size).Select(i => new Cell(_unit.Frame, _tempBase + i))];
    }

    /// <summary>Temporaries for <paramref name="value"/>'s bytes, which live as long as it is used.</summary>
    private Cell[] TempFor(TirValue value, int size) => Temp(size, LastUse(value));

    /// <summary>Temporaries the instruction being written needs only while it is written.</summary>
    private Cell[] Scratch(int size) => Temp(size, _index);

    private void FreeAfter(int index)
    {
        foreach (var (freeAfter, start, size) in _owned.Where(owned => owned.FreeAfter <= index).ToList())
        {
            for (var i = start; i < start + size; i++)
            {
                _temps[i] = false;
            }

            _owned.Remove((freeAfter, start, size));
        }
    }

    private string NewLabel() => _unit.Symbol + "_x" + (_label++).ToString(CultureInfo.InvariantCulture);

    // ---- slots ----

    /// <summary>
    /// A load of a slot: its cells, when nothing writes the slot before the value's last use; else a copy.
    /// </summary>
    private Val LoadSlot(TirLoad load)
    {
        var cells = SlotCells(load.Slot);
        if (!load.Slot.IsVolatile && !WrittenBetween(_index, LastUse(load), instruction => Writes(instruction, load.Slot)))
        {
            return Val.OfCells(cells[0], cells.Length);
        }

        var copy = TempFor(load, cells.Length);
        var value = Val.OfCells(cells[0], cells.Length);
        Copy(copy, value);
        return Val.OfCells(copy[0], copy.Length);
    }

    /// <summary>True when an instruction after <paramref name="from"/> and before <paramref name="to"/> writes, as <paramref name="writes"/> says.</summary>
    private bool WrittenBetween(int from, int to, Func<TirInstruction, bool> writes)
    {
        for (var i = from + 1; i < to && i < _block.Count; i++)
        {
            if (writes(_block[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when <paramref name="instruction"/> may write <paramref name="slot"/>.</summary>
    private bool Writes(TirInstruction instruction, TirSlot slot) => instruction switch
    {
        TirStore store => store.Slot == slot,
        TirPointerStore store => _addressTaken.Contains(slot) && MayPointTo(store.Address, slot),
        TirCall => _addressTaken.Contains(slot),
        _ => false,
    };

    /// <summary>False when <paramref name="address"/> is shown to be another slot's or a global's.</summary>
    private static bool MayPointTo(TirValue address, TirSlot slot) => TirMemoryOf.Root(address) switch
    {
        TirSlotAddress other => other.Slot == slot,
        TirGlobalAddress => false,
        _ => true,
    };

    // ---- moves ----

    /// <summary>A into A: the byte <paramref name="b"/>, unless A holds it already.</summary>
    private void LoadA(B b)
    {
        switch (b)
        {
            case BConst constant:
                if (!_e.AHolds(Imm.Of(constant.Value)))
                {
                    _e.Op(K.MovAK, imm: Imm.Of(constant.Value));
                }

                break;
            case BMem memory:
                if (memory.Volatile || !_e.AHolds(memory.Cell))
                {
                    _e.Op(K.MovAM, memory.Cell);
                }

                break;
            case BImm immediate:
                if (!_e.AHolds(immediate.Imm))
                {
                    _e.Op(K.MovAK, imm: immediate.Imm);
                }

                break;
            case BSign sign:
                // bit 7 into C, then 0 - C: 0 or 0xff
                LoadA(sign.Of);
                _e.Op(K.SlA);
                _e.Op(K.MovAK, imm: Imm.Of(0));
                _e.Op(K.SubcA);
                break;
        }
    }

    /// <summary>Copies <paramref name="value"/>'s bytes into <paramref name="cells"/> (as many as there are cells).</summary>
    private void Copy(Cell[] cells, Val value)
    {
        for (var i = 0; i < cells.Length; i++)
        {
            var b = i < value.Size ? value.Bytes[i] : new BConst(0);
            if (b is BMem memory && memory.Cell == cells[i] && !memory.Volatile)
            {
                continue;
            }

            if (b is BConst { Value: 0 } && !_e.AHolds(Imm.Of(0)))
            {
                _e.Op(K.ClearM, cells[i]);
                continue;
            }

            LoadA(b);
            _e.Op(K.MovMA, cells[i]);
        }
    }

    /// <summary>
    /// The bytes with each sign (<see cref="BSign"/>) worked out into a temporary first: an operation that carries from
    /// byte to byte cannot work one out in the middle (its sl changes C).
    /// </summary>
    private B[] Settle(B[] bytes)
    {
        var settled = (B[])bytes.Clone();
        var made = new Dictionary<B, B>();
        for (var i = 0; i < settled.Length; i++)
        {
            if (settled[i] is BSign sign)
            {
                if (!made.TryGetValue(sign, out var cell))
                {
                    var scratch = Scratch(1)[0];
                    LoadA(sign);
                    _e.Op(K.MovMA, scratch);
                    made[sign] = cell = new BMem(scratch);
                }

                settled[i] = cell;
            }
        }

        return settled;
    }

    // ---- control ----

    private void WriteReturn(TirReturn ret)
    {
        var result = _unit.Result;
        switch (result.Kind)
        {
            case ResultKind.A:
                var b = ValueOf(ret.Value!).Bytes[0];
                if (b is BConst constant)
                {
                    _e.Op(K.RetK, imm: Imm.Of(constant.Value));
                    return;
                }

                LoadA(b);
                break;
            case ResultKind.Cells:
                // a value worked out straight into them is there already (Copy leaves a byte in its own cell alone)
                Copy([.. Enumerable.Range(0, result.Stored).Select(i => new Cell(_unit.Frame, result.Offset + i))],
                    ValueOf(ret.Value!));
                break;
        }

        _e.Op(K.Ret);
    }

    private void WriteBranch(TirBranch branch, TirBlock? next)
    {
        var whenTrue = _labels[branch.WhenTrue];
        var whenFalse = _labels[branch.WhenFalse];
        if (branch.WhenTrue == branch.WhenFalse)
        {
            if (branch.WhenTrue != next)
            {
                _e.Goto(whenTrue);
            }

            return;
        }

        if (branch.Condition is TirCompare compare && _fused.Contains(compare))
        {
            var left = ValueOf(compare.Left);
            var right = ValueOf(compare.Right);
            if (branch.WhenFalse == next)
            {
                JumpIf(compare.Op, left, right, whenTrue, true);
            }
            else if (branch.WhenTrue == next)
            {
                JumpIf(compare.Op, left, right, whenFalse, false);
            }
            else
            {
                JumpIf(compare.Op, left, right, whenTrue, true);
                _e.Goto(whenFalse);
            }

            return;
        }

        var condition = ValueOf(branch.Condition).Bytes[0];
        if (condition is BConst known)
        {
            var target = known.Value != 0 ? branch.WhenTrue : branch.WhenFalse;
            if (target != next)
            {
                _e.Goto(_labels[target]);
            }

            return;
        }

        // a bool is 0 or 1: ceqsn skips the goto when it is 0
        LoadA(condition);
        _e.Op(K.CeqsnAK, imm: Imm.Of(0));
        _e.Goto(whenTrue);
        if (branch.WhenFalse != next)
        {
            _e.Goto(whenFalse);
        }
    }

    private readonly HashSet<TirCompare> _fused = [];

    /// <summary>
    /// True for a comparison whose only use is the block's branch, right after it: it is written with the branch, as a
    /// jump on the flags, and makes no bool.
    /// </summary>
    private bool FusedWithBranch(TirCompare compare)
    {
        if (_uses.GetValueOrDefault(compare) != 1 || _index + 1 >= _block.Count
            || _block[^1] is not TirBranch branch || branch.Condition != compare)
        {
            return false;
        }

        for (var i = _index + 1; i < _block.Count - 1; i++)
        {
            if (!IsSilent(_block[i]))
            {
                return false;
            }
        }

        _fused.Add(compare);
        return true;
    }

    /// <summary>True for an instruction that writes no code and reads no memory.</summary>
    private static bool IsSilent(TirInstruction instruction) => instruction is TirConst or TirZero or TirSizeOf
        or TirSlotAddress or TirGlobalAddress or TirTypeAddress or TirFieldAddress or TirArrayData
        or TirElementAddress { Index: TirConst };

    private void WriteNullCheck(TirNullCheck check)
    {
        var reference = ValueOf(check.Reference);
        if (reference.Address is { Root: RamRoot or RomRoot })
        {
            return;
        }

        var bytes = Settle(Bytes(reference));
        var ok = NewLabel();
        LoadA(bytes[0]);
        for (var i = 1; i < bytes.Length; i++)
        {
            OpA(K.OrAK, K.OrAM, bytes[i]);
        }

        _e.Op(K.CeqsnAK, imm: Imm.Of(0));
        _e.Goto(ok);
        _e.Call(_needs.External("ChipSharp_Runtime_NullReference"));
        _e.Label(ok);
    }

    /// <summary>
    /// An operation of A with a byte: <paramref name="immediate"/> for a constant or a symbol's byte, <paramref name="memory"/>
    /// for a RAM byte; a sign is worked out into a temporary first.
    /// </summary>
    private void OpA(K immediate, K memory, B b)
    {
        switch (b)
        {
            case BConst constant:
                _e.Op(immediate, imm: Imm.Of(constant.Value));
                break;
            case BImm imm:
                _e.Op(immediate, imm: imm.Imm);
                break;
            case BMem cell:
                _e.Op(memory, cell.Cell);
                break;
            default:
                throw new InvalidOperationException("A sign must be settled before an operation reads it.");
        }
    }
}
