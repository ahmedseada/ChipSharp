using System.Numerics;
using ChipSharp.Ir;
using ChipSharp.Ir.Optimizations;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// The arithmetic: each operation byte by byte through A, low byte first, carrying in C. Padauk has add, sub, and, or
/// and xor of A with a constant or a RAM byte, and addc and subc with a RAM byte only, so a constant in the middle of a
/// carry goes through p (as SDCC's own code does it), or, for the top byte, whose carry out nobody needs, as addc a then
/// add a, k. A store right after an operation into a slot or field gets the result straight into its cells, and an
/// operation on what is already there works in place (inc m, add m, a, addc m). Shifts by a constant shift the cells;
/// a multiply by a constant of at most two bits is shifts and an add. The rest calls the runtime's helpers: the operands
/// in <c>__cs_x</c> and <c>__cs_y</c> (8 bytes each, little-endian), the result in <c>__cs_x</c>, a shift's count in A
/// (docs/contributing/padauk-backend.md).
/// </summary>
internal sealed partial class PadaukFunctionWriter
{
    private static readonly Cell P = new(new SymbolBase("p", true), 0);

    private static Cell HelperCell(string name, int i) => new(new SymbolBase(name, true), i);

    private void WriteBinary(TirBinary binary)
    {
        var size = Size(binary.Type);
        var left = ValueOf(binary.Left);
        var right = ValueOf(binary.Right);
        var target = _chained.TryGetValue(binary, out var chained) ? chained : FusedStore(binary, left, right);
        var l = Bytes(left);
        var r = Bytes(right);
        if (l.All(b => b is BConst) && r.All(b => b is BConst)
            && Fold(binary.Op, new Val(l).ConstantValue, new Val(r).ConstantValue, size) is { } folded)
        {
            Finish(binary, target, Val.Constant(folded, size).Bytes, null);
            return;
        }

        // only the low bytes every use keeps, when the low bytes of the result need only the operands' low bytes
        var demand = target is null ? Demanded(binary) : size;
        if (demand < size)
        {
            l = l[..demand];
            r = binary.Op == TirBinaryOp.Shl ? r : r[..demand];
        }

        var dest = target ?? TempFor(binary, demand);
        var result = binary.Op switch
        {
            TirBinaryOp.Add => AddSub(false, l, r, dest),
            TirBinaryOp.Sub => AddSub(true, l, r, dest),
            TirBinaryOp.And or TirBinaryOp.Or or TirBinaryOp.Xor => Logic(binary.Op, l, r, dest),
            TirBinaryOp.Shl or TirBinaryOp.Shr or TirBinaryOp.ShrUnsigned => Shift(binary.Op, l, r, dest),
            TirBinaryOp.Mul => Multiply(l, r, dest),
            _ => Divide(binary.Op, l, r, dest),
        };
        if (result.Length < size)
        {
            // bytes no use reads
            result = [.. result, .. Enumerable.Repeat<B>(new BConst(0), size - result.Length)];
        }

        Finish(binary, target, result, dest);
    }

    /// <summary>
    /// The low bytes of <paramref name="binary"/>'s result its uses keep: fewer than its size when every use is a
    /// conversion to a narrower type, for an operation whose low bytes come from its operands' low bytes alone (add,
    /// sub, and, or, xor, mul, a shift left by a constant).
    /// </summary>
    private int Demanded(TirBinary binary)
    {
        var size = Size(binary.Type);
        if (binary.Op is not (TirBinaryOp.Add or TirBinaryOp.Sub or TirBinaryOp.And or TirBinaryOp.Or or TirBinaryOp.Xor
            or TirBinaryOp.Mul or TirBinaryOp.Shl) || (binary.Op == TirBinaryOp.Shl && binary.Right is not TirConst))
        {
            return size;
        }

        var demand = 0;
        foreach (var use in _block.Where(instruction => instruction.Operands.Contains(binary)))
        {
            if (use is not TirConvert convert || Size(convert.Type) >= size)
            {
                return size;
            }

            demand = Math.Max(demand, Size(convert.Type));
        }

        // a shift left by as many bits as the bytes kept, or more, leaves them 0: not worth a case of its own
        return demand == 0 || (binary.Right is TirConst amount && amount.IntegerValue >= 8 * demand) ? size : demand;
    }

    /// <summary>The value of <paramref name="binary"/>: its fused store's cells, written whole, or its own bytes.</summary>
    private void Finish(TirBinary binary, Cell[]? target, B[] result, Cell[]? dest)
    {
        if (target is null)
        {
            _values[binary] = new Val(result);
            return;
        }

        for (var i = 0; i < target.Length; i++)
        {
            if (!(result[i] is BMem m && m.Cell == target[i]))
            {
                Copy([target[i]], new Val([result[i]]));
            }
        }

        _values[binary] = Val.OfCells(target[0], target.Length);
        _ = dest;
    }

