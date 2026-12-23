namespace ChipSharp.Backend.Padauk;

/// <summary>
/// The frames' overlay. Without recursion, two functions are running at once only when one calls the other, directly or
/// not; so each frame starts where the frames of all its callers end, and the frames of functions that never run at once
/// (two that Main calls one after the other) share their RAM. The interrupt handler may come at any moment, so the
/// functions it runs have an overlay of their own after Main's; a function both reach is two units, one in each
/// (<see cref="PadaukProgram"/>), and the handlers, which the runtime's interrupt entry calls one after the other with
/// interrupts off, share theirs.
/// </summary>
internal static class PadaukFrames
{
    /// <summary>The label of the overlay in RAM, local to the program's file.</summary>
    public const string Symbol = "cs_frames";

    /// <summary>Places every unit's frame (<see cref="PadaukUnit.FrameOffset"/>); returns the overlay's bytes.</summary>
    public static int Place(PadaukProgram program)
    {
        var main = Place(program.Units.Where(unit => unit.Context == PadaukContext.Main).ToList(), 0);
        return Place(program.Units.Where(unit => unit.Context == PadaukContext.Interrupt).ToList(), main);
    }

    /// <summary>Places <paramref name="units"/> (one context's) from <paramref name="start"/>; returns where they end.</summary>
    private static int Place(List<PadaukUnit> units, int start)
    {
        var callers = units.ToDictionary(unit => unit, _ => 0);
        foreach (var unit in units)
        {
            foreach (var callee in unit.Callees.Where(callers.ContainsKey))
            {
                callers[callee]++;
            }
        }

        // callers before callees (the calls make no cycle: recursion is refused)
        var ready = new Queue<PadaukUnit>(units.Where(unit => callers[unit] == 0));
        foreach (var unit in units)
        {
            unit.FrameOffset = start;
        }

        var end = start;
        while (ready.TryDequeue(out var unit))
        {
            end = Math.Max(end, unit.FrameOffset + unit.FrameSize);
            foreach (var callee in unit.Callees.Where(callers.ContainsKey))
            {
                callee.FrameOffset = Math.Max(callee.FrameOffset, unit.FrameOffset + unit.FrameSize);
                if (--callers[callee] == 0)
                {
                    ready.Enqueue(callee);
                }
            }
        }

        return end;
    }

    /// <summary>The RAM byte a cell is at: a frame's place in the overlay, or the symbol's.</summary>
    public static string Place(Cell cell) => cell.Base switch
    {
        FrameBase frame => Plus(Symbol, frame.Unit.FrameOffset + cell.Offset),
        SymbolBase symbol => Plus(symbol.Name, cell.Offset),
        _ => throw new InvalidOperationException(),
    };

    private static string Plus(string symbol, int offset) =>
        offset == 0 ? symbol : symbol + "+" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
