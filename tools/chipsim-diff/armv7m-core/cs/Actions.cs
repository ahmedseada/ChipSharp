// The handlers, and the exception, fault and FPU instructions of the exc, fault and fpu suites.
using System.Globalization;
using System.Text;

namespace ArmV7MDiff;

internal sealed partial class RandomProgram
{
    // The handlers: faults (HardFault, MemManage, BusFault, UsageFault, DebugMonitor) step past the faulting instruction
    // (and set the stacked Thumb bit) and count; the others count and, in the exc, fault and fpu suites, do random
    // things (pend other exceptions, change the masks, an SVC, FP work) before they return by one of three instructions.
    /// <summary>The handlers of the int suite, which the directed cases use too.</summary>
    public static string SimpleHandlers { get; } = new RandomProgram(new Random(0), "int", "cortex-m3").Handlers();

    private string Handlers()
    {
        var text = new StringBuilder();
        text.Append("""
                .balign 4
                .thumb_func
            fault:
                tst lr, #4
                ite eq
                mrseq r0, msp
                mrsne r0, psp
                ldr r1, [r0, #24]
                ldrh r2, [r1]
                lsrs r3, r2, #11
                cmp r3, #0x1d
                ite hs
                addhs r1, r1, #4
                addlo r1, r1, #2
                str r1, [r0, #24]
                ldr r2, [r0, #28]
                orr r2, r2, #0x01000000
                str r2, [r0, #28]

            """);
        if (suite == "fault" && r.Next(15) == 0)
        {
            // a fault in HardFault: Lockup
            text.Append("""
                    mrs r0, ipsr
                    cmp r0, #3
                    bne 1f
                    udf #1
                1:

                """);
        }

        text.Append(Count()).Append("    bx lr\n");
        foreach (var name in new[] { "nmi", "svc", "pendsv", "systick", "irq0", "irq1", "irq2", "irq3", "irq4", "irq5", "irq6", "irq7" })
        {
            text.Append("    .thumb_func\n").Append(name).Append(":\n");
            var style = suite == "int" ? 0 : r.Next(3);
            if (style == 1)
            {
                text.Append("    push {r4, lr}\n");
            }
            else if (style == 2)
            {
                text.Append("    push {lr}\n");
            }

            text.Append(Count());
            if (suite != "int")
            {
                for (var i = r.Next(0, 4); i > 0; i--)
                {
                    text.Append(HandlerAction());
                }
            }

            if (suite == "fault" && r.Next(8) == 0)
            {
                // a corrupted EXC_RETURN: a mode with no return, or Thread while nested
                var bad = new[] { 0xfffffff5u, 0xfffffff9u, 0xfffffffdu, 0xffffffe9u, 0xfffffff1u }[r.Next(5)];
                text.Append(CultureInfo.InvariantCulture, $"    movw lr, #0x{bad & 0xffff:x}\n    movt lr, #0x{bad >> 16:x}\n");
                if (style != 0)
                {
                    text.Append(style == 1 ? "    pop {r4, r12}\n" : "    pop {r12}\n");
                    style = 0;
                }
            }

            text.Append(style switch
            {
                1 => "    pop {r4, pc}\n",
                2 => "    ldr pc, [sp], #4\n",
                _ => "    bx lr\n",
            });
        }

        return text.ToString();
    }

    private static string Count() => """
            movw r1, #0
            movt r1, #0x2000
            mrs r2, ipsr
            ldr r3, [r1, r2, lsl #2]
            adds r3, #1
            str r3, [r1, r2, lsl #2]

        """;

    // one thing a handler does, with R0 to R3 and R12 alone (the frame keeps them)
    private string HandlerAction()
    {
        switch (r.Next(fpu ? 9 : 8))
        {
            case 0:
                return PpbStore(0xe000e200, 1u << r.Next(8)); // ISPR: pend an interrupt
            case 1:
                return PpbStore(0xe000e280, 1u << r.Next(8)); // ICPR: clear one
            case 2:
                return PpbStore(0xe000ed04, r.Next(2) == 0 ? 0x10000000u : 0x04000000u); // ICSR: PENDSVSET, PENDSTSET
            case 3:
                return $"    svc #{r.Next(256)}\n";
            case 4:
                return $"    movs r0, #0x{Priority():x}\n    msr basepri, r0\n";
            case 5:
                return r.Next(2) == 0 ? "    cpsie i\n" : "    cpsid i\n";
            case 6:
                return "    adds r0, r0, r1\n    eors r2, r3\n    lsls r1, r2, #3\n";
            case 7:
                return r.Next(2) == 0 ? "    cpsie f\n" : "    cpsid f\n";
            default:
                return "    vadd.f32 s0, s1, s2\n    vmul.f32 s3, s0, s4\n";
        }
    }

