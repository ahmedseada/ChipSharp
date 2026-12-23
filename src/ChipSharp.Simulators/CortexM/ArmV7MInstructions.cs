// ChipSharp's own (not a port): the instructions of the ARMv7-M profiles (CortexMProfile.CortexM3 and CortexM4F) that
// the shared executors (ExecuteThumb16.cs, ExecuteThumb32.cs, ported from rp2350js) do not run as ARMv7-M does: which
// encodings are UNDEFINED (a UsageFault, UNDEFINSTR), the special registers, the hints, the exclusive monitor, the
// coprocessor space and the DSP extension of ARMv7E-M (the Cortex-M4's). Every other instruction goes to the shared
// executors. The architecture is the ARMv7-M Architecture Reference Manual (Arm DDI 0403E), whose section numbers the
// comments give; where Renode 1.17.1's CPU behaves otherwise, its behaviour is kept and marked "Kept from Renode"
// (tools/chipsim-diff/armv7m-core/README.md lists them).
namespace ChipSharp.Simulators.CortexM;

internal static class ArmV7MInstructions
{
    /// <summary>
    /// A 16-bit instruction (DDI 0403E, A5.2): the shared executor's, its quirks switched off by the profile. Kept from
    /// Renode: BX and BLX run whatever their bits 2:0 hold (which the architecture requires 000).
    /// </summary>
    public static int ExecuteThumb16(CortexM33Core core, uint opcodePC, uint opcode)
    {
        if ((opcode & 0xfc00) == 0x4400 && (opcode & 0x0300) != 0x0300)
        {
            // ADD, CMP and MOV (register) with a high register: the PC as an operand reads its address plus 4, not
            // aligned (DDI 0403E, A7.7.4, A7.7.28, A7.7.77), where the shared executor keeps rp2350js's reads
            var rm = (int)((opcode >> 3) & 0xf);
            var rdn = (int)(((opcode >> 4) & 0x8) | (opcode & 0x7));
            if (rm == 15 || (rdn == 15 && (opcode & 0x0300) != 0x0200))
            {
                return HighRegisterWithPc(core, opcodePC, opcode, rm, rdn);
            }
        }

        return CortexM.ExecuteThumb16.Execute(core, opcodePC, (opcode & 0xff00) == 0x4700 ? opcode & ~7u : opcode);
    }

    private static int HighRegisterWithPc(CortexM33Core core, uint opcodePC, uint opcode, int rm, int rdn)
    {
        var regs = core.Regs;
        var pc = opcodePC + 4;
        var right = rm == 15 ? pc : regs.R[rm];
        switch ((opcode >> 8) & 3)
        {
            case 0:
            {
                // ADD: to the PC, a branch (BranchWritePC)
                var result = (rdn == 15 ? pc : regs.R[rdn]) + right;
                regs.R[rdn] = rdn == 15 ? result & ~1u : result;
                return 1;
            }

            case 1:
            {
                // CMP: the shared executor's, with the PC read as it should be
                regs.Pc = pc;
                CortexM.ExecuteThumb16.Execute(core, opcodePC, opcode);
                regs.Pc = opcodePC + 2;
                return 1;
            }

            default:
                // MOV from the PC (to the PC is the shared executor's)
                regs.R[rdn] = right;
                return 1;
        }
    }

