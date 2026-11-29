using System.Runtime.CompilerServices;
namespace ChipSharp.Simulators.Xtensa;

/// <summary>The floating-point coprocessor's instructions (the ISA's 4.3.13; <see cref="XtensaFloat"/> for the arithmetic).</summary>
public sealed partial class XtensaCpu
{
    /// <summary>
    /// The FPU instruction <paramref name="op"/>: FCR.RM rounds FLOAT.S, UFLOAT.S and the arithmetic, whose flags FSR
    /// collects. False when an address register it names overflows the window.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool ExecuteFloat(XtensaOp op, int limit, int r, int s, int t, uint imm8)
    {
        var f = F;
        var a = A;
        var mode = (int)(_fcr & 3);
        var flags = 0;
        switch (op)
        {
            case XtensaOp.Lsi:
                if (s >= limit) return false;
                f[t] = Load(a[s] + (imm8 << 2), 4);
                break;
            case XtensaOp.Lsip:
            {
                if (s >= limit) return false;
                var value = Load(a[s], 4);
                f[t] = value;
                a[s] += imm8 << 2;
                break;
            }
            case XtensaOp.Lsx:
                if (s >= limit || t >= limit) return false;
                f[r] = Load(a[s] + a[t], 4);
                break;
            case XtensaOp.Lsxp:
            {
                if (s >= limit || t >= limit) return false;
                var value = Load(a[s], 4);
                f[r] = value;
                a[s] += a[t];
                break;
            }
            case XtensaOp.Ssi:
                if (s >= limit) return false;
                Store(a[s] + (imm8 << 2), 4, f[t]);
                break;
            case XtensaOp.Ssip:
                if (s >= limit) return false;
                Store(a[s], 4, f[t]);
                a[s] += imm8 << 2;
                break;
            case XtensaOp.Ssx:
                if (s >= limit || t >= limit) return false;
                Store(a[s] + a[t], 4, f[r]);
                break;
            case XtensaOp.Ssxp:
                if (s >= limit || t >= limit) return false;
                Store(a[s], 4, f[r]);
                a[s] += a[t];
                break;
            case XtensaOp.AddS:
                f[r] = XtensaFloat.Add(f[s], f[t], mode, ref flags);
                break;
            case XtensaOp.SubS:
                f[r] = XtensaFloat.Subtract(f[s], f[t], mode, ref flags);
                break;
            case XtensaOp.MulS:
                f[r] = XtensaFloat.Multiply(f[s], f[t], mode, ref flags);
                break;
            case XtensaOp.MaddS or XtensaOp.MsubS:
                f[r] = XtensaFloat.MultiplyAdd(f[r], f[s], f[t], op == XtensaOp.MsubS, mode, ref flags);
                break;
            case XtensaOp.MkdadjS:
                f[r] = XtensaFloat.Divide(f[s], f[r], mode, ref flags);
                break;
            case XtensaOp.MksadjS:
                f[r] = XtensaFloat.SquareRoot(f[s], mode, ref flags);
                break;
            case XtensaOp.Recip0S:
                f[r] = XtensaFloat.Divide(0x3F80_0000, f[s], mode, ref flags);
                break;
            case XtensaOp.Rsqrt0S:
                f[r] = XtensaFloat.Divide(0x3F80_0000, XtensaFloat.SquareRoot(f[s], mode, ref flags), mode, ref flags);
                break;
            case XtensaOp.AddexpmS:
                f[r] = f[s];
                break;
            case XtensaOp.Div0S or XtensaOp.DivnS or XtensaOp.Nexp01S or XtensaOp.Sqrt0S or XtensaOp.AddexpS or XtensaOp.MaddnS:
                break;
            case XtensaOp.RoundS or XtensaOp.TruncS or XtensaOp.FloorS or XtensaOp.CeilS:
            {
                if (r >= limit) return false;
                var rounding = op switch
                {
                    XtensaOp.RoundS => XtensaFloat.ToNearest,
                    XtensaOp.TruncS => XtensaFloat.TowardZero,
                    XtensaOp.FloorS => XtensaFloat.Downward,
                    _ => XtensaFloat.Upward,
                };
                a[r] = XtensaFloat.ToInteger(f[s], t, rounding, ref flags);
                break;
            }
            case XtensaOp.UtruncS:
                if (r >= limit) return false;
                a[r] = XtensaFloat.ToUnsigned(f[s], t, XtensaFloat.TowardZero, ref flags);
                if ((flags & XtensaFloat.Invalid) != 0 && (int)f[s] < 0 && !XtensaFloat.IsNaN(f[s]))
                {
                    // a negative value's Invalid replaces the flags gathered so far, as QEMU's ftoui_s leaves them
                    _fsrFlags = XtensaFloat.Invalid;
                    return true;
                }

                break;
            case XtensaOp.FloatS or XtensaOp.UfloatS:
                if (s >= limit) return false;
                f[r] = XtensaFloat.FromInteger(a[s], op == XtensaOp.FloatS, t, mode, ref flags);
                break;
            case XtensaOp.MovS:
                f[r] = f[s];
                break;
            case XtensaOp.AbsS:
                f[r] = f[s] & 0x7FFF_FFFF;
                break;
            case XtensaOp.NegS:
                f[r] = f[s] ^ 0x8000_0000;
                break;
            case XtensaOp.ConstS:
                f[r] = FloatConstants[s & 3];
                break;
            case XtensaOp.Rfr:
                if (r >= limit) return false;
                a[r] = f[s];
                break;
            case XtensaOp.Wfr:
                if (s >= limit) return false;
                f[r] = a[s];
                break;
            case XtensaOp.UnS or XtensaOp.OeqS or XtensaOp.UeqS or XtensaOp.OltS or XtensaOp.UltS or XtensaOp.OleS or XtensaOp.UleS:
            {
                var signaling = op is XtensaOp.OltS or XtensaOp.OleS;
                var order = XtensaFloat.Compare(f[s], f[t], signaling, ref flags);
                var result = op switch
                {
                    XtensaOp.UnS => order == 2,
                    XtensaOp.OeqS => order == 0,
                    XtensaOp.UeqS => order is 0 or 2,
                    XtensaOp.OltS => order == -1,
                    XtensaOp.UltS => order is -1 or 2,
                    XtensaOp.OleS => order is -1 or 0,
                    _ => order != 1,
                };
                _br = (_br & ~(1u << r)) | ((result ? 1u : 0) << r);
                break;
            }
            case XtensaOp.MoveqzS or XtensaOp.MovnezS or XtensaOp.MovltzS or XtensaOp.MovgezS:
            {
                if (t >= limit) return false;
                var condition = op switch
                {
                    XtensaOp.MoveqzS => a[t] == 0,
                    XtensaOp.MovnezS => a[t] != 0,
                    XtensaOp.MovltzS => (int)a[t] < 0,
                    _ => (int)a[t] >= 0,
                };
                if (condition)
                {
                    f[r] = f[s];
                }

                break;
            }
            case XtensaOp.MovfS or XtensaOp.MovtS:
                if (((_br >> t) & 1) == (op == XtensaOp.MovtS ? 1u : 0))
                {
                    f[r] = f[s];
                }

                break;
        }

        _fsrFlags |= flags;
        return true;
    }
}
