using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>
/// Calls on an AVR that pass arguments on the stack, which LLVM 22 (the one in Zig 0.17) can get wrong in two ways: the AVR passes
/// a call's first 18 bytes of arguments in r25 down to r8, each argument rounded up to an even number of bytes, and the
/// rest on the stack, from the first argument that does not fit on. In a function without a frame pointer, LLVM makes
/// room for those on the stack right before the call by reading the stack pointer into r31:r30 (Z) and writing it back
/// lowered, but its register allocator does not take Z as changed there (the pseudo-instruction that becomes this,
/// ADJCALLSTACKDOWN, says only SP and SREG): a value it keeps in Z across it, and uses to work an argument out, is the
/// stack pointer then (seen: the high half of a double passed on, which printed every double as 2.6E-266). A function
/// with a frame pointer has its calls' stack room set up once, in its prologue, and stores the arguments through the
/// frame pointer, Y; LLVM gives an AVR function one when it has a variable on the stack. So a function that makes such a
/// call gets one of a byte (<see cref="FrameVariable"/>), which LLVM keeps for its volatile store; a function it is inlined
/// into gets it too, with the call.
/// <para>
/// The second fault is in LLVM 22.1.8 (Zig 0.17.1), at every optimization level: a call with more than 63 bytes of arguments
/// on the stack. The caller stores each with STD Y+q, whose q has 6 bits (the AVR Instruction Set Manual, STD: 0 to 63).
/// LLVM writes a 2-byte store further up in a way that reaches there, but a store of one byte as it is: std Y+65 becomes
/// Y+1 in the machine code, and the function reads a byte nobody wrote (seen: the last bytes of a struct of 65 bytes and
/// more; whether it happens hangs on how LLVM pairs the bytes). So such a call passes one argument, the address of a struct
/// of them all that the caller fills right before it, and the function loads them from there first
/// (<see cref="TakesBlock(TirType, IReadOnlyList{TirValue}, LlvmTypes)"/>).
/// </para>
/// <para>
/// A struct of 32 bytes or more, one register for each byte to LLVM on a chip with 32, is no value of LLVM's on an AVR
/// either, but bytes in memory (<see cref="LlvmTypes.IsInMemory"/>, <see cref="LlvmMemoryValues"/>), and an argument of 2
/// bytes, its address: a third of the code, and few such calls.
/// </para>
/// <para>
/// To try a later LLVM without these: TakesBlock false, and LlvmTypes' AvrMemoryValueBytes out of reach; then a program that
/// passes structs of 40 to 96 bytes by value must print what .NET prints, and its .s have no displacement above 63. A third
/// fault, a product lost in r0, is put right in the assembly, where alone it shows: the toolchain's AvrProducts.
/// </para>
/// </summary>
internal static class LlvmAvrCalls
{
    /// <summary>The bytes of arguments an AVR call passes in registers, r25 down to r8.</summary>
    public const int RegisterBytes = 18;

    /// <summary>The bytes of arguments a call can pass on the stack: as far as the STD instruction reaches from Y.</summary>
    private const int StackBytes = 63;

    /// <summary>A result of more than 8 bytes is written where a hidden first argument, its address, says.</summary>
    private const int ReturnRegisterBytes = 8;

    /// <summary>True when <paramref name="function"/> makes a call that passes arguments on the stack on an AVR.</summary>
    public static bool NeedsFrame(TirFunction function, LlvmTypes types) =>
        function.Blocks.SelectMany(block => block.Instructions).Any(instruction => instruction switch
        {
            TirCall call => PassesOnStack(call.Type, call.Arguments, types) && !TakesBlock(call.Callee, types),
            TirCallIndirect call => PassesOnStack(call.Type, call.Arguments, types)
                && !TakesBlock(call.Type, call.Arguments, types),
            _ => false,
        });

    /// <summary>
    /// True when <paramref name="function"/> takes its arguments in a struct, by its address. An external function never
    /// does: the runtime's C has its own convention, and none of its functions takes that many.
    /// </summary>
    public static bool TakesBlock(TirFunction function, LlvmTypes types) =>
        function.Kind == TirFunctionKind.Defined && TakesBlock(function.ReturnType, function.Parameters, types);