    private static string PpbStore(uint address, uint value) => string.Create(CultureInfo.InvariantCulture,
        $"    movw r1, #0x{address & 0xffff:x}\n    movt r1, #0x{address >> 16:x}\n    movw r2, #0x{value & 0xffff:x}\n    movt r2, #0x{value >> 16:x}\n    str r2, [r1]\n");

    // ---- in the body ----

    private void ExceptionAction()
    {
        switch (r.Next(14))
        {
            case 0:
            case 1:
                Emit16(0xdf00 | (uint)r.Next(256)); // SVC
                break;
            case 2:
                BodyStore(0xe000e200, (uint)r.Next(1, 256)); // ISPR
                break;
            case 3:
                BodyStore(0xe000e280, (uint)r.Next(1, 256)); // ICPR
                break;
            case 4:
                BodyStore(0xe000ed04, r.Next(2) == 0 ? 0x10000000u : 0x04000000u); // ICSR
                break;
            case 5:
                Emit16(0xb660 | (uint)r.Next(2) << 4 | (uint)r.Next(1, 4)); // CPSIE, CPSID: i, f, both
                break;
            case 6:
            case 7:
            {
                // MSR PRIMASK, BASEPRI, BASEPRI_MAX, FAULTMASK
                var value = new[] { 0u, 1u, Priority() }[r.Next(3)];
                LoadBody(12, value);
                Emit32(0xf38c, 0x8800 | (uint)new[] { 16, 17, 18, 19 }[r.Next(4)]);
                break;
            }

            case 8:
                Emit16(0xbf30); // WFI
                break;
            case 9:
                Emit16(0xbf20); // WFE
                break;
            case 10:
                Emit16(0xbf40); // SEV
                break;
            case 11:
            {
                // MSR CONTROL: SPSEL, nPRIV (privileged code only: unprivileged ignores it)
                LoadBody(12, (uint)r.Next(4));
                Emit32(0xf38c, 0x8800 | 20);
                break;
            }

            case 12:
                BodyStore(0xe000ed20, (Priority() << 16) | (Priority() << 24)); // SHPR3
                break;
            default:
                BodyStore(0xe000e100, (uint)r.Next(256)); // ISER0
                break;
        }
    }

    private void FaultAction()
    {
        switch (r.Next(12))
        {
            case 0:
                if (r.Next(2) == 0)
                {
                    Emit16(0xde00 | (uint)r.Next(256)); // UDF
                }
                else
                {
                    Emit32(0xf7f0 | (uint)r.Next(16), 0xa000 | (uint)r.Next(4096)); // UDF.W
                }

                break;
            case 1:
            case 2:
                Undefined32();
                break;
            case 3:
                Emit16(0xbe00 | (uint)r.Next(256)); // BKPT
                break;
            case 4:
                // a coprocessor other than the FPU's (MCR, MRC, CDP), or the FPU's
                if (r.Next(2) == 0)
                {
                    Emit32(0xee00 | (uint)r.Next(2) << 4 | (uint)r.Next(16), (uint)Reg() << 12 | (uint)r.Next(10) << 8 | 0x10 | (uint)r.Next(16));
                }
                else
                {
                    Emit32(0xee30, 0x0a00); // VADD.F32 S0, S0, S0
                }

                break;
            case 5:
            {
                // a division by 0
                Emit16(0x2000 | 4u << 8); // MOVS R4, #0
                Emit32(0xfb90 | (uint)r.Next(2) << 5 | (uint)Reg(), 0xf0f4 | (uint)Reg() << 8);
                break;
            }

            case 6:
            {
                // an unaligned LDM, LDRD, LDREX or LDR
                var rn = Reg();
                LoadBody(rn, Data + (uint)r.Next(1000) * 4 + (uint)r.Next(1, 4));
                switch (r.Next(4))
                {
                    case 0:
                        Emit32(0xe890 | (uint)rn, (1u << ((rn + 1) % 13)) | (1u << ((rn + 2) % 13)));
                        break;
                    case 1:
                        Emit32(0xe9d0 | (uint)rn, (uint)((rn + 1) % 13) << 12 | (uint)((rn + 2) % 13) << 8);
                        break;
                    case 2:
                        Emit32(0xe850 | (uint)rn, (uint)((rn + 1) % 13) << 12 | 0xf00);
                        break;
                    default:
                        Emit32(0xf8d0 | (uint)rn, (uint)((rn + 1) % 13) << 12);
                        break;
                }

                break;
            }

            case 7:
                // BX to an even address: INVSTATE
                Emit32(0xf20f, 0x0c00 | 4); // ADR.W R12, the instruction after the BX
                Emit16(0x4760); // BX R12
                break;
            case 8:
                // an SVC with PRIMASK set: escalated to HardFault
                Emit16(0xb672); // CPSID I
                Emit16(0xdf00 | (uint)r.Next(256));
                Emit16(0xb662); // CPSIE I
                break;
            default:
                ExceptionAction();
                break;
        }
    }