    /// <summary>
    /// The cells of the store that takes <paramref name="binary"/>'s result next (a slot, or a field the address shows),
    /// when nothing between them writes code and the operands are not in those cells at other places; else null. The
    /// store is then done.
    /// </summary>
    private Cell[]? FusedStore(TirBinary binary, Val left, Val right)
    {
        if (_uses.GetValueOrDefault(binary) != 1)
        {
            return null;
        }

        // through conversions that keep its bytes where they are (a widening), to the one use that takes them
        TirValue value = binary;
        var size = Size(binary.Type);
        for (var i = _index + 1; i < _block.Count; i++)
        {
            var instruction = _block[i];
            if (instruction is TirConvert convert && convert.Value == value && Size(convert.Type) >= size
                && _uses.GetValueOrDefault(convert) == 1)
            {
                value = convert;
                continue;
            }

            Cell[]? cells = instruction switch
            {
                // into the destination of the next operation, which then works in place on it (x + y + z)
                TirBinary next when value == binary && next.Left == binary && next.Right != binary && next.Op is
                    TirBinaryOp.Add or TirBinaryOp.Sub or TirBinaryOp.And or TirBinaryOp.Or or TirBinaryOp.Xor
                    && Size(next.Type) == size && Demanded(next) == size && _values.ContainsKey(next.Right)
                    && !_fusing.Contains(next) && Chained(next) is { } chained
                    && Disjoint(chained, ValueOf(next.Right)) => chained,
                TirStore store when store.Value == binary && !store.Slot.IsVolatile => SlotCells(store.Slot),
                TirPointerStore { IsVolatile: false } store when store.Value == binary
                    && Early(store.Address) is { Address: { Root: RamRoot root, Index: null, Offset: var offset } }
                    => [.. Enumerable.Range(0, size).Select(j => root.Base.At(offset + j))],
                TirCall call when call.Arguments.Count(argument => argument == value) == 1
                    && ArgumentCells(call, call.Arguments.ToList().IndexOf(value)) is { } argument
                    && argument.Length >= size => argument[..size],
                TirReturn ret when ret.Value == value && _unit.Result is { Kind: ResultKind.Cells } result
                    && result.Stored >= size
                    => [.. Enumerable.Range(0, size).Select(j => new Cell(_unit.Frame, result.Offset + j))],
                _ => null,
            };
            if (cells is not null)
            {
                if (!Disjoint(cells, left) || !Disjoint(cells, right))
                {
                    return null;
                }

                if (instruction is TirStore or TirPointerStore)
                {
                    _done.Add(instruction);
                }

                return cells;
            }

            if (!IsSilent(instruction))
            {
                return null;
            }
        }

        return null;
    }

    private readonly HashSet<TirBinary> _fusing = [];
    private readonly Dictionary<TirBinary, Cell[]> _chained = [];

    /// <summary>The cells <paramref name="next"/> will be written into (its own fused store's), kept for it; null for none.</summary>
    private Cell[]? Chained(TirBinary next)
    {
        if (_chained.TryGetValue(next, out var known))
        {
            return known;
        }

        _fusing.Add(next);
        var saved = _index;
        _index = _block.ToList().IndexOf(next);
        var cells = FusedStore(next, Val.Constant(0, Size(next.Type)), ValueOf(next.Right));
        _index = saved;
        _fusing.Remove(next);
        if (cells is not null)
        {
            _chained[next] = cells;
        }

        return cells;
    }

    /// <summary>
    /// The value of an address the block makes later without code (a silent instruction: a global's, a field's), worked
    /// out now; null for any other.
    /// </summary>
    private Val? Early(TirValue value)
    {
        if (_values.TryGetValue(value, out var known))
        {
            return known;
        }

        if (value is not TirInstruction instruction || !IsSilent(instruction) || instruction.Block?.Instructions != _block
            || instruction.Operands.Any(operand => Early(operand) is null && operand is not TirParameter))
        {
            return null;
        }

        Write(instruction, null);
        _done.Add(instruction);
        return _values.GetValueOrDefault(instruction);
    }

