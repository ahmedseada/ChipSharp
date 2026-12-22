// Ported to C# from wokwi/rp2040js src/cortex-m0-core.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (nPRIV is NPRIV, xPSR is XPSR, bankedSP is
// BankedSP; registers a uint[16] as the Uint32Array; IPSR, VTOR, SHPR2, SHPR3, BankedSP and InterruptNMIMask uints;
// pendingInterrupts, enabledInterrupts and the interruptPriorities array ints, the int32 values JavaScript's bitwise
// operators leave in them (the first priority's 0xffffffff is -1); cycles a double; the flag arithmetic in longs and the
// address arithmetic in uints, which keep the same low 32 bits as JavaScript's doubles); APSR, XPSR and
// ReadSpecialRegister give uints (JavaScript gives an int32 for APSR and xPSR: the same 32 bits); the chip is an
// ICoreBus (Bus, for rp2040: its reads, writes, onBreak and logger), an address goes to it as ToUint32 of the number the
// TypeScript passes, and a value written as a uint (RP2040's reads and writes convert both the same way, but for two
// cases no working program makes: a halfword read by LDRH or LDRSH with a register offset whose sum passes 0xffffffff
// and lands on an odd address in flash or RAM, which rp2040js's readUint16 answers from the aligned word, and an
// exception's stack frame pushed into a peripheral, whose xPSR and return address rp2040js passes as negative int32s
// when their bit 31 is set); exceptionEntry is a delegate, ExceptionEntry, which a harness can replace and call the
// original through (run.mjs and two-chips.mjs replace core.exceptionEntry), and every exception the core takes goes
// through it; blTaken is the delegate BlTaken; the "not implemented" warning writes the PC as JavaScript's toString(16)
// writes its int32 (with a minus sign from 0x80000000 up). Nothing else: the same decoding order, flags, cycle counts
// and order of memory accesses.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Globalization;
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

public enum ExecutionMode
{
    Mode_Thread,
    Mode_Handler,
}

public enum StackPointerBank
{
    SPmain,
    SPprocess,
}

/// <summary>
/// rp2040js's Cortex-M0+ core: the registers, the flags, the stacks, the exceptions and the NVIC's state, and
/// <see cref="ExecuteInstruction"/>, which takes a pending exception if any, then runs one Thumb instruction and gives
/// its cycles. It reaches its chip only through <see cref="ICoreBus"/>.
/// </summary>
public sealed class CortexM0Core
{
    private const int EXC_RESET = 1;
    private const int EXC_NMI = 2;
    private const int EXC_HARDFAULT = 3;
    private const int EXC_SVCALL = 11;
    private const int EXC_PENDSV = 14;
    private const int EXC_SYSTICK = 15;

    private const int SYSM_APSR = 0;
    private const int SYSM_XPSR = 3;
    private const int SYSM_IPSR = 5;
    public const int SYSM_MSP = 8;
    public const int SYSM_PSP = 9;
    public const int SYSM_PRIMASK = 16;
    public const int SYSM_CONTROL = 20;

    // Lowest possible exception priority
    private const int LOWEST_PRIORITY = 4;

    private const int spRegister = 13;
    private const int pcRegister = 15;

    private const string LOG_NAME = "CortexM0Core";

    private readonly uint[] _registers = new uint[16];

    public CortexM0Core(ICoreBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        Bus = bus;
        ExceptionEntry = DefaultExceptionEntry;
        SP = 0xfffffffc;
        BankedSP = 0xfffffffc;
    }

    /// <summary>The chip (rp2040js's core.rp2040): its memory, its onBreak and its logger.</summary>
    public ICoreBus Bus { get; }

    /// <summary>R0 to R15 (R13 the SP, R14 the LR, R15 the PC).</summary>
    public uint[] Registers => _registers;

    public uint BankedSP { get; set; }

    public double Cycles { get; set; }

    public bool EventRegistered { get; set; }

    public bool Waiting { get; set; }

    // APSR fields
    public bool N { get; set; }

    public bool C { get; set; }

    public bool Z { get; set; }

    public bool V { get; set; }

    // How many bytes to rewind the last break instruction
    public int BreakRewind { get; set; }

    // PRIMASK fields
    public bool PM { get; set; }

    // CONTROL fields
    public StackPointerBank SPSEL { get; set; } = StackPointerBank.SPmain;

    public bool NPRIV { get; set; }

    public ExecutionMode CurrentMode { get; set; } = ExecutionMode.Mode_Thread;

    public uint IPSR { get; set; }

    public uint InterruptNMIMask { get; set; }

    public int PendingInterrupts { get; set; }

    public int EnabledInterrupts { get; set; }

    public int[] InterruptPriorities { get; set; } = [unchecked((int)0xffffffff), 0x0, 0x0, 0x0];

    public bool PendingNMI { get; set; }

    public bool PendingPendSV { get; set; }

    public bool PendingSVCall { get; set; }

    public bool PendingSystick { get; set; }

    public bool InterruptsUpdated { get; set; }

    public uint VTOR { get; set; }

    public uint SHPR2 { get; set; }

    public uint SHPR3 { get; set; }

    /// <summary>Hook to listen for function calls - branch-link (BL/BLX) instructions</summary>
    public Action<CortexM0Core, bool> BlTaken { get; set; } = static (_, _) => { };

    /// <summary>
    /// Takes an exception (rp2040js's exceptionEntry): a delegate, so that a harness can put its own in front and call
    /// the one it replaced, as run.mjs and two-chips.mjs replace core.exceptionEntry. Every exception the core takes
    /// (CheckForInterrupts) goes through it.
    /// </summary>
    public Action<int> ExceptionEntry { get; set; }

    public ILogger Logger => Bus.Logger;

    public void Reset()
    {
        SP = Bus.ReadUint32(VTOR);
        PC = Bus.ReadUint32(VTOR + 4) & 0xfffffffe;
        Cycles = 0;
    }

    public uint SP
    {
        get => _registers[13];
        set => _registers[13] = value & ~0x3u;
    }