    /// <summary>A 32-bit instruction (DDI 0403E, A5.3): -1 for an UNDEFINED encoding.</summary>
    public static int ExecuteThumb32(CortexM33Core core, uint opcodePC, uint hw0, uint hw1)
    {
        if ((hw0 & 0xec00) == 0xec00)
        {
            return Coprocessor(core, hw0, hw1);
        }

        if ((hw0 & 0xf800) == 0xf000 && (hw1 & 0xd001) == 0xc000)
        {
            // BLX (immediate): kept from Renode, a branch to Arm state (CortexM33Core.BlxImmediateArmV7); with hw1's
            // bit 0 set (H), UNDEFINED
            var s = (hw0 >> 10) & 1;
            var i1 = ((hw1 >> 13) & 1) ^ s ^ 1;
            var i2 = ((hw1 >> 11) & 1) ^ s ^ 1;
            var offset = (uint)((int)((s << 24 | i1 << 23 | i2 << 22 | (hw0 & 0x3ff) << 12 | (hw1 & 0x7fe) << 1) << 7) >> 7);
            core.BlxImmediateArmV7(((opcodePC + 4) & ~3u) + offset);
            return 1;
        }

        if ((hw0 & 0xfff0) == 0xf3c0 && (hw1 & 0xd000) == 0x8000)
        {
            // BXJ (not ARMv7-M's: UNDEFINED); kept from Renode, it runs as BX Rm
            core.BxWritePC(core.Regs.R[hw0 & 0xf]);
            return 1;
        }

        if ((hw0 & 0xfa10) == 0xf210 && (hw1 & 0x8000) == 0)
        {
            // data processing, plain binary immediate (A5.3.3), op's bit 0 set (unallocated, UNDEFINED); kept from
            // Renode, that bit is ignored
            hw0 &= ~0x10u;
        }

        if ((hw0 & 0xfe40) == 0xe800 && (hw0 & 0x20) != 0 && ((hw1 >> (int)(hw0 & 0xf)) & 1) != 0
            && ((hw0 >> 7) & 3) is 1 or 2)
        {
            return MultipleWithListedBase(core, hw0, hw1);
        }

        if (Undefined32(core.Profile.Dsp, hw0, hw1))
        {
            return -1;
        }

        var regs = core.Regs;
        switch (hw0 & 0xff00)
        {
            case 0xf300 when (hw1 & 0x8000) != 0 && (hw1 & 0x5000) == 0:
                if ((hw0 & 0xfff0) == 0xf380)
                {
                    WriteSpecialRegister(core, hw1 & 0xff, regs.R[hw0 & 0xf], (hw1 >> 10) & 3);
                    return 1;
                }

                if (hw0 == 0xf3ef)
                {
                    var rd = (int)((hw1 >> 8) & 0xf);
                    regs.R[rd] = ReadSpecialRegister(core, hw1 & 0xff);
                    return 1;
                }

                if (hw0 == 0xf3af)
                {
                    return Hint(core, hw1);
                }

                if (hw0 == 0xf3bf)
                {
                    // CLREX, DSB, DMB, ISB (A5.3.4): only CLREX changes anything here
                    if (((hw1 >> 4) & 0xf) == 2)
                    {
                        core.ClearExclusive();
                    }

                    return 1;
                }

                break;
            case 0xe800 when (hw0 & 0xffe0) == 0xe840 || (hw0 & 0xffe0) == 0xe8c0:
                if (Exclusive(core, hw0, hw1) is int done)
                {
                    return done;
                }

                break;
            case 0xfa00:
            {
                // kept from Renode: a parallel addition or subtraction (A5.3.13, A5.3.14) reads the PC (UNPREDICTABLE)
                // as its address plus 6
                var pcOperand = (hw0 & 0xff80) == 0xfa80 && (hw1 & 0xf000) == 0xf000 && ((hw0 & 0xf) == 0xf || (hw1 & 0xf) == 0xf);
                if (pcOperand)
                {
                    regs.Pc = opcodePC + 6;
                }

                var dp = Dsp.DataProcessing(core, hw0, hw1);
                if (pcOperand)
                {
                    regs.Pc = opcodePC + 4;
                }

                if (dp is int dpResult)
                {
                    return dpResult;
                }

                break;
            }
            case 0xfb00:
                return (hw0 & 0x80) == 0 ? Multiply(core, hw0, hw1) : LongMultiply(core, hw0, hw1);
        }

        // kept from Renode: in data processing (modified immediate or shifted register), Rn 15 reads as 0 (MOV and MVN
        // as ORR and ORN with it), where the architecture makes Rn 15 UNPREDICTABLE but for those two
        var pcReadsZero = (hw0 & 0xf) == 0xf && ((hw0 & 0xfe00) == 0xea00 || ((hw0 & 0xfa00) == 0xf000 && (hw1 & 0x8000) == 0));
        var pc = regs.Pc;
        if (pcReadsZero)
        {
            regs.Pc = 0;
        }

        var result = CortexM.ExecuteThumb32.Execute(core, opcodePC, hw0, hw1);
        if (pcReadsZero && regs.Pc == 0)
        {
            regs.Pc = pc;
        }

        // a B.W to itself (T4, unconditional): kept from Renode, the CPU counts no instructions until an exception
        if ((hw0 & 0xf800) == 0xf000 && (hw1 & 0xd000) == 0x9000 && regs.Pc == opcodePC)
        {
            core.ParkArmV7();
        }

        return result;
    }

    // An LDM or STM (A7.7.41, A7.7.42, A7.7.159, A7.7.160) that writes back a base in its list: UNPREDICTABLE. Kept
    // from Renode: the transfers are made from the base as it was, the base is not written back, and then the
    // instruction is UNDEFINED, the registers it loaded kept.
    private static int MultipleWithListedBase(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var load = (hw0 & 0x10) != 0;
        var list = hw1 & 0xffff;
        var count = (uint)System.Numerics.BitOperations.PopCount(list);
        var address = ((hw0 >> 7) & 3) == 1 ? regs.R[hw0 & 0xf] : regs.R[hw0 & 0xf] - 4 * count;
        for (var i = 0; i < 16; i++)
        {
            if (((list >> i) & 1) == 0)
            {
                continue;
            }

            if (load)
            {
                var value = core.Chip.ReadUint32(address);
                if (i != 15)
                {
                    regs.R[i] = value;
                }
            }
            else
            {
                core.Chip.WriteUint32(address, regs.R[i]);
            }

            address += 4;
        }

        core.UndefinedKeepingRegistersArmV7();
        return 1;
    }

    // ---- the coprocessor space (A5.3.18) ----

