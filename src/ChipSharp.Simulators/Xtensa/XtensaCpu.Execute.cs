using System.Numerics;
using System.Runtime.CompilerServices;

namespace ChipSharp.Simulators.Xtensa;

/// <summary>The instructions' semantics (Xtensa ISA Reference Manual, chapter 6), one case per <see cref="XtensaOp"/>.</summary>
public sealed partial class XtensaCpu
{
    /// <summary>The constants BEQI, BNEI, BLTI and BGEI compare with (the ISA's B4CONST), by the r field.</summary>
    private static readonly int[] B4Const = [-1, 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 32, 64, 128, 256];

    /// <summary>The constants BLTUI and BGEUI compare with (B4CONSTU).</summary>
    private static readonly uint[] B4ConstU = [32768, 65536, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 32, 64, 128, 256];

    /// <summary>CONST.S's constants: 0, 1, 2 and 0.5.</summary>
    private static readonly uint[] FloatConstants = [0x0000_0000, 0x3F80_0000, 0x4000_0000, 0x3F00_0000];

    private static int Sext(uint value, int bits) => (int)(value << (32 - bits)) >> (32 - bits);

    /// <summary>Runs the instruction at <paramref name="pc"/>: Pc becomes the next one (or a vector).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Execute(uint pc)
    {
        var w = Fetch(pc);
        var op = _isa.Decode(w, out var length);
        w &= length switch { 3 => 0xFF_FFFFu, 2 => 0xFFFFu, _ => uint.MaxValue };
        var next = pc + (uint)length;
        int r = (int)(w >> 12) & 15, s = (int)(w >> 8) & 15, t = (int)(w >> 4) & 15;
        var imm8 = (w >> 16) & 0xFF;
        var limit = _limit;
        var a = A;
        switch (op)
        {
            // ---- the core: arithmetic and logic (RRR)
            case XtensaOp.Add or XtensaOp.AddN:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] + a[t];
                break;
            case XtensaOp.Addx2 or XtensaOp.Addx4 or XtensaOp.Addx8:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (a[s] << (op - XtensaOp.Addx2 + 1)) + a[t];
                break;
            case XtensaOp.Sub:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] - a[t];
                break;
            case XtensaOp.Subx2 or XtensaOp.Subx4 or XtensaOp.Subx8:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (a[s] << (op - XtensaOp.Subx2 + 1)) - a[t];
                break;
            case XtensaOp.And:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] & a[t];
                break;
            case XtensaOp.Or:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] | a[t];
                break;
            case XtensaOp.Xor:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] ^ a[t];
                break;
            case XtensaOp.Neg:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = (uint)-(int)a[t];
                break;
            case XtensaOp.Abs:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = (int)a[t] < 0 ? (uint)-(int)a[t] : a[t];
                break;
            case XtensaOp.Addi:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = a[s] + (uint)(sbyte)imm8;
                break;
            case XtensaOp.Addmi:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = a[s] + (uint)((sbyte)imm8 << 8);
                break;
            case XtensaOp.AddiN:
                if (r >= limit || s >= limit) goto overflow;
                a[r] = a[s] + (t == 0 ? uint.MaxValue : (uint)t);
                break;
            case XtensaOp.Movi:
                if (t >= limit) goto overflow;
                a[t] = (uint)Sext(((uint)s << 8) | imm8, 12);
                break;
            case XtensaOp.MoviN:
            {
                if (s >= limit) goto overflow;
                var value = ((t & 7) << 4) | r;
                a[s] = (uint)((value & 0x60) == 0x60 ? value - 128 : value);
                break;
            }
            case XtensaOp.MovN:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = a[s];
                break;
            case XtensaOp.Moveqz or XtensaOp.Movnez or XtensaOp.Movltz or XtensaOp.Movgez:
            {
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                var condition = op switch
                {
                    XtensaOp.Moveqz => a[t] == 0,
                    XtensaOp.Movnez => a[t] != 0,
                    XtensaOp.Movltz => (int)a[t] < 0,
                    _ => (int)a[t] >= 0,
                };
                if (condition)
                {
                    a[r] = a[s];
                }

                break;
            }
            case XtensaOp.Movf or XtensaOp.Movt:
                if (r >= limit || s >= limit) goto overflow;
                if (((_br >> t) & 1) == (op == XtensaOp.Movt ? 1u : 0))
                {
                    a[r] = a[s];
                }

                break;
            case XtensaOp.Min:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)Math.Min((int)a[s], (int)a[t]);
                break;
            case XtensaOp.Max:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)Math.Max((int)a[s], (int)a[t]);
                break;
            case XtensaOp.Minu:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = Math.Min(a[s], a[t]);
                break;
            case XtensaOp.Maxu:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = Math.Max(a[s], a[t]);
                break;
            case XtensaOp.Salt:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (int)a[s] < (int)a[t] ? 1u : 0;
                break;
            case XtensaOp.Saltu:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] < a[t] ? 1u : 0;
                break;
            case XtensaOp.Sext:
                if (r >= limit || s >= limit) goto overflow;
                a[r] = (uint)Sext(a[s], t + 8);
                break;
            case XtensaOp.Clamps:
            {
                if (r >= limit || s >= limit) goto overflow;
                var bound = 1 << (t + 7);
                a[r] = (uint)Math.Clamp((int)a[s], -bound, bound - 1);
                break;
            }
            case XtensaOp.Nsa:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = (uint)BitOperations.LeadingZeroCount(a[s] ^ (uint)((int)a[s] >> 31)) - 1;
                break;
            case XtensaOp.Nsau:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = (uint)BitOperations.LeadingZeroCount(a[s]);
                break;

            // ---- the multiplies and divides
            case XtensaOp.Mul16u:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (a[s] & 0xFFFF) * (a[t] & 0xFFFF);
                break;
            case XtensaOp.Mul16s:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)((short)a[s] * (short)a[t]);
                break;
            case XtensaOp.Mull:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = a[s] * a[t];
                _cycles++;
                break;
            case XtensaOp.Muluh:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)(((ulong)a[s] * a[t]) >> 32);
                _cycles++;
                break;
            case XtensaOp.Mulsh:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)(((long)(int)a[s] * (int)a[t]) >> 32);
                _cycles++;
                break;
            case XtensaOp.Quou or XtensaOp.Quos or XtensaOp.Remu or XtensaOp.Rems:
            {
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                var dividend = a[s];
                var divisor = a[t];
                if (divisor == 0)
                {
                    GeneralException(IntegerDivideByZero, pc);
                    return;
                }

                a[r] = op switch
                {
                    XtensaOp.Quou => dividend / divisor,
                    XtensaOp.Remu => dividend % divisor,
                    XtensaOp.Quos => dividend == 0x8000_0000 && divisor == uint.MaxValue ? dividend : (uint)((int)dividend / (int)divisor),
                    _ => dividend == 0x8000_0000 && divisor == uint.MaxValue ? 0 : (uint)((int)dividend % (int)divisor),
                };
                var magnitude = op is XtensaOp.Quos or XtensaOp.Rems && (int)dividend < 0 ? (uint)-(int)dividend : dividend;
                _cycles += 1 + (32 - BitOperations.LeadingZeroCount(magnitude) + 1) / 2;
                break;
            }

            // ---- shifts
            case XtensaOp.Ssr:
                if (s >= limit) goto overflow;
                _sar = a[s] & 31;
                break;
            case XtensaOp.Ssl:
                if (s >= limit) goto overflow;
                _sar = 32 - (a[s] & 31);
                break;
            case XtensaOp.Ssa8l:
                if (s >= limit) goto overflow;
                _sar = (a[s] & 3) << 3;
                break;
            case XtensaOp.Ssa8b:
                if (s >= limit) goto overflow;
                _sar = 32 - ((a[s] & 3) << 3);
                break;
            case XtensaOp.Ssai:
                _sar = (uint)(s | ((t & 1) << 4));
                break;
            case XtensaOp.Src:
                if (r >= limit || s >= limit || t >= limit) goto overflow;
                a[r] = (uint)((((ulong)a[s] << 32) | a[t]) >> (int)_sar);
                break;
            case XtensaOp.Srl:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = (uint)((ulong)a[t] >> (int)_sar);
                break;
            case XtensaOp.Sll:
                if (r >= limit || s >= limit) goto overflow;
                a[r] = (uint)((ulong)a[s] << (int)((32 - _sar) & 63));
                break;
            case XtensaOp.Sra:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = (uint)((long)(int)a[t] >> (int)_sar);
                break;
            case XtensaOp.Slli:
                if (r >= limit || s >= limit) goto overflow;
                a[r] = a[s] << ((32 - ((int)((w >> 20) & 1) << 4 | t)) & 31);
                break;
            case XtensaOp.Srai:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = (uint)((int)a[t] >> ((int)((w >> 20) & 1) << 4 | s));
                break;
            case XtensaOp.Srli:
                if (r >= limit || t >= limit) goto overflow;
                a[r] = a[t] >> s;
                break;
            case XtensaOp.Extui:
            {
                if (r >= limit || t >= limit) goto overflow;
                var shift = ((int)((w >> 16) & 1) << 4) | s;
                var bits = (int)((w >> 20) & 15) + 1;
                a[r] = (a[t] >> shift) & (uint)((1L << bits) - 1);
                break;
            }

            // ---- loads and stores
            case XtensaOp.L8ui:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load(a[s] + imm8, 1);
                break;
            case XtensaOp.L16ui:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load(a[s] + (imm8 << 1), 2);
                break;
            case XtensaOp.L16si:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = (uint)(short)Load(a[s] + (imm8 << 1), 2);
                break;
            case XtensaOp.L32i:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load(a[s] + (imm8 << 2), 4);
                break;
            case XtensaOp.L32ai:
                // acquire: an aligned word (the low address bits are ignored, as without the unaligned exception option)
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load((a[s] + (imm8 << 2)) & ~3u, 4);
                break;
            case XtensaOp.L32iN:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load(a[s] + ((uint)r << 2), 4);
                break;
            case XtensaOp.S8i:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + imm8, 1, a[t]);
                break;
            case XtensaOp.S16i:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + (imm8 << 1), 2, a[t]);
                break;
            case XtensaOp.S32i:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + (imm8 << 2), 4, a[t]);
                break;
            case XtensaOp.S32ri:
                if (s >= limit || t >= limit) goto overflow;
                Store((a[s] + (imm8 << 2)) & ~3u, 4, a[t]);
                break;
            case XtensaOp.S32iN:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + ((uint)r << 2), 4, a[t]);
                break;
            case XtensaOp.S32nb:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + ((uint)r << 2), 4, a[t]);
                break;
            case XtensaOp.S32c1i:
            {
                if (s >= limit || t >= limit) goto overflow;
                var address = (a[s] + (imm8 << 2)) & ~3u;
                var old = Load(address, 4);
                if (old == _scompare1)
                {
                    Store(address, 4, a[t]);
                }

                a[t] = old;
                _cycles++;
                break;
            }
            case XtensaOp.L32r:
            {
                if (t >= limit) goto overflow;
                var offset = 0xFFFC_0000u | (((w >> 8) & 0xFFFF) << 2);
                a[t] = Load(((pc + 3) & ~3u) + offset, 4);
                break;
            }

            // ---- branches
            case XtensaOp.Beq or XtensaOp.Bne or XtensaOp.Blt or XtensaOp.Bge or XtensaOp.Bltu or XtensaOp.Bgeu or XtensaOp.Bany
                or XtensaOp.Bnone or XtensaOp.Ball or XtensaOp.Bnall or XtensaOp.Bbc or XtensaOp.Bbs:
            {
                if (s >= limit || t >= limit) goto overflow;
                uint x = a[s], y = a[t];
                var taken = op switch
                {
                    XtensaOp.Beq => x == y,
                    XtensaOp.Bne => x != y,
                    XtensaOp.Blt => (int)x < (int)y,
                    XtensaOp.Bge => (int)x >= (int)y,
                    XtensaOp.Bltu => x < y,
                    XtensaOp.Bgeu => x >= y,
                    XtensaOp.Bany => (x & y) != 0,
                    XtensaOp.Bnone => (x & y) == 0,
                    XtensaOp.Ball => (~x & y) == 0,
                    XtensaOp.Bnall => (~x & y) != 0,
                    XtensaOp.Bbc => ((x >> (int)(y & 31)) & 1) == 0,
                    _ => ((x >> (int)(y & 31)) & 1) != 0,
                };
                if (taken)
                {
                    Jump(pc + 4 + (uint)(sbyte)imm8);
                    return;
                }

                break;
            }
            case XtensaOp.Bbci or XtensaOp.Bbsi:
            {
                if (s >= limit) goto overflow;
                var bit = ((r & 1) << 4) | t;
                if (((a[s] >> bit) & 1) == (op == XtensaOp.Bbsi ? 1u : 0))
                {
                    Jump(pc + 4 + (uint)(sbyte)imm8);
                    return;
                }

                break;
            }
            case XtensaOp.Beqz or XtensaOp.Bnez or XtensaOp.Bltz or XtensaOp.Bgez:
            {
                if (s >= limit) goto overflow;
                var x = (int)a[s];
                var taken = op switch
                {
                    XtensaOp.Beqz => x == 0,
                    XtensaOp.Bnez => x != 0,
                    XtensaOp.Bltz => x < 0,
                    _ => x >= 0,
                };
                if (taken)
                {
                    Jump(pc + 4 + (uint)Sext(w >> 12, 12));
                    return;
                }

                break;
            }
            case XtensaOp.Beqi or XtensaOp.Bnei or XtensaOp.Blti or XtensaOp.Bgei:
            {
                if (s >= limit) goto overflow;
                var x = (int)a[s];
                var constant = B4Const[r];
                var taken = op switch
                {
                    XtensaOp.Beqi => x == constant,
                    XtensaOp.Bnei => x != constant,
                    XtensaOp.Blti => x < constant,
                    _ => x >= constant,
                };
                if (taken)
                {
                    Jump(pc + 4 + (uint)(sbyte)imm8);
                    return;
                }

                break;
            }
            case XtensaOp.Bltui or XtensaOp.Bgeui:
                if (s >= limit) goto overflow;
                if (op == XtensaOp.Bltui ? a[s] < B4ConstU[r] : a[s] >= B4ConstU[r])
                {
                    Jump(pc + 4 + (uint)(sbyte)imm8);
                    return;
                }

                break;
            case XtensaOp.BeqzN or XtensaOp.BnezN:
                if (s >= limit) goto overflow;
                if ((a[s] == 0) == (op == XtensaOp.BeqzN))
                {
                    Jump(pc + 4 + (uint)(((t & 3) << 4) | r));
                    return;
                }

                break;
            case XtensaOp.Bf or XtensaOp.Bt:
                if (((_br >> s) & 1) == (op == XtensaOp.Bt ? 1u : 0))
                {
                    Jump(pc + 4 + (uint)(sbyte)imm8);
                    return;
                }

                break;

            // ---- jumps and calls
            case XtensaOp.J:
                Jump(pc + 4 + (uint)Sext(w >> 6, 18));
                return;
            case XtensaOp.Jx:
                if (s >= limit) goto overflow;
                Jump(a[s]);
                return;
            case XtensaOp.Call0:
                a[0] = pc + 3;
                Jump((pc & ~3u) + ((uint)Sext(w >> 6, 18) << 2) + 4);
                return;
            case XtensaOp.Callx0:
            {
                if (s >= limit) goto overflow;
                var target = a[s];
                a[0] = pc + 3;
                Jump(target);
                return;
            }
            case XtensaOp.Call4 or XtensaOp.Call8 or XtensaOp.Call12:
            {
                var n = op == XtensaOp.Call4 ? 1 : op == XtensaOp.Call8 ? 2 : 3;
                if (n * 4 >= limit) goto overflow;
                CallWindowed(n, pc, (pc & ~3u) + ((uint)Sext(w >> 6, 18) << 2) + 4);
                return;
            }
            case XtensaOp.Callx4 or XtensaOp.Callx8 or XtensaOp.Callx12:
            {
                var n = op == XtensaOp.Callx4 ? 1 : op == XtensaOp.Callx8 ? 2 : 3;
                if (s >= limit || n * 4 >= limit) goto overflow;
                CallWindowed(n, pc, a[s]);
                return;
            }
            case XtensaOp.Ret or XtensaOp.RetN:
                Jump(a[0]);
                return;
            case XtensaOp.Retw or XtensaOp.RetwN:
                ReturnWindowed(pc);
                return;
            case XtensaOp.Entry:
            {
                if (s > 3 || (_ps & (PsWoe | PsExcm)) != PsWoe)
                {
                    GeneralException(IllegalInstruction, pc, detail: "ENTRY with PS.WOE 0 or PS.EXCM 1 (the start-up must set PS first)");
                    return;
                }

                var callinc = (int)((_ps >> 16) & 3);
                if (callinc * 4 >= limit) goto overflow;
                a[(callinc << 2) | (s & 3)] = a[s] - ((w >> 12) << 3);
                Rotate(_windowBase + callinc);
                _windowStart |= 1u << _windowBase;
                UpdateWindowLimit();
                break;
            }
            case XtensaOp.Movsp:
            {
                if (s >= limit || t >= limit) goto overflow;
                if (!Started(_windowBase - 1) && !Started(_windowBase - 2) && !Started(_windowBase - 3))
                {
                    GeneralException(Alloca, pc);
                    return;
                }

                a[t] = a[s];
                break;
            }
            case XtensaOp.Rotw:
                Rotate(_windowBase + Sext((uint)t, 4));
                UpdateWindowLimit();
                break;
            case XtensaOp.L32e:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = Load(a[s] + ((uint)r << 2) - 64, 4);
                break;
            case XtensaOp.S32e:
                if (s >= limit || t >= limit) goto overflow;
                Store(a[s] + ((uint)r << 2) - 64, 4, a[t]);
                break;
            case XtensaOp.Rfwo or XtensaOp.Rfwu:
                if (op == XtensaOp.Rfwo)
                {
                    _windowStart &= ~(1u << _windowBase);
                }
                else
                {
                    _windowStart |= 1u << _windowBase;
                }

                _ps &= ~PsExcm;
                Rotate((int)((_ps >> 8) & 15));
                UpdateWindowLimit();
                InterruptStateChanged?.Invoke();
                _cycles += 2;
                Pc = _epc[1];
                return;

            // ---- loops
            case XtensaOp.Loop or XtensaOp.Loopnez or XtensaOp.Loopgtz:
            {
                if (s >= limit) goto overflow;
                var count = a[s];
                _lcount = count - 1;
                _lbeg = next;
                _lend = pc + 4 + imm8;
                if ((op == XtensaOp.Loopnez && count == 0) || (op == XtensaOp.Loopgtz && (int)count <= 0))
                {
                    Jump(_lend);
                    return;
                }

                Pc = next;
                return;
            }

            // ---- exceptions, interrupts, synchronisation
            case XtensaOp.Rfe:
                _ps &= ~PsExcm;
                UpdateWindowLimit();
                InterruptStateChanged?.Invoke();
                _cycles += 2;
                Pc = _epc[1];
                return;
            case XtensaOp.Rfde:
                _cycles += 2;
                Pc = _depc;
                return;
            case XtensaOp.Rfi:
                if (s < 2 || s > 7)
                {
                    goto illegal;
                }

                _ps = _eps[s];
                UpdateWindowLimit();
                InterruptStateChanged?.Invoke();
                _cycles += 2;
                Pc = _epc[s];
                return;
            case XtensaOp.Rsil:
                if (t >= limit) goto overflow;
                a[t] = _ps;
                _ps = (_ps & ~PsIntLevel) | (uint)s;
                InterruptStateChanged?.Invoke();
                break;
            case XtensaOp.Waiti:
                _ps = (_ps & ~PsIntLevel) | (uint)s;
                Waiting = true;
                InterruptStateChanged?.Invoke();
                break;
            case XtensaOp.Syscall:
                GeneralException(Syscall, pc);
                return;
            case XtensaOp.Break or XtensaOp.BreakN:
                BreakHit = true;
                BreakOperands = (s, op == XtensaOp.Break ? t : 0);
                Pc = pc;
                return;
            case XtensaOp.Simcall or XtensaOp.Nop or XtensaOp.NopN or XtensaOp.Isync or XtensaOp.Rsync or XtensaOp.Esync
                or XtensaOp.Dsync or XtensaOp.Excw or XtensaOp.Memw or XtensaOp.Extw:
                break;

            // ---- special and user registers
            case XtensaOp.Rsr:
            {
                var number = (int)((w >> 8) & 0xFF);
                if (!_isa.CanRead(number)) goto illegal;
                if (t >= limit) goto overflow;
                a[t] = ReadSr(number);
                break;
            }
            case XtensaOp.Wsr:
            {
                var number = (int)((w >> 8) & 0xFF);
                if (!_isa.CanWrite(number)) goto illegal;
                if (t >= limit) goto overflow;
                WriteSr(number, a[t]);
                break;
            }
            case XtensaOp.Xsr:
            {
                var number = (int)((w >> 8) & 0xFF);
                if (!_isa.CanExchange(number)) goto illegal;
                if (t >= limit) goto overflow;
                var value = a[t];
                a[t] = ReadSr(number);
                WriteSr(number, value);
                break;
            }
            case XtensaOp.Rur:
            {
                var number = (s << 4) | t;
                if (!_isa.CanReadUser(number)) goto illegal;
                if (r >= limit) goto overflow;
                if (number is Ur.Fcr or Ur.Fsr && (_cpenable & 1) == 0) goto disabled;
                a[r] = ReadUr(number);
                break;
            }
            case XtensaOp.Wur:
            {
                var number = (r << 4) | s;
                if (!_isa.CanWriteUser(number)) goto illegal;
                if (t >= limit) goto overflow;
                if (number is Ur.Fcr or Ur.Fsr && (_cpenable & 1) == 0) goto disabled;
                WriteUr(number, a[t]);
                break;
            }

            // ---- the Boolean registers
            case XtensaOp.Andb or XtensaOp.Andbc or XtensaOp.Orb or XtensaOp.Orbc or XtensaOp.Xorb:
            {
                uint x = (_br >> s) & 1, y = (_br >> t) & 1;
                var bit = op switch
                {
                    XtensaOp.Andb => x & y,
                    XtensaOp.Andbc => x & ~y & 1,
                    XtensaOp.Orb => x | y,
                    XtensaOp.Orbc => (x | ~y) & 1,
                    _ => x ^ y,
                };
                _br = (_br & ~(1u << r)) | (bit << r);
                break;
            }
            case XtensaOp.Any4 or XtensaOp.All4 or XtensaOp.Any8 or XtensaOp.All8:
            {
                // bs names a group of 4 (or 8) Boolean registers: its low bits are not part of it
                var width = op is XtensaOp.Any4 or XtensaOp.All4 ? 4 : 8;
                var mask = ((1u << width) - 1) << (s & -width);
                var bits = _br & mask;
                var result = op is XtensaOp.Any4 or XtensaOp.Any8 ? bits != 0 : bits == mask;
                _br = (_br & ~(1u << t)) | ((result ? 1u : 0) << t);
                break;
            }

            // ---- MAC16
            case XtensaOp.Mac16:
                if (!Mac16(w, limit, s, t, r))
                {
                    goto overflow;
                }

                break;
            case XtensaOp.Ldinc or XtensaOp.Lddec:
            {
                if (s >= limit) goto overflow;
                var address = a[s] + (op == XtensaOp.Ldinc ? 4u : unchecked((uint)-4));
                var value = Load(address, 4);
                a[s] = address;
                _m[r & 3] = value;
                break;
            }

            // ---- region protection (the TLBs' instructions)
            case XtensaOp.Witlb or XtensaOp.Wdtlb:
                if (s >= limit || t >= limit) goto overflow;
                (op == XtensaOp.Witlb ? _instructionAttributes : _dataAttributes)[a[s] >> 29] = (byte)(a[t] & 0xF);
                break;
            case XtensaOp.Ritlb0 or XtensaOp.Rdtlb0:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = a[s] & 0xE000_0000;
                break;
            case XtensaOp.Ritlb1 or XtensaOp.Rdtlb1:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = (a[s] & 0xE000_0000) | (op == XtensaOp.Ritlb1 ? _instructionAttributes : _dataAttributes)[a[s] >> 29];
                break;
            case XtensaOp.Pitlb or XtensaOp.Pdtlb:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = (a[s] & 0xE000_0000) | 1;
                break;
            case XtensaOp.Iitlb or XtensaOp.Idtlb:
                if (s >= limit) goto overflow;
                break;
            case XtensaOp.Rer:
                if (s >= limit || t >= limit) goto overflow;
                a[t] = 0;
                break;
            case XtensaOp.Wer:
                if (s >= limit || t >= limit) goto overflow;
                break;

            // ---- the ESP32's EXPSTATE port (its TIE) and the ESP32-S3's dedicated GPIO
            case XtensaOp.ReadImpwire:
                if (t >= limit) goto overflow;
                a[t] = 0;
                break;
            case XtensaOp.SetbExpstate:
                _expstate |= 1u << (t | ((s & 1) << 4));
                break;
            case XtensaOp.ClrbExpstate:
                _expstate &= ~(1u << (t | ((s & 1) << 4)));
                break;
            case XtensaOp.WrmskExpstate:
                if (s >= limit || t >= limit) goto overflow;
                _expstate = (_expstate & ~a[s]) | (a[t] & a[s]);
                break;
            case XtensaOp.EeWrMaskGpioOut:
                if (s >= limit || t >= limit) goto overflow;
                SetGpioOut((_gpioOut & ~a[s]) | (a[t] & a[s]));
                break;
            case XtensaOp.EeSetBitGpioOut:
                SetGpioOut(_gpioOut | ((w >> 4) & 0xFF));
                break;
            case XtensaOp.EeClrBitGpioOut:
                SetGpioOut(_gpioOut & ~((w >> 4) & 0xFF));
                break;
            case XtensaOp.EeGetGpioIn:
                if (t >= limit) goto overflow;
                a[t] = (DedicatedGpioIn?.Invoke() ?? 0) & 0xFF;
                break;

            // ---- the floating-point coprocessor
            case XtensaOp.AbsS or XtensaOp.AddS or XtensaOp.AddexpS or XtensaOp.AddexpmS or XtensaOp.CeilS or XtensaOp.ConstS
                or XtensaOp.Div0S or XtensaOp.DivnS or XtensaOp.FloatS or XtensaOp.FloorS or XtensaOp.Lsi or XtensaOp.Lsip
                or XtensaOp.Lsx or XtensaOp.Lsxp or XtensaOp.MaddS or XtensaOp.MaddnS or XtensaOp.MkdadjS or XtensaOp.MksadjS
                or XtensaOp.MovS or XtensaOp.MoveqzS or XtensaOp.MovfS or XtensaOp.MovgezS or XtensaOp.MovltzS or XtensaOp.MovnezS
                or XtensaOp.MovtS or XtensaOp.MsubS or XtensaOp.MulS or XtensaOp.NegS or XtensaOp.Nexp01S or XtensaOp.OeqS
                or XtensaOp.OleS or XtensaOp.OltS or XtensaOp.Recip0S or XtensaOp.Rfr or XtensaOp.RoundS or XtensaOp.Rsqrt0S
                or XtensaOp.Sqrt0S or XtensaOp.Ssi or XtensaOp.Ssip or XtensaOp.Ssx or XtensaOp.Ssxp or XtensaOp.SubS
                or XtensaOp.TruncS or XtensaOp.UeqS or XtensaOp.UfloatS or XtensaOp.UleS or XtensaOp.UltS or XtensaOp.UnS
                or XtensaOp.UtruncS or XtensaOp.Wfr:
                if ((_cpenable & 1) == 0) goto disabled;
                if (!ExecuteFloat(op, limit, r, s, t, imm8))
                {
                    goto overflow;
                }

                break;

            default:
                goto illegal;
        }

        // the zero-overhead loop: an instruction that falls through to LEND goes back to LBEG while LCOUNT counts
        if (next == _lend && _lcount != 0 && (_ps & PsExcm) == 0)
        {
            _lcount--;
            next = _lbeg;
        }

        Pc = next;
        return;

    overflow:
        WindowOverflow(pc);
        return;
    illegal:
        GeneralException(IllegalInstruction, pc, detail: op == XtensaOp.Pie ? "a PIE vector instruction (EE.*), which the simulator does not model"
            : op == XtensaOp.Dfp ? "a double-precision accelerator instruction (F64*), which the simulator does not model"
            : length == 0 ? "op0 14 and 15 start no instruction on this core" : null);
        return;
    disabled:
        GeneralException(Coprocessor0Disabled, pc, detail: "the floating-point coprocessor is off (CPENABLE bit 0)");
    }

    /// <summary>A taken branch or jump: 2 cycles more (the pipeline refetches); no loop back.</summary>
    private void Jump(uint target)
    {
        _cycles += 2;
        Pc = target;
    }

    /// <summary>CALL4/8/12, CALLX4/8/12: the return address in a(4n), with n in its top two bits; PS.CALLINC = n.</summary>
    private void CallWindowed(int n, uint pc, uint target)
    {
        A[n * 4] = ((uint)n << 30) | ((pc + 3) & 0x3FFF_FFFF);
        _ps = (_ps & ~PsCallinc) | ((uint)n << 16);
        Jump(target);
    }

    /// <summary>
    /// RETW, RETW.N: back to the caller's window (n, a0's top two bits, frames back), or, when the caller's frame is no
    /// longer in the registers (its WINDOWSTART bit clear), the window underflow exception of its size, whose handler
    /// loads it and runs RETW again with RFWU.
    /// </summary>
    private void ReturnWindowed(uint pc)
    {
        var a0 = A[0];
        var n = (int)(a0 >> 30);
        if ((_ps & (PsWoe | PsExcm)) != PsWoe)
        {
            GeneralException(IllegalInstruction, pc, detail: "RETW with PS.WOE 0 or PS.EXCM 1");
            return;
        }

        var m = 0;
        for (var back = 1; back <= 3; back++)
        {
            if ((_windowStart & (1u << ((_windowBase - back) & 15))) != 0)
            {
                m = back;
                break;
            }
        }

        if (n == 0 || (m != 0 && m != n))
        {
            GeneralException(IllegalInstruction, pc, detail: "RETW whose a0 does not return to the caller's window");
            return;
        }

        var owb = (uint)_windowBase;
        if ((_windowStart & (1u << ((_windowBase - n) & 15))) == 0)
        {
            var vector = n switch
            {
                1 => XtensaCore.WindowUnderflow4,
                2 => XtensaCore.WindowUnderflow8,
                _ => XtensaCore.WindowUnderflow12,
            };
            RequireHandler(vector, $"a window underflow ({n * 4} registers)");
            Rotate(_windowBase - n);
            _ps = (_ps & ~PsOwb) | (owb << 8) | PsExcm;
            _epc[1] = pc;
            Pc = _vecbase + vector;
            UpdateWindowLimit();
            _cycles += 3;
            return;
        }

        _windowStart &= ~(1u << _windowBase);
        Rotate(_windowBase - n);
        UpdateWindowLimit();
        Jump((pc & 0xC000_0000) | (a0 & 0x3FFF_FFFF));
    }

    /// <summary>
    /// A MAC16 multiply (MUL, UMUL, MULA, MULS; AA, AD, DA, DD; MULA's LDINC and LDDEC forms): op1 holds the kind (bits
    /// 3-2) and the halves (bit 0 the first operand's high one, bit 1 the second's), op2 the operands' kinds. ACCHI holds
    /// the accumulator's bits 39-32, sign-extended. False when a register it names overflows the window.
    /// </summary>
    private bool Mac16(uint w, int limit, int s, int t, int r)
    {
        var op1 = (int)(w >> 16) & 15;
        var op2 = (int)(w >> 20) & 15;
        uint x, y;
        uint? loaded = null;
        var address = 0u;
        switch (op2)
        {
            case 7: // AA: as, at
                if (s >= limit || t >= limit) return false;
                (x, y) = (A[s], A[t]);
                break;
            case 3: // AD: as, my
                if (s >= limit) return false;
                (x, y) = (A[s], _m[2 + ((t >> 2) & 1)]);
                break;
            case 6: // DA: mx, at
                if (t >= limit) return false;
                (x, y) = (_m[(r >> 2) & 1], A[t]);
                break;
            case 2: // DD: mx, my
                (x, y) = (_m[(r >> 2) & 1], _m[2 + ((t >> 2) & 1)]);
                break;
            case 4 or 5: // MULA.DA.*.LDINC, .LDDEC: mw, as, mx, at
                if (s >= limit || t >= limit) return false;
                address = A[s] + (op2 == 4 ? 4u : unchecked((uint)-4));
                loaded = Load(address, 4);
                (x, y) = (_m[(r >> 2) & 1], A[t]);
                break;
            default: // 0, 1: MULA.DD.*.LDINC, .LDDEC: mw, as, mx, my
                if (s >= limit) return false;
                address = A[s] + (op2 == 0 ? 4u : unchecked((uint)-4));
                loaded = Load(address, 4);
                (x, y) = (_m[(r >> 2) & 1], _m[2 + ((t >> 2) & 1)]);
                break;
        }

        var kind = op1 >> 2;
        var first = (op1 & 1) != 0 ? x >> 16 : x & 0xFFFF;
        var second = (op1 & 2) != 0 ? y >> 16 : y & 0xFFFF;
        if (kind == 0)
        {
            _accLo = first * second;
            _accHi = 0;
        }
        else
        {
            var product = (long)(short)first * (short)second;
            if (kind == 1)
            {
                _accLo = (uint)product;
                _accHi = (uint)((int)product >> 31);
            }
            else
            {
                var accumulator = ((long)(int)_accHi << 32) | _accLo;
                accumulator += kind == 2 ? product : -product;
                _accLo = (uint)accumulator;
                _accHi = (uint)(sbyte)(accumulator >> 32);
            }
        }

        if (loaded is { } value)
        {
            A[s] = address;
            _m[r & 3] = value;
        }

        return true;
    }

    private void SetGpioOut(uint value)
    {
        value &= 0xFF;
        if (value != _gpioOut)
        {
            _gpioOut = value;
            DedicatedGpioChanged?.Invoke();
        }
    }
}