    public uint LR
    {
        get => _registers[14];
        set => _registers[14] = value;
    }

    public uint PC
    {
        get => _registers[15];
        set => _registers[15] = value;
    }

    public uint APSR
    {
        get => (N ? 0x80000000 : 0) |
            (Z ? 0x40000000u : 0) |
            (C ? 0x20000000u : 0) |
            (V ? 0x10000000u : 0);
        set
        {
            N = (value & 0x80000000) != 0;
            Z = (value & 0x40000000) != 0;
            C = (value & 0x20000000) != 0;
            V = (value & 0x10000000) != 0;
        }
    }

    public uint XPSR
    {
        get => APSR | IPSR | (1 << 24);
        set
        {
            APSR = value;
            // kept from rp2040js: an xPSR written (MSR, or a harness) sets IPSR too; the silicon keeps it
            IPSR = value & 0x3f;
        }
    }

    public bool CheckCondition(int cond)
    {
        // Evaluate base condition.
        var result = false;
        switch (cond >> 1)
        {
            case 0b000:
                result = Z;
                break;
            case 0b001:
                result = C;
                break;
            case 0b010:
                result = N;
                break;
            case 0b011:
                result = V;
                break;
            case 0b100:
                result = C && !Z;
                break;
            case 0b101:
                result = N == V;
                break;
            case 0b110:
                result = N == V && !Z;
                break;
            case 0b111:
                result = true;
                break;
        }

        return (cond & 0b1) != 0 && cond != 0b1111 ? !result : result;
    }

    public uint ReadUint32(uint address) => Bus.ReadUint32(address);

    public uint ReadUint16(uint address) => Bus.ReadUint16(address);

    public uint ReadUint8(uint address) => Bus.ReadUint8(address);

    public void WriteUint32(uint address, uint value) => Bus.WriteUint32(address, value);

    public void WriteUint16(uint address, uint value) => Bus.WriteUint16(address, value);

    public void WriteUint8(uint address, uint value) => Bus.WriteUint8(address, value);

    public void SwitchStack(StackPointerBank stack)
    {
        if (SPSEL != stack)
        {
            var temp = SP;
            SP = BankedSP;
            BankedSP = temp;
            SPSEL = stack;
        }
    }

    public uint SPprocess
    {
        get => SPSEL == StackPointerBank.SPprocess ? SP : BankedSP;
        set
        {
            if (SPSEL == StackPointerBank.SPprocess)
            {
                SP = value;
            }
            else
            {
                BankedSP = value;
            }
        }
    }

    public uint SPmain
    {
        get => SPSEL == StackPointerBank.SPmain ? SP : BankedSP;
        set
        {
            if (SPSEL == StackPointerBank.SPmain)
            {
                SP = value;
            }
            else
            {
                BankedSP = value;
            }
        }
    }

    // kept from rp2040js: taking an exception and returning from one cost no cycles; the silicon spends cycles on both
    // (15 on the entry: the Cortex-M0+'s interrupt latency)
    private void DefaultExceptionEntry(int exceptionNumber)
    {
        // PushStack:
        uint framePtr;
        uint framePtrAlign;
        if (SPSEL != StackPointerBank.SPmain && CurrentMode == ExecutionMode.Mode_Thread)
        {
            framePtrAlign = (SPprocess & 0b100) != 0 ? 1u : 0;
            SPprocess = (SPprocess - 0x20) & ~0b100u;
            framePtr = SPprocess;
        }
        else
        {
            framePtrAlign = (SPmain & 0b100) != 0 ? 1u : 0;
            SPmain = (SPmain - 0x20) & ~0b100u;
            framePtr = SPmain;
        }

        /* only the stack locations, not the store order, are architected */
        WriteUint32(framePtr, _registers[0]);
        WriteUint32(framePtr + 0x4, _registers[1]);
        WriteUint32(framePtr + 0x8, _registers[2]);
        WriteUint32(framePtr + 0xc, _registers[3]);
        WriteUint32(framePtr + 0x10, _registers[12]);
        WriteUint32(framePtr + 0x14, LR);
        WriteUint32(framePtr + 0x18, PC & ~1u); // ReturnAddress(ExceptionType);
        WriteUint32(framePtr + 0x1c, (XPSR & ~(1u << 9)) | (framePtrAlign << 9));
        if (CurrentMode == ExecutionMode.Mode_Handler)
        {
            LR = 0xfffffff1;
        }
        else
        {
            if (SPSEL == StackPointerBank.SPmain)
            {
                LR = 0xfffffff9;
            }
            else
            {
                LR = 0xfffffffd;
            }
        }

        // ExceptionTaken:
        CurrentMode = ExecutionMode.Mode_Handler; // Enter Handler Mode, now Privileged
        IPSR = (uint)exceptionNumber;
        SwitchStack(StackPointerBank.SPmain);
        EventRegistered = true;
        var vectorTable = VTOR;
        // kept from rp2040js: the handler starts at its vector's value with bit 0 (the Thumb bit) still set; the
        // silicon clears it (ExceptionTaken). run.mjs's exceptionEntry clears it after this, two-chips.mjs's does not
        PC = ReadUint32(vectorTable + 4 * (uint)exceptionNumber);
    }

