using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// Calls. A function of the program gets its arguments in its parameters' cells (in its frame, as many bytes as the
/// values passed need, none for a constant) and gives its result in A (one byte) or in its result's cells. A function
/// of the runtime is called as SDCC calls it (docs/contributing/padauk-backend.md, "Calling the runtime"): a reentrant
/// one's arguments pushed, the last first, each low byte first and padded to an even size (push af pushes A and FLAG,
/// and the FLAG byte is then written with idxm through p); another's in its <c>_name_PARM_n</c> cells; a result of more
/// than two bytes through a RAM address pushed last; the caller pops what it pushed.
/// </summary>
internal sealed partial class PadaukFunctionWriter
{
    private void WriteCall(TirCall call)
    {
        if (call.Callee.Kind == TirFunctionKind.Defined)
        {
            ProgramCall(call);
            return;
        }

        var symbol = _program.ExternalSymbols[call.Callee];
        if (symbol is "memset" or "memcpy" or "memmove")
        {
            LibraryCall(call, symbol);
            return;
        }

        RuntimeCall(call, symbol);
    }

    private void ProgramCall(TirCall call)
    {
        var callee = _program.Unit(call.Callee, _unit.Context);
        _unit.Callees.Add(callee);
        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var place = callee.Parameters[i];
            if (place.Constant is not null || place.Stored == 0)
            {
                continue;
            }

            Copy([.. Enumerable.Range(0, place.Stored).Select(j => new Cell(callee.Frame, place.Offset + j))],
                new Val(Bytes(ValueOf(call.Arguments[i]))));
        }

        _e.Call(callee.Symbol);
        if (!call.HasResult)
        {
            return;
        }

