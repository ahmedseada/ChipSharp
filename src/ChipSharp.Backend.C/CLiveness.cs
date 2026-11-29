using ChipSharp.Ir;

namespace ChipSharp.Backend.C;

/// <summary>
/// The instructions of a function whose code is written: those that do something (store, call, make an object, check,
/// end the block, read volatile memory), and those whose value one of them uses, through others, in the blocks the
/// function can reach (<see cref="Blocks"/>). A value nothing uses is not computed (C would warn of a variable never
/// read), and a store to a slot nothing reads is not made: that slot is not even declared (C would warn of a variable
/// set but not used). Each slot left out may leave others unread, so this goes on until none is. What only an
/// instruction left out names (a string literal whose address is never used, a function only a block nothing reaches
/// calls) is not written either (see <see cref="CReachable"/>).
/// </summary>
internal sealed record CLiveness(
    IReadOnlySet<TirInstruction> Live,
    IReadOnlySet<TirInstruction> Used,
    IReadOnlyDictionary<TirInstruction, int> Uses,
    IReadOnlySet<TirBlock> Blocks)
{
    public static CLiveness Find(TirFunction function)
    {
        var blocks = ReachableBlocks(function);
        var read = new HashSet<TirSlot>(function.Slots);
        while (true)
        {
            var live = new HashSet<TirInstruction>();
            var used = new HashSet<TirInstruction>();
            var uses = new Dictionary<TirInstruction, int>();
            foreach (var block in function.Blocks.Where(blocks.Contains))
            {
                // a value is used only later in its block: from the end, every use is seen before its value
                for (var i = block.Instructions.Count - 1; i >= 0; i--)
                {
                    var instruction = block.Instructions[i];
                    var acts = instruction switch
                    {
                        TirStore store => read.Contains(store.Slot),
                        TirPointerStore or TirCall or TirCallIndirect or TirNewObject or TirNewArray or TirNullCheck
                            or TirTerminator or TirPointerLoad { IsVolatile: true } => true,
                        _ => false,
                    };
                    if (!acts && !live.Contains(instruction))
                    {
                        continue;
                    }

                    live.Add(instruction);

                    // a branch that goes one way only uses no condition
                    var operands = instruction is TirBranch branch && Taken(branch) is not null ? [] : instruction.Operands;
                    foreach (var operand in operands.OfType<TirInstruction>())
                    {
                        live.Add(operand);
                        used.Add(operand);
                        uses[operand] = uses.GetValueOrDefault(operand) + 1;
                    }
                }
            }

            var stillRead = new HashSet<TirSlot>(live.Select(instruction => instruction switch
            {
                TirLoad load => load.Slot,
                TirSlotAddress address => address.Slot,
                _ => null,
            }).OfType<TirSlot>());
            if (stillRead.SetEquals(read))
            {
                return new CLiveness(live, used, uses, blocks);
            }

            read = stillRead;
        }
    }

    /// <summary>
    /// The block a branch on a constant goes to (C#'s <c>if (typeof(T) == typeof(float))</c> in an instance of generic
    /// code, which the frontend made true or false); null for a branch that may go either way (<see cref="TirConstantBranches"/>).
    /// </summary>
    public static TirBlock? Taken(TirBranch branch) => TirConstantBranches.Taken(branch);

    /// <summary>
    /// The blocks the function reaches from its entry, a branch on a constant going one way only: the code of the other
    /// way is not written, nor what only it calls or names (the double code of a generic sort's instance for ints).
    /// </summary>
    private static HashSet<TirBlock> ReachableBlocks(TirFunction function) => TirConstantBranches.ReachableBlocks(function);
}