    public void ExceptionReturn(uint excReturn)
    {
        var framePtr = SPmain;
        switch (excReturn & 0xf)
        {
            case 0b0001: // Return to Handler
                CurrentMode = ExecutionMode.Mode_Handler;
                SwitchStack(StackPointerBank.SPmain);
                break;
            case 0b1001: // Return to Thread using Main stack
                CurrentMode = ExecutionMode.Mode_Thread;
                SwitchStack(StackPointerBank.SPmain);
                break;
            case 0b1101: // Return to Thread using Process stack
                framePtr = SPprocess;
                CurrentMode = ExecutionMode.Mode_Thread;
                SwitchStack(StackPointerBank.SPprocess);
                break;
            // Assigning CurrentMode to Mode_Thread causes a drop in privilege
            // if CONTROL.nPRIV is set to 1
        }

        // PopStack:
        _registers[0] = ReadUint32(framePtr); // Stack accesses are performed as Unprivileged accesses if
        _registers[1] = ReadUint32(framePtr + 0x4); // CONTROL<0>=='1' && EXC_RETURN<3>=='1' Privileged otherwise
        _registers[2] = ReadUint32(framePtr + 0x8);
        _registers[3] = ReadUint32(framePtr + 0xc);
        _registers[12] = ReadUint32(framePtr + 0x10);
        LR = ReadUint32(framePtr + 0x14);
        PC = ReadUint32(framePtr + 0x18);
        var psr = ReadUint32(framePtr + 0x1c);

        var framePtrAlign = (psr & (1u << 9)) != 0 ? 0b100u : 0;

        switch (excReturn & 0xf)
        {
            case 0b0001: // Returning to Handler mode
                SPmain = (SPmain + 0x20) | framePtrAlign;
                break;

            case 0b1001: // Returning to Thread mode using Main stack
                SPmain = (SPmain + 0x20) | framePtrAlign;
                break;

            case 0b1101: // Returning to Thread mode using Process stack
                SPprocess = (SPprocess + 0x20) | framePtrAlign;
                break;
        }

        APSR = psr & 0xf0000000;
        var forceThread = CurrentMode == ExecutionMode.Mode_Thread && NPRIV;
        IPSR = forceThread ? 0 : psr & 0x3f;
        InterruptsUpdated = true;
        // Thumb bit should always be one! EPSR<24> = psr<24>; // Load valid EPSR bits from memory
        EventRegistered = true;
        // if CurrentMode == Mode_Thread && SCR.SLEEPONEXIT == '1' then
        // SleepOnExit(); // IMPLEMENTATION DEFINED
    }

    public int PendSVPriority => (int)((SHPR3 >> 22) & 0x3);

    public int SvCallPriority => (int)(SHPR2 >> 30);

    public int SystickPriority => (int)(SHPR3 >> 30);

    public int ExceptionPriority(uint n)
    {
        switch (n)
        {
            case EXC_RESET:
                return -3;
            case EXC_NMI:
                return -2;
            case EXC_HARDFAULT:
                return -1;
            case EXC_SVCALL:
                return SvCallPriority;
            case EXC_PENDSV:
                return PendSVPriority;
            case EXC_SYSTICK:
                return SystickPriority;
            default:
            {
                if (n < 16)
                {
                    return LOWEST_PRIORITY;
                }

                var intNum = (int)(n - 16);
                for (var priority = 0; priority < 4; priority++)
                {
                    if ((InterruptPriorities[priority] & (1 << intNum)) != 0)
                    {
                        return priority;
                    }
                }

                return LOWEST_PRIORITY;
            }
        }
    }

    public int VectPending
    {
        get
        {
            if (PendingNMI)
            {
                return EXC_NMI;
            }

            var svCallPriority = SvCallPriority;
            var systickPriority = SystickPriority;
            var pendSVPriority = PendSVPriority;
            var pendingInterrupts = PendingInterrupts;
            for (var priority = 0; priority < LOWEST_PRIORITY; priority++)
            {
                var levelInterrupts = pendingInterrupts & InterruptPriorities[priority];
                if (PendingSVCall && priority == svCallPriority)
                {
                    return EXC_SVCALL;
                }

                if (PendingPendSV && priority == pendSVPriority)
                {
                    return EXC_PENDSV;
                }

                if (PendingSystick && priority == systickPriority)
                {
                    return EXC_SYSTICK;
                }

                if (levelInterrupts != 0)
                {
                    for (var interruptNumber = 0; interruptNumber < 32; interruptNumber++)
                    {
                        if ((levelInterrupts & (1 << interruptNumber)) != 0)
                        {
                            return 16 + interruptNumber;
                        }
                    }
                }
            }

            return 0;
        }
    }

    public void SetInterrupt(int irq, bool value)
    {
        var irqBit = 1 << irq;
        if (value && (PendingInterrupts & irqBit) == 0)
        {
            PendingInterrupts |= irqBit;
            InterruptsUpdated = true;
            if (Waiting && CheckForInterrupts())
            {
                Waiting = false;
            }
        }
        else if (!value)
        {
            PendingInterrupts &= ~irqBit;
        }
    }

    public bool CheckForInterrupts()
    {
        /* If we're waiting for an interrupt (i.e. WFI/WFE), the ARM says:
           > If PRIMASK.PM is set to 1, an asynchronous exception that has a higher group priority than any
           > active exception results in a WFI instruction exit. If the group priority of the exception is less than or
           > equal to the execution group priority, the exception is ignored.
        */
        var currentPriority = Waiting
            ? PM
                ? ExceptionPriority(IPSR)
                : LOWEST_PRIORITY
            : Math.Min(ExceptionPriority(IPSR), PM ? 0 : LOWEST_PRIORITY);
        var interruptSet = PendingInterrupts & EnabledInterrupts;
        var svCallPriority = SvCallPriority;
        var systickPriority = SystickPriority;
        var pendSVPriority = PendSVPriority;
        if (PendingNMI)
        {
            PendingNMI = false;
            ExceptionEntry(EXC_NMI);
            return true;
        }

        for (var priority = 0; priority < currentPriority; priority++)
        {
            var levelInterrupts = interruptSet & InterruptPriorities[priority];
            if (PendingSVCall && priority == svCallPriority)
            {
                PendingSVCall = false;
                ExceptionEntry(EXC_SVCALL);
                return true;
            }

            if (PendingPendSV && priority == pendSVPriority)
            {
                PendingPendSV = false;
                ExceptionEntry(EXC_PENDSV);
                return true;
            }

            if (PendingSystick && priority == systickPriority)
            {
                PendingSystick = false;
                ExceptionEntry(EXC_SYSTICK);
                return true;
            }

            if (levelInterrupts != 0)
            {
                for (var interruptNumber = 0; interruptNumber < 32; interruptNumber++)
                {
                    if ((levelInterrupts & (1 << interruptNumber)) != 0)
                    {
                        // kept from rp2040js: a hardware interrupt (0 to 25) stays pending as its handler starts, for
                        // its block to clear; the silicon's NVIC clears it (ARMv6-M ARM B3.4.1). two-chips.mjs's
                        // exceptionEntry clears an I2C's or SPI's itself
                        if (interruptNumber > IRQ.MAX_HARDWARE_IRQ)
                        {
                            PendingInterrupts &= ~(1 << interruptNumber);
                        }

                        ExceptionEntry(16 + interruptNumber);
                        return true;
                    }
                }
            }
        }

        InterruptsUpdated = false;
        return false;
    }