        var size = Size(call.Type);
        var result = callee.Result;
        switch (result.Kind)
        {
            case ResultKind.Constant:
                _values[call] = Val.Constant(result.Constant, size);
                break;
            case ResultKind.A:
            {
                var cell = TempFor(call, 1)[0];
                _e.Op(K.MovMA, cell);
                _values[call] = Extend([new BMem(cell)], size, result.Extension);
                break;
            }

            default:
            {
                // the callee's cells, until a call that may write them (the next call's arguments are such a write)
                // or until that call, when it is the runtime's and the value only its argument: the runtime's cells and
                // the stack are not the program's frames
                var cells = new Cell(callee.Frame, result.Offset);
                var next = NextCall();
                if (LastUse(call) < next || (LastUse(call) == next && OnlyRuntimeArgument(call, next)))
                {
                    _values[call] = Extend(Val.OfCells(cells, result.Stored).Bytes, size, result.Extension);
                    break;
                }

                var copy = TempFor(call, result.Stored);
                Copy(copy, Val.OfCells(cells, result.Stored));
                _values[call] = Extend(Val.OfCells(copy[0], result.Stored).Bytes, size, result.Extension);
                break;
            }
        }
    }

    /// <summary>
    /// The cells argument <paramref name="index"/> of <paramref name="call"/> is copied into: a parameter's of the
    /// program's (as many as it keeps), the runtime's _PARM_ cells; null for one that is pushed or is a constant.
    /// </summary>
    private Cell[]? ArgumentCells(TirCall call, int index)
    {
        if (call.Callee.Kind == TirFunctionKind.Defined)
        {
            var place = _program.Unit(call.Callee, _unit.Context).Parameters[index];
            return place.Constant is not null || place.Stored == 0
                ? null
                : [.. Enumerable.Range(0, place.Stored).Select(j => new Cell(_program.Unit(call.Callee, _unit.Context).Frame, place.Offset + j))];
        }

        var symbol = _program.ExternalSymbols[call.Callee];
        if (symbol is "memset" or "memcpy" or "memmove" || HardwareContract.Find(symbol) is { Reentrant: true }
            || call.Callee.Parameters[index].Type.IsAggregate)
        {
            return null;
        }

        var cells = new Cell(new SymbolBase($"_{symbol}_PARM_{index + 1}", true), 0);
        return [.. Enumerable.Range(0, Size(call.Callee.Parameters[index].Type)).Select(cells.At)];
    }

    /// <summary>True when every use of <paramref name="value"/> at the block's instruction <paramref name="at"/> is an argument of a call of the runtime.</summary>
    private bool OnlyRuntimeArgument(TirValue value, int at) =>
        at < _block.Count && _block[at] is TirCall { Callee.Kind: TirFunctionKind.External } call
        && call.Arguments.Any(argument => argument == value || MadeFrom(argument, value));

    /// <summary>True when <paramref name="value"/> is <paramref name="from"/> through conversions.</summary>
    private static bool MadeFrom(TirValue value, TirValue from) =>
        value == from || (value is TirConvert convert && MadeFrom(convert.Value, from));

    /// <summary>The index of the block's next call after the one being written, or the block's length.</summary>
    private int NextCall()
    {
        for (var i = _index + 1; i < _block.Count; i++)
        {
            if (_block[i] is TirCall)
            {
                return i;
            }
        }

        return _block.Count;
    }

    private void RuntimeCall(TirCall call, string symbol)
    {
        var name = _needs.External(symbol);
        var reentrant = HardwareContract.Find(symbol) is { Reentrant: true };
        var sizes = call.Callee.Parameters.Select(parameter => parameter.Type.IsAggregate
            ? throw new ChipSharpException($"{_function.Name} passes a {parameter.Type} to the runtime's {symbol}: " +
                "ChipSharp's own Padauk back end passes numbers, bools and addresses to the runtime. " + PadaukProgram.SdccAdvice)
            : Size(parameter.Type)).ToList();
        var resultSize = call.HasResult ? Size(call.Type) : 0;
        if (call.Type.IsAggregate)
        {
            throw new ChipSharpException($"The runtime's {symbol} returns a {call.Type}: ChipSharp's own Padauk back end " +
                "takes numbers, bools and addresses from the runtime. " + PadaukProgram.SdccAdvice);
        }

        var pushed = 0;
        Cell[]? buffer = null;
        if (reentrant)
        {
            // the last argument first, each low byte first; p is kept on the FLAG byte of the last push af that needed it
            var pushes = 0;
            var pAt = -1;
            for (var i = call.Arguments.Count - 1; i >= 0; i--)
            {
                var bytes = Bytes(ValueOf(call.Arguments[i]));
                for (var b = 0; b < sizes[i]; b += 2)
                {
                    LoadA(b < bytes.Length ? bytes[b] : new BConst(0));
                    _e.Op(K.Pushaf);
                    pushes++;
                    pushed += 2;
                    if (b + 1 >= sizes[i])
                    {
                        continue;
                    }

                    if (pAt < 0)
                    {
                        _e.Io(K.MovAIo, "sp");
                        _e.Op(K.AddAK, imm: Imm.Of(-1));
                        _e.Op(K.MovMA, P);
                    }
                    else if (pushes - pAt == 1)
                    {
                        _e.Op(K.IncM, P);
                        _e.Op(K.IncM, P);
                    }
                    else
                    {
                        _e.Op(K.MovAK, imm: Imm.Of(2 * (pushes - pAt)));
                        _e.Op(K.AddMA, P);
                    }

                    pAt = pushes;
                    LoadA(b + 1 < bytes.Length ? bytes[b + 1] : new BConst(0));
                    _e.Op(K.IdxmMA, P);
                }
            }
        }
        else
        {
            for (var i = 0; i < call.Arguments.Count; i++)
            {
                var cells = new Cell(new SymbolBase($"{name}_PARM_{i + 1}", true), 0);
                _needs.External($"{symbol}_PARM_{i + 1}");
                Copy([.. Enumerable.Range(0, sizes[i]).Select(cells.At)], new Val(Bytes(ValueOf(call.Arguments[i]))));
            }
        }

        if (resultSize > 2)
        {
            // more than two bytes: where to put them, a RAM address pushed last
            buffer = TempFor(call, resultSize);
            _e.Op(K.MovAK, imm: Imm.AddressOf(buffer[0]));
            _e.Op(K.Pushaf);
            pushed += 2;
        }

        _e.Call(name);
        if (resultSize is 1 or 2)
        {
            var cell = TempFor(call, resultSize);
            _e.Op(K.MovMA, cell[0]);
            if (resultSize == 2)
            {
                // 16 bits: the low byte in A, the high one in p
                _e.Op(K.MovAM, P);
                _e.Op(K.MovMA, cell[1]);
            }

            _values[call] = Val.OfCells(cell[0], resultSize);
        }
        else if (buffer is not null)
        {
            _values[call] = Val.OfCells(buffer[0], resultSize);
        }

        Pop(pushed);
    }

    /// <summary>Takes <paramref name="bytes"/> off the stack: a pop af each (A and FLAG), or SP less them.</summary>
    private void Pop(int bytes)
    {
        if (bytes == 0)
        {
            return;
        }

        if (bytes <= 6)
        {
            for (var i = 0; i < bytes; i += 2)
            {
                _e.Op(K.Popaf);
            }

            return;
        }

        _e.Io(K.MovAIo, "sp");
        _e.Op(K.AddAK, imm: Imm.Of(-bytes));
        _e.Io(K.MovIoA, "sp");
    }

    /// <summary>
    /// memset, memcpy and memmove, which the program calls for a span's Fill, Clear and CopyTo: a loop of the program's
    /// own here (the chips' runtime has no C library), on RAM, from RAM or a table.
    /// </summary>
    private void LibraryCall(TirCall call, string symbol)
    {
        var destination = Scratch(1)[0];
        var count = Scratch(2);
        var to = Bytes(ValueOf(call.Arguments[0]));
        Copy([destination], new Val([to[0]]));
        var countBytes = Bytes(ValueOf(call.Arguments[2]));
        Copy(count, new Val(countBytes));
        var loop = NewLabel();
        var end = NewLabel();
        if (symbol == "memset")
        {
            var fill = Scratch(1)[0];
            Copy([fill], new Val([Bytes(ValueOf(call.Arguments[1]))[0]]));
            _e.Label(loop);
            CountDown(count, end);
            _e.Op(K.MovAM, destination);
            _e.Op(K.MovMA, P);
            _e.Op(K.MovAM, fill);
            _e.Op(K.IdxmMA, P);
            _e.Op(K.IncM, destination);
            _e.Goto(loop);
            _e.Label(end);
            return;
        }

        // memmove: from the end when the destination is above the source in RAM; a table (bit 15) is never
        // overlapped
        var from = Scratch(2);
        Copy(from, new Val(Bytes(ValueOf(call.Arguments[1]))));
        var backward = NewLabel();
        if (symbol == "memmove")
        {
            // destination > source (both RAM, source's high byte 0): copy from the last byte down
            _e.Op(K.MovAM, from[1]);
            _e.Op(K.CeqsnAK, imm: Imm.Of(0));
            _e.Goto(loop);
            _e.Op(K.MovAM, from[0]);
            _e.Op(K.SubAM, destination);
            _e.Io(K.T0snIo, Flag, CarryBit);
            _e.Goto(backward);
        }

        _e.Label(loop);
        CountDown(count, end);
        _e.Op(K.MovAM, from[0]);
        _e.Op(K.MovMA, P);
        _e.Op(K.MovAM, from[1]);
        _e.Call(_needs.GenericRead());
        _e.Op(K.XchAM, destination);
        _e.Op(K.MovMA, P);
        _e.Op(K.XchAM, destination);
        _e.Op(K.IdxmMA, P);
        _e.Op(K.IncM, destination);
        _e.Op(K.IncM, from[0]);
        _e.Op(K.AddcM, from[1]);
        _e.Goto(loop);
        if (symbol == "memmove")
        {
            // backward: both addresses moved to their last byte
            _e.Label(backward);
            _e.Op(K.MovAM, count[0]);
            _e.Op(K.AddMA, destination);
            _e.Op(K.AddMA, from[0]);
            var back = NewLabel();
            _e.Label(back);
            CountDown(count, end);
            _e.Op(K.DecM, destination);
            _e.Op(K.DecM, from[0]);
            _e.Op(K.MovAM, from[0]);
            _e.Op(K.MovMA, P);
            _e.Op(K.IdxmAM, P);
            _e.Op(K.XchAM, destination);
            _e.Op(K.MovMA, P);
            _e.Op(K.XchAM, destination);
            _e.Op(K.IdxmMA, P);
            _e.Goto(back);
        }

        _e.Label(end);
    }

    /// <summary>Goes to <paramref name="end"/> when the count (2 bytes) is 0, else counts it down by one.</summary>
    private void CountDown(Cell[] count, string end)
    {
        _e.Op(K.MovAM, count[0]);
        _e.Op(K.OrAM, count[1]);
        _e.Op(K.CeqsnAK, imm: Imm.Of(0));
        var go = NewLabel();
        _e.Goto(go);
        _e.Goto(end);
        _e.Label(go);
        _e.Op(K.DecM, count[0]);
        _e.Op(K.SubcM, count[1]);
    }
}