    // CP10 and CP11 are the FPU's (A6), when the profile has one and CPACR lets the code use it (NOCP otherwise); kept
    // from Renode: any other coprocessor, and CP10 and CP11 on a core with no FPU, are UNDEFINED (UNDEFINSTR), where
    // the architecture says NOCP (B3.2.15).
    private static int Coprocessor(CortexM33Core core, uint hw0, uint hw1)
    {
        var coproc = (hw1 >> 8) & 0xf;
        if ((coproc & 0xe) != 0xa || core.Profile.Fpu == CortexMFpu.None)
        {
            return -1;
        }

        // kept from Renode: VMRS and VMSR (FPSCR) run whatever CPACR says
        var fpscrTransfer = (hw0 & 0xffef) == 0xeee1 && (hw1 & 0x0fff) == 0x0a10;
        if (!fpscrTransfer && !core.FpuAccessAllowed())
        {
            core.NoCoprocessorArmV7();
            return 1;
        }

        // kept from Renode: the lazy state and a new context (ExecuteFPCheck) come before the decoding, so that an
        // UNDEFINED encoding in the FPU's space faults with CONTROL.FPCA set
        core.FpCheckArmV7();
        return ExecuteFpuArmV7.Execute(core, hw0, hw1);
    }

    // ---- UNDEFINED 32-bit encodings (A5.3) ----

    /// <summary>
    /// Whether a 32-bit encoding outside the coprocessor space is UNDEFINED in ARMv7-M (ARMv7E-M with
    /// <paramref name="dsp"/>): the tables of A5.3.1 to A5.3.17. UNPREDICTABLE encodings are not told apart.
    /// </summary>
    public static bool Undefined32(bool dsp, uint hw0, uint hw1)
    {
        var op2 = (hw0 >> 4) & 0x7f;
        switch ((hw0 >> 11) & 3)
        {
            case 1:
                if ((op2 & 0x64) == 0x00)
                {
                    // load/store multiple (A5.3.5): SRS and RFE are not ARMv7-M's; kept from Renode, an LDM or STM
                    // that writes back a base in its list (UNPREDICTABLE) is UNDEFINED
                    var pu = (hw0 >> 7) & 3;
                    var writesBackListedBase = (hw0 & 0x20) != 0 && ((hw1 >> (int)(hw0 & 0xf)) & 1) != 0;
                    return pu is 0 or 3 || writesBackListedBase;
                }

                if ((op2 & 0x64) == 0x04)
                {
                    // load/store dual or exclusive, table branch (A5.3.6)
                    var o1 = (hw0 >> 7) & 3;
                    var o2 = (hw0 >> 4) & 3;
                    var o3 = (hw1 >> 4) & 0xf;
                    return (o1, o2) switch
                    {
                        (1, 0) => o3 is not (4 or 5),
                        (1, 1) => o3 is not (0 or 1 or 4 or 5),
                        _ => false,
                    };
                }

                if ((op2 & 0x60) == 0x20)
                {
                    // data processing, shifted register (A5.3.11): PKHBT and PKHTB are the DSP extension's; kept from
                    // Renode, ORR and MOV with the second halfword's bit 15 set (it should be 0: UNPREDICTABLE) are
                    // UNDEFINED, the others run as if it were clear
                    var op = (hw0 >> 5) & 0xf;
                    if ((hw1 & 0x8000) != 0 && op == 2)
                    {
                        return true;
                    }

                    return op == 6 ? !dsp : op is not (0 or 1 or 2 or 3 or 4 or 8 or 10 or 11 or 13 or 14);
                }

                return false;
            case 2:
                if ((hw1 & 0x8000) == 0)
                {
                    if ((op2 & 0x20) == 0)
                    {
                        // data processing, modified immediate (A5.3.1)
                        var op = (hw0 >> 5) & 0xf;
                        return op is not (0 or 1 or 2 or 3 or 4 or 8 or 10 or 11 or 13 or 14);
                    }

                    // data processing, plain binary immediate (A5.3.3): SSAT16 and USAT16 (no shift) are the DSP
                    // extension's
                    return ((hw0 >> 4) & 0x1f) switch
                    {
                        0 or 4 or 10 or 12 or 16 or 20 or 22 or 24 or 28 => false,
                        18 or 26 => !dsp && (hw1 & 0x70c0) == 0,
                        _ => true,
                    };
                }

                // branches and miscellaneous control (A5.3.4)
                var b = (hw1 >> 12) & 7;
                var bop = (hw0 >> 4) & 0x7f;
                if ((b & 5) == 0)
                {
                    if (b == 2 && bop == 0x7f)
                    {
                        return true; // permanently UNDEFINED
                    }

                    if ((bop & 0x38) != 0x38)
                    {
                        return false; // B, T3
                    }

                    return bop switch
                    {
                        0x38 or 0x39 or 0x3e or 0x3f => false, // MSR, MRS
                        0x3a => ((hw1 >> 8) & 7) != 0, // hints
                        0x3b => ((hw1 >> 4) & 0xf) is not (2 or 4 or 5 or 6), // CLREX, DSB, DMB, ISB
                        _ => true,
                    };
                }

                return (b & 5) == 4; // BLX (immediate) is not ARMv7-M's; B T4 and BL are
            default:
                if ((op2 & 0x40) != 0)
                {
                    return false; // the coprocessor space, decoded apart
                }

                if ((op2 & 0x71) == 0x00)
                {
                    // store single data item (A5.3.10). Kept from Renode: a store of the PC (UNPREDICTABLE) is
                    // UNDEFINED too; one with Rn 15 (UNDEFINED) runs, PC-relative, with no writeback
                    var op1 = (hw0 >> 5) & 7;
                    if (op1 >= 4)
                    {
                        return op1 == 7 || (hw1 >> 12) == 0xf;
                    }

                    return op1 == 3 || (hw1 >> 12) == 0xf || ((hw0 & 0xf) != 0xf && !ValidRegisterOrImmediate8(hw1));
                }

                if ((op2 & 0x61) == 0x01)
                {
                    // load byte, halfword, word, memory hints (A5.3.7, A5.3.8, A5.3.9)
                    var size = (hw0 >> 5) & 3;
                    if (size == 3)
                    {
                        return true;
                    }

                    if (size == 2 && (hw0 & 0x100) != 0)
                    {
                        return true; // no signed word load
                    }

                    if ((hw0 & 0xf) == 0xf || (hw0 & 0x80) != 0)
                    {
                        return false; // literal, or a 12-bit immediate
                    }

                    return !ValidRegisterOrImmediate8(hw1);
                }

                if ((op2 & 0x70) == 0x20)
                {
                    return UndefinedDataProcessingRegister(dsp, hw0, hw1);
                }

                if ((op2 & 0x70) == 0x30)
                {
                    // multiply, multiply accumulate, absolute difference, long multiply, divide (A5.3.16, A5.3.17):
                    // kept from Renode, none is UNDEFINED (Multiply and LongMultiply run each encoding)
                    return false;
                }

                return true;
        }
    }

