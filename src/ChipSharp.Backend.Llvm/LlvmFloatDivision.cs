using ChipSharp.Ir;

namespace ChipSharp.Backend.Llvm;

/// <summary>
/// A division of floats that may be 0 / 0 (<see cref="TirBinary.MayDivideZeroByZero"/>) is LLVM's
/// <c>llvm.experimental.constrained.fdiv</c> with LLVM's default behaviour (<c>round.tonearest</c>,
/// <c>fpexcept.ignore</c>: the same quotient as <c>fdiv</c>, the way the LangRef gives to mix constrained and plain
/// operations in one function). LLVM 23.1's InstCombine (23.1.0 to 23.1.6 at least: release/23.x has not taken
/// llvm-project's fix, commit bcb4e7d061ac, pull request #202482) turns <c>fdiv 0.0, x</c> into
/// <c>copysign(0.0, x)</c> when x is never NaN (an integer converted, say) and the quotient is a multiplication's
/// operand, also when x may be 0, where the quotient is NaN: C#'s <c>(0.0 / i) * y</c> printed 0 for i = 0 on the PC,
/// the Pico and the ESP32-C5. Its analysis of a value's float classes does not look into the constrained division, so
/// the NaN stays; LLVM still folds one of constants and merges two of the same values, and every target compiles it as
/// it compiles <c>fdiv</c> (divsd, __aeabi_ddiv, __divdf3), but does not hoist it out of a loop. The divisions this
/// cannot happen to (a constant divisor that is not 0 or NaN, a constant dividend that is not 0) stay plain
/// <c>fdiv</c>s, so <c>x / 2.0</c> still becomes <c>x * 0.5</c>. The C code generator does the same for clang with a
/// function it does not inline.
/// </summary>
internal static class LlvmFloatDivision
{
    /// <summary>The intrinsic for <paramref name="llvmType"/> (float or double), e.g. llvm.experimental.constrained.fdiv.f64.</summary>
    public static string Intrinsic(string llvmType) => "llvm.experimental.constrained.fdiv." + Suffix(llvmType);

    /// <summary>The intrinsic's declaration, which the module writes once.</summary>
    public static string Declaration(string llvmType) =>
        $"declare {llvmType} @{Intrinsic(llvmType)}({llvmType}, {llvmType}, metadata, metadata)";

    /// <summary>The call that divides <paramref name="left"/> by <paramref name="right"/> (typed operands, "double %t1").</summary>
    public static string Call(string llvmType, string left, string right) =>
        $"call {llvmType} @{Intrinsic(llvmType)}({left}, {right}, metadata !\"round.tonearest\", metadata !\"fpexcept.ignore\")";

    private static string Suffix(string llvmType) => llvmType switch
    {
        "float" => "f32",
        "double" => "f64",
        _ => throw new ArgumentException($"A float division of {llvmType}.", nameof(llvmType)),
    };
}