    // an encoding the ARMv7-M tables leave UNDEFINED (A5.3)
    private void Undefined32()
    {
        var rn = (uint)Reg();
        var rd = (uint)Reg();
        var rm = (uint)Reg();
        switch (r.Next(9))
        {
            case 0:
                // not SRS or RFE: Renode's CPU runs them as an A-profile CPU does, and aborts (a CPU mode it does not
                // have); a coprocessor instruction instead
                Emit32(0xee00 | (uint)r.Next(256), (uint)r.Next(16) << 12 | (uint)r.Next(10) << 8 | (uint)r.Next(256));
                break;
            case 1:
                Emit32(0xf000 | (uint)new[] { 5, 6, 7, 9, 12, 15 }[r.Next(6)] << 5 | rn, rd << 8 | (uint)r.Next(256)); // modified immediate
                break;
            case 2:
                Emit32(0xea00 | (uint)new[] { 5, 7, 9, 12, 15 }[r.Next(5)] << 5 | rn, rd << 8 | rm); // shifted register
                break;
            case 3:
                Emit32(0xf870 | rn, rd << 12 | (uint)r.Next(4096)); // a load of size 11
                break;
            case 4:
                Emit32(0xf860 | rn, rd << 12 | (uint)r.Next(4096)); // a store, op1 011
                break;
            case 5:
                Emit32(0xfb00 | (uint)r.Next(8) << 4 | rn, rd << 8 | 0xc0 | rm); // multiply, op2 bits 7:6 set
                break;
            case 6:
                Emit32(0xf000, 0xc000 | (uint)r.Next(2048)); // BLX (immediate)
                break;
            case 7:
                Emit32(0xfa00 | rn, 0xf070 | rd << 8 | rm); // data processing (register), op2 0111
                break;
            default:
                Emit32(0xf3c0 | rn, 0x8000 | (uint)r.Next(4096)); // branch space op 0111100
                break;
        }
    }

    // a store to the PPB through R12 and R11, which then point into the data again (a byte or halfword store through
    // an NVIC address left in a register can make Renode's NVIC throw)
    private void BodyStore(uint address, uint value)
    {
        LoadBody(12, address);
        LoadBody(11, value);
        Emit32(0xf8cc, 0xb000); // STR R11, [R12]
        LoadBody(12, Data + 0x100);
        LoadBody(11, Data + 0x200);
    }

    private void LoadBody(int reg, uint value)
    {
        Emit32(0xf240 | ((value >> 1) & 0x400) | ((value >> 12) & 0xf), ((value << 4) & 0x7000) | ((uint)reg << 8) | (value & 0xff));
        Emit32(0xf2c0 | ((value >> 17) & 0x400) | ((value >> 28) & 0xf), ((value >> 12) & 0x7000) | ((uint)reg << 8) | ((value >> 16) & 0xff));
    }
}