    // The second halfword of a load or store with a register offset (000000) or an 8-bit immediate (1PUW: W set,
    // negative without writeback 1100, or unprivileged 1110); post-indexed without writeback (10x0) is UNDEFINED.
    private static bool ValidRegisterOrImmediate8(uint hw1)
    {
        var op2 = (hw1 >> 6) & 0x3f;
        if ((op2 & 0x20) == 0)
        {
            return op2 == 0;
        }

        var puw = (hw1 >> 8) & 7;
        return (puw & 1) != 0 || puw == 4 || puw == 6;
    }

    // data processing, register (A5.3.12, A5.3.13, A5.3.14, A5.3.15)
    private static bool UndefinedDataProcessingRegister(bool dsp, uint hw0, uint hw1)
    {
        if ((hw1 & 0xf000) != 0xf000)
        {
            return true;
        }

        var op1 = (hw0 >> 4) & 0xf;
        var op2 = (hw1 >> 4) & 0xf;
        if ((op1 & 0x8) == 0)
        {
            if (op2 == 0)
            {
                return false; // LSL, LSR, ASR, ROR (register)
            }

            if ((op2 & 0x8) == 0 || op1 > 5)
            {
                return true;
            }

            // SXTH, UXTH, SXTB, UXTB (Rn 15) are ARMv7-M's; their accumulating forms and the 16-bit-pair ones the DSP
            // extension's
            return !dsp && ((op1 & 0xe) == 2 || (hw0 & 0xf) != 0xf);
        }

        if ((op2 & 0x8) == 0)
        {
            // parallel addition and subtraction, signed and unsigned (A5.3.13, A5.3.14)
            return !dsp || (op1 & 3) == 3 || (op2 & 3) == 3;
        }

        if ((op1 & 0xc) == 0x8 && (op2 & 0xc) == 0x8)
        {
            // miscellaneous operations (A5.3.15)
            var o1 = op1 & 3;
            var o2 = op2 & 3;
            return o1 switch
            {
                0 => !dsp,
                1 => false,
                2 => !dsp || o2 != 0,
                _ => o2 != 0,
            };
        }

        return true;
    }

    // ---- the special registers (B5.2.2, B5.2.3) ----

    /// <summary>
    /// MRS (B5.2.2): APSR, IPSR and EPSR by SYSm's bits (kept from Renode: EPSR's T bit reads as it is, where the
    /// architecture reads EPSR 0); the stack pointers, masks and CONTROL, unprivileged code reading PSP and the masks as 0
    /// (kept from Renode: MSP reads as it is, where the architecture reads it 0 too).
    /// </summary>
    public static uint ReadSpecialRegister(CortexM33Core core, uint sysm)
    {
        var regs = core.Regs;
        var privileged = core.IsPrivilegedArmV7();
        switch (sysm >> 3)
        {
            case 0:
                var value = 0u;
                if ((sysm & 1) != 0)
                {
                    value |= (uint)regs.Ipsr;
                }

                if ((sysm & 2) != 0)
                {
                    value |= regs.Xpsr & M33Registers.XPSR_T;
                }

                if ((sysm & 4) == 0)
                {
                    value |= regs.Xpsr & (core.Profile.Dsp ? 0xf80f0000u : 0xf8000000u);
                }

                return value;
            case 1:
                return (sysm & 7) switch
                {
                    0 => regs.ActiveSpIsPsp() ? unchecked((uint)regs.Msp) : regs.Sp,
                    1 when !privileged => 0,
                    1 => regs.ActiveSpIsPsp() ? regs.Sp : unchecked((uint)regs.Psp),
                    _ => 0,
                };
            case 2:
                return (sysm & 7) switch
                {
                    4 => (uint)regs.Control & 7,
                    _ when !privileged => 0,
                    0 => (uint)regs.Primask & 1,
                    1 or 2 => (uint)regs.Basepri & 0xff,
                    3 => (uint)regs.Faultmask & 1,
                    _ => 0,
                };
            default:
                return 0;
        }
    }

