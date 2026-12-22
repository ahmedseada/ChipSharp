// Ported to C# from wokwi/rp2040js src/peripherals/ppb.ts at v1.4.1 (8693315df527adce8bf2bc315aeb4a1ca61c02a3),
// changed: C# names and types (offsets and read values uints, a written value a long, as BasePeripheral has them;
// systickReload a long, as it keeps the written number); reset's this.writeUint32 calls go through IPeripheral, so that
// they take the harness's replacements, as JavaScript's calls through the object do. Nothing else.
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

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// PPB stands for Private Periphral Bus.
/// These are peripherals that are part of the ARM Cortex Core, and there's one copy for each processor core.
///
/// Included peripheral: NVIC, SysTick timer
/// </summary>
public sealed class RPPPB : BasePeripheral
{
    public const uint CPUID = 0xd00;
    public const uint ICSR = 0xd04;
    public const uint VTOR = 0xd08;
    public const uint SHPR2 = 0xd1c;
    public const uint SHPR3 = 0xd20;

    private const uint SYST_CSR = 0x010; // SysTick Control and Status Register
    private const uint SYST_RVR = 0x014; // SysTick Reload Value Register
    private const uint SYST_CVR = 0x018; // SysTick Current Value Register
    private const uint SYST_CALIB = 0x01c; // SysTick Calibration Value Register
    private const uint NVIC_ISER = 0x100; // Interrupt Set-Enable Register
    private const uint NVIC_ICER = 0x180; // Interrupt Clear-Enable Register
    private const uint NVIC_ISPR = 0x200; // Interrupt Set-Pending Register
    private const uint NVIC_ICPR = 0x280; // Interrupt Clear-Pending Register

    // Interrupt priority registers:
    private const uint NVIC_IPR0 = 0x400;
    private const uint NVIC_IPR1 = 0x404;
    private const uint NVIC_IPR2 = 0x408;
    private const uint NVIC_IPR3 = 0x40c;
    private const uint NVIC_IPR4 = 0x410;
    private const uint NVIC_IPR5 = 0x414;
    private const uint NVIC_IPR6 = 0x418;
    private const uint NVIC_IPR7 = 0x41c;

    /** ICSR Bits */
    private const int NMIPENDSET = 1 << 31;
    private const int PENDSVSET = 1 << 28;
    private const int PENDSVCLR = 1 << 27;
    private const int PENDSTSET = 1 << 26;
    private const int PENDSTCLR = 1 << 25;
    private const int ISRPENDING = 1 << 22;
    private const int VECTPENDING_SHIFT = 12;
    private const uint VECTACTIVE_MASK = 0x1ff;
    private const int VECTACTIVE_SHIFT = 0;

    public RPPPB(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        ArgumentNullException.ThrowIfNull(rp2040);
        SystickTimer = new Timer32(Rp2040.Clock, Rp2040.ClkSys);
        SystickAlarm = new Timer32PeriodicAlarm(SystickTimer, () =>
        {
            SystickCountFlag = true;
            if (SystickIntEnable)
            {
                Rp2040.Core.PendingSystick = true;
                Rp2040.Core.InterruptsUpdated = true;
            }

            SystickTimer.Set(SystickReload);
        });
        SystickTimer.Top = 0xffffff;
        SystickTimer.Mode = TimerMode.Decrement;
        SystickAlarm.Target = 0;
        SystickAlarm.Enable = true;
        Reset();
    }

    // Systick
    public bool SystickCountFlag { get; set; }

    public bool SystickClkSource { get; set; }

    public bool SystickIntEnable { get; set; }

    public long SystickReload { get; set; }

    public Timer32 SystickTimer { get; }

    public Timer32PeriodicAlarm SystickAlarm { get; }

    public void Reset()
    {
        var self = (IPeripheral)this; // this.writeUint32: the harness's replacement, if any
        self.WriteUint32(SYST_CSR, 0);
        self.WriteUint32(SYST_RVR, 0xffffff);
        SystickTimer.Set(0xffffff);
    }