    /// <summary>True when no byte of <paramref name="value"/> is one of <paramref name="cells"/> but at its own place.</summary>
    private static bool Disjoint(Cell[] cells, Val value)
    {
        for (var i = 0; i < value.Size; i++)
        {
            var b = value.Bytes[i] is BSign sign ? sign.Of : value.Bytes[i];
            if (b is BMem m && Array.IndexOf(cells, m.Cell) is var at and >= 0 && (at != i || value.Bytes[i] is BSign))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameCells(B[] bytes, Cell[] cells) =>
        bytes.Length >= cells.Length && cells.Select((cell, i) => bytes[i] is BMem m && m.Cell == cell).All(same => same);

    /// <summary>
    /// The result of an operation on two constants of <paramref name="size"/> bytes, as .NET works it out; null for a
    /// division by zero, which the TIR checks before.
    /// </summary>
    internal static long? Fold(TirBinaryOp op, long left, long right, int size)
    {
        var bits = size * 8;
        var mask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
        var ul = (ulong)left & mask;
        var ur = (ulong)right & mask;
        var shift = (int)(ur & (ulong)(bits - 1));
        long result;
        switch (op)
        {
            case TirBinaryOp.Add: result = left + right; break;
            case TirBinaryOp.Sub: result = left - right; break;
            case TirBinaryOp.Mul: result = unchecked(left * right); break;
            case TirBinaryOp.And: result = left & right; break;
            case TirBinaryOp.Or: result = left | right; break;
            case TirBinaryOp.Xor: result = left ^ right; break;
            case TirBinaryOp.Shl: result = (long)(ul << shift); break;
            case TirBinaryOp.Shr: result = left >> shift; break;
            case TirBinaryOp.ShrUnsigned: result = (long)(ul >> shift); break;
            case TirBinaryOp.DivUnsigned when ur != 0: result = (long)(ul / ur); break;
            case TirBinaryOp.RemUnsigned when ur != 0: result = (long)(ul % ur); break;
            case TirBinaryOp.Div when right != 0 && !(right == -1 && left == SignedMin(bits)): result = left / right; break;
            case TirBinaryOp.Rem when right != 0 && !(right == -1 && left == SignedMin(bits)): result = left % right; break;
            default: return null;
        }

        return bits >= 64 ? result : (long)((ulong)result << (64 - bits)) >> (64 - bits);
    }

    private static long SignedMin(int bits) => bits >= 64 ? long.MinValue : -(1L << (bits - 1));

    // ---- add, sub ----

    private B[] AddSub(bool subtract, B[] left, B[] right, Cell[] dest)
    {
        left = Settle(left);
        right = Settle(right);
        if (!subtract && !SameCells(left, dest) && SameCells(right, dest))
        {
            (left, right) = (right, left);
        }

        var n = dest.Length;
        var inPlace = SameCells(left, dest);
        var chain = false;
        var result = new B[n];
        for (var i = 0; i < n; i++)
        {
            var l = left[i];
            var r = right[i];
            var top = i == n - 1;
            result[i] = new BMem(dest[i]);
            if (inPlace)
            {
                if (r is BConst { Value: 0 } && !chain)
                {
                    continue;
                }

                if (r is BConst { Value: 1 } && !chain)
                {
                    _e.Op(subtract ? K.DecM : K.IncM, dest[i]);
                    chain = true;
                    continue;
                }

                if (r is BConst { Value: 0 })
                {
                    _e.Op(subtract ? K.SubcM : K.AddcM, dest[i]);
                    continue;
                }

                LoadA(r);
                _e.Op(subtract ? (chain ? K.SubcMA : K.SubMA) : (chain ? K.AddcMA : K.AddMA), dest[i]);
                chain = true;
                continue;
            }

            // the byte to load into A, and the one the instruction takes: for an add, a RAM byte where there is one
            var (x, y) = !subtract && y_is_not_memory(r) && l is BMem ? (r, l) : (l, r);
            if (!chain && y is BConst { Value: 0 })
            {
                // nothing added yet: the byte is the other's, and no carry has started
                if (x is BConst constant)
                {
                    result[i] = constant;
                    continue;
                }

                LoadA(x);
                _e.Op(K.MovMA, dest[i]);
                continue;
            }

            if (y is BMem ym)
            {
                LoadA(x);
                _e.Op(subtract ? (chain ? K.SubcAM : K.SubAM) : (chain ? K.AddcAM : K.AddAM), ym.Cell);
            }
            else if (!chain)
            {
                LoadA(x);
                OpA(subtract ? K.SubAK : K.AddAK, K.Nop, y);
            }
            else if (y is BConst { Value: 0 })
            {
                LoadA(x);
                _e.Op(subtract ? K.SubcA : K.AddcA);
            }
            else if (top)
            {
                // the top byte: its carry out is not needed, so the carry and the constant may be added apart
                LoadA(x);
                _e.Op(subtract ? K.SubcA : K.AddcA);
                OpA(subtract ? K.SubAK : K.AddAK, K.Nop, y);
            }
            else
            {
                LoadA(y);
                _e.Op(K.MovMA, P);
                LoadA(x);
                _e.Op(subtract ? K.SubcAM : K.AddcAM, P);
            }

            chain = true;
            _e.Op(K.MovMA, dest[i]);
        }

        return result;

        static bool y_is_not_memory(B b) => b is not BMem;
    }

    // ---- and, or, xor ----

    private B[] Logic(TirBinaryOp op, B[] left, B[] right, Cell[] dest)
    {
        left = Settle(left);
        right = Settle(right);
        if (!SameCells(left, dest) && SameCells(right, dest))
        {
            (left, right) = (right, left);
        }

        var inPlace = SameCells(left, dest);
        var (immediate, memory, inMemory) = op switch
        {
            TirBinaryOp.And => (K.AndAK, K.AndAM, K.AndMA),
            TirBinaryOp.Or => (K.OrAK, K.OrAM, K.OrMA),
            _ => (K.XorAK, K.XorAM, K.XorMA),
        };
        var result = new B[dest.Length];
        for (var i = 0; i < dest.Length; i++)
        {
            var l = left[i];
            var r = right[i];
            if (l is BConst && r is not BConst && !inPlace)
            {
                (l, r) = (r, l);
            }

            result[i] = new BMem(dest[i]);
            int? known = (op, l, r) switch
            {
                (_, BConst a, BConst b) => op == TirBinaryOp.And ? a.Value & b.Value
                    : op == TirBinaryOp.Or ? a.Value | b.Value : a.Value ^ b.Value,
                (TirBinaryOp.And, _, BConst { Value: 0 }) => 0,
                (TirBinaryOp.Or, _, BConst { Value: 0xff }) => 0xff,
                _ => null,
            };
            if (known is { } k)
            {
                result[i] = new BConst(k);
                continue;
            }

            var keeps = (op, r) is (TirBinaryOp.And, BConst { Value: 0xff }) or (TirBinaryOp.Or, BConst { Value: 0 })
                or (TirBinaryOp.Xor, BConst { Value: 0 });
            if (inPlace)
            {
                if (!keeps)
                {
                    LoadA(r);
                    _e.Op(inMemory, dest[i]);
                }

                continue;
            }

            LoadA(l);
            if (!keeps)
            {
                OpA(immediate, memory, r);
            }

            _e.Op(K.MovMA, dest[i]);
        }

        return result;
    }

    // ---- shifts ----

    private B[] Shift(TirBinaryOp op, B[] left, B[] right, Cell[] dest)
    {
        var n = dest.Length;
        if (right[0] is not BConst amount || right.Skip(1).Any(b => b is not BConst))
        {
            if (n == 1)
            {
                return VariableShift8(op, left[0], right[0], dest[0]);
            }

            var name = op switch { TirBinaryOp.Shl => "shl", TirBinaryOp.Shr => "shrs", _ => "shru" };
            return Helper($"__cs_{name}{n * 8}", left, null, right[0], dest);
        }

        var count = amount.Value & (n * 8 - 1);
        var whole = count / 8;
        var bits = count % 8;
        var moved = new B[n];
        for (var i = 0; i < n; i++)
        {
            moved[i] = op switch
            {
                TirBinaryOp.Shl => i < whole ? new BConst(0) : left[i - whole],
                TirBinaryOp.ShrUnsigned => i + whole < n ? left[i + whole] : new BConst(0),
                _ => i + whole < n ? left[i + whole] : Sign(left[n - 1]),
            };
        }

        // a shift left moves bytes up: copied from the top down, so that one in place reads each byte before it is
        // written over; a shift right from the bottom up
        var downward = op == TirBinaryOp.Shl;
        if (bits == 0)
        {
            // whole bytes: a copy into the cells, the constants as constants
            var copy = new B[n];
            foreach (var i in downward ? Enumerable.Range(0, n).Reverse() : Enumerable.Range(0, n))
            {
                if (moved[i] is BConst constant)
                {
                    copy[i] = constant;
                    continue;
                }

                Copy([dest[i]], new Val([moved[i]]));
                copy[i] = new BMem(dest[i]);
            }

            return copy;
        }

        var result = new B[n];
        if (op != TirBinaryOp.Shr && bits >= 5 && n - whole >= 2)
        {
            // 5 to 7 bits: a byte more, then back the other way by 3 to 1, the byte that went over the edge (in p) giving
            // its bits back: x << 7 is x << 8 >> 1
            var up = op == TirBinaryOp.Shl;
            var edge = up ? left[n - 1 - whole] : left[whole];
            LoadA(edge);
            _e.Op(K.MovMA, P);
            var low = up ? whole + 1 : 0;
            var high = up ? n - 1 : n - whole - 2;
            for (var i = 0; i < n; i++)
            {
                result[i] = new BConst(0);
            }

            foreach (var i in up ? Enumerable.Range(low, high - low + 1).Reverse() : Enumerable.Range(low, high - low + 1))
            {
                Copy([dest[i]], new Val([up ? left[i - whole - 1] : left[i + whole + 1]]));
            }

            // the byte the edge's bits come into, 0 before them
            var into = up ? whole : n - whole - 1;
            _e.Op(K.ClearM, dest[into]);
            low = Math.Min(low, into);
            high = Math.Max(high, into);
            for (var b = 0; b < 8 - bits; b++)
            {
                if (up)
                {
                    _e.Op(K.SrM, P);
                    for (var i = high; i >= low; i--)
                    {
                        _e.Op(K.SrcM, dest[i]);
                    }
                }
                else
                {
                    _e.Op(K.SlM, P);
                    for (var i = low; i <= high; i++)
                    {
                        _e.Op(K.SlcM, dest[i]);
                    }
                }
            }

            for (var i = low; i <= high; i++)
            {
                result[i] = new BMem(dest[i]);
            }

            return result;
        }

        if (op == TirBinaryOp.Shl)
        {
            for (var i = 0; i < whole; i++)
            {
                result[i] = new BConst(0);
            }

            if (n - whole == 1 && bits <= 2 && moved[whole] is BMem same && same.Cell == dest[whole])
            {
                // one byte, in place: sl on it
                for (var b = 0; b < bits; b++)
                {
                    _e.Op(K.SlM, dest[whole]);
                }

                result[whole] = new BMem(dest[whole]);
                return result;
            }

            if (n - whole == 1)
            {
                // one byte: in A
                LoadA(moved[whole]);
                ShiftA(bits, left: true);
                _e.Op(K.MovMA, dest[whole]);
                result[whole] = new BMem(dest[whole]);
                return result;
            }

            for (var i = n - 1; i >= whole; i--)
            {
                Copy([dest[i]], new Val([moved[i]]));
            }

            for (var b = 0; b < bits; b++)
            {
                _e.Op(K.SlM, dest[whole]);
                for (var i = whole + 1; i < n; i++)
                {
                    _e.Op(K.SlcM, dest[i]);
                }
            }

            for (var i = whole; i < n; i++)
            {
                result[i] = new BMem(dest[i]);
            }

            return result;
        }

        if (op == TirBinaryOp.ShrUnsigned)
        {
            // from the highest byte that is not a zero
            var high = n - 1 - whole;
            while (high > 0 && moved[high] is BConst { Value: 0 })
            {
                high--;
            }

            for (var i = high + 1; i < n; i++)
            {
                result[i] = new BConst(0);
            }

            if (high == 0 && bits <= 2 && moved[0] is BMem same && same.Cell == dest[0])
            {
                for (var b = 0; b < bits; b++)
                {
                    _e.Op(K.SrM, dest[0]);
                }

                result[0] = new BMem(dest[0]);
                return result;
            }

            if (high == 0)
            {
                LoadA(moved[0]);
                ShiftA(bits, left: false);
                _e.Op(K.MovMA, dest[0]);
                result[0] = new BMem(dest[0]);
                return result;
            }

            Copy(dest[..(high + 1)], new Val(moved[..(high + 1)]));
            for (var b = 0; b < bits; b++)
            {
                _e.Op(K.SrM, dest[high]);
                for (var i = high - 1; i >= 0; i--)
                {
                    _e.Op(K.SrcM, dest[i]);
                }
            }

            for (var i = 0; i <= high; i++)
            {
                result[i] = new BMem(dest[i]);
            }

            return result;
        }

        // a signed shift: the sign into C before each step; the bytes of sign stay as they are
        var top = n - 1 - whole;
        Copy(dest[..(top + 1)], new Val(Settle(moved[..(top + 1)])));
        for (var b = 0; b < bits; b++)
        {
            _e.Op(K.MovAM, dest[top]);
            _e.Op(K.SlA);
            for (var i = top; i >= 0; i--)
            {
                _e.Op(K.SrcM, dest[i]);
            }
        }

        for (var i = 0; i <= top; i++)
        {
            result[i] = new BMem(dest[i]);
        }

        for (var i = top + 1; i < n; i++)
        {
            result[i] = new BSign(new BMem(dest[top]));
        }

        return result;
    }

    /// <summary>
    /// A byte shifted by a count the program works out (a pin's mask, 1 &lt;&lt; bit): a loop in place, the count in p, as
    /// small as a helper's call and without the helpers' 24 bytes of RAM.
    /// </summary>
    private B[] VariableShift8(TirBinaryOp op, B value, B count, Cell dest)
    {
        var step = NewLabel();
        var loop = NewLabel();
        var end = NewLabel();
        if (count is BMem cell && cell.Cell == dest)
        {
            // the count in the cell the result goes into: read first
            LoadA(count);
            _e.Op(K.MovMA, P);
            LoadA(value);
            _e.Op(K.MovMA, dest);
        }
        else
        {
            LoadA(value);
            _e.Op(K.MovMA, dest);
            LoadA(count);
            _e.Op(K.MovMA, P);
        }

        // p + 1 times round: the last dzsn makes p 0 and skips the step
        _e.Op(K.IncM, P);
        _e.Label(loop);
        _e.Op(K.DzsnM, P);
        _e.Goto(step);
        _e.Goto(end);
        _e.Label(step);
        switch (op)
        {
            case TirBinaryOp.Shl:
                _e.Op(K.SlM, dest);
                break;
            case TirBinaryOp.ShrUnsigned:
                _e.Op(K.SrM, dest);
                break;
            default:
                _e.Op(K.MovAM, dest);
                _e.Op(K.SlA);
                _e.Op(K.SrcM, dest);
                break;
        }

        _e.Goto(loop);
        _e.Label(end);
        return [new BMem(dest)];
    }

    /// <summary>Shifts A by <paramref name="bits"/> (1-7), filling with zeros: four of them a swap and a mask.</summary>
    private void ShiftA(int bits, bool left)
    {
        if (bits >= 4)
        {
            _e.Op(K.SwapA);
            _e.Op(K.AndAK, imm: Imm.Of(left ? 0xf0 : 0x0f));
            bits -= 4;
        }

        for (var i = 0; i < bits; i++)
        {
            _e.Op(left ? K.SlA : K.SrA);
        }
    }

    // ---- multiply, divide ----

    private B[] Multiply(B[] left, B[] right, Cell[] dest)
    {
        var n = dest.Length;
        if (left.All(b => b is BConst) && !right.All(b => b is BConst))
        {
            (left, right) = (right, left);
        }

        if (right.All(b => b is BConst))
        {
            var bits = n * 8;
            var mask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
            var k = (ulong)new Val(right).ConstantValue & mask;
            if (k == 0)
            {
                return Val.Constant(0, n).Bytes;
            }

            if (k == 1)
            {
                return Logic(TirBinaryOp.Or, left, Val.Constant(0, n).Bytes, dest);
            }

            if (BitOperations.IsPow2(k))
            {
                return Shift(TirBinaryOp.Shl, left, Val.Constant(BitOperations.Log2(k), n).Bytes, dest);
            }

            if (k == mask)
            {
                return AddSub(true, Val.Constant(0, n).Bytes, left, dest);
            }

            if (n == 1 && BitOperations.PopCount(k) == 2)
            {
                // (x << a) + (x << b), in A and the result's cell
                var low = BitOperations.TrailingZeroCount(k);
                var high = BitOperations.Log2(k);
                LoadA(Settle(left)[0]);
                ShiftA(low, left: true);
                _e.Op(K.MovMA, dest[0]);
                ShiftA(high - low, left: true);
                _e.Op(K.AddAM, dest[0]);
                _e.Op(K.MovMA, dest[0]);
                return [new BMem(dest[0])];
            }
        }

        return Helper($"__cs_mul{n * 8}", left, right, null, dest);
    }

    private B[] Divide(TirBinaryOp op, B[] left, B[] right, Cell[] dest)
    {
        var n = dest.Length;
        var unsigned = op is TirBinaryOp.DivUnsigned or TirBinaryOp.RemUnsigned;
        var quotient = op is TirBinaryOp.Div or TirBinaryOp.DivUnsigned;
        if (right.All(b => b is BConst))
        {
            var bits = n * 8;
            var mask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
            var k = (ulong)new Val(right).ConstantValue & mask;
            if (k == 1)
            {
                return quotient ? Logic(TirBinaryOp.Or, left, Val.Constant(0, n).Bytes, dest) : Val.Constant(0, n).Bytes;
            }

            if (unsigned && BitOperations.IsPow2(k))
            {
                return quotient
                    ? Shift(TirBinaryOp.ShrUnsigned, left, Val.Constant(BitOperations.Log2(k), n).Bytes, dest)
                    : Logic(TirBinaryOp.And, left, Val.Constant((long)(k - 1), n).Bytes, dest);
            }

            if (!unsigned && k == mask)
            {
                // by -1: the TIR has checked that the dividend is not the smallest value
                return quotient ? AddSub(true, Val.Constant(0, n).Bytes, left, dest) : Val.Constant(0, n).Bytes;
            }
        }

        var name = (quotient ? "div" : "mod") + (unsigned ? "u" : "s");
        return Helper($"__cs_{name}{n * 8}", left, right, null, dest);
    }

    /// <summary>
    /// A call of an arithmetic helper: <paramref name="x"/> into <c>__cs_x</c>, <paramref name="y"/> into <c>__cs_y</c>,
    /// a count into A, then the result from <c>__cs_x</c> into <paramref name="dest"/>.
    /// </summary>
    private B[] Helper(string name, B[] x, B[]? y, B? count, Cell[] dest)
    {
        var n = dest.Length;
        _unit.HelperBytes = Math.Max(_unit.HelperBytes, n);
        Copy([.. Enumerable.Range(0, n).Select(i => HelperCell("__cs_x", i))], new Val(x));
        if (y is not null)
        {
            Copy([.. Enumerable.Range(0, n).Select(i => HelperCell("__cs_y", i))], new Val(y));
        }

        if (count is not null)
        {
            LoadA(count);
        }

        _e.Call(_needs.Helper(name));
        _needs.HelperBytes = Math.Max(_needs.HelperBytes, n);

        Copy(dest, Val.OfCells(HelperCell("__cs_x", 0), n));
        return [.. dest.Select(cell => (B)new BMem(cell))];
    }

    // ---- conversions ----

    private Val Convert(TirConvert convert)
    {
        var value = ValueOf(convert.Value);
        var size = Size(convert.Type);
        var bytes = Bytes(value);
        if (size <= bytes.Length)
        {
            return new Val(bytes[..size]);
        }

        return Extend(bytes, size, convert.IsUnsigned || convert.Value.Type == TirType.Bool ? Extension.Zero : Extension.Sign);
    }

    // ---- comparisons ----

    private static TirCompareOp Mirror(TirCompareOp op) => op switch
    {
        TirCompareOp.Lt => TirCompareOp.Gt,
        TirCompareOp.Le => TirCompareOp.Ge,
        TirCompareOp.Gt => TirCompareOp.Lt,
        TirCompareOp.Ge => TirCompareOp.Le,
        TirCompareOp.LtUnsigned => TirCompareOp.GtUnsigned,
        TirCompareOp.LeUnsigned => TirCompareOp.GeUnsigned,
        TirCompareOp.GtUnsigned => TirCompareOp.LtUnsigned,
        TirCompareOp.GeUnsigned => TirCompareOp.LeUnsigned,
        _ => op,
    };

    internal static bool Compare(TirCompareOp op, long left, long right, int size)
    {
        var bits = size * 8;
        var mask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
        var ul = (ulong)left & mask;
        var ur = (ulong)right & mask;
        return op switch
        {
            TirCompareOp.Eq => ul == ur,
            TirCompareOp.Ne => ul != ur,
            TirCompareOp.Lt => left < right,
            TirCompareOp.Le => left <= right,
            TirCompareOp.Gt => left > right,
            TirCompareOp.Ge => left >= right,
            TirCompareOp.LtUnsigned => ul < ur,
            TirCompareOp.LeUnsigned => ul <= ur,
            TirCompareOp.GtUnsigned => ul > ur,
            _ => ul >= ur,
        };
    }

    /// <summary>
    /// A comparison made smaller where its operands allow: top bytes that are the same constant on both sides decide
    /// nothing (what is left of a signed comparison is then an unsigned one), and an unsigned one against 0 or 1 is an
    /// equality. Null when the comparison's result is known (<paramref name="known"/>).
    /// </summary>
    private static (TirCompareOp Op, B[] Left, B[] Right)? Simplify(TirCompareOp op, B[] left, B[] right, out bool known)
    {
        known = false;
        var n = left.Length;
        while (n > 1 && left[n - 1] is BConst a && right[n - 1] is BConst b && a.Value == b.Value)
        {
            n--;
            op = op switch
            {
                TirCompareOp.Lt => TirCompareOp.LtUnsigned,
                TirCompareOp.Le => TirCompareOp.LeUnsigned,
                TirCompareOp.Gt => TirCompareOp.GtUnsigned,
                TirCompareOp.Ge => TirCompareOp.GeUnsigned,
                _ => op,
            };
        }

        left = left[..n];
        right = right[..n];
        if (left.All(b => b is BConst) && !right.All(b => b is BConst))
        {
            (left, right) = (right, left);
            op = Mirror(op);
        }

        if (right.All(b => b is BConst))
        {
            var k = new Val(right).ConstantValue;
            var unsignedK = n >= 8 ? (ulong)k : (ulong)k & ((1UL << (8 * n)) - 1);
            TirCompareOp? equality = (op, unsignedK) switch
            {
                (TirCompareOp.GtUnsigned, 0) => TirCompareOp.Ne,
                (TirCompareOp.LeUnsigned, 0) => TirCompareOp.Eq,
                (TirCompareOp.LtUnsigned, 1) => TirCompareOp.Eq,
                (TirCompareOp.GeUnsigned, 1) => TirCompareOp.Ne,
                _ => null,
            };
            if (equality is { } newOp)
            {
                return (newOp, left, Val.Constant(0, n).Bytes);
            }

            if ((op, unsignedK) is (TirCompareOp.LtUnsigned, 0) or (TirCompareOp.GeUnsigned, 0))
            {
                known = op == TirCompareOp.GeUnsigned;
                return null;
            }
        }

        return (op, left, right);
    }

    /// <summary>
    /// Jumps to <paramref name="target"/> when the comparison is <paramref name="when"/>, else goes on. Padauk's
    /// conditions are skips (ceqsn skips the next instruction when A equals its operand, t0sn and t1sn on a bit), so each
    /// jump is a skip and a goto; the peephole pass turns a skip over a goto that a goto follows the other way round.
    /// </summary>
    private void JumpIf(TirCompareOp op, Val leftValue, Val rightValue, string target, bool when)
    {
        var left = Bytes(leftValue);
        var right = Bytes(rightValue);
        if (left.All(b => b is BConst) && right.All(b => b is BConst))
        {
            if (Compare(op, new Val(left).ConstantValue, new Val(right).ConstantValue, left.Length) == when)
            {
                _e.Goto(target);
            }

            return;
        }

        if (Simplify(op, left, right, out var always) is not { } simple)
        {
            if (always == when)
            {
                _e.Goto(target);
            }

            return;
        }

        (op, left, right) = simple;
        if (op is TirCompareOp.Eq or TirCompareOp.Ne)
        {
            JumpIfEqual(left, right, target, (op == TirCompareOp.Eq) == when);
            return;
        }

        var carry = Ordered(op, left, right);
        if (carry is null)
        {
            return;
        }

        if (carry is { Known: { } known })
        {
            if (known == when)
            {
                _e.Goto(target);
            }

            return;
        }

        // C is the comparison when TrueWhenCarry, else its opposite: t0sn skips the goto while C is clear
        _e.Io(carry.Value.TrueWhenCarry == when ? K.T0snIo : K.T1snIo, Flag, CarryBit);
        _e.Goto(target);
    }

    private void JumpIfEqual(B[] left, B[] right, string target, bool jumpIfEqual)
    {
        left = Settle(left);
        right = Settle(right);
        var places = new List<int>();
        for (var i = 0; i < left.Length; i++)
        {
            if (left[i] is BConst a && right[i] is BConst b)
            {
                if (a.Value != b.Value)
                {
                    // never equal
                    if (!jumpIfEqual)
                    {
                        _e.Goto(target);
                    }

                    return;
                }

                continue;
            }

            places.Add(i);
        }

        if (places.Count == 0)
        {
            if (jumpIfEqual)
            {
                _e.Goto(target);
            }

            return;
        }

        // the bytes against zero or'd together, one test; each other byte a test of its own
        var zeros = places.Where(i => right[i] is BConst { Value: 0 }).ToList();
        var others = places.Where(i => right[i] is not BConst { Value: 0 }).ToList();
        var groups = new List<List<int>>();
        if (zeros.Count > 1)
        {
            groups.Add(zeros);
        }
        else
        {
            others.AddRange(zeros);
        }

        groups.AddRange(others.Select(i => new List<int> { i }));
        var different = jumpIfEqual ? NewLabel() : target;
        foreach (var group in groups)
        {
            LoadA(left[group[0]]);
            if (group.Count > 1)
            {
                foreach (var i in group.Skip(1))
                {
                    OpA(K.OrAK, K.OrAM, left[i]);
                }

                _e.Op(K.CeqsnAK, imm: Imm.Of(0));
            }
            else
            {
                OpA(K.CeqsnAK, K.CeqsnAM, right[group[0]]);
            }

            // skipped when equal: a difference goes on to the goto
            _e.Goto(different);
        }

        if (jumpIfEqual)
        {
            _e.Goto(target);
            _e.Label(different);
        }
    }

    /// <summary>Jumps when A equals (or, <paramref name="equal"/> false, differs from) <paramref name="k"/>.</summary>
    private void JumpIfA(int k, string target, bool equal)
    {
        _e.Op(K.CeqsnAK, imm: Imm.Of(k));
        if (!equal)
        {
            _e.Goto(target);
            return;
        }

        var differs = NewLabel();
        _e.Goto(differs);
        _e.Goto(target);
        _e.Label(differs, keepA: true);
    }

    /// <summary>
    /// An ordered comparison worked out as C, the borrow of X - Y (X &lt; Y): the comparison is C when TrueWhenCarry,
    /// else not C; or Known when the operands tell it without code. A signed one flips both top bytes' bit 7, which makes
    /// it an unsigned one. A constant Y is turned into the X of the other way round (x &lt; k is not k - 1 &lt; x), as
    /// subc takes no constant.
    /// </summary>
    private (bool TrueWhenCarry, bool? Known)? Ordered(TirCompareOp op, B[] left, B[] right)
    {
        var signed = op is TirCompareOp.Lt or TirCompareOp.Le or TirCompareOp.Gt or TirCompareOp.Ge;
        var (x, y, trueWhenCarry) = op switch
        {
            TirCompareOp.Lt or TirCompareOp.LtUnsigned => (left, right, true),
            TirCompareOp.Ge or TirCompareOp.GeUnsigned => (left, right, false),
            TirCompareOp.Gt or TirCompareOp.GtUnsigned => (right, left, true),
            _ => (right, left, false),
        };

        var n = x.Length;
        if (y.All(b => b is BConst) && !x.All(b => b is BConst))
        {
            // X < k is not (k - 1 < X); X < smallest is never
            var k = new Val(y).ConstantValue;
            var smallest = signed ? SignedMin(n * 8) : 0;
            var unsignedK = n >= 8 ? (ulong)k : (ulong)k & ((1UL << (n * 8)) - 1);
            if ((signed && k == smallest) || (!signed && unsignedK == 0))
            {
                return (trueWhenCarry, !trueWhenCarry);
            }

            (x, y, trueWhenCarry) = (Val.Constant(k - 1, n).Bytes, x, !trueWhenCarry);
        }

        if (!Borrow(x, y, signed))
        {
            // nothing below zero unsigned: X < 0 is never
            return (trueWhenCarry, !trueWhenCarry);
        }

        return (trueWhenCarry, null);
    }

    /// <summary>
    /// C = the borrow of X - Y, byte by byte; signed: with both top bytes' bit 7 flipped. False when no byte needed an
    /// instruction (Y is zero and unsigned: no borrow).
    /// </summary>
    private bool Borrow(B[] x, B[] y, bool signed)
    {
        x = Settle(x);
        y = Settle(y);
        var n = x.Length;
        var chain = false;
        for (var i = 0; i < n; i++)
        {
            var xi = x[i];
            var yi = y[i];
            var flip = signed && i == n - 1;
            if (flip)
            {
                if (xi is BConst cx)
                {
                    xi = new BConst(cx.Value ^ 0x80);
                }

                if (yi is BConst cy)
                {
                    yi = new BConst(cy.Value ^ 0x80);
                }
                else
                {
                    LoadA(yi);
                    _e.Op(K.XorAK, imm: Imm.Of(0x80));
                    _e.Op(K.MovMA, P);
                    yi = new BMem(P);
                }
            }

            void LoadX()
            {
                LoadA(xi);
                if (flip && x[i] is not BConst)
                {
                    _e.Op(K.XorAK, imm: Imm.Of(0x80));
                }
            }

            if (!chain && yi is BConst { Value: 0 })
            {
                continue;
            }

            if (yi is BMem ym)
            {
                LoadX();
                _e.Op(chain ? K.SubcAM : K.SubAM, ym.Cell);
            }
            else if (!chain)
            {
                LoadX();
                OpA(K.SubAK, K.Nop, yi);
            }
            else if (yi is BConst { Value: 0 })
            {
                LoadX();
                _e.Op(K.SubcA);
            }
            else
            {
                LoadA(yi);
                _e.Op(K.MovMA, P);
                LoadX();
                _e.Op(K.SubcAM, P);
            }

            chain = true;
        }

        return chain;
    }

    /// <summary>A comparison whose bool is a value: 0 or 1 in a temporary.</summary>
    private Val MaterializeCompare(TirCompare compare)
    {
        var left = Bytes(ValueOf(compare.Left));
        var right = Bytes(ValueOf(compare.Right));
        var op = compare.Op;
        if (left.All(b => b is BConst) && right.All(b => b is BConst))
        {
            return Val.Constant(Compare(op, new Val(left).ConstantValue, new Val(right).ConstantValue, left.Length) ? 1 : 0, 1);
        }

        // the operand compared with zero, if one is
        var subject = right.All(b => b is BConst { Value: 0 }) ? compare.Left
            : left.All(b => b is BConst { Value: 0 }) ? compare.Right : null;
        if (Simplify(op, left, right, out var always) is not { } simple)
        {
            return Val.Constant(always ? 1 : 0, 1);
        }

        (op, left, right) = simple;

        // a value that is 0 or 1 (TIR's ranges say so) compared with 0: itself
        if (op is TirCompareOp.Ne && subject is not null && right.All(b => b is BConst { Value: 0 })
            && _program.Ranges is { } ranges && TirRange.BitsOf(subject.Type) > 0
            && ranges.RangeOf(subject) is { IsEmpty: false } range && range.Min >= 0 && range.Max <= 1 && left[0] is BMem)
        {
            return new Val([left[0]]);
        }

        var dest = TempFor(compare, 1)[0];
        if (op is TirCompareOp.Eq or TirCompareOp.Ne)
        {
            var l = Settle(left);
            var r = Settle(right);
            if (l.Length == 1 || r.All(b => b is BConst { Value: 0 }))
            {
                // A is 0 when they are equal: the bytes' differences or'd together
                LoadA(l[0]);
                if (r[0] is not BConst { Value: 0 })
                {
                    OpA(K.XorAK, K.XorAM, r[0]);
                }

                for (var i = 1; i < l.Length; i++)
                {
                    OpA(K.OrAK, K.OrAM, l[i]);
                }

                if (op == TirCompareOp.Ne)
                {
                    // 0 stays 0 (the skip), anything else becomes 1
                    _e.Op(K.CeqsnAK, imm: Imm.Of(0));
                    _e.Op(K.MovAK, imm: Imm.Of(1));
                }
                else
                {
                    // A - 1 borrows only from 0
                    _e.Op(K.SubAK, imm: Imm.Of(1));
                    _e.Op(K.MovAK, imm: Imm.Of(0));
                    _e.Op(K.SlcA);
                }

                _e.Op(K.MovMA, dest);
                return new Val([new BMem(dest)]);
            }

            var end = NewLabel();
            _e.Op(K.ClearM, dest);
            JumpIfEqual(l, r, end, op == TirCompareOp.Ne);
            _e.Op(K.MovAK, imm: Imm.Of(1));
            _e.Op(K.MovMA, dest);
            _e.Label(end);
            return new Val([new BMem(dest)]);
        }

        var carry = Ordered(op, left, right);
        if (carry is { Known: { } known })
        {
            return Val.Constant(known ? 1 : 0, 1);
        }

        if (carry!.Value.TrueWhenCarry)
        {
            _e.Op(K.MovAK, imm: Imm.Of(0));
            _e.Op(K.SlcA);
        }
        else
        {
            _e.Op(K.MovAK, imm: Imm.Of(1));
            _e.Op(K.SubcA);
        }

        _e.Op(K.MovMA, dest);
        return new Val([new BMem(dest)]);
    }
}