    /// <summary>
    /// MSR (B5.2.3): the APSR's flags; privileged, the stack pointers, PRIMASK, BASEPRI (to the NVIC), BASEPRI_MAX,
    /// FAULTMASK and CONTROL.
    /// </summary>
    public static void WriteSpecialRegister(CortexM33Core core, uint sysm, uint value, uint mask)
    {
        var regs = core.Regs;
        if (!core.IsPrivilegedArmV7())
        {
            // kept from Renode: unprivileged, MSR writes nothing, the APSR neither (which the architecture lets
            // unprivileged code write)
            return;
        }

        if (sysm >> 3 == 0)
        {
            if ((sysm & 4) == 0)
            {
                // Kept from Renode: the flags (NZCVQ) are written whatever the mask, and the GE bits are not; the
                // architecture writes the flags for mask bit 1 and GE for mask bit 0 (B5.2.3)
                regs.Xpsr = (regs.Xpsr & ~0xf8000000u) | (value & 0xf8000000u);
            }

            if ((sysm & 2) != 0)
            {
                // Kept from Renode: with EPSR in SYSm (EAPSR, XPSR, EPSR, IEPSR) the IT bits are written, where the
                // architecture's EPSR is read-only
                regs.Xpsr = (regs.Xpsr & ~0x0600fc00u) | (value & 0x0600fc00u);
            }

            return;
        }

        switch (sysm)
        {
            case 8:
                regs.SyncSpToBanked();
                regs.Msp = value & ~3u;
                regs.SyncSpFromBanked();
                break;
            case 9:
                regs.SyncSpToBanked();
                regs.Psp = value & ~3u;
                regs.SyncSpFromBanked();
                break;
            case 16:
                regs.Primask = (int)(value & 1);
                core.InterruptsUpdated = true;
                break;
            case 17:
                core.WriteBasepriArmV7(value & 0xff);
                break;
            case 18:
                if ((value & 0xff) != 0 && ((value & 0xff) < (uint)regs.Basepri || regs.Basepri == 0))
                {
                    core.WriteBasepriArmV7(value & 0xff);
                }

                break;
            case 19:
                // FAULTMASK cannot be set at a priority of -1 or less (in HardFault or the NMI)
                if ((value & 1) == 0 || regs.Ipsr is not (CortexM33Core.EXC_NMI or CortexM33Core.EXC_HARDFAULT))
                {
                    regs.Faultmask = (int)(value & 1);
                    core.InterruptsUpdated = true;
                }

                break;
            case 20:
                regs.SyncSpToBanked();
                var control = (regs.Control & ~1) | (int)(value & 1);
                if (core.CurrentMode == ExecutionModeM33.Thread)
                {
                    control = (control & ~2) | (int)(value & 2);
                }

                // FPCA: kept from Renode, written on a core with no FPU too (the Cortex-M3's reads 0, DDI 0403E B1.4.4)
                control = (control & ~4) | (int)(value & 4);

                regs.Control = control;
                regs.SyncSpFromBanked();
                break;
        }
    }

    // ---- hints (A5.3.4) ----

    private static int Hint(CortexM33Core core, uint hw1)
    {
        switch (hw1 & 0xff)
        {
            case 2:
                core.WaitForEventArmV7();
                break;
            case 3:
                core.WaitForInterruptArmV7();
                break;
            case 4:
                core.FireSEV();
                break;
        }

        return 1;
    }

    // ---- the exclusives (A3.4, A7.7.52 to A7.7.54, A7.7.167 to A7.7.169) ----

    // LDREX, LDREXB, LDREXH open the local monitor; STREX, STREXB, STREXH store when it is open for the address (kept
    // from Renode: and the location holds the value LDREX read), writing 0 to Rd, else 1. Kept from Renode: an
    // unaligned address is no fault (see CortexM33Core.ArmV7M.cs). Null: not an exclusive (TBB, TBH).
    private static int? Exclusive(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var rn = (int)(hw0 & 0xf);
        var rt = (int)((hw1 >> 12) & 0xf);
        var load = (hw0 & 0x10) != 0;
        uint address;
        uint size;
        if ((hw0 & 0xffe0) == 0xe840)
        {
            address = regs.R[rn] + ((hw1 & 0xff) << 2);
            size = 4;
        }
        else
        {
            var op3 = (hw1 >> 4) & 0xf;
            if (op3 is not (4 or 5))
            {
                return null;
            }

            address = regs.R[rn];
            size = op3 == 4 ? 1u : 2u;
        }

        if (load)
        {
            var value = Read(core, address, size);
            regs.R[rt] = value;
            core.MarkExclusive(address, value);
            return 1;
        }

        var rd = (int)(size == 4 ? (hw1 >> 8) & 0xf : hw1 & 0xf);
        if (core.CheckExclusive(address, Read(core, address, size)))
        {
            switch (size)
            {
                case 4:
                    core.Chip.WriteUint32(address, regs.R[rt]);
                    break;
                case 2:
                    core.Chip.WriteUint16(address, regs.R[rt] & 0xffff);
                    break;
                default:
                    core.Chip.WriteUint8(address, regs.R[rt] & 0xff);
                    break;
            }

            regs.R[rd] = 0;
        }
        else
        {
            regs.R[rd] = 1;
        }

        return 1;
    }

