using ChipSharp.Ir;

namespace ChipSharp.Backend.Vm;

/// <summary>
/// A program as the VM runs it: its bytecode image (ChipSharp.Bytecode's format) and what the glue needs that the image
/// does not say: the C symbol and TIR signature of each external the image's externals table lists (in its order),
/// the C symbol of each data symbol (in the data-symbol table's order), and each interrupt handler's method and the
/// symbol the runtime calls it by.
/// </summary>
public sealed record VmProgram(
    byte[] Image,
    IReadOnlyList<VmExternal> Externals,
    IReadOnlyList<string> DataSymbols,
    IReadOnlyList<VmInterrupt> Interrupts)
{
    /// <summary>The program's name, for the glue's comments.</summary>
    public string Name { get; init; } = "program";
}

/// <summary>
/// A function of the runtime the image calls (CALL_EXT): its C symbol (e.g. <c>ChipSharp_Runtime_WriteLineInt32</c>) and its
/// parameters' and result's TIR types, which say how its arguments sit in the operand stack's cells.
/// </summary>
public sealed record VmExternal(string Symbol, IReadOnlyList<TirType> Parameters, TirType Result);

/// <summary>An [Interrupt] handler: the method the VM runs, and the symbol the runtime calls (e.g. <c>chipsharp_isr_irq1</c>).</summary>
public sealed record VmInterrupt(int Method, string Symbol);