    /// <summary>
    /// True when a function that returns <paramref name="result"/> and takes <paramref name="arguments"/> would take more
    /// than <see cref="StackBytes"/> of them on the stack. The types alone decide, so a call through an address (a delegate's,
    /// a virtual or an interface method's), which does not know its function, passes them as the function takes them.
    /// </summary>
    public static bool TakesBlock(TirType result, IReadOnlyList<TirValue> arguments, LlvmTypes types)
    {
        var (total, onStack) = (HiddenBytes(result, types), 0L);
        foreach (var argument in arguments)
        {
            // from the first argument that does not fit in the registers on, all go on the stack
            var bytes = ArgumentBytes(argument.Type, types);
            total += bytes;
            onStack += total > RegisterBytes ? bytes : 0;
        }

        return onStack > StackBytes;
    }

    /// <summary>
    /// True when a call that returns <paramref name="result"/> and takes <paramref name="arguments"/> passes some of them
    /// on the stack: each takes its size rounded up to even, in order, and those past the first 18 bytes go there.
    /// </summary>
    public static bool PassesOnStack(TirType result, IReadOnlyList<TirValue> arguments, LlvmTypes types)
    {
        var bytes = HiddenBytes(result, types);
        foreach (var argument in arguments)
        {
            bytes += ArgumentBytes(argument.Type, types);
        }

        return bytes > RegisterBytes;
    }

    /// <summary>The bytes an argument takes: its size rounded up to even, or 2 for the address of a value in memory.</summary>
    private static long ArgumentBytes(TirType type, LlvmTypes types) =>
        types.IsInMemory(type) ? 2 : (types.Layout.SizeOf(type) + 1) / 2 * 2;

    /// <summary>The bytes of the hidden first argument of a function that returns <paramref name="result"/>: 2 or none.</summary>
    private static long HiddenBytes(TirType result, LlvmTypes types) =>
        result.Kind != TirTypeKind.Void && types.Layout.SizeOf(result) > ReturnRegisterBytes ? 2L : 0L;

    /// <summary>
    /// The size, in TIR instructions, above which a function with a loop stays a function of its own on an AVR
    /// (<see cref="StaysOutOfLine"/>).
    /// </summary>
    public const int OutOfLineSize = 100;

    /// <summary>
    /// True when <paramref name="function"/>, on an AVR, is never inlined (LLVM's <c>noinline</c>): it has a loop and more
    /// than <see cref="OutOfLineSize"/> instructions. LLVM inlines a function called once wherever it is, so a program of
    /// many such functions called from one loop becomes one function of thousands of instructions with hundreds of
    /// bytes of spilled values. On an AVR that costs more than the calls it saves:
    /// <list type="bullet">
    /// <item>LLVM 22's faults come with such a function. Inlined, 144 of 487 generated programs lost a product in r0, 68 as it
    /// is. The toolchain's AvrProducts puts them right, but in 4 of the 144 not in place, which takes 10 to 20% more flash.
    /// Inlined and with machine-sink on (targets/arch/avr.json), one program got an <c>ldi r5, 3</c>, which the chip does not
    /// have, and did not build.</item>
    /// <item>Stack. In a recursion, what the function spills is in the frame of every call: one that goes 59 calls deep with
    /// 917 bytes of stack stops at 24 with "Stack overflow." when a function it calls at its end is inlined.</item>
    /// <item>Flash. A variable past Y+63 takes five instructions to reach: programs of many large functions grow by 2% on
    /// average, up to 17%. Those of small ones shrink, the AVR examples and samples by 0.4%.</item>
    /// </list>
    /// </summary>
    public static bool StaysOutOfLine(TirFunction function)
    {
        var count = 0;
        var loops = false;
        var index = function.Blocks.Select((block, i) => (block, i)).ToDictionary(pair => pair.block, pair => pair.i);
        foreach (var (block, i) in function.Blocks.Select((block, i) => (block, i)))
        {
            count += block.Instructions.Count;
            loops |= block.Instructions.Any(instruction => instruction switch
            {
                TirJump jump => index[jump.Target] <= i,
                TirBranch branch => index[branch.WhenTrue] <= i || index[branch.WhenFalse] <= i,
                _ => false,
            });
        }

        return loops && count > OutOfLineSize;
    }

    /// <summary>
    /// The line that gives a function a variable of one byte on the stack, <paramref name="name"/>. It belongs in LLVM's entry
    /// block: only a variable from there has its place in the frame (seen: after the check of the stack in a function that
    /// copies big structs, it was no use, and an argument in Z was the stack pointer).
    /// </summary>
    public static string FrameVariable(string name) => $"{name} = alloca i8, align 1";

    /// <summary>The line that makes LLVM keep <see cref="FrameVariable"/>: a volatile store, which writes to the stack.</summary>
    public static string FrameStore(string name) => $"store volatile i8 0, ptr {name}, align 1";
}
