namespace ChipSharp.Toolchain.Sdcc;

/// <summary>
/// Rules for SDCC's peephole optimizer that the toolchain adds to its own (<c>sdcc --peep-file</c>), for the ports where
/// SDCC 4.6 makes code that is wrong, each with what it fixes, and for the calls that are there for SDCC's optimizer alone.
/// SDCC applies them after its own rules, once, so that nothing it does comes after them.
/// </summary>
/// <remarks>
/// <para>
/// A program with a volatile field calls <c>cs_fence</c>, which only returns, at each access of it (the c code generator's
/// CNeeds.Fence): SDCC moves no read or write of a variable across a call. Once it has optimized, the rules take the call out,
/// with the push and the pop of the registers it kept over it. A register it kept in another way stays so: a few bytes.
/// </para>
/// <para>
/// On the STM8 SDCC drops the test of A between <c>ld a, xl</c> (or xh, yl, yh) and the conditional jump on it, as if
/// that load set the flags; it sets none (PM0044, and SDCC's own simulator ucsim agree). So the jump goes by the flags
/// of the instruction before: after a 16-bit remainder (<c>call __modsint</c>, <c>divw x, y</c>), the quotient's, and
/// <c>if ((uint8_t)(n % 7) == 0)</c> took every n. The rules put the test back (<c>tnz a</c>, 1 byte and 1 cycle).
/// </para>
/// </remarks>
internal static class SdccPeepholes
{
    /// <summary>The file the rules are written to in the build folder, which sdcc reads with --peep-file.</summary>
    public const string FileName = "chipsharp_peephole.def";

    /// <summary>The call the rules take out, as the C has it.</summary>
    public const string Fence = "cs_fence();";

    /// <summary>
    /// The rules for <paramref name="port"/> (sdcc -m), or null when it needs none; those that take <see cref="Fence"/> out only
    /// for a program that <paramref name="hasFences"/>.
    /// </summary>
    public static string? For(string port, bool hasFences) =>
        (port == "stm8" ? Stm8 : "") + (hasFences ? Fences(port) : "") is { Length: > 0 } rules ? rules : null;

    private static string Fences(string port)
    {
        var isStm8 = port == "stm8";
        (string Keep, string Back)[] kept = isStm8
            ? [("push\ta", "pop\ta"), ("pushw\tx", "popw\tx"), ("pushw\ty", "popw\ty")]
            : [("push\taf", "pop\taf")];
        var note = "\t; ChipSharp: the fence of a volatile access, no instruction\n";
        return string.Concat(kept.Select(pair =>
                $"replace {{\n\t{pair.Keep}\n\tcall\t_cs_fence\n\t{pair.Back}\n}} by {{\n{note}}}\n\n")) +
            $"replace {{\n\tcall\t_cs_fence\n}} by {{\n{note}}}\n\n" +
            // the last call of a function, which SDCC made a jump
            $"replace {{\n\t{(isStm8 ? "jp" : "goto")}\t_cs_fence\n}} by {{\n{note}\tret\n}}\n\n";
    }

    private static readonly string Stm8 = string.Concat(new[] { "jrne", "jreq", "jrmi", "jrpl" }.Select(jump => $$"""
        replace {
        	ld	a, %1
        	{{jump}}	%2
        } by {
        	ld	a, %1
        	tnz	a
        	; ChipSharp: ld a, %1 sets no flags, the {{jump}} tests a
        	{{jump}}	%2
        } if same(%1 'xl' 'xh' 'yl' 'yh')


        """)).ReplaceLineEndings("\n");
}