    private static uint Read(CortexM33Core core, uint address, uint size) => size switch
    {
        4 => core.Chip.ReadUint32(address),
        2 => core.Chip.ReadUint16(address),
        _ => core.Chip.ReadUint8(address),
    };

    // ---- saturation (A7.7.140, A7.7.141, A7.7.193, A7.7.194) ----

    /// <summary>
    /// SSAT, USAT (to sat_imm + 1 and sat_imm bits, the input shifted), SSAT16 and USAT16 (each half; the DSP
    /// extension's): Q set when a value saturates.
    /// </summary>
    public static int Saturate(CortexM33Core core, bool unsigned, bool asr, int shift, int satImm, int rn, int rd)
    {
        var regs = core.Regs;
        var input = regs.R[rn];
        var saturated = false;
        if (asr && shift == 0)
        {
            var bits = unsigned ? satImm & 0xf : (satImm & 0xf) + 1;
            var lo = Sat((short)(input & 0xffff), bits, unsigned, ref saturated);
            var hi = Sat((short)(input >> 16), bits, unsigned, ref saturated);
            regs.R[rd] = (lo & 0xffff) | (hi << 16);
        }
        else
        {
            long value = asr ? (int)input >> shift : (int)(input << shift);
            regs.R[rd] = Sat(value, unsigned ? satImm : satImm + 1, unsigned, ref saturated);
        }

        if (saturated)
        {
            regs.SetQ();
        }

        return 1;
    }

    private static uint Sat(long value, int bits, bool unsigned, ref bool saturated)
    {
        long max = unsigned ? (1L << bits) - 1 : (1L << (bits - 1)) - 1;
        long min = unsigned ? 0 : -(1L << (bits - 1));
        if (value > max)
        {
            saturated = true;
            return unchecked((uint)max);
        }

        if (value < min)
        {
            saturated = true;
            return unchecked((uint)min);
        }

        return unchecked((uint)value);
    }

    // ---- the multiply spaces (A5.3.16, A5.3.17) ----

    // The 32-bit multiplies (A5.3.16), op1 = hw0[6:4], op2 = hw1[7:4]. Kept from Renode: no encoding is UNDEFINED; op2's
    // bits the architecture fixes are ignored or widened: MLS for any op2 but 0 (MUL when Ra is 15), the dual and
    // word-half multiplies' X or T for any op2 but 0, SMMLS a SMMUL when Ra is 15, USAD8 for any op2.
    private static int Multiply(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var op1 = (hw0 >> 4) & 7;
        var op2 = (hw1 >> 4) & 0xf;
        var n = regs.R[hw0 & 0xf];
        var m = regs.R[hw1 & 0xf];
        var ra = (int)((hw1 >> 12) & 0xf);
        var rd = (int)((hw1 >> 8) & 0xf);
        var accumulate = ra != 15;
        var a = accumulate ? regs.R[ra] : 0;
        uint result;
        switch (op1)
        {
            case 0:
                // MUL, MLA, MLS
                result = !accumulate ? n * m : op2 == 0 ? n * m + a : a - n * m;
                break;
            case 1:
            {
                // SMULxy, SMLAxy: Q when the accumulation overflows
                long product = (long)Half(n, (op2 & 2) != 0) * Half(m, (op2 & 1) != 0);
                result = accumulate ? AddQ(regs, (int)product, (int)a) : (uint)product;
                break;
            }

            case 2:
            case 4:
            {
                // SMUAD, SMLAD (2), SMUSD, SMLSD (4), X for op2 not 0: the products summed then Ra added, each step
                // setting Q when it overflows, the subtraction never
                var x = op2 != 0 ? (m >> 16) | (m << 16) : m;
                var p1 = Half(n, false) * Half(x, false);
                var p2 = Half(n, true) * Half(x, true);
                result = op1 == 2 ? AddQ(regs, p1, p2) : unchecked((uint)(p1 - p2));
                if (accumulate)
                {
                    result = AddQ(regs, (int)result, (int)a);
                }

                break;
            }

            case 3:
            {
                // SMULWB, SMLAWB, T for op2 not 0: the top 32 of Rn times a half, Ra added with Q
                var product = (long)(int)n * Half(m, op2 != 0);
                result = (uint)(product >> 16);
                if (accumulate)
                {
                    result = AddQ(regs, (int)result, (int)a);
                }

                break;
            }

            case 5:
            case 6:
            {
                // SMMUL, SMMLA (5), SMMLS (6; a SMMUL when Ra is 15), rounded when op2's bit 0 is set
                var product = (long)(int)n * (int)m;
                var total = !accumulate ? product : op1 == 5 ? ((long)(int)a << 32) + product : ((long)(int)a << 32) - product;
                if ((op2 & 1) != 0)
                {
                    total += 0x80000000L;
                }

                result = (uint)(total >> 32);
                break;
            }

            default:
            {
                // USAD8, USADA8
                var sum = a;
                for (var i = 0; i < 32; i += 8)
                {
                    sum += (uint)Math.Abs((int)((n >> i) & 0xff) - (int)((m >> i) & 0xff));
                }

                result = sum;
                break;
            }
        }

        regs.R[rd] = result;
        return 1;
    }