    public uint ReadSpecialRegister(int sysm)
    {
        switch (sysm)
        {
            case SYSM_APSR:
                return APSR;

            case SYSM_XPSR:
                // kept from rp2040js: MRS xPSR reads the T bit (24) as 1; the silicon reads the EPSR as zero (ARMv6-M
                // ARM, MRS)
                return XPSR;

            case SYSM_IPSR:
                return IPSR;

            case SYSM_PRIMASK:
                return PM ? 1u : 0;

            case SYSM_MSP:
                return SPmain;

            case SYSM_PSP:
                return SPprocess;

            case SYSM_CONTROL:
                return (SPSEL == StackPointerBank.SPprocess ? 2u : 0) | (NPRIV ? 1u : 0);

            default:
                // kept from rp2040js: IAPSR, EAPSR, EPSR and IEPSR (SYSm 1, 2, 6, 7) read as 0, with a warning; the silicon
                // reads the IPSR and the APSR they combine
                Logger.Warn(LOG_NAME, $"MRS with unimplemented SYSm value: {sysm.ToString(CultureInfo.InvariantCulture)}");
                return 0;
        }
    }

    public void WriteSpecialRegister(int sysm, uint value)
    {
        switch (sysm)
        {
            case SYSM_APSR:
                APSR = value;
                break;

            case SYSM_XPSR:
                XPSR = value;
                break;

            case SYSM_IPSR:
                // kept from rp2040js: MSR IPSR writes it (all 32 bits); the silicon ignores the write
                IPSR = value;
                break;

            case SYSM_PRIMASK:
                // kept from rp2040js: no write here (nor CPS) checks the privilege (nPRIV); the silicon ignores
                // unprivileged writes of PRIMASK, CONTROL and the stack pointers' banks
                PM = (value & 1) != 0;
                InterruptsUpdated = true;
                break;

            case SYSM_MSP:
                SPmain = value;
                break;

            case SYSM_PSP:
                SPprocess = value;
                break;

            case SYSM_CONTROL:
                NPRIV = (value & 1) != 0;
                if (CurrentMode == ExecutionMode.Mode_Thread)
                {
                    SwitchStack((value & 2) != 0 ? StackPointerBank.SPprocess : StackPointerBank.SPmain);
                }

                break;

            default:
                // kept from rp2040js: MSR IAPSR and EAPSR (SYSm 1, 2) write nothing, with a warning; the silicon writes
                // the flags
                Logger.Warn(LOG_NAME, $"MRS with unimplemented SYSm value: {sysm.ToString(CultureInfo.InvariantCulture)}");
                return;
        }
    }

    public void BXWritePC(uint address)
    {
        if (CurrentMode == ExecutionMode.Mode_Handler && address >> 28 == 0b1111)
        {
            ExceptionReturn(address & 0x0fffffff);
        }
        else
        {
            PC = address & ~1u;
        }
    }

    // The operands are below 2^32 but for SBCS's (Rm + 1 - C, up to 2^32): a long holds the JavaScript's exact result
    private long SubstractUpdateFlags(long minuend, long subtrahend)
    {
        var result = minuend - subtrahend;
        N = (result & 0x80000000) != 0;
        Z = (result & 0xffffffff) == 0;
        C = minuend >= subtrahend;
        // kept from rp2040js: SBCS's subtrahend is Rm + 1 - C, whose sign bit is not that of the operand the silicon
        // adds (NOT(Rm) with the carry, AddWithCarry), so V is wrong for some operands (docs/contributing/tests.md: a
        // borrow that takes the subtrahend to 0x80000000)
        V =
            ((result & 0x80000000) != 0 && (minuend & 0x80000000) == 0 && (subtrahend & 0x80000000) != 0) ||
            ((result & 0x80000000) == 0 && (minuend & 0x80000000) != 0 && (subtrahend & 0x80000000) == 0);
        return result;
    }

    private int AddUpdateFlags(long addend1, long addend2)
    {
        var unsignedSum = (uint)(addend1 + addend2);
        var signedSum = (long)(int)(uint)addend1 + (int)(uint)addend2;
        var result = addend1 + addend2;
        N = (result & 0x80000000) != 0;
        Z = (result & 0xffffffff) == 0;
        C = result != unsignedSum;
        V = (int)(uint)result != signedSum;
        return (int)(uint)result;
    }

    public int CyclesIO(uint addr, bool write = false)
    {
        if (addr >= RP2040.SIO_START_ADDRESS && addr < RP2040.SIO_START_ADDRESS + 0x10000000)
        {
            return 0;
        }

        if (addr >= RP2040.APB_START_ADDRESS && addr < RP2040.APB_START_ADDRESS + 0x10000000)
        {
            return write ? 4 : 3;
        }

        return 1;
    }

    private static int SignExtend8(uint value) => ((int)value << 24) >> 24;

    private static int SignExtend16(uint value) => ((int)value << 16) >> 16;

    // JavaScript's Number.prototype.toString(16) of an int32
    private static string JsHex(int value) => value < 0
        ? "-" + (-(long)value).ToString("x", CultureInfo.InvariantCulture)
        : value.ToString("x", CultureInfo.InvariantCulture);

