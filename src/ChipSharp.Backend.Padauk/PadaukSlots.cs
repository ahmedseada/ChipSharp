using ChipSharp.Ir;

namespace ChipSharp.Backend.Padauk;

/// <summary>
/// Where a function's slots are in its frame: two slots whose lives never meet share cells (a loop counter of one loop
/// and of the next). A slot lives from a store to the last use of the values loaded from it, which may be its cells
/// themselves (see <see cref="PadaukFunctionWriter"/>); the lives come from a liveness pass over the blocks, the slots
/// then placed first fit, each at the lowest offset no slot it meets has.
/// </summary>
internal static class PadaukSlots
{
    /// <summary>The offset of each of <paramref name="used"/> from the slots' start, and the slots' bytes.</summary>
    public static (Dictionary<TirSlot, int> Offsets, int Size) Place(TirFunction function, HashSet<TirSlot> used,
        HashSet<TirSlot> alone, Func<TirType, int> size, Func<IReadOnlyList<TirInstruction>, Dictionary<TirValue, int>> lastUses)
    {
        var shared = used.Where(slot => !alone.Contains(slot)).ToHashSet();
        var meets = used.ToDictionary(slot => slot, _ => new HashSet<TirSlot>());

        // liveness by blocks: what a block reads before it writes, and what it writes
        var reads = function.Blocks.ToDictionary(block => block, _ => new HashSet<TirSlot>());
        var writes = function.Blocks.ToDictionary(block => block, _ => new HashSet<TirSlot>());
        foreach (var block in function.Blocks)
        {
            foreach (var instruction in block.Instructions)
            {
                if (instruction is TirLoad load && shared.Contains(load.Slot) && !writes[block].Contains(load.Slot))
                {
                    reads[block].Add(load.Slot);
                }
                else if (instruction is TirStore store && shared.Contains(store.Slot))
                {
                    writes[block].Add(store.Slot);
                }
            }
        }

        var liveIn = function.Blocks.ToDictionary(block => block, _ => new HashSet<TirSlot>());
        var liveOut = function.Blocks.ToDictionary(block => block, _ => new HashSet<TirSlot>());
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var block in function.Blocks.Reverse())
            {
                var output = new HashSet<TirSlot>();
                foreach (var target in block.Terminator?.Targets ?? [])
                {
                    output.UnionWith(liveIn[target]);
                }

                var input = new HashSet<TirSlot>(output);
                input.ExceptWith(writes[block]);
                input.UnionWith(reads[block]);
                if (!input.SetEquals(liveIn[block]) || !output.SetEquals(liveOut[block]))
                {
                    liveIn[block] = input;
                    liveOut[block] = output;
                    changed = true;
                }
            }
        }

        // within each block, backwards: a store meets every slot live after it; a load's slot lives to its value's
        // last use
        var copies = new List<(TirSlot To, TirSlot From)>();
        foreach (var block in function.Blocks)
        {
            var instructions = block.Instructions;
            var last = lastUses(instructions);
            var endsAt = new Dictionary<int, List<TirSlot>>();
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i] is TirLoad load && shared.Contains(load.Slot))
                {
                    var end = last.GetValueOrDefault(load, i);
                    if (!endsAt.TryGetValue(end, out var list))
                    {
                        endsAt[end] = list = [];
                    }

                    list.Add(load.Slot);
                }
            }

            var live = new HashSet<TirSlot>(liveOut[block]);
            for (var i = instructions.Count - 1; i >= 0; i--)
            {
                // what is live after instruction i, before the loads whose values it is the last to use
                var after = new HashSet<TirSlot>(live);
                foreach (var slot in endsAt.GetValueOrDefault(i) ?? [])
                {
                    live.Add(slot);
                }

                switch (instructions[i])
                {
                    case TirStore store when shared.Contains(store.Slot):
                        // a copy of another slot whose loaded value only this store uses: the two may be one
                        var copied = store.Value is TirLoad { Slot: var from } copy && shared.Contains(from)
                            && from != store.Slot && last.GetValueOrDefault(copy) == i && !after.Contains(from)
                            && size(from.Type) == size(store.Slot.Type)
                            ? from
                            : null;
                        if (copied is not null)
                        {
                            copies.Add((store.Slot, copied));
                        }

                        foreach (var other in live.Where(other => other != store.Slot && other != copied))
                        {
                            meets[store.Slot].Add(other);
                            meets[other].Add(store.Slot);
                        }

                        live.Remove(store.Slot);
                        break;
                    case TirLoad load when shared.Contains(load.Slot):
                        live.Add(load.Slot);
                        break;
                }
            }
        }

        // the copies whose two slots never meet otherwise: one class, the same cells (the copy then copies nothing);
        // any other copy's two slots meet
        var classOf = used.ToDictionary(slot => slot, slot => new HashSet<TirSlot> { slot });
        foreach (var (to, from) in copies)
        {
            var a = classOf[to];
            var b = classOf[from];
            if (a == b)
            {
                continue;
            }

            if (a.Any(x => b.Any(y => meets[x].Contains(y))))
            {
                meets[to].Add(from);
                meets[from].Add(to);
                continue;
            }

            a.UnionWith(b);
            foreach (var member in b)
            {
                classOf[member] = a;
            }
        }

        var offsets = new Dictionary<TirSlot, int>();
        var total = 0;
        foreach (var slot in function.Slots.Where(used.Contains))
        {
            if (classOf[slot].FirstOrDefault(offsets.ContainsKey) is { } placed)
            {
                offsets[slot] = offsets[placed];
                continue;
            }

            // the class's slots all meet what any of them meets
            var group = classOf[slot];

            var bytes = size(slot.Type);
            var taken = offsets.Where(placed => alone.Contains(slot) || alone.Contains(placed.Key)
                    || group.Any(member => meets[member].Contains(placed.Key)))
                .Select(placed => (Start: placed.Value, End: placed.Value + size(placed.Key.Type))).OrderBy(range => range.Start)
                .ToList();
            var at = 0;
            foreach (var (start, end) in taken)
            {
                if (at + bytes <= start)
                {
                    break;
                }

                at = Math.Max(at, end);
            }

            offsets[slot] = at;
            total = Math.Max(total, at + bytes);
        }

        return (offsets, total);
    }
}