    // The long multiplies and the divides (A5.3.17), by op = op1:op2 (hw0[6:4], hw1[7:4]). Kept from Renode: no encoding
    // is UNDEFINED. op1 001 and 011 divide (SDIV, UDIV into hw1[11:8]) whatever op2; else op2 110x is SMLALD or SMLSLD
    // (op1's bit 0: subtract; op2's bit 0: the halves of Rm swapped); else the product is unsigned (op1's bit 1), or of
    // two halves (op2's bit 3: SMLALxy, its halves by op2's bits 1 and 0), or signed, to which RdLo and RdHi are added as
    // UMAAL adds them (op2's bit 2), or RdHi:RdLo (op1's bit 2).
    private static int LongMultiply(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var op = ((hw0 >> 4) & 7) << 4 | ((hw1 >> 4) & 0xf);
        var n = regs.R[hw0 & 0xf];
        var m = regs.R[hw1 & 0xf];
        var lo = (int)((hw1 >> 12) & 0xf);
        var hi = (int)((hw1 >> 8) & 0xf);
        if ((op & 0x50) == 0x10)
        {
            if (m == 0 && core.DivideByZeroFault())
            {
                return 1;
            }

            regs.R[hi] = m == 0 ? 0 : (op & 0x20) != 0 ? n / m : unchecked((uint)((long)(int)n / (int)m));
            return 1;
        }

        var accumulator = (long)(((ulong)regs.R[hi] << 32) | regs.R[lo]);
        long result;
        if ((op & 0xe) == 0xc)
        {
            var x = (op & 1) != 0 ? (m >> 16) | (m << 16) : m;
            long p1 = Half(n, false) * Half(x, false);
            long p2 = Half(n, true) * Half(x, true);
            result = unchecked(((op & 0x10) != 0 ? p1 - p2 : p1 + p2) + accumulator);
        }
        else
        {
            if ((op & 0x20) != 0)
            {
                result = (long)((ulong)n * m);
            }
            else if ((op & 8) != 0)
            {
                result = (long)Half(n, (op & 2) != 0) * Half(m, (op & 1) != 0);
            }
            else
            {
                result = (long)(int)n * (int)m;
            }

            if ((op & 4) != 0)
            {
                result = unchecked(result + regs.R[lo] + regs.R[hi]);
            }
            else if ((op & 0x40) != 0)
            {
                result = unchecked(result + accumulator);
            }
        }

        regs.R[lo] = unchecked((uint)result);
        regs.R[hi] = unchecked((uint)(result >> 32));
        return 1;
    }

    private static int Half(uint value, bool top) => top ? (short)(value >> 16) : (short)value;

    // a 32-bit addition that sets Q when it overflows
    private static uint AddQ(M33Registers regs, int a, int b)
    {
        long sum = (long)a + b;
        if (sum != (int)sum)
        {
            regs.SetQ();
        }

        return unchecked((uint)sum);
    }

    // ---- the DSP extension (ARMv7E-M, A4.4) ----

    private static class Dsp
    {
        // In the data processing (register) space (A5.3.12): the parallel additions and subtractions, QADD, QSUB,
        // QDADD, QDSUB, SEL, SXTB16, UXTB16, SXTAB16 and UXTAB16. Null: the shared executor runs it.
        public static int? DataProcessing(CortexM33Core core, uint hw0, uint hw1)
        {
            var regs = core.Regs;
            var op1 = (hw0 >> 4) & 0xf;
            var op2 = (hw1 >> 4) & 0xf;
            var rn = regs.R[hw0 & 0xf];
            var rm = regs.R[hw1 & 0xf];
            var rd = (int)((hw1 >> 8) & 0xf);
            if ((op1 & 0x8) != 0 && (op2 & 0x8) == 0)
            {
                regs.R[rd] = Parallel(core, op1 & 7, op2, rn, rm);
                return 1;
            }

            if ((op1 & 0xc) == 0x8 && (op2 & 0xc) == 0x8)
            {
                switch (op1 & 3)
                {
                    case 0:
                        // QADD, QDADD, QSUB, QDSUB: Rd = Rm op Rn, Rn doubled first by the D forms
                        var saturated = false;
                        long second = (int)rn;
                        if ((op2 & 1) != 0)
                        {
                            second = (int)Sat(second * 2, 32, false, ref saturated);
                        }

                        long sum = (op2 & 2) == 0 ? (long)(int)rm + second : (long)(int)rm - second;
                        regs.R[rd] = Sat(sum, 32, false, ref saturated);
                        if (saturated)
                        {
                            regs.SetQ();
                        }

                        return 1;
                    case 2:
                        // SEL: each byte from Rn where its GE bit is set, else from Rm
                        var ge = regs.GE;
                        var result = 0u;
                        for (var i = 0; i < 4; i++)
                        {
                            var source = (ge & (1u << i)) != 0 ? rn : rm;
                            result |= source & (0xffu << (8 * i));
                        }

                        regs.R[rd] = result;
                        return 1;
                }

                return null;
            }

            if ((op1 & 0xe) == 2 && (op2 & 0x8) != 0)
            {
                // SXTB16, UXTB16, SXTAB16, UXTAB16: bytes 0 and 2 of the rotated Rm, extended to halves (+ Rn's halves)
                var rotate = (int)((hw1 >> 4) & 3) * 8;
                var rotated = rotate == 0 ? rm : (rm >> rotate) | (rm << (32 - rotate));
                var signed = op1 == 2;
                var lo = signed ? (uint)(sbyte)(rotated & 0xff) : rotated & 0xff;
                var hi = signed ? (uint)(sbyte)((rotated >> 16) & 0xff) : (rotated >> 16) & 0xff;
                if ((hw0 & 0xf) != 0xf)
                {
                    lo += rn & 0xffff;
                    hi += rn >> 16;
                }

                regs.R[rd] = (lo & 0xffff) | (hi << 16);
                return 1;
            }

            return null;
        }