    public int ExecuteInstruction()
    {
        if (InterruptsUpdated)
        {
            if (CheckForInterrupts())
            {
                Waiting = false;
            }
        }

        var registers = _registers;
        // ARM Thumb instruction encoding - 16 bits / 2 bytes
        var opcodePC = (int)(PC & ~1u); //ensure no LSB set PC are executed
        var opcode = (int)ReadUint16((uint)opcodePC);
        var wideInstruction = opcode >> 12 == 0b1111 || opcode >> 11 == 0b11101;
        var opcode2 = wideInstruction ? (int)ReadUint16((uint)(opcodePC + 2)) : 0;
        PC += 2;
        var deltaCycles = 1;
        // ADCS
        if (opcode >> 6 == 0b0100000101)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            registers[Rdn] = (uint)AddUpdateFlags(registers[Rm], (long)registers[Rdn] + (C ? 1 : 0));
        }
        // ADD (register = SP plus immediate)
        else if (opcode >> 11 == 0b10101)
        {
            var imm8 = opcode & 0xff;
            var Rd = (opcode >> 8) & 0x7;
            registers[Rd] = SP + (uint)(imm8 << 2);
        }
        // ADD (SP plus immediate)
        else if (opcode >> 7 == 0b101100000)
        {
            var imm32 = (opcode & 0x7f) << 2;
            SP += (uint)imm32;
        }
        // ADDS (Encoding T1)
        else if (opcode >> 9 == 0b0001110)
        {
            var imm3 = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)AddUpdateFlags(registers[Rn], imm3);
        }
        // ADDS (Encoding T2)
        else if (opcode >> 11 == 0b00110)
        {
            var imm8 = opcode & 0xff;
            var Rdn = (opcode >> 8) & 0x7;
            registers[Rdn] = (uint)AddUpdateFlags(registers[Rdn], imm8);
        }
        // ADDS (register)
        else if (opcode >> 9 == 0b0001100)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)AddUpdateFlags(registers[Rn], registers[Rm]);
        }
        // ADD (register)
        else if (opcode >> 8 == 0b01000100)
        {
            var Rm = (opcode >> 3) & 0xf;
            var Rdn = ((opcode & 0x80) >> 4) | (opcode & 0x7);
            var leftValue = Rdn == pcRegister ? PC + 2 : registers[Rdn];
            var rightValue = Rm == pcRegister ? PC + 2 : registers[Rm];
            var result = leftValue + rightValue;
            if (Rdn != spRegister && Rdn != pcRegister)
            {
                registers[Rdn] = result;
            }
            else if (Rdn == pcRegister)
            {
                registers[Rdn] = result & ~0x1u;
                deltaCycles++;
            }
            else if (Rdn == spRegister)
            {
                registers[Rdn] = result & ~0x3u;
            }
        }
        // ADR
        else if (opcode >> 11 == 0b10100)
        {
            var imm8 = opcode & 0xff;
            var Rd = (opcode >> 8) & 0x7;
            registers[Rd] = (uint)(opcodePC & 0xfffffffc) + 4 + (uint)(imm8 << 2);
        }
        // ANDS (Encoding T2)
        else if (opcode >> 6 == 0b0100000000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = registers[Rdn] & registers[Rm];
            registers[Rdn] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // ASRS (immediate)
        else if (opcode >> 11 == 0b00010)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            var shiftN = imm5 != 0 ? imm5 : 32;
            var result = shiftN < 32 ? (int)input >> shiftN : ((int)input & int.MinValue) >> 31;
            registers[Rd] = (uint)result;
            N = (result & int.MinValue) != 0;
            Z = result == 0;
            C = (input & (1u << (shiftN - 1))) != 0;
        }
        // ASRS (register)
        else if (opcode >> 6 == 0b0100000100)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = registers[Rdn];
            var shiftN = (registers[Rm] & 0xff) < 32 ? (int)(registers[Rm] & 0xff) : 32;
            var result = shiftN < 32 ? (int)input >> shiftN : ((int)input & int.MinValue) >> 31;
            registers[Rdn] = (uint)result;
            N = (result & int.MinValue) != 0;
            Z = result == 0;
            // kept from rp2040js: a shift by 0 sets C from bit 31 (a shift count of -1 is 31, in JavaScript as in C#);
            // the silicon leaves C
            C = (input & (1u << (shiftN - 1))) != 0;
        }
        // B (with cond)
        else if (opcode >> 12 == 0b1101 && ((opcode >> 9) & 0x7) != 0b111)
        {
            var imm8 = (opcode & 0xff) << 1;
            var cond = (opcode >> 8) & 0xf;
            if ((imm8 & (1 << 8)) != 0)
            {
                imm8 = (imm8 & 0x1ff) - 0x200;
            }

            if (CheckCondition(cond))
            {
                PC += (uint)(imm8 + 2);
                deltaCycles++;
            }
        }
        // B
        else if (opcode >> 11 == 0b11100)
        {
            var imm11 = (opcode & 0x7ff) << 1;
            if ((imm11 & (1 << 11)) != 0)
            {
                imm11 = (imm11 & 0x7ff) - 0x800;
            }

            PC += (uint)(imm11 + 2);
            deltaCycles++;
        }
        // BICS
        else if (opcode >> 6 == 0b0100001110)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = registers[Rdn] &= ~registers[Rm];
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // BKPT
        else if (opcode >> 8 == 0b10111110)
        {
            // kept from rp2040js: BKPT and UDF call the chip's onBreak and go on; the silicon halts for a debugger or
            // takes a HardFault
            var imm8 = opcode & 0xff;
            BreakRewind = 2;
            Bus.OnBreak((uint)imm8);
        }
        // BL
        else if (opcode >> 11 == 0b11110 && opcode2 >> 14 == 0b11 && ((opcode2 >> 12) & 0x1) == 1)
        {
            var imm11 = opcode2 & 0x7ff;
            var J2 = (opcode2 >> 11) & 0x1;
            var J1 = (opcode2 >> 13) & 0x1;
            var imm10 = opcode & 0x3ff;
            var S = (opcode >> 10) & 0x1;
            var I1 = 1 - (S ^ J1);
            var I2 = 1 - (S ^ J2);
            var imm32 =
                ((S != 0 ? 0b11111111 : 0) << 24) | ((I1 << 23) | (I2 << 22) | (imm10 << 12) | (imm11 << 1));
            LR = (PC + 2) | 0x1;
            PC += (uint)(2 + imm32);
            deltaCycles += 2;
            BlTaken(this, false);
        }
        // BLX
        else if (opcode >> 7 == 0b010001111 && (opcode & 0x7) == 0)
        {
            var Rm = (opcode >> 3) & 0xf;
            LR = PC | 0x1;
            // kept from rp2040js: Rm is read after LR is written, so BLX LR goes to the next instruction; the silicon
            // reads it first
            PC = registers[Rm] & ~1u;
            deltaCycles++;
            BlTaken(this, true);
        }
        // BX
        else if (opcode >> 7 == 0b010001110 && (opcode & 0x7) == 0)
        {
            var Rm = (opcode >> 3) & 0xf;
            BXWritePC(registers[Rm]);
            deltaCycles++;
        }
        // CMN (register)
        else if (opcode >> 6 == 0b0100001011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            AddUpdateFlags(registers[Rn], registers[Rm]);
        }
        // CMP immediate
        else if (opcode >> 11 == 0b00101)
        {
            var Rn = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            SubstractUpdateFlags(registers[Rn], imm8);
        }
        // CMP (register)
        else if (opcode >> 6 == 0b0100001010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            SubstractUpdateFlags(registers[Rn], registers[Rm]);
        }
        // CMP (register) encoding T2
        else if (opcode >> 8 == 0b01000101)
        {
            var Rm = (opcode >> 3) & 0xf;
            var Rn = ((opcode >> 4) & 0x8) | (opcode & 0x7);
            SubstractUpdateFlags(registers[Rn], registers[Rm]);
        }
        // CPSID i
        else if (opcode == 0xb672)
        {
            PM = true;
        }
        // CPSIE i
        else if (opcode == 0xb662)
        {
            PM = false;
            InterruptsUpdated = true;
        }
        // DMB SY
        else if (opcode == 0xf3bf && (opcode2 & 0xfff0) == 0x8f50)
        {
            PC += 2;
            deltaCycles += 2;
        }
        // DSB SY
        else if (opcode == 0xf3bf && (opcode2 & 0xfff0) == 0x8f40)
        {
            PC += 2;
            deltaCycles += 2;
        }
        // EORS
        else if (opcode >> 6 == 0b0100000001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = registers[Rm] ^ registers[Rdn];
            registers[Rdn] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // ISB SY
        else if (opcode == 0xf3bf && (opcode2 & 0xfff0) == 0x8f60)
        {
            PC += 2;
            deltaCycles += 2;
        }
        // LDMIA
        else if (opcode >> 11 == 0b11001)
        {
            var Rn = (opcode >> 8) & 0x7;
            var registerList = opcode & 0xff;
            var address = registers[Rn];
            for (var i = 0; i < 8; i++)
            {
                if ((registerList & (1 << i)) != 0)
                {
                    registers[i] = ReadUint32(address);
                    address += 4;
                    deltaCycles++;
                }
            }

            // Write back
            if ((registerList & (1 << Rn)) == 0)
            {
                registers[Rn] = address;
            }
        }
        // LDR (immediate)
        else if (opcode >> 11 == 0b01101)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 2;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rn] + (uint)imm5;
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint32(addr);
        }
        // LDR (sp + immediate)
        else if (opcode >> 11 == 0b10011)
        {
            var Rt = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            var addr = SP + (uint)(imm8 << 2);
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint32(addr);
        }
        // LDR (literal)
        else if (opcode >> 11 == 0b01001)
        {
            var imm8 = (opcode & 0xff) << 2;
            var Rt = (opcode >> 8) & 7;
            var nextPC = PC + 2;
            var addr = (nextPC & 0xfffffffc) + (uint)imm8;
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint32(addr);
        }
        // LDR (register)
        else if (opcode >> 9 == 0b0101100)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint32(addr);
        }
        // LDRB (immediate)
        else if (opcode >> 11 == 0b01111)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rn] + (uint)imm5;
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint8(addr);
        }
        // LDRB (register)
        else if (opcode >> 9 == 0b0101110)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint8(addr);
        }
        // LDRH (immediate)
        else if (opcode >> 11 == 0b10001)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rn] + (uint)(imm5 << 1);
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint16(addr);
        }
        // LDRH (register)
        else if (opcode >> 9 == 0b0101101)
        {
            // (a sum past 0xffffffff goes to the bus wrapped: see the header for the one case that reads otherwise)
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(addr);
            registers[Rt] = ReadUint16(addr);
        }
        // LDRSB
        else if (opcode >> 9 == 0b0101011)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(addr);
            registers[Rt] = (uint)SignExtend8(ReadUint8(addr));
        }
        // LDRSH
        else if (opcode >> 9 == 0b0101111)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(addr);
            registers[Rt] = (uint)SignExtend16(ReadUint16(addr));
        }
        // LSLS (immediate)
        else if (opcode >> 11 == 0b00000)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            var result = (int)input << imm5;
            registers[Rd] = (uint)result;
            N = (result & int.MinValue) != 0;
            Z = result == 0;
            C = imm5 != 0 ? (input & (1u << (32 - imm5))) != 0 : C;
        }
        // LSLS (register)
        else if (opcode >> 6 == 0b0100000010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = registers[Rdn];
            var shiftCount = (int)(registers[Rm] & 0xff);
            var result = shiftCount >= 32 ? 0 : (int)input << shiftCount;
            registers[Rdn] = (uint)result;
            N = (result & int.MinValue) != 0;
            Z = result == 0;
            // kept from rp2040js: a shift by more than 32 sets C from bit (32 - count) modulo 32 of the input; the
            // silicon clears it
            C = shiftCount != 0 ? (input & (1u << (32 - shiftCount))) != 0 : C;
        }
        // LSRS (immediate)
        else if (opcode >> 11 == 0b00001)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            var result = imm5 != 0 ? input >> imm5 : 0;
            registers[Rd] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
            C = ((input >> (imm5 != 0 ? imm5 - 1 : 31)) & 0x1) != 0;
        }
        // LSRS (register)
        else if (opcode >> 6 == 0b0100000011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var shiftAmount = (int)(registers[Rm] & 0xff);
            var input = registers[Rdn];
            var result = shiftAmount < 32 ? input >> shiftAmount : 0;
            registers[Rdn] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
            // kept from rp2040js: a shift by 0 sets C from bit 31 (a shift count of -1 is 31); the silicon leaves C
            C = shiftAmount <= 32 && ((input >> (shiftAmount - 1)) & 0x1) != 0;
        }
        // MOV
        else if (opcode >> 8 == 0b01000110)
        {
            var Rm = (opcode >> 3) & 0xf;
            var Rd = ((opcode >> 4) & 0x8) | (opcode & 0x7);
            var value = Rm == pcRegister ? PC + 2 : registers[Rm];
            if (Rd == pcRegister)
            {
                deltaCycles++;
                value &= ~1u;
            }
            else if (Rd == spRegister)
            {
                value &= ~3u;
            }

            registers[Rd] = value;
        }
        // MOVS
        else if (opcode >> 11 == 0b00100)
        {
            var value = opcode & 0xff;
            var Rd = (opcode >> 8) & 7;
            registers[Rd] = (uint)value;
            N = (value & 0x80000000) != 0;
            Z = value == 0;
        }
        // MRS
        else if (opcode == 0b1111001111101111 && opcode2 >> 12 == 0b1000)
        {
            var SYSm = opcode2 & 0xff;
            var Rd = (opcode2 >> 8) & 0xf;
            registers[Rd] = ReadSpecialRegister(SYSm);
            PC += 2;
            deltaCycles += 2;
        }
        // MSR
        else if (opcode >> 4 == 0b111100111000 && opcode2 >> 8 == 0b10001000)
        {
            var SYSm = opcode2 & 0xff;
            var Rn = opcode & 0xf;
            WriteSpecialRegister(SYSm, registers[Rn]);
            PC += 2;
            deltaCycles += 2;
        }
        // MULS
        else if (opcode >> 6 == 0b0100001101)
        {
            var Rn = (opcode >> 3) & 0x7;
            var Rdm = opcode & 0x7;
            var result = (int)(registers[Rn] * registers[Rdm]);
            registers[Rdm] = (uint)result;
            N = (result & int.MinValue) != 0;
            Z = result == 0;
        }
        // MVNS
        else if (opcode >> 6 == 0b0100001111)
        {
            var Rm = (opcode >> 3) & 7;
            var Rd = opcode & 7;
            var result = ~registers[Rm];
            registers[Rd] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // ORRS (Encoding T2)
        else if (opcode >> 6 == 0b0100001100)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = registers[Rdn] | registers[Rm];
            registers[Rdn] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // POP
        else if (opcode >> 9 == 0b1011110)
        {
            var P = (opcode >> 8) & 1;
            var address = SP;
            for (var i = 0; i <= 7; i++)
            {
                if ((opcode & (1 << i)) != 0)
                {
                    registers[i] = ReadUint32(address);
                    address += 4;
                    deltaCycles++;
                }
            }

            if (P != 0)
            {
                SP = address + 4;
                BXWritePC(ReadUint32(address));
                deltaCycles += 2;
            }
            else
            {
                SP = address;
            }
        }
        // PUSH
        else if (opcode >> 9 == 0b1011010)
        {
            var bitCount = 0;
            for (var i = 0; i <= 8; i++)
            {
                if ((opcode & (1 << i)) != 0)
                {
                    bitCount++;
                }
            }

            var address = SP - (uint)(4 * bitCount);
            for (var i = 0; i <= 7; i++)
            {
                if ((opcode & (1 << i)) != 0)
                {
                    WriteUint32(address, registers[i]);
                    deltaCycles++;
                    address += 4;
                }
            }

            if ((opcode & (1 << 8)) != 0)
            {
                WriteUint32(address, registers[14]);
            }

            SP -= (uint)(4 * bitCount);
        }
        // REV
        else if (opcode >> 6 == 0b1011101000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            registers[Rd] =
                ((input & 0xff) << 24) |
                (((input >> 8) & 0xff) << 16) |
                (((input >> 16) & 0xff) << 8) |
                ((input >> 24) & 0xff);
        }
        // REV16
        else if (opcode >> 6 == 0b1011101001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            registers[Rd] =
                (((input >> 16) & 0xff) << 24) |
                (((input >> 24) & 0xff) << 16) |
                ((input & 0xff) << 8) |
                ((input >> 8) & 0xff);
        }
        // REVSH
        else if (opcode >> 6 == 0b1011101011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = registers[Rm];
            registers[Rd] = (uint)SignExtend16(((input & 0xff) << 8) | ((input >> 8) & 0xff));
        }
        // ROR
        else if (opcode >> 6 == 0b0100000111)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = registers[Rdn];
            var shift = (int)((registers[Rm] & 0xff) % 32);
            var result = (input >> shift) | (input << (32 - shift));
            registers[Rdn] = result;
            N = (result & 0x80000000) != 0;
            Z = result == 0;
            // kept from rp2040js: a rotation by 0 (Rm's low byte 0) sets C from bit 31; the silicon leaves C
            C = (result & 0x80000000) != 0;
        }
        // NEGS / RSBS
        else if (opcode >> 6 == 0b0100001001)
        {
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)SubstractUpdateFlags(0, registers[Rn]);
        }
        // NOP
        else if (opcode == 0b1011111100000000)
        {
            // Do nothing!
        }
        // SBCS (Encoding T1)
        else if (opcode >> 6 == 0b0100000110)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            registers[Rdn] = (uint)SubstractUpdateFlags(
                registers[Rdn],
                registers[Rm] + (1 - (C ? 1L : 0L)));
        }
        // SEV
        else if (opcode == 0b1011111101000000)
        {
            // kept from rp2040js: SEV only logs; the silicon sets the event register, so that the next WFE does not wait
            Logger.Info(LOG_NAME, "SEV");
        }
        // STMIA
        else if (opcode >> 11 == 0b11000)
        {
            var Rn = (opcode >> 8) & 0x7;
            var registerList = opcode & 0xff;
            var address = registers[Rn];
            for (var i = 0; i < 8; i++)
            {
                if ((registerList & (1 << i)) != 0)
                {
                    WriteUint32(address, registers[i]);
                    address += 4;
                    deltaCycles++;
                }
            }

            // Write back
            // kept from rp2040js: no write-back when Rn is in the list; the silicon writes back (ARMv6-M ARM, STM)
            if ((registerList & (1 << Rn)) == 0)
            {
                registers[Rn] = address;
            }
        }
        // STR (immediate)
        else if (opcode >> 11 == 0b01100)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 2;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rn] + (uint)imm5;
            deltaCycles += CyclesIO(address, true);
            WriteUint32(address, registers[Rt]);
        }
        // STR (sp + immediate)
        else if (opcode >> 11 == 0b10010)
        {
            var Rt = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            var address = SP + (uint)(imm8 << 2);
            deltaCycles += CyclesIO(address, true);
            WriteUint32(address, registers[Rt]);
        }
        // STR (register)
        else if (opcode >> 9 == 0b0101000)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(address, true);
            WriteUint32(address, registers[Rt]);
        }
        // STRB (immediate)
        else if (opcode >> 11 == 0b01110)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rn] + (uint)imm5;
            deltaCycles += CyclesIO(address, true);
            WriteUint8(address, registers[Rt]);
        }
        // STRB (register)
        else if (opcode >> 9 == 0b0101010)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(address, true);
            WriteUint8(address, registers[Rt]);
        }
        // STRH (immediate)
        else if (opcode >> 11 == 0b10000)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 1;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rn] + (uint)imm5;
            deltaCycles += CyclesIO(address, true);
            WriteUint16(address, registers[Rt]);
        }
        // STRH (register)
        else if (opcode >> 9 == 0b0101001)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = registers[Rm] + registers[Rn];
            deltaCycles += CyclesIO(address, true);
            WriteUint16(address, registers[Rt]);
        }
        // SUB (SP minus immediate)
        else if (opcode >> 7 == 0b101100001)
        {
            var imm32 = (opcode & 0x7f) << 2;
            SP -= (uint)imm32;
        }
        // SUBS (Encoding T1)
        else if (opcode >> 9 == 0b0001111)
        {
            var imm3 = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)SubstractUpdateFlags(registers[Rn], imm3);
        }
        // SUBS (Encoding T2)
        else if (opcode >> 11 == 0b00111)
        {
            var imm8 = opcode & 0xff;
            var Rdn = (opcode >> 8) & 0x7;
            registers[Rdn] = (uint)SubstractUpdateFlags(registers[Rdn], imm8);
        }
        // SUBS (register)
        else if (opcode >> 9 == 0b0001101)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)SubstractUpdateFlags(registers[Rn], registers[Rm]);
        }
        // SVC
        else if (opcode >> 8 == 0b11011111)
        {
            PendingSVCall = true;
            InterruptsUpdated = true;
        }
        // SXTB
        else if (opcode >> 6 == 0b1011001001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)SignExtend8(registers[Rm]);
        }
        // SXTH
        else if (opcode >> 6 == 0b1011001000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = (uint)SignExtend16(registers[Rm]);
        }
        // TST
        else if (opcode >> 6 == 0b0100001000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            var result = registers[Rn] & registers[Rm];
            N = (result & 0x80000000) != 0;
            Z = result == 0;
        }
        // UDF
        else if (opcode >> 8 == 0b11011110)
        {
            var imm8 = opcode & 0xff;
            BreakRewind = 2;
            Bus.OnBreak((uint)imm8);
        }
        // UDF (Encoding T2)
        else if (opcode >> 4 == 0b111101111111 && opcode2 >> 12 == 0b1010)
        {
            var imm4 = opcode & 0xf;
            var imm12 = opcode2 & 0xfff;
            BreakRewind = 4;
            Bus.OnBreak((uint)((imm4 << 12) | imm12));
            PC += 2;
        }
        // UXTB
        else if (opcode >> 6 == 0b1011001011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = registers[Rm] & 0xff;
        }
        // UXTH
        else if (opcode >> 6 == 0b1011001010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            registers[Rd] = registers[Rm] & 0xffff;
        }
        // WFE
        else if (opcode == 0b1011111100100000)
        {
            deltaCycles++;
            if (EventRegistered)
            {
                EventRegistered = false;
            }
            else
            {
                Waiting = true;
            }
        }
        // WFI
        else if (opcode == 0b1011111100110000)
        {
            deltaCycles++;
            Waiting = true;
        }
        // YIELD
        else if (opcode == 0b1011111100010000)
        {
            // do nothing for now. Wait for event!
            Logger.Info(LOG_NAME, "Yield");
        }
        else
        {
            // kept from rp2040js: an encoding it does not decode is passed over (2 bytes) with two warnings; the silicon
            // takes a HardFault
            Logger.Warn(LOG_NAME, $"Warning: Instruction at {JsHex(opcodePC)} is not implemented yet!");
            Logger.Warn(LOG_NAME,
                $"Opcode: 0x{opcode.ToString("x", CultureInfo.InvariantCulture)} (0x{opcode2.ToString("x", CultureInfo.InvariantCulture)})");
        }

        Cycles += deltaCycles;
        return deltaCycles;
    }
}