    public override uint ReadUint32(uint offset)
    {
        var rp2040 = Rp2040;
        var core = rp2040.Core;

        switch (offset)
        {
            case CPUID:
                return 0x410cc601; /* Verified against actual hardware */

            case ICSR:
            {
                var pendingInterrupts =
                    core.PendingInterrupts != 0 || core.PendingPendSV || core.PendingSystick || core.PendingSVCall;
                var vectPending = core.VectPending;
                return (uint)(
                    (core.PendingNMI ? NMIPENDSET : 0) |
                    (core.PendingPendSV ? PENDSVSET : 0) |
                    (core.PendingSystick ? PENDSTSET : 0) |
                    (pendingInterrupts ? ISRPENDING : 0) |
                    (vectPending << VECTPENDING_SHIFT) |
                    (int)((core.IPSR & VECTACTIVE_MASK) << VECTACTIVE_SHIFT));
            }

            case VTOR:
                return core.VTOR;

            /* NVIC */
            case NVIC_ISPR:
                return (uint)core.PendingInterrupts;
            case NVIC_ICPR:
                return (uint)core.PendingInterrupts;
            case NVIC_ISER:
                return (uint)core.EnabledInterrupts;
            case NVIC_ICER:
                return (uint)core.EnabledInterrupts;

            case NVIC_IPR0:
            case NVIC_IPR1:
            case NVIC_IPR2:
            case NVIC_IPR3:
            case NVIC_IPR4:
            case NVIC_IPR5:
            case NVIC_IPR6:
            case NVIC_IPR7:
            {
                var regIndex = (int)((offset - NVIC_IPR0) >> 2);
                var result = 0;
                for (var byteIndex = 0; byteIndex < 4; byteIndex++)
                {
                    var interruptNumber = regIndex * 4 + byteIndex;
                    for (var priority = 0; priority < core.InterruptPriorities.Length; priority++)
                    {
                        if ((core.InterruptPriorities[priority] & (1 << interruptNumber)) != 0)
                        {
                            result |= priority << (8 * byteIndex + 6);
                        }
                    }
                }

                return (uint)result;
            }

            case SHPR2:
                return core.SHPR2;
            case SHPR3:
                return core.SHPR3;

            /* SysTick */
            case SYST_CSR:
            {
                var countFlagValue = SystickCountFlag ? 1u << 16 : 0;
                var clkSourceValue = SystickClkSource ? 1u << 2 : 0;
                var tickIntValue = SystickIntEnable ? 1u << 1 : 0;
                var enableFlagValue = SystickTimer.Enable ? 1u << 0 : 0;
                SystickCountFlag = false;
                return countFlagValue | clkSourceValue | tickIntValue | enableFlagValue;
            }
            case SYST_CVR:
                return SystickTimer.Counter;
            case SYST_RVR:
                return (uint)SystickReload;
            case SYST_CALIB:
                return 0x0000270f;
        }

        return base.ReadUint32(offset);
    }

    // A written value is JavaScript's number (BasePeripheral): its bitwise operators take (int)value, its ToInt32
    public override void WriteUint32(uint offset, long value)
    {
        var rp2040 = Rp2040;
        var core = rp2040.Core;

        const int hardwareInterruptMask = (1 << IRQ.MAX_HARDWARE_IRQ) - 1;
        var bits = unchecked((int)value);

        switch (offset)
        {
            case ICSR:
                if ((bits & NMIPENDSET) != 0)
                {
                    core.PendingNMI = true;
                    core.InterruptsUpdated = true;
                }

                if ((bits & PENDSVSET) != 0)
                {
                    core.PendingPendSV = true;
                    core.InterruptsUpdated = true;
                }

                if ((bits & PENDSVCLR) != 0)
                {
                    core.PendingPendSV = false;
                }

                if ((bits & PENDSTSET) != 0)
                {
                    core.PendingSystick = true;
                    core.InterruptsUpdated = true;
                }

                if ((bits & PENDSTCLR) != 0)
                {
                    core.PendingSystick = false;
                }

                return;

            case VTOR:
                core.VTOR = (uint)bits;
                return;

            /* NVIC */
            case NVIC_ISPR:
                core.PendingInterrupts |= bits;
                core.InterruptsUpdated = true;
                return;
            case NVIC_ICPR:
                core.PendingInterrupts &= ~bits | hardwareInterruptMask;
                return;
            case NVIC_ISER:
                core.EnabledInterrupts |= bits;
                core.InterruptsUpdated = true;
                return;
            case NVIC_ICER:
                core.EnabledInterrupts &= ~bits;
                return;

            case NVIC_IPR0:
            case NVIC_IPR1:
            case NVIC_IPR2:
            case NVIC_IPR3:
            case NVIC_IPR4:
            case NVIC_IPR5:
            case NVIC_IPR6:
            case NVIC_IPR7:
            {
                var regIndex = (int)((offset - NVIC_IPR0) >> 2);
                for (var byteIndex = 0; byteIndex < 4; byteIndex++)
                {
                    var interruptNumber = regIndex * 4 + byteIndex;
                    var newPriority = (bits >> (8 * byteIndex + 6)) & 0x3;
                    for (var priority = 0; priority < core.InterruptPriorities.Length; priority++)
                    {
                        core.InterruptPriorities[priority] &= ~(1 << interruptNumber);
                    }

                    core.InterruptPriorities[newPriority] |= 1 << interruptNumber;
                }

                core.InterruptsUpdated = true;
                return;
            }

            case SHPR2:
                core.SHPR2 = (uint)bits;
                return;
            case SHPR3:
                core.SHPR3 = (uint)bits;
                return;

            // SysTick
            case SYST_CSR:
                SystickClkSource = (bits & (1 << 2)) != 0;
                SystickIntEnable = (bits & (1 << 1)) != 0;
                SystickTimer.Enable = (bits & (1 << 0)) != 0;
                return;
            case SYST_CVR:
                SystickTimer.Set(0);
                return;
            case SYST_RVR:
                SystickReload = value;
                return;

            default:
                base.WriteUint32(offset, value);
                return;
        }
    }
}