        // The parallel additions and subtractions (A5.3.13, A5.3.14): op = ADD8 0, ADD16 1, ASX 2, SUB8 4, SUB16 5,
        // SAX 6; prefix = S 0, Q 1, SH 2, U 4, UQ 5, UH 6. S and U set the GE bits.
        private static uint Parallel(CortexM33Core core, uint op, uint prefix, uint rn, uint rm)
        {
            var unsigned = (prefix & 4) != 0;
            var kind = prefix & 3;
            var bytes = op == 0 || op == 4;
            if (kind == 2 && unsigned && bytes)
            {
                return op == 0 ? RenodeUhadd8(rn, rm) : RenodeUhsub8(rn, rm);
            }

            var lanes = bytes ? 4 : 2;
            var width = bytes ? 8 : 16;
            var laneMask = bytes ? 0xffu : 0xffffu;
            var result = 0u;
            var ge = 0u;
            for (var i = 0; i < lanes; i++)
            {
                // the lane each operand gives: ASX and SAX cross Rm's halves
                var mLane = op is 2 or 6 ? 1 - i : i;
                long a = Lane(rn, i, width, unsigned);
                long b = Lane(rm, mLane, width, unsigned);
                bool subtract = op switch
                {
                    4 or 5 => true,
                    2 => i == 0,
                    6 => i == 1,
                    _ => false,
                };
                var value = subtract ? a - b : a + b;
                long lane;
                switch (kind)
                {
                    case 1:
                        var dummy = false;
                        lane = unsigned ? Sat(value, width, true, ref dummy) : Sat(value, width, false, ref dummy);
                        break;
                    case 2:
                        lane = value >> 1;
                        break;
                    default:
                        lane = value;
                        var set = unsigned ? (subtract ? value >= 0 : value >= 1L << width) : value >= 0;
                        if (!bytes && (op is 2 or 6 || (unsigned && subtract)))
                        {
                            // kept from Renode: ASX's and SAX's GE halves swapped, and the unsigned subtractions of
                            // USUB16, UASX and USAX give GE by a signed compare (the difference of the signed halves)
                            if (unsigned && subtract)
                            {
                                set = (short)Lane(rn, i, 16, true) - (long)(short)Lane(rm, mLane, 16, true) >= 0;
                            }

                            if (op is 2 or 6)
                            {
                                ge |= set ? 3u << (2 * (1 - i)) : 0;
                                set = false;
                            }
                        }

                        if (set)
                        {
                            ge |= (bytes ? 1u : 3u) << (bytes ? i : 2 * i);
                        }

                        break;
                }

                result |= ((uint)lane & laneMask) << (width * i);
            }

            if (kind == 0)
            {
                core.Regs.GE = ge;
            }

            return result;
        }

        // Kept from Renode: UHADD8 and UHSUB8 halve each byte with bit 7 taken from the next byte's (Rn XOR Rm) bit 0:
        // (Rn AND Rm) + ((Rn XOR Rm) >> 1), and ((Rn XOR Rm) >> 1) - (NOT Rn AND Rm), byte by byte; the architecture's
        // bit 7 is the byte's own carry or borrow (A7.7.193, A7.7.196).
        private static uint RenodeUhadd8(uint rn, uint rm) => RenodeHalving(rn, rm, (a, b, half) => (a & b) + half);

        private static uint RenodeUhsub8(uint rn, uint rm) => RenodeHalving(rn, rm, (a, b, half) => half - (~a & b & 0xff));

        private static uint RenodeHalving(uint rn, uint rm, Func<uint, uint, uint, uint> lane)
        {
            var result = 0u;
            for (var i = 0; i < 4; i++)
            {
                var a = (rn >> (8 * i)) & 0xff;
                var b = (rm >> (8 * i)) & 0xff;
                var next = i < 3 ? ((rn ^ rm) >> (8 * (i + 1))) & 1 : 0;
                var half = ((a ^ b) >> 1) | (next << 7);
                result |= (lane(a, b, half) & 0xff) << (8 * i);
            }

            return result;
        }

        private static long Lane(uint value, int lane, int width, bool unsigned)
        {
            var bits = (value >> (width * lane)) & (width == 8 ? 0xffu : 0xffffu);
            return unsigned ? bits : width == 8 ? (sbyte)bits : (short)bits;
        }
    }
}
