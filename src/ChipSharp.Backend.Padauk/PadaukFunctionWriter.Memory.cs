using System.Globalization;
using System.Numerics;
using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// Addresses, loads and stores. An address the code shows (a slot's, a field's, a table's, plus constant offsets) is
/// followed to the byte itself: a load or store of a slot's or field's byte is one instruction on it, a load from a
/// constant table at a constant offset is the constant. Otherwise:
/// <list type="bullet">
/// <item>RAM at an offset the program works out: the address's low byte in p, then idxm (the RAM of every Padauk chip
/// is at most 256 bytes, so the address's high byte is 0 and idxm reads only p's low byte, as SDCC's code takes it).</item>
/// <item>A constant table of at most 255 bytes at a worked-out offset: a call of its reader, <c>pcadd a</c> right in front
/// of its <c>ret k</c> words, with the offset plus 1 in A.</item>
/// <item>An address that may be either (SDCC's generic pointer: bit 15 set for program memory): <c>cs_gread</c>, which
/// reads RAM with idxm or calls the program word with the address's <c>ret k</c>.</item>
/// </list>
/// An address used as a number (passed, stored, compared) is two bytes: a RAM byte's address and 0, or a table's word
/// address plus 0x8000.
/// </summary>
internal sealed partial class PadaukFunctionWriter
{
    /// <summary>The address <paramref name="instruction"/> makes.</summary>
    private Val Address(TirInstruction instruction)
    {
        var value = instruction switch
        {
            TirSlotAddress slot => MakeAddress(new PadaukAddress(new RamRoot(
                _parameterSlots.TryGetValue(slot.Slot, out var cells) ? cells : _slots[slot.Slot], slot.Slot, null), 0, null)),
            TirGlobalAddress { Global: { IsConstant: true } global } => MakeAddress(new PadaukAddress(new RomRoot(global), 0,
                null)),
            TirGlobalAddress global => MakeAddress(new PadaukAddress(
                new RamRoot(GlobalCell(global.Global), null, global.Global), 0, null)),
            TirFieldAddress field => MakeAddress(Offset(AddressOf(field.Address),
                checked((int)_program.Layout.OffsetOf(field.StructType, field.FieldIndex)))),
            TirArrayData data => MakeAddress(Offset(AddressOf(data.Array), _program.Layout.ArrayDataOffset)),
            TirArrayObject arrayObject => MakeAddress(Offset(AddressOf(arrayObject.Data), -_program.Layout.ArrayDataOffset)),
            TirElementAddress element => MakeAddress(Index(AddressOf(element.Address), ValueOf(element.Index),
                Size(element.ElementType), element)),
            TirTypeAddress type => new Val([new BImm(Imm.Low(DescriptorSymbol(type.TypeDescriptor))), new BConst(0)]),
            TirPtrToInt toInt => Extend(Bytes(ValueOf(toInt.Address)), Size(toInt.Type), Extension.Zero),
            TirIntToPtr toPointer => Pointer(ValueOf(toPointer.Value)),
            _ => throw new InvalidOperationException(instruction.ToString()),
        };

        // an address the code uses as a number, worked out once where it is made
        if (value.Address is { } address && value.Bytes.Length == 0 && UsedAsNumber(instruction))
        {
            value.Bytes = Materialize(address, TempFor(instruction, 2));
        }

        return value;
    }

    private Val Pointer(Val number)
    {
        var bytes = Bytes(number);
        return new Val([bytes[0], bytes.Length > 1 ? bytes[1] : new BConst(0)]);
    }

    /// <summary>True when a use of <paramref name="value"/> needs its bytes, not only where it points.</summary>
    private bool UsedAsNumber(TirValue value) => _block.Any(instruction => instruction.Operands.Contains(value)
        && instruction switch
        {
            TirPointerLoad load => load.Address != value,
            TirPointerStore store => store.Address != value || store.Value == value,
            TirFieldAddress or TirArrayData or TirArrayObject or TirArrayLength or TirTypeOf or TirNullCheck => false,
            TirElementAddress element => element.Address != value,
            _ => true,
        });

    /// <summary>The symbol of a type descriptor: the runtime's (the string types, padauk_string_types.s).</summary>
    private string DescriptorSymbol(TirTypeDescriptor descriptor) => descriptor.ExternalSymbol is { } symbol
        ? _needs.External(symbol)
        : throw new ChipSharpException($"The program needs the type descriptor of {descriptor.Name}, an object's: " +
            "ChipSharp's own Padauk back end has no objects. " + PadaukProgram.SdccAdvice);

    private Cell GlobalCell(TirGlobal global) => new(new SymbolBase(_program.GlobalSymbols[global], false), 0);

