namespace ChipSharp.Simulators.Xtensa;

/// <summary>
/// The ESP8266's core's instruction set (Tensilica's L106, an Xtensa LX106: QEMU's target/xtensa/core-lx106/core-isa.h):
/// the ESP32's encodings (its tables: the formats and the core ISA are the same) without the options the LX106 does not
/// configure, whose instructions are illegal on it: the windowed registers (XCHAL_HAVE_WINDOWED 0: ENTRY, RETW, CALL4-12,
/// CALLX4-12, MOVSP, ROTW, L32E, S32E, RFWO, RFWU), the zero-overhead loops (LOOP*), MIN/MAX, SEXT, CLAMPS, MUL32_HIGH
/// (MULUH, MULSH), DIV32 (QUOS, QUOU, REMS, REMU), MAC16, the Boolean registers, the floating-point coprocessor, S32C1I,
/// L32AI and S32RI (XCHAL_HAVE_RELEASE_SYNC 0), THREADPTR, and the newer cores' S32NB, SALT and SALTU, the ESP32-S3's
/// dedicated GPIO and PIE. The special registers are the LX106's: SAR, LITBASE (absolute literals), the debug option's
/// (IBREAKENABLE, DDR, IBREAKA0, DBREAKA0, DBREAKC0, DEBUGCAUSE, ICOUNT, ICOUNTLEVEL), CONFIGID0 and 1, EPC1-3, DEPC,
/// EPS2-3, EXCSAVE1-3, INTERRUPT (INTSET), INTCLEAR, INTENABLE, PS, VECBASE, EXCCAUSE, CCOUNT, PRID, EXCVADDR and the one
/// timer's CCOMPARE0; no user register.
/// </summary>
public sealed partial class XtensaIsa
{
    private static readonly HashSet<XtensaOp> NotOnLx106 =
    [
        // windowed registers
        XtensaOp.Entry, XtensaOp.Retw, XtensaOp.RetwN, XtensaOp.Call4, XtensaOp.Call8, XtensaOp.Call12, XtensaOp.Callx4,
        XtensaOp.Callx8, XtensaOp.Callx12, XtensaOp.Movsp, XtensaOp.Rotw, XtensaOp.L32e, XtensaOp.S32e, XtensaOp.Rfwo,
        XtensaOp.Rfwu,
        // loops, MIN/MAX, SEXT, CLAMPS, MUL32_HIGH, DIV32, MAC16
        XtensaOp.Loop, XtensaOp.Loopgtz, XtensaOp.Loopnez, XtensaOp.Min, XtensaOp.Max, XtensaOp.Minu, XtensaOp.Maxu,
        XtensaOp.Sext, XtensaOp.Clamps, XtensaOp.Mulsh, XtensaOp.Muluh, XtensaOp.Quos, XtensaOp.Quou, XtensaOp.Rems,
        XtensaOp.Remu, XtensaOp.Mac16, XtensaOp.Lddec, XtensaOp.Ldinc,
        // the Boolean registers
        XtensaOp.Andb, XtensaOp.Andbc, XtensaOp.Orb, XtensaOp.Orbc, XtensaOp.Xorb, XtensaOp.Any4, XtensaOp.All4,
        XtensaOp.Any8, XtensaOp.All8, XtensaOp.Bf, XtensaOp.Bt, XtensaOp.Movf, XtensaOp.Movt,
        // the floating-point coprocessor and the ESP32's double-precision steps
        XtensaOp.AbsS, XtensaOp.AddS, XtensaOp.AddexpS, XtensaOp.AddexpmS, XtensaOp.CeilS, XtensaOp.ConstS, XtensaOp.Div0S,
        XtensaOp.DivnS, XtensaOp.FloatS, XtensaOp.FloorS, XtensaOp.Lsi, XtensaOp.Lsip, XtensaOp.Lsx, XtensaOp.Lsxp,
        XtensaOp.MaddS, XtensaOp.MaddnS, XtensaOp.MkdadjS, XtensaOp.MksadjS, XtensaOp.MovS, XtensaOp.MoveqzS, XtensaOp.MovfS,
        XtensaOp.MovgezS, XtensaOp.MovltzS, XtensaOp.MovnezS, XtensaOp.MovtS, XtensaOp.MsubS, XtensaOp.MulS, XtensaOp.NegS,
        XtensaOp.Nexp01S, XtensaOp.OeqS, XtensaOp.OleS, XtensaOp.OltS, XtensaOp.Recip0S, XtensaOp.RoundS, XtensaOp.Rsqrt0S,
        XtensaOp.Sqrt0S, XtensaOp.Ssi, XtensaOp.Ssip, XtensaOp.Ssx, XtensaOp.Ssxp, XtensaOp.SubS, XtensaOp.TruncS,
        XtensaOp.UeqS, XtensaOp.UfloatS, XtensaOp.UleS, XtensaOp.UltS, XtensaOp.UnS, XtensaOp.UtruncS, XtensaOp.Rfr,
        XtensaOp.Wfr, XtensaOp.Dfp,
        // S32C1I, release and acquire, the newer cores' and the ESP32-S3's own
        XtensaOp.S32c1i, XtensaOp.L32ai, XtensaOp.S32ri, XtensaOp.S32nb, XtensaOp.Salt, XtensaOp.Saltu, XtensaOp.Pie,
        XtensaOp.EeClrBitGpioOut, XtensaOp.EeGetGpioIn, XtensaOp.EeSetBitGpioOut, XtensaOp.EeWrMaskGpioOut,
        XtensaOp.ClrbExpstate, XtensaOp.SetbExpstate, XtensaOp.WrmskExpstate, XtensaOp.Lddr32P, XtensaOp.Sddr32P,
    ];

    private static byte[] Lx106Rsr => [3, 5, 96, 104, 128, 144, 160, 176, 177, 178, 179, 192, 194, 195, 208, 209, 210, 211, 226, 228,
        230, 231, 232, 233, 234, 235, 236, 237, 238, 240];

    private static byte[] Lx106Wsr => [3, 5, 96, 104, 128, 144, 160, 177, 178, 179, 192, 194, 195, 209, 210, 211, 226, 227, 228,
        230, 231, 232, 233, 234, 236, 237, 238, 240];

    private static byte[] Lx106Xsr => [3, 5, 96, 104, 128, 144, 160, 177, 178, 179, 192, 194, 195, 209, 210, 211, 228, 230, 231,
        232, 233, 234, 236, 237, 238, 240];

    private static readonly Lazy<XtensaIsa> Lx106Isa = new(() => new("esp8266",
        [.. Esp32Wide.Where(p => !NotOnLx106.Contains(p.Op))], [.. Esp32NarrowA.Where(p => !NotOnLx106.Contains(p.Op))],
        [.. Esp32NarrowB.Where(p => !NotOnLx106.Contains(p.Op))], false, Lx106Rsr, Lx106Wsr, Lx106Xsr, [], []));

    /// <summary>The ESP8266's core (Xtensa LX106, clang's -mcpu=esp8266).</summary>
    public static XtensaIsa Lx106 => Lx106Isa.Value;
}
