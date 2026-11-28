namespace ChipSharp.Simulators;

/// <summary>
/// Told of every instruction a chip's CPU runs, for a measurement of where its cycles go (the tests' measurement harness:
/// cycles a function, the stack's deepest point): the instruction's address (in bytes, as
/// <see cref="SimulatedChip.ProgramCounter"/>), the CPU cycles it took (its wait states included) and the stack pointer
/// as it starts (an interrupt taken before it has moved it already). Time the CPU sleeps (wfi, wait for an interrupt)
/// runs no instruction, so it is not told. The PFS154 tells nothing.
/// </summary>
public interface ICycleProfiler
{
    void Executed(int address, int cycles, int stackPointer);
}
