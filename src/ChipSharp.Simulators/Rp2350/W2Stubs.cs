namespace ChipSharp.Simulators.Rp2350;

// Temporary stand-ins for W2's files (ExecuteThumb32.cs, FpuHelpers.cs), so that the core builds before they are merged.
// W2 deletes this file when merging. Only what CortexM33Core uses: the Thumb-32 dispatch and the three out-parameter
// scratch classes it makes (with a public parameterless constructor each).

/// <summary>Stand-in for execute-thumb32.ts (W2's).</summary>
public static class ExecuteThumb32
{
    /// <summary>executeThumb32: elapsed cycles, or below 0 if unimplemented.</summary>
    public static int Execute(CortexM33Core core, uint opcodePC, uint hw0, uint hw1) =>
        throw new NotImplementedException("W2's ExecuteThumb32.Execute");

    /// <summary>Per ARMv7-M §A5.1: bits [15:13]=0b111 and bits [12:11] != 0b00.</summary>
    public static bool IsThumb32(uint hw0) => (hw0 & 0xe000) == 0xe000 && (hw0 & 0x1800) != 0;
}

/// <summary>Stand-in for execute-thumb32.ts's ImmCarry (W2's).</summary>
public sealed class ImmCarry
{
    public uint Value { get; set; }

    public bool CarryOut { get; set; }
}

/// <summary>Stand-in for execute-thumb32.ts's Mul64Result (W2's).</summary>
public sealed class Mul64Result
{
    public uint Hi { get; set; }

    public uint Lo { get; set; }
}

/// <summary>Stand-in for fpu-helpers.ts's FpResult (W2's).</summary>
public sealed class FpResult
{
    public float Value { get; set; }

    public uint Fpscr { get; set; }
}