    /// <summary>A value for an address: its bytes now when the linker knows them, else when it is used as a number.</summary>
    private Val MakeAddress(PadaukAddress address)
    {
        if (address.Index is not null)
        {
            return new Val([], address);
        }

        return address.Root switch
        {
            RamRoot ram => new Val([new BImm(Imm.AddressOf(ram.Base.At(address.Offset))), new BConst(0)], address),
            RomRoot rom => new Val(RomPointer(rom.Global, address.Offset), address),
            PointerRoot pointer when address.Offset == 0 => new Val(Bytes(pointer.Pointer), address),
            _ => new Val([], address),
        };
    }

    /// <summary>A pointer into a constant table: its word address and 0x8000 (SDCC's generic pointer to program memory).</summary>
    private B[] RomPointer(TirGlobal global, int offset)
    {
        var symbol = _program.GlobalSymbols[global];
        var plus = offset == 0 ? "" : (offset > 0 ? "+" : "-") + Math.Abs(offset).ToString(CultureInfo.InvariantCulture);
        return [new BImm(Imm.Low(symbol + plus)), new BImm(Imm.HighOf(symbol + "+0x8000" + plus))];
    }

    /// <summary>Where an operand that is an address points.</summary>
    private PadaukAddress AddressOf(TirValue value)
    {
        var known = ValueOf(value);
        return known.Address ?? new PadaukAddress(new PointerRoot(known, TirMemoryOf.Address(value)), 0, null);
    }

    private static PadaukAddress Offset(PadaukAddress address, int offset) => address with { Offset = address.Offset + offset };

    /// <summary>
    /// The address of element <paramref name="index"/> of <paramref name="size"/>-byte elements from
    /// <paramref name="address"/>: a constant index is an offset; another is worked out into a byte offset of one byte
    /// (RAM, a small table) or two.
    /// </summary>
    private PadaukAddress Index(PadaukAddress address, Val index, int size, TirValue owner)
    {
        var indexBytes = Bytes(index);
        if (indexBytes.All(b => b is BConst))
        {
            return Offset(address, checked((int)(new Val(indexBytes).ConstantValue * size)));
        }

        var width = OffsetWidth(address.Root);
        var low = new B[width];
        for (var i = 0; i < width; i++)
        {
            low[i] = i < indexBytes.Length ? indexBytes[i] : Sign(indexBytes[^1]);
        }

        Val offset;
        if (size == 1)
        {
            offset = new Val(low);
        }
        else
        {
            var dest = TempFor(owner, width);
            var bytes = BitOperations.IsPow2((uint)size)
                ? Shift(TirBinaryOp.Shl, low, Val.Constant(BitOperations.Log2((uint)size), width).Bytes, dest)
                : Multiply(low, Val.Constant(size, width).Bytes, dest);
            offset = new Val(bytes);
        }

        if (address.Index is { } before)
        {
            var dest = TempFor(owner, width);
            offset = new Val(AddSub(false, Widen(Bytes(before), width), offset.Bytes, dest));
        }

        return address with { Index = offset };
    }

    private static B[] Widen(B[] bytes, int width) =>
        [.. Enumerable.Range(0, width).Select(i => i < bytes.Length ? bytes[i] : new BConst(0))];

    /// <summary>The bytes an offset into <paramref name="root"/> needs: one in RAM and in a table of at most 255 bytes.</summary>
    private int OffsetWidth(PadaukRoot root) => root switch
    {
        RamRoot => 1,
        RomRoot rom when PadaukData.Size(_program, rom.Global) <= 255 => 1,
        PointerRoot { Memory: TirMemory.Variables } => 1,
        _ => 2,
    };

    /// <summary>A value's bytes; an address not used as a number before is worked out now, into scratch.</summary>
    private B[] Bytes(Val value) =>
        value.Bytes.Length > 0 || value.Address is null ? value.Bytes : Materialize(value.Address, Scratch(2));

    /// <summary>The two bytes of <paramref name="address"/>, worked out into <paramref name="cells"/> where they are not constants.</summary>
    private B[] Materialize(PadaukAddress address, Cell[] cells)
    {
        B[] start = address.Root switch
        {
            RamRoot ram => [new BImm(Imm.AddressOf(ram.Base.At(address.Offset))), new BConst(0)],
            RomRoot rom => RomPointer(rom.Global, address.Offset),
            PointerRoot pointer => Bytes(pointer.Pointer),
            _ => throw new InvalidOperationException(),
        };
        if (address.Root is PointerRoot && address.Offset != 0)
        {
            start = address.Index is null
                ? AddSub(false, start, Val.Constant(address.Offset, 2).Bytes, cells)
                : AddSub(false, start, Val.Constant(address.Offset, 2).Bytes, Scratch(2));
        }

        if (address.Index is not { } index)
        {
            return start;
        }

        var offset = Bytes(index);
        if (address.Root is RamRoot || address.Root is PointerRoot { Memory: TirMemory.Variables })
        {
            // RAM: one byte, the high one 0
            var low = AddSub(false, [start[0]], [offset[0]], [cells[0]]);
            return [low[0], new BConst(0)];
        }

        return AddSub(false, start, Widen(offset, 2), cells);
    }

