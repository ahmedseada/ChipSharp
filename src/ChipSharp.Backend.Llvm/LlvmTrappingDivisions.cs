using ChipSharp.Abstractions;
using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>
/// The integer divisions of a core whose division instructions trap on a zero divisor: Xtensa's QUOS, QUOU, REMS and REMU
/// (the DIV32 option) raise the IntegerDivideByZero exception, which on a chip is the failure stop. The translation checks
/// the divisor before every division (ChipSharp.Frontend's DivisionFunctions: a division runs only when it is safe), but
/// Espressif's LLVM (esp-clang 22.1.4) takes those instructions for ones that may run whether or not their block does:
/// its MachineLICM hoists a division whose operands do not change in a loop out of the block the check guards, to before
/// the loop, where it divides by the zero the check was there for. The differential fuzz test's seeds 58 and 196 stopped
/// at QUOS so on both chips, and seed 471 at QUOU: a ulong division of values that fit in 32 bits, which LLVM had made
/// a 32-bit one instead of a call of __udivdi3. So on such a core each division by a value that is not a constant, of
/// 32 bits or 64, takes its divisor through an empty inline asm with side effects, in the guarded block: the division
/// needs the asm's result, and the asm stays where it is, so the division does too, and LLVM no longer knows the
/// divisor's high bits to make a 64-bit division a 32-bit one (the runtime's __udivdi3 and friends, which check the
/// divisor themselves, take a 32-bit divisor in one step). A division by a constant (whose check could not fail) is left
/// as it is, for LLVM's multiplications by the reciprocal.
/// </summary>
internal static class LlvmTrappingDivisions
{
    /// <summary>True when the target's division instructions trap on zero (Xtensa's).</summary>
    public static bool Trap(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return (target.Triple ?? "").StartsWith("xtensa", StringComparison.Ordinal);
    }

    /// <summary>
    /// True for a division or remainder of 32 or 64 bits (C# divides nothing narrower) by a value that is not a constant.
    /// </summary>
    public static bool NeedsGuard(TirBinary binary, string llvmType)
    {
        ArgumentNullException.ThrowIfNull(binary);
        return binary.Op is TirBinaryOp.Div or TirBinaryOp.DivUnsigned or TirBinaryOp.Rem or TirBinaryOp.RemUnsigned
            && !binary.Type.IsFloat && binary.Right is not TirConst && llvmType is "i32" or "i64";
    }

    /// <summary>The asm that gives back <paramref name="divisor"/> (an <paramref name="llvmType"/>) where it stands.</summary>
    public static string Pinned(string llvmType, string divisor) => $"call {llvmType} asm sideeffect \"\", \"=r,0\"({llvmType} {divisor})";
}
