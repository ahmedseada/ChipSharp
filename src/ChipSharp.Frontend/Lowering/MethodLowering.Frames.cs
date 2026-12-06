using ChipSharp.Frontend.Il;
using ChipSharp.Ir;

namespace ChipSharp.Frontend.Lowering;

/// <summary>
/// The handler frames of a method in a program that catches exceptions (see <see cref="ExceptionFrames"/>), as TIR:
/// <list type="bullet">
/// <item>Each frame is a slot of the function, <see cref="ExceptionFrames.FrameWords"/> pointers, which the runtime fills
/// (src/ChipSharp.Runtime.Shared/chipsharp_catch.c).</item>
/// <item>Where a try block starts, before its code, a block for each frame that starts there, the outermost first:
/// <c>call chipsharp_try_enter(frame, catches)</c>, which links the frame and returns 0, and again 1 when an exception
/// comes; on 1, a block that puts the exception (<c>chipsharp_try_caught</c>) in the frame's local and goes to its
/// landing. A jump to the start from inside some of those try blocks (a loop in one) goes past their frames' blocks.</item>
/// <item>Before an instruction <see cref="IlFrames.Pops"/> names, <c>call chipsharp_try_leave(frame)</c> for each frame
/// it takes off the chain.</item>
/// <item>The function's locals (and arguments) that the code of a try block writes or takes the address of are
/// <see cref="TirSlot.IsVolatile"/>: in memory, so that the handler reads what the try block wrote last. The others are
/// as they were where the try block started, which is what the second return of chipsharp_try_enter finds.</item>
/// </list>
/// </summary>
internal sealed partial class MethodLowering
{
    /// <summary>The slot of each frame, by its index.</summary>
    private readonly Dictionary<int, TirSlot> _frameSlots = [];

    /// <summary>
    /// Gives the blocks that start try blocks their entries (<see cref="IlBlock.Entries"/>), each frame its slot, and
    /// the slots the try blocks write their volatility; once every block has its TIR block.
    /// </summary>
    private void SetUpFrames()
    {
        if (_body.Frames.Count == 0)
        {
            return;
        }

        foreach (var block in _blocks)
        {
            var frames = _body.Frames.List.Where(frame => frame.TryOffset == block.Offset)
                .OrderByDescending(frame => frame.TryEnd).ThenBy(frame => frame.Index).ToList();
            if (frames.Count == 0)
            {
                continue;
            }

            block.Frames = frames;
            List<TirBlock> entries = [block.Tir];
            for (var k = 1; k <= frames.Count; k++)
            {
                entries.Add(_function.AddBlock($"{IlPrinter.Label(block.Offset)}_try{k}"));
            }

            block.Entries = entries;
        }

        // a slot for each depth of try blocks: two frames of one depth are never on the chain together (the try block
        // after another starts once the first is left; one in a catch once the exception took the catch's frame off)
        var slots = new Dictionary<int, TirSlot>();
        foreach (var frame in _body.Frames.List)
        {
            var depth = _body.Frames.List.Count(outer => outer != frame && outer.TryOffset <= frame.TryOffset
                && outer.TryEnd >= frame.TryEnd && outer.TryEnd - outer.TryOffset > frame.TryEnd - frame.TryOffset);
            if (!slots.TryGetValue(depth, out var slot))
            {
                slot = AddSlot($"frame{depth}", new TirArrayType(TirType.Ptr, ExceptionFrames.FrameWords));
                slots.Add(depth, slot);
            }

            _frameSlots[frame.Index] = slot;
        }

        foreach (var instruction in _body.Instructions.Where(i => _body.Frames.List.Any(frame => frame.Contains(i.Offset))))
        {
            switch (instruction.OpCode)
            {
                case >= IlOpCode.Stloc_0 and <= IlOpCode.Stloc_3 or IlOpCode.Stloc_S or IlOpCode.Stloc
                    or IlOpCode.Ldloca_S or IlOpCode.Ldloca when instruction.LocalIndex is { } local
                    && local < _localSlots.Length:
                    _localSlots[local].IsVolatile = true;
                    break;

                case IlOpCode.Starg_S or IlOpCode.Starg or IlOpCode.Ldarga_S or IlOpCode.Ldarga
                    when instruction.ArgumentIndex is { } argument && argument < _argumentSlots.Length
                    && _argumentSlots[argument] is { } slot:
                    slot.IsVolatile = true;
                    break;
            }
        }
    }

    /// <summary>
    /// The frames of <paramref name="block"/>, a block that starts try blocks, set up in its entries; the TIR block then
    /// is the block's code.
    /// </summary>
    private void EnterFrames(IlBlock block)
    {
        var entries = block.Entries!;
        for (var k = 0; k < block.Frames.Count; k++)
        {
            var frame = block.Frames[k];
            var slot = _frameSlots[frame.Index];
            _ir.Block = entries[k];
            var entered = _ir.Call(_program.TryEnter, _ir.AddressOf(slot), _program.CatchTable(frame, _method.Assembly, _ir));
            var landed = _function.AddBlock($"{IlPrinter.Label(block.Offset)}_landed{k + 1}");
            _ir.Branch(_ir.Compare(TirCompareOp.Ne, entered, _ir.Const(TirType.I32, 0)), landed, entries[k + 1]);

            // an exception came: in the frame's local, then to the landing, with nothing on the stack
            _ir.Block = landed;
            _ir.Store(_localSlots[frame.ExceptionLocal], _ir.Call(_program.TryCaught, _ir.AddressOf(slot)));
            var landing = BlockAt(frame.Landing);
            landing.EntryStack ??= [];
            _ir.Jump(landing.Tir);
        }

        _ir.Block = block.Code;
    }

    /// <summary>Takes the frames <see cref="IlFrames.Pops"/> names for the instruction at <paramref name="offset"/> off the chain.</summary>
    private void PopFrames(int offset)
    {
        if (_body.Frames.Pops.TryGetValue(offset, out var frames))
        {
            foreach (var frame in frames)
            {
                _ir.Call(_program.TryLeave, _ir.AddressOf(_frameSlots[frame]));
            }
        }
    }

    /// <summary>
    /// The TIR block a jump from the instruction being translated to <paramref name="target"/> goes to: past the frames
    /// of the try blocks it starts that the instruction is inside (the IL it stands for, for one added after the
    /// method's: <see cref="IlFrames.Origins"/>).
    /// </summary>
    private TirBlock TirOf(IlBlock target)
    {
        if (target.Entries is not { } entries)
        {
            return target.Tir;
        }

        var from = _body.Frames.Origins.TryGetValue(_instruction.Offset, out var origin) ? origin : _instruction.Offset;
        return entries[target.Frames.Count(frame => frame.Contains(from))];
    }
}