    // ---- loads ----

    /// <summary>A load of <paramref name="size"/> bytes from <paramref name="address"/>, the value of <paramref name="owner"/>.</summary>
    private Val LoadFrom(PadaukAddress address, int size, bool isVolatile, TirValue owner)
    {
        switch (address.Root)
        {
            case RamRoot ram when address.Index is null:
            {
                var start = ram.Base.At(address.Offset);
                var stable = !isVolatile && !(ram.Global is { } global && _unit.Context == PadaukContext.Main
                    && _program.WrittenByInterrupt.Contains(global))
                    && !WrittenBetween(_index, LastUse(owner), instruction => WritesMemory(instruction, ram));
                if (stable)
                {
                    return Val.OfCells(start, size);
                }

                var copy = TempFor(owner, size);
                Copy(copy, Val.OfCells(start, size, isVolatile));
                return Val.OfCells(copy[0], size);
            }

            case RomRoot rom when address.Index is null:
            {
                var data = PadaukData.Initial(_program, rom.Global);
                return new Val([.. Enumerable.Range(0, size).Select(i => address.Offset + i is var at && at >= 0
                    && at < data.Length ? data[at] : new BConst(0))]);
            }

            case RamRoot or PointerRoot { Memory: TirMemory.Variables }:
            {
                var dest = TempFor(owner, size);
                var low = Materialize(address, Scratch(2))[0];
                LoadA(low);
                _e.Op(K.MovMA, P);
                for (var i = 0; i < size; i++)
                {
                    if (i > 0)
                    {
                        _e.Op(K.IncM, P);
                    }

                    _e.Op(K.IdxmAM, P);
                    _e.Op(K.MovMA, dest[i]);
                }

                return Val.OfCells(dest[0], size);
            }

            case RomRoot rom when OffsetWidth(rom) == 1:
            {
                // the table's reader: pcadd jumps over itself by A, onto the ret k of the byte
                var dest = TempFor(owner, size);
                var offset = Bytes(address.Index!)[0];
                if (offset is not BMem)
                {
                    var cell = Scratch(1)[0];
                    Copy([cell], new Val([offset]));
                    offset = new BMem(cell);
                }

                var reader = _needs.Reader(rom.Global, _program.GlobalSymbols[rom.Global]);
                for (var i = 0; i < size; i++)
                {
                    LoadA(offset);
                    _e.Op(K.AddAK, imm: Imm.Of(address.Offset + 1 + i));
                    _e.Call(reader);
                    _e.Op(K.MovMA, dest[i]);
                }

                return Val.OfCells(dest[0], size);
            }

            default:
            {
                // RAM or program memory: the generic pointer's bit 15 says which (cs_gread)
                var dest = TempFor(owner, size);
                var pointer = Scratch(2);
                var bytes = Materialize(address, pointer);
                Copy(pointer, new Val(bytes));
                for (var i = 0; i < size; i++)
                {
                    if (i > 0)
                    {
                        _e.Op(K.IncM, pointer[0]);
                        _e.Op(K.AddcM, pointer[1]);
                    }

                    _e.Op(K.MovAM, pointer[0]);
                    _e.Op(K.MovMA, P);
                    _e.Op(K.MovAM, pointer[1]);
                    _e.Call(_needs.GenericRead());
                    _e.Op(K.MovMA, dest[i]);
                }

                return Val.OfCells(dest[0], size);
            }
        }
    }

    /// <summary>True when <paramref name="instruction"/> may write the RAM <paramref name="root"/> names.</summary>
    private static bool WritesMemory(TirInstruction instruction, RamRoot root) => instruction switch
    {
        TirStore store => store.Slot == root.Slot,
        TirPointerStore store => TirMemoryOf.Root(store.Address) switch
        {
            TirSlotAddress slot => slot.Slot == root.Slot,
            TirGlobalAddress global => global.Global == root.Global,
            _ => true,
        },
        TirCall => true,
        _ => false,
    };

    // ---- stores ----

    private void StoreTo(PadaukAddress address, Val value)
    {
        var bytes = Bytes(value);
        switch (address.Root)
        {
            case RamRoot ram when address.Index is null:
                Copy([.. Enumerable.Range(0, bytes.Length).Select(i => ram.Base.At(address.Offset + i))], new Val(bytes));
                return;
            case RomRoot:
                throw new ChipSharpException($"{_function.Name} writes into a constant: program memory cannot be written.");
            default:
            {
                // RAM: an address of program memory cannot be written, so its low byte is the RAM byte's
                var low = Materialize(address, Scratch(2))[0];
                LoadA(low);
                _e.Op(K.MovMA, P);
                for (var i = 0; i < bytes.Length; i++)
                {
                    if (i > 0)
                    {
                        _e.Op(K.IncM, P);
                    }

                    LoadA(bytes[i]);
                    _e.Op(K.IdxmMA, P);
                }

                return;
            }
        }
    }
}
