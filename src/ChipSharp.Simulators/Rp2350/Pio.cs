// Ported to C# from c1570/rp2350js src/peripherals/pio.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// module's register and bit constants are the classes', its function bitReverse StateMachine's; WaitType's members are
// PascalCase (rxFIFO is RxFIFO, txFIFO TxFIFO) and it is the Rp2350 namespace's own (Rp2040.WaitType is rp2040js's);
// a state machine's x, y, shift registers, execOpcode, execCtrl, shiftCtrl, pinCtrl, out pins, fifoStat and waitIndex,
// and the PIO's machinesRunning, irq, fdebug, inputSyncBypass, pins and interrupt registers, are kept as their 32 bits
// (uints: every use of them is a bitwise operator, a test for zero or equality, a store into a Uint32Array or a read),
// as the written values are; cycles and curClockPhase are longs (JavaScript's numbers, which a clock divider of 0 makes
// grow past 32 bits); the FIFOs are Rp2040.FIFO (rp2350js's utils/fifo.ts differs from rp2040js's only in keeping its
// capacity apart from the buffer's length, which are the same; a joined FIFO's other half has 0 entries, as there);
// the IrqTarget interface is a small class, its scratch object the same; an EXEC that executes an EXEC runs it inside
// itself as rp2350js does, to a depth of 1000, then throws V8's RangeError's text ("Maximum call stack size exceeded")
// as an InvalidOperationException, where Node's stack runs out (an EXEC that executes itself recurses for ever; nothing
// the deeper levels do is seen before the throw stops the run); wait's optional targetPio is a nullable
// parameter; a WAIT on a pin past the chip's last GPIO (its index plus GPIOBASE, 48 or more) throws JavaScript's
// TypeError's text as an InvalidOperationException, as checkWait reads inputValue of undefined there; an error's
// offset is written in decimal, as JavaScript's template writes the number; runTimer (left over, never assigned) is
// not ported, so stop only disables the machines; no save-state code (transferState). Not rp2040js 1.4.1's pio.ts:
// rp2350js's runs on the chip's cycles (stepUnchecked, the clock divider's phase, the delays, the chip's lists of
// running machines), has three PIOs with GPIOBASE, IN_COUNT, FJOIN and the RP2350's IRQ indexing, so it is ported apart
// from Rp2040.RPPIO. The harness steps the machines through the chip (RP2350.StepPios and the chip's
// ReplacedStepThings hook, as run.mjs's stepPiosByTheCycle wraps stepThings) and reads them (pioBusy: waiting,
// remainingDelay, waitType, txFIFO, waitIndex, waitPolarity, the PIO's gpiobase): all public here. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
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
using System.Numerics;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

// TODO(RP2350) RXF0_PUTGET0 expose each RX FIFO's internal storage registers
// TODO(RP2350) FJOIN_RX_GET FIFO mode
// TODO(RP2350) FJOIN_RX_PUT FIFO mode
// kept from rp2350js: the RP2350's additions above are not modelled (the RX FIFO's PUTGET registers, FJOIN_RX_GET and
// FJOIN_RX_PUT, WAIT's JMPPIN source, MOV's PINDIRS destination and its IRQ-flag STATUS), nor are SM IRQ flags 4 to 7
// in INTR (only flags 0 to 3, at bits 8 to 11, as the RP2040's); RP2350 datasheet 11.4 and 11.7

/// <summary>What a stalled state machine waits for (pio.ts's WaitType).</summary>
public enum WaitType
{
    None,
    Pin,
    RxFIFO,
    TxFIFO,
    IRQ,
    Out, // Out instruction
}

/// <summary>Where an IRQ index points: a PIO (this one or a neighbour) and its flag (pio.ts's IrqTarget).</summary>
public sealed class IrqTarget
{
    public IrqTarget(RPPIO targetPio, int irqBit)
    {
        TargetPio = targetPio;
        IrqBit = irqBit;
    }

    public RPPIO TargetPio { get; set; }

    public int IrqBit { get; set; }
}

/// <summary>
/// rp2350js's PIO state machine: its registers, its FIFOs, and its instructions, run on the chip's cycles through its
/// clock divider, with their delays; a stalled instruction waits in <see cref="Waiting"/>.
/// </summary>
public sealed class StateMachine
{
    // Generic registers
    private const uint SM0_CLKDIV = 0x0c8; // Clock divisor register for state machine 0
    private const uint SM0_EXECCTRL = 0x0cc; // Execution/behavioural settings for state machine 0
    private const uint SM0_SHIFTCTRL = 0x0d0; // Control behaviour of the input/output shift registers for state machine 0
    private const uint SM0_ADDR = 0x0d4; // Current instruction address of state machine 0
    private const uint SM0_INSTR = 0x0d8; // Write to execute an instruction immediately (including jumps) and then resume execution.
    private const uint SM0_PINCTRL = 0x0dc; //State machine pin control

    // FSTAT bits
    private const uint FSTAT_TXEMPTY = 1 << 24;
    private const uint FSTAT_TXFULL = 1 << 16;
    private const uint FSTAT_RXEMPTY = 1 << 8;
    private const uint FSTAT_RXFULL = 1 << 0;

    // FDEBUG bits
    private const uint FDEBUG_TXSTALL = 1 << 24;
    private const uint FDEBUG_TXOVER = 1 << 16;
    private const uint FDEBUG_RXUNDER = 1 << 8;
    private const uint FDEBUG_RXSTALL = 1 << 0;

    // SHIFTCTRL bits
    private const uint SHIFTCTRL_FJOIN_RX = 1u << 31;
    private const uint SHIFTCTRL_FJOIN_TX = 1 << 30;
    private const uint SHIFTCTRL_AUTOPUSH = 1 << 16;
    private const uint SHIFTCTRL_AUTOPULL = 1 << 17;
    private const uint SHIFTCTRL_IN_SHIFTDIR = 1 << 18; // 1 = shift input shift register to right (data enters from left). 0 = to left
    private const uint SHIFTCTRL_OUT_SHIFTDIR = 1 << 19; // 1 = shift out of output shift register to right. 0 = to left

    // EXECCTRL bits
    private const uint EXECCTRL_STATUS_SEL = 1 << 4;
    private const uint EXECCTRL_SIDE_PINDIR = 1 << 29;
    private const uint EXECCTRL_SIDE_EN = 1 << 30;
    private const uint EXECCTRL_EXEC_STALLED = 1u << 31;

    // How deep an EXEC (OUT EXEC, MOV EXEC) runs the instruction it executes inside the one before: an EXEC that executes
    // itself again (MOV EXEC, X with X that instruction, OUT EXEC, 32) recurses in rp2350js until V8 stops it with a
    // RangeError; no finite chain of EXECs goes this deep.
    private const int EXEC_DEPTH_MAX = 1000;

    private bool _enabled;

    private int _execDepth;

    // Reused scratch output for resolveIrqTarget() (see its own comment). Scratch: not saved.
    private readonly IrqTarget _irqTargetScratch;

    public StateMachine(IRPChip rpchip, RPPIO pio, int index)
    {
        ArgumentNullException.ThrowIfNull(pio);
        Rpchip = rpchip;
        Pio = pio;
        Index = index;
        WaitTargetPio = pio;
        DreqRx = pio.DreqRxBase + index;
        DreqTx = pio.DreqTxBase + index;
        _irqTargetScratch = new IrqTarget(pio, 0);
        UpdateDMARx();
        UpdateDMATx();
    }

    public IRPChip Rpchip { get; }

    public RPPIO Pio { get; }

    public int Index { get; }

    // State machine registers
    public uint X { get; set; }

    public uint Y { get; set; }

    public int Pc { get; set; }

    public uint InputShiftReg { get; set; }

    public int InputShiftCount { get; set; }

    public uint OutputShiftReg { get; set; }

    public int OutputShiftCount { get; set; }

    public long Cycles { get; set; }

    public uint ExecOpcode { get; set; }

    public bool ExecValid { get; set; }

    public int NextPC { get; set; }

    // kept from rp2350js: CLKDIV's INT 0 gives a divider of FRAC/256 (a machine then runs every cycle), where the
    // silicon divides by 65536 (RP2350 datasheet 11.7, SM0_CLKDIV)
    public int ClockDiv { get; set; } = 256; // INT*256 + FRAC

    public long CurClockPhase { get; set; }

    public int RemainingDelay { get; set; }

    public uint ExecCtrl { get; set; } = 0x1f << 12;

    public uint ShiftCtrl { get; set; } = 0b11 << 18;

    public uint PinCtrl { get; set; } = 0x5 << 26;

    public FIFO RxFIFO { get; set; } = new(4);

    public FIFO TxFIFO { get; set; } = new(4);

    public uint OutPinValues { get; set; }

    public uint OutPinDirection { get; set; }

    public bool Waiting { get; set; }

    public WaitType WaitType { get; set; } = WaitType.None;

    public uint WaitIndex { get; set; }

    public bool WaitPolarity { get; set; }

    public int WaitDelay { get; set; } = -1;

    public RPPIO WaitTargetPio { get; set; }

    public int DreqRx { get; }

    public int DreqTx { get; }

    public uint FifoStat { get; set; }

    private void UpdateDMATx()
    {
        UpdateFifoStat();
        if (TxFIFO.Full)
        {
            Rpchip.DmaClearDREQ(DreqTx);
        }
        else
        {
            Rpchip.DmaSetDREQ(DreqTx);
        }
    }

    private void UpdateDMARx()
    {
        UpdateFifoStat();
        if (RxFIFO.Empty)
        {
            Rpchip.DmaClearDREQ(DreqRx);
        }
        else
        {
            Rpchip.DmaSetDREQ(DreqRx);
        }
    }

    public void WriteFIFO(uint value)
    {
        if (TxFIFO.Full)
        {
            Pio.Fdebug |= FDEBUG_TXOVER << Index;
            return;
        }

        TxFIFO.Push(value);
        UpdateDMATx();
        CheckWait();
        if (TxFIFO.Full)
        {
            Pio.CheckInterrupts();
        }
    }

    public uint ReadFIFO()
    {
        if (RxFIFO.Empty)
        {
            Pio.Fdebug |= FDEBUG_RXUNDER << Index;
            return 0;
        }

        var result = RxFIFO.Pull();
        UpdateDMARx();
        CheckWait();
        if (RxFIFO.Empty)
        {
            Pio.CheckInterrupts();
        }

        return result;
    }

    public uint Status
    {
        get
        {
            var statusN = ExecCtrl & 0xf;
            if ((ExecCtrl & EXECCTRL_STATUS_SEL) != 0)
            {
                return RxFIFO.ItemCount < statusN ? 0xffffffff : 0;
            }
            else
            {
                return TxFIFO.ItemCount < statusN ? 0xffffffff : 0;
            }
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (value)
            {
                Pio.MachinesRunning |= 1u << Index;
            }
            else
            {
                Pio.MachinesRunning &= ~(1u << Index);
            }

            Rpchip.UpdatePioActiveLists();
        }
    }

    public bool JmpCondition(int condition)
    {
        switch (condition)
        {
            // (no condition): Always
            case 0b000:
                return true;

            // !X: scratch X zero
            case 0b001:
                return X == 0;

            // X--: scratch X non-zero, post-decrement
            case 0b010:
            {
                var oldX = X;
                X = unchecked(X - 1);
                return oldX != 0;
            }

            // !Y: scratch Y zero
            case 0b011:
                return Y == 0;

            // Y--: scratch Y non-zero, post-decrement
            case 0b100:
            {
                var oldY = Y;
                Y = unchecked(Y - 1);
                return oldY != 0;
            }

            // X!=Y: scratch X not equal scratch Y
            case 0b101:
                return X != Y;

            // PIN: branch on input pin
            case 0b110:
            {
                var gpio = Rpchip.Gpio;
                var jmpPin = JmpPin;
                return jmpPin < gpio.Count ? gpio[jmpPin].InputValue : false;
            }

            // !OSRE: output shift register not empty
            case 0b111:
                return OutputShiftCount < PullThreshold;
        }

        Pio.Error($"jmpCondition with unsupported condition: {condition.ToString(CultureInfo.InvariantCulture)}");
        return false;
    }

    public uint InCountMask
    {
        get
        {
            // IN_COUNT: RP2350 only, number of LSB pins NOT to mask to 0 in IN PINS/WAIT PIN/MOV x,PINS (0 = keep all pins)
            if (!Pio.IsRp2040)
            {
                var value = ShiftCtrl & 0b11111;
                return value != 0 ? (1u << (int)value) - 1 : 0xffffffff;
            }

            return 0xffffffff;
        }
    }

    public uint InPins
    {
        get
        {
            var gpioValues = Rpchip.GpioValues(Pio.Gpiobase);
            var inBase = InBase;
            return inBase != 0 ? (gpioValues << (32 - inBase)) | (gpioValues >> inBase) : gpioValues;
        }
    }

    public uint InSourceValue(int source)
    {
        switch (source)
        {
            // PINS
            case 0b000:
                return InPins & InCountMask;

            // X (scratch register X)
            case 0b001:
                return X;

            // Y (scratch register Y)
            case 0b010:
                return Y;

            // NULL (all zeroes)
            case 0b011:
                return 0;

            // Reserved
            case 0b100:
                return 0;

            // Reserved for IN, STATUS for MOV
            case 0b101:
                return Status;

            // ISR
            case 0b110:
                return InputShiftReg;

            // OSR
            case 0b111:
                return OutputShiftReg;
        }

        Pio.Error($"inSourceValue with unsupported source: {source.ToString(CultureInfo.InvariantCulture)}");
        return 0;
    }

    public void WriteOutValue(int destination, uint value, int bitCount)
    {
        switch (destination)
        {
            // PINS
            case 0b000:
                SetOutPins(value);
                break;

            // X (scratch register X)
            case 0b001:
                X = value;
                break;

            // Y (scratch register Y)
            case 0b010:
                Y = value;
                break;

            // NULL (discard data)
            case 0b011:
                break;

            // PINDIRS
            case 0b100:
                SetOutPinDirs(value);
                break;

            // PC
            case 0b101:
                NextPC = (int)(value & 0x1f);
                break;

            // ISR (also sets ISR shift counter to Bit count)
            case 0b110:
                InputShiftReg = value;
                InputShiftCount = bitCount;
                break;

            // EXEC (Execute OSR shift data as instruction)
            case 0b111:
                ExecOpcode = value;
                ExecValid = true;
                break;
        }
    }

    public int PushThreshold
    {
        get
        {
            var value = (int)((ShiftCtrl >> 20) & 0x1f);
            return value != 0 ? value : 32;
        }
    }

    public int PullThreshold
    {
        get
        {
            var value = (int)((ShiftCtrl >> 25) & 0x1f);
            return value != 0 ? value : 32;
        }
    }

    public int SidesetCount => (int)((PinCtrl >> 29) & 0x7);

    public int SetCount => (int)((PinCtrl >> 26) & 0x7);

    public int OutCount => (int)((PinCtrl >> 20) & 0x3f);

    public int InBase => (int)((PinCtrl >> 15) & 0x1f);

    public int SidesetBase => (int)((PinCtrl >> 10) & 0x1f);

    public int SetBase => (int)((PinCtrl >> 5) & 0x1f);

    public int OutBase => (int)((PinCtrl >> 0) & 0x1f);

    public int JmpPin => (int)((ExecCtrl >> 24) & 0x1f);

    public int WrapTop => (int)((ExecCtrl >> 12) & 0x1f);

    public int WrapBottom => (int)((ExecCtrl >> 7) & 0x1f);

    public void SetOutPinDirs(uint value)
    {
        OutPinDirection = value;
        Pio.PinDirectionsChanged(value, OutBase, OutCount);
    }

    public void SetOutPins(uint value)
    {
        OutPinValues = value;
        Pio.PinValuesChanged(value, OutBase, OutCount);
    }

    public void OutInstruction(int arg)
    {
        var bitCount = arg & 0x1f;
        var destination = arg >> 5;

        if (bitCount == 0)
        {
            WriteOutValue(destination, OutputShiftReg, 32);
            OutputShiftCount = 32;
        }
        else
        {
            if ((ShiftCtrl & SHIFTCTRL_OUT_SHIFTDIR) != 0)
            {
                var value = OutputShiftReg & ((1u << bitCount) - 1);
                OutputShiftReg >>= bitCount;
                WriteOutValue(destination, value, bitCount);
            }
            else
            {
                var value = OutputShiftReg >> (32 - bitCount);
                OutputShiftReg <<= bitCount;
                WriteOutValue(destination, value, bitCount);
            }

            OutputShiftCount += bitCount;
            if (OutputShiftCount > 32)
            {
                OutputShiftCount = 32;
            }
        }
    }

    public void ExecuteInstruction(uint opcode)
    {
        var arg = (int)(opcode & 0xff);
        switch ((opcode >> 13) & 0x7)
        {
            /* JMP */
            case 0b000:
                if (JmpCondition(arg >> 5))
                {
                    NextPC = arg & 0x1f;
                }

                break;

            /* WAIT */
            case 0b001:
            {
                var polarity = (arg & 0x80) != 0;
                var source = (arg >> 5) & 0x3;
                var index = arg & 0x1f;
                switch (source)
                {
                    // TODO(RP2350) PINCTRL_JMP_PIN source
                    // GPIO:
                    case 0b00:
                        Wait(WaitType.Pin, polarity, (uint)index);
                        break;

                    // PIN:
                    case 0b01:
                        Wait(WaitType.Pin, polarity, (uint)((index + InBase) % 32));
                        break;

                    // IRQ:
                    case 0b10:
                    {
                        ResolveIrqTarget(index, _irqTargetScratch);
                        Wait(
                            WaitType.IRQ,
                            polarity,
                            (uint)_irqTargetScratch.IrqBit,
                            _irqTargetScratch.TargetPio);
                        break;
                    }
                }

                break;
            }

            /* IN */
            case 0b010:
            {
                var bitCount = arg & 0x1f;
                var sourceValue = InSourceValue(arg >> 5);

                if (bitCount == 0)
                {
                    InputShiftReg = sourceValue;
                    InputShiftCount = 32;
                }
                else
                {
                    sourceValue &= (1u << bitCount) - 1;
                    if ((ShiftCtrl & SHIFTCTRL_IN_SHIFTDIR) != 0)
                    {
                        InputShiftReg >>= bitCount;
                        InputShiftReg |= sourceValue << (32 - bitCount);
                    }
                    else
                    {
                        InputShiftReg <<= bitCount;
                        InputShiftReg |= sourceValue;
                    }

                    InputShiftCount += bitCount;
                    if (InputShiftCount > 32)
                    {
                        InputShiftCount = 32;
                    }
                }

                if ((ShiftCtrl & SHIFTCTRL_AUTOPUSH) != 0 && InputShiftCount >= PushThreshold)
                {
                    if (!RxFIFO.Full)
                    {
                        RxFIFO.Push(InputShiftReg);
                        UpdateDMARx();
                        Pio.CheckInterrupts();
                    }
                    else
                    {
                        Pio.Fdebug |= FDEBUG_RXSTALL << Index;
                        Wait(WaitType.RxFIFO, false, InputShiftReg);
                    }

                    InputShiftCount = 0;
                    InputShiftReg = 0;
                }

                break;
            }

            /* OUT */
            case 0b011:
            {
                if ((ShiftCtrl & SHIFTCTRL_AUTOPULL) != 0 && OutputShiftCount >= PullThreshold)
                {
                    OutputShiftCount = 0;
                    if (!TxFIFO.Empty)
                    {
                        OutputShiftReg = TxFIFO.Pull();
                        UpdateDMATx();
                        Pio.CheckInterrupts();
                    }
                    else
                    {
                        Pio.Fdebug |= FDEBUG_TXSTALL << Index;
                        Wait(WaitType.Out, false, (uint)arg);
                    }
                }

                if (!Waiting)
                {
                    OutInstruction(arg);
                }

                break;
            }

            /* PUSH/PULL */
            case 0b100:
            {
                var block = (arg & (1 << 5)) != 0;
                var ifFullOrEmpty = (arg & (1 << 6)) != 0;
                if ((arg & 0x1f) != 0)
                {
                    // Unknown instruction
                    break;
                }

                if ((arg & 0x80) != 0)
                {
                    // PULL
                    if (
                        ifFullOrEmpty &&
                        (ShiftCtrl & SHIFTCTRL_AUTOPULL) != 0 &&
                        OutputShiftCount < PullThreshold)
                    {
                        break;
                    }

                    if (!TxFIFO.Empty)
                    {
                        OutputShiftReg = TxFIFO.Pull();
                        UpdateDMATx();
                        Pio.CheckInterrupts();
                    }
                    else
                    {
                        Pio.Fdebug |= FDEBUG_TXSTALL << Index;
                        if (block)
                        {
                            Wait(WaitType.TxFIFO, false, 0);
                        }
                        else
                        {
                            OutputShiftReg = X;
                        }
                    }

                    OutputShiftCount = 0;
                }
                else
                {
                    // PUSH
                    if (
                        ifFullOrEmpty &&
                        (ShiftCtrl & SHIFTCTRL_AUTOPUSH) != 0 &&
                        InputShiftCount < PushThreshold)
                    {
                        break;
                    }

                    if (!RxFIFO.Full)
                    {
                        RxFIFO.Push(InputShiftReg);
                        UpdateDMARx();
                        Pio.CheckInterrupts();
                    }
                    else
                    {
                        Pio.Fdebug |= FDEBUG_RXSTALL << Index;
                        if (block)
                        {
                            Wait(WaitType.RxFIFO, false, InputShiftReg);
                        }
                    }

                    InputShiftReg = 0;
                    InputShiftCount = 0;
                }

                break;
            }

            /* MOV */
            case 0b101:
            {
                var source = arg & 0x7;
                var op = (arg >> 3) & 0x3;
                // TODO(RP2350) PINDIRS destination
                // TODO(RP2350) SM IRQ flags as a source for MOV x, STATUS
                var destination = (arg >> 5) & 0x7;
                var value = InSourceValue(source);
                var transformedValue = TransformMovValue(value, op);
                SetMovDestination(destination, transformedValue);
                break;
            }

            /* IRQ */
            case 0b110:
            {
                if ((arg & 0x80) != 0)
                {
                    // Unknown instruction
                    break;
                }

                var clear = (arg & 0x40) != 0;
                var wait = (arg & 0x20) != 0;
                ResolveIrqTarget(arg & 0x1f, _irqTargetScratch);
                var targetPio = _irqTargetScratch.TargetPio;
                var irqBit = _irqTargetScratch.IrqBit;
                if (clear)
                {
                    targetPio.Irq &= ~(1u << irqBit);
                    targetPio.IrqUpdated();
                }
                else
                {
                    targetPio.Irq |= 1u << irqBit;
                    targetPio.IrqUpdated();
                    if (wait)
                    {
                        Wait(WaitType.IRQ, false, (uint)irqBit, targetPio);
                    }
                }

                break;
            }

            /* SET */
            case 0b111:
            {
                var data = (uint)(arg & 0x1f);
                var destination = arg >> 5;
                switch (destination)
                {
                    case 0b000:
                        SetSetPins(data);
                        break;
                    case 0b001:
                        X = data;
                        break;
                    case 0b010:
                        Y = data;
                        break;
                    case 0b100:
                        SetSetPinDirs(data);
                        break;
                }

                break;
            }
        }

        var sidesetCount = SidesetCount;
        var execCtrl = ExecCtrl;
        var delaySideset = (int)((opcode >> 8) & 0x1f);
        var sideEn = (execCtrl & EXECCTRL_SIDE_EN) != 0;
        // (a side-set count of 6 or 7 shifts by -1 or -2, which JavaScript's << and >> take modulo 32, as C#'s do)
        var delay = delaySideset & unchecked((1 << (5 - sidesetCount)) - 1);

        if (sidesetCount != 0 && (!sideEn || (delaySideset & 0x10) != 0))
        {
            var sideset = delaySideset >> (5 - sidesetCount);
            SetSideset((uint)sideset, sideEn ? sidesetCount - 1 : sidesetCount);
        }

        if (ExecValid)
        {
            ExecValid = false;
            RemainingDelay += 1; // delay on EXEC is ignored but EXEC takes 1 cycle
            if (_execDepth >= EXEC_DEPTH_MAX)
            {
                // JavaScript's RangeError, where Node's stack runs out (at a depth of its own)
                throw new InvalidOperationException("Maximum call stack size exceeded");
            }

            _execDepth++;
            try
            {
                ExecuteInstruction(ExecOpcode);
            }
            finally
            {
                _execDepth--;
            }
        }
        else if (Waiting)
        {
            if (WaitDelay < 0)
            {
                WaitDelay = delay;
            }

            CheckWait();
        }
        else
        {
            RemainingDelay += delay;
        }
    }

    // Writes the resolved target into `out` (the caller's own IrqTarget, e.g.
    // irqTargetScratch below) instead of returning a fresh object.
    public void ResolveIrqTarget(int irqField, IrqTarget output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var pio = Pio;
        if (pio.IsRp2040)
        {
            var rel = (irqField & 0x10) != 0;
            var irqBit = rel
                ? (irqField & 0x4) | (((irqField & 0x3) + Index) & 0x3)
                : irqField & 0x7;
            output.TargetPio = pio;
            output.IrqBit = irqBit;
            return;
        }

        var idxMode = (irqField >> 3) & 3;
        var irqNum = irqField & 7;
        switch (idxMode)
        {
            case 0:
                output.TargetPio = pio;
                output.IrqBit = irqNum;
                return;
            case 1:
            {
                var pioCount = Rpchip.Pio.Count;
                var prevPio = Rpchip.Pio[(pio.Index + pioCount - 1) % pioCount];
                output.TargetPio = prevPio;
                output.IrqBit = irqNum;
                return;
            }
            case 2:
                output.TargetPio = pio;
                output.IrqBit = (irqNum & 4) | ((irqNum + Index) & 3);
                return;
            case 3:
            {
                var nextPio = Rpchip.Pio[(pio.Index + 1) % Rpchip.Pio.Count];
                output.TargetPio = nextPio;
                output.IrqBit = irqNum;
                return;
            }
            default:
                output.TargetPio = pio;
                output.IrqBit = irqNum;
                return;
        }
    }

    public void Wait(WaitType type, bool polarity, uint index, RPPIO? targetPio = null)
    {
        Waiting = true;
        WaitType = type;
        WaitPolarity = polarity;
        WaitIndex = index;
        WaitDelay = -1;
        WaitTargetPio = targetPio ?? Pio;
    }

    public void Step()
    {
        if (_enabled)
        {
            StepUnchecked();
        }
    }

    /// <summary>Steps the machine, assuming the caller has already checked `enabled`.</summary>
    public void StepUnchecked()
    {
        // Fractional clock divider via phase accumulator: advance by 256 each
        if (ClockDiv != 256)
        {
            CurClockPhase += 256;
            if (CurClockPhase < ClockDiv)
            {
                return;
            }

            CurClockPhase -= ClockDiv;
        }

        Cycles++;

        if (RemainingDelay > 0)
        {
            RemainingDelay--;
            return;
        }

        if (Waiting)
        {
            CheckWait();
            if (Waiting)
            {
                Cycles++;
                return;
            }

            if (RemainingDelay > 0)
            {
                RemainingDelay--;
                return;
            }
        }

        Pc = NextPC & 0x1f;
        NextPC = Pc == WrapTop ? WrapBottom : Pc + 1; // set default next PC
        ExecuteInstruction(Pio.Instructions[Pc]);
    }

    public void SetSetPinDirs(uint value)
    {
        Pio.PinDirectionsChanged(value, SetBase, SetCount);
    }

    public void SetSetPins(uint value)
    {
        Pio.PinValuesChanged(value, SetBase, SetCount);
    }

    public void SetSideset(uint value, int count)
    {
        if ((ExecCtrl & EXECCTRL_SIDE_PINDIR) != 0)
        {
            Pio.PinDirectionsChanged(value, SidesetBase, count);
        }
        else
        {
            Pio.PinValuesChanged(value, SidesetBase, count);
        }
    }

    private static uint BitReverse(uint x)
    {
        x = ((x & 0x55555555) << 1) | ((x & 0xaaaaaaaa) >> 1);
        x = ((x & 0x33333333) << 2) | ((x & 0xcccccccc) >> 2);
        x = ((x & 0x0f0f0f0f) << 4) | ((x & 0xf0f0f0f0) >> 4);
        x = ((x & 0x00ff00ff) << 8) | ((x & 0xff00ff00) >> 8);
        x = ((x & 0x0000ffff) << 16) | ((x & 0xffff0000) >> 16);
        return x;
    }

    public static uint TransformMovValue(uint value, int op)
    {
        switch (op)
        {
            case 0b00:
                return value;
            case 0b01:
                return ~value;
            case 0b10:
                return BitReverse(value);
            case 0b11:
            default:
                return value; // reserved
        }
    }

    public void SetMovDestination(int destination, uint value)
    {
        switch (destination)
        {
            // PINS
            case 0b000:
                SetOutPins(value);
                break;

            // X (scratch register X)
            case 0b001:
                X = value;
                break;

            // Y (scratch register Y)
            case 0b010:
                Y = value;
                break;

            // reserved (discard data)
            case 0b011:
                break;

            // EXEC
            case 0b100:
                ExecOpcode = value;
                ExecValid = true;
                break;

            // PC
            case 0b101:
                NextPC = (int)(value & 0x1f);
                break;

            // ISR (Input shift counter is reset to 0 by this operation, i.e. empty)
            case 0b110:
                InputShiftReg = value;
                InputShiftCount = 0;
                break;

            // OSR (Output shift counter is reset to 0 by this operation, i.e. full)
            case 0b111:
                OutputShiftReg = value;
                OutputShiftCount = 0;
                break;
        }
    }

    public uint ReadUint32(uint offset)
    {
        switch (offset + SM0_CLKDIV)
        {
            case SM0_CLKDIV:
                // ((clockDiv / 256) << 16): the quotient's whole part, as << takes it
                return unchecked((uint)(((ClockDiv / 256) << 16) | ((ClockDiv & 0xff) << 8)));
            case SM0_EXECCTRL:
                return ExecCtrl;
            case SM0_SHIFTCTRL:
                return ShiftCtrl;
            case SM0_ADDR:
                return (uint)Pc;
            case SM0_INSTR:
                return Pio.Instructions[Pc];
            case SM0_PINCTRL:
                return PinCtrl;
        }

        Pio.Error($"Read from invalid state machine register: {offset.ToString(CultureInfo.InvariantCulture)}");
        return 0;
    }

    public void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset + SM0_CLKDIV)
        {
            case SM0_CLKDIV:
                ClockDiv = (int)((bits >> 16) * 256 + ((bits >> 8) & 0xff));
                break;
            case SM0_EXECCTRL:
                ExecCtrl = (bits & 0x7fffffff) | (ExecCtrl & 0x80000000);
                break;
            case SM0_SHIFTCTRL:
                if (((bits >> 30) ^ (ShiftCtrl >> 30)) != 0)
                {
                    if ((bits & SHIFTCTRL_FJOIN_RX) != 0)
                    {
                        RxFIFO = new FIFO(8);
                        TxFIFO = new FIFO(0);
                    }
                    else if ((bits & SHIFTCTRL_FJOIN_TX) != 0)
                    {
                        RxFIFO = new FIFO(0);
                        TxFIFO = new FIFO(8);
                    }
                    else
                    {
                        RxFIFO = new FIFO(4);
                        TxFIFO = new FIFO(4);
                    }

                    UpdateDMATx();
                    UpdateDMARx();
                }

                ShiftCtrl = bits;
                break;
            case SM0_ADDR:
                /* read-only */
                break;
            case SM0_INSTR:
                ExecuteInstruction(bits & 0xffff);
                if (Waiting)
                {
                    ExecCtrl |= EXECCTRL_EXEC_STALLED;
                }

                break;
            case SM0_PINCTRL:
                PinCtrl = bits;
                break;
            default:
                Pio.Error($"Write to invalid state machine register: {offset.ToString(CultureInfo.InvariantCulture)}");
                break;
        }
    }

    public void UpdateFifoStat()
    {
        var result =
            (TxFIFO.Empty ? FSTAT_TXEMPTY : 0) |
            (TxFIFO.Full ? FSTAT_TXFULL : 0) |
            (RxFIFO.Empty ? FSTAT_RXEMPTY : 0) |
            (RxFIFO.Full ? FSTAT_RXFULL : 0);
        FifoStat = result << Index;
    }

    public void Restart()
    {
        Cycles = 0;
        CurClockPhase = 0;
        RemainingDelay = 0;
        InputShiftCount = 0;
        OutputShiftCount = 32;
        InputShiftReg = 0;
        Waiting = false;
        // TODO any pin write left asserted due to OUT_STICKY.
    }

    public void ClkDivRestart()
    {
        CurClockPhase = 0;
    }

    public void CheckWait()
    {
        if (!Waiting)
        {
            return;
        }

        switch (WaitType)
        {
            case WaitType.IRQ:
            {
                var targetPio = WaitTargetPio;
                var irqValue = (targetPio.Irq & (1u << (int)WaitIndex)) != 0;
                if (irqValue == WaitPolarity)
                {
                    Waiting = false;
                    if (irqValue)
                    {
                        targetPio.Irq &= ~(1u << (int)WaitIndex);
                    }

                    if (targetPio != Pio)
                    {
                        targetPio.IrqUpdated();
                    }
                }

                break;
            }

            case WaitType.Pin:
            {
                var gpio = Rpchip.Gpio;
                if (WaitIndex < gpio.Count)
                {
                    var pinIndex = WaitIndex + Pio.Gpiobase;
                    if (pinIndex >= gpio.Count)
                    {
                        // gpio[waitIndex + gpiobase] is undefined past the last pin
                        throw new InvalidOperationException("Cannot read properties of undefined (reading 'inputValue')");
                    }

                    if (gpio[(int)pinIndex].InputValue == WaitPolarity)
                    {
                        Waiting = false;
                    }
                }

                break;
            }

            case WaitType.RxFIFO:
            {
                if (!RxFIFO.Full)
                {
                    RxFIFO.Push(WaitIndex);
                    Waiting = false;
                    UpdateDMARx();
                    Pio.CheckInterrupts();
                }

                break;
            }

            case WaitType.TxFIFO:
            {
                if (!TxFIFO.Empty)
                {
                    OutputShiftReg = TxFIFO.Pull();
                    Waiting = false;
                    UpdateDMATx();
                    Pio.CheckInterrupts();
                }

                break;
            }

            case WaitType.Out:
            {
                if (!TxFIFO.Empty)
                {
                    OutputShiftReg = TxFIFO.Pull();
                    OutInstruction((int)WaitIndex);
                    Waiting = false;
                    UpdateDMATx();
                    Pio.CheckInterrupts();
                }

                break;
            }
        }

        if (!Waiting)
        {
            RemainingDelay += WaitDelay;
            ExecCtrl &= ~EXECCTRL_EXEC_STALLED;
        }
    }
}

/// <summary>
/// rp2350js's PIO block (RP2350 datasheet 11): its instruction memory, four state machines, the pins they drive (from
/// GPIOBASE), the IRQ flags, and its two interrupt lines.
/// </summary>
public sealed class RPPIO : BasePeripheral<IRPChip>
{
    // Generic registers
    private const uint CTRL = 0x000;
    private const uint FSTAT = 0x004;
    private const uint FDEBUG = 0x008;
    private const uint FLEVEL = 0x00c;
    private const uint IRQ_REG = 0x030;
    private const uint IRQ_FORCE = 0x034;
    private const uint INPUT_SYNC_BYPASS = 0x038;
    private const uint DBG_PADOUT = 0x03c;
    private const uint DBG_PADOE = 0x040;
    private const uint DBG_CFGINFO = 0x044;
    private const uint INSTR_MEM0 = 0x48;
    private const uint INSTR_MEM31 = 0x0c4;

    private const uint INTR = 0x128; // Raw Interrupts
    private const uint RP2350_INTR = 0x16c;
    private const uint IRQ0_INTE = 0x12c; // Interrupt Enable for irq0
    private const uint IRQ0_INTF = 0x130; // Interrupt Force for irq0
    private const uint IRQ0_INTS = 0x134; // Interrupt status after masking & forcing for irq0
    private const uint IRQ1_INTE = 0x138; // Interrupt Enable for irq1
    private const uint IRQ1_INTF = 0x13c; // Interrupt Force for irq1
    private const uint IRQ1_INTS = 0x140; // Interrupt status after masking & forcing for irq1

    private const uint RP2350_GPIOBASE = 0x168;

    // State-machine specific registers
    private const uint TXF0 = 0x010;
    private const uint TXF1 = 0x014;
    private const uint TXF2 = 0x018;
    private const uint TXF3 = 0x01c;
    private const uint RXF0 = 0x020;
    private const uint RXF1 = 0x024;
    private const uint RXF2 = 0x028;
    private const uint RXF3 = 0x02c;
    private const uint SM0_CLKDIV = 0x0c8; // Clock divisor register for state machine 0
    private const uint SM0_PINCTRL = 0x0dc; //State machine pin control
    private const uint SM1_CLKDIV = 0x0e0;
    private const uint SM1_PINCTRL = 0x0f4;
    private const uint SM2_CLKDIV = 0x0f8;
    private const uint SM2_PINCTRL = 0x10c;
    private const uint SM3_CLKDIV = 0x110;
    private const uint SM3_PINCTRL = 0x124;

    public RPPIO(IRPChip rpchip, string name, int firstIrq, int index, int dreqRx_base, int dreqTx_base)
        : base(rpchip, name)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        FirstIrq = firstIrq;
        Index = index;
        DreqRxBase = dreqRx_base;
        DreqTxBase = dreqTx_base;
        Machines =
        [
            new StateMachine(Rpchip, this, 0),
            new StateMachine(Rpchip, this, 1),
            new StateMachine(Rpchip, this, 2),
            new StateMachine(Rpchip, this, 3),
        ];
        // Both fixed by the chip type.
        IsRp2040 = Rpchip.Identifier == "rp2040";
        switch (rpchip.Identifier)
        {
            case "rp2040":
                break;
            case "rp2350":
                IrqRegOffset = RP2350_INTR - INTR;
                break;
            default:
                throw new InvalidOperationException("Unknown chip id");
        }
    }

    public int FirstIrq { get; }

    public int Index { get; }

    public int DreqRxBase { get; }

    public int DreqTxBase { get; }

    public uint[] Instructions { get; } = new uint[32];

    public StateMachine[] Machines { get; }

    public uint MachinesRunning { get; set; }

    public uint Fdebug { get; set; }

    public uint InputSyncBypass { get; set; }

    public uint Irq { get; set; }

    public bool IsRp2040 { get; }

    public int Gpiobase { get; set; }

    public uint PinValues { get; set; }

    public uint PinDirections { get; set; }

    public uint OldPinValues { get; set; }

    public uint OldPinDirections { get; set; }

    public uint IrqRegOffset { get; }

    public uint Irq0IntEnable { get; set; }

    public uint Irq0IntForce { get; set; }

    public uint Irq1IntEnable { get; set; }

    public uint Irq1IntForce { get; set; }

    public bool Stopped => MachinesRunning == 0;

    public uint IntRaw =>
        ((Irq & 0xf) << 8) |
        (!Machines[3].TxFIFO.Full ? 0x80u : 0) |
        (!Machines[2].TxFIFO.Full ? 0x40u : 0) |
        (!Machines[1].TxFIFO.Full ? 0x20u : 0) |
        (!Machines[0].TxFIFO.Full ? 0x10u : 0) |
        (!Machines[3].RxFIFO.Empty ? 0x08u : 0) |
        (!Machines[2].RxFIFO.Empty ? 0x04u : 0) |
        (!Machines[1].RxFIFO.Empty ? 0x02u : 0) |
        (!Machines[0].RxFIFO.Empty ? 0x01u : 0);

    public uint Irq0IntStatus => (IntRaw & Irq0IntEnable) | Irq0IntForce;

    public uint Irq1IntStatus => (IntRaw & Irq1IntEnable) | Irq1IntForce;

    public override uint ReadUint32(uint offset)
    {
        if (offset >= SM0_CLKDIV && offset <= SM0_PINCTRL)
        {
            return Machines[0].ReadUint32(offset - SM0_CLKDIV);
        }

        if (offset >= SM1_CLKDIV && offset <= SM1_PINCTRL)
        {
            return Machines[1].ReadUint32(offset - SM1_CLKDIV);
        }

        if (offset >= SM2_CLKDIV && offset <= SM2_PINCTRL)
        {
            return Machines[2].ReadUint32(offset - SM2_CLKDIV);
        }

        if (offset >= SM3_CLKDIV && offset <= SM3_PINCTRL)
        {
            return Machines[3].ReadUint32(offset - SM3_CLKDIV);
        }

        switch (offset)
        {
            case CTRL:
                return MachinesRunning;
            case FSTAT:
                return
                    Machines[0].FifoStat |
                    Machines[1].FifoStat |
                    Machines[2].FifoStat |
                    Machines[3].FifoStat;
            case FDEBUG:
                return Fdebug;
            case FLEVEL:
                return
                    ((uint)Machines[0].TxFIFO.ItemCount & 0xf) |
                    (((uint)Machines[0].RxFIFO.ItemCount & 0xf) << 4) |
                    (((uint)Machines[1].TxFIFO.ItemCount & 0xf) << 8) |
                    (((uint)Machines[1].RxFIFO.ItemCount & 0xf) << 12) |
                    (((uint)Machines[2].TxFIFO.ItemCount & 0xf) << 16) |
                    (((uint)Machines[2].RxFIFO.ItemCount & 0xf) << 20) |
                    (((uint)Machines[3].TxFIFO.ItemCount & 0xf) << 24) |
                    (((uint)Machines[3].RxFIFO.ItemCount & 0xf) << 28);

            case RXF0:
                return Machines[0].ReadFIFO();
            case RXF1:
                return Machines[1].ReadFIFO();
            case RXF2:
                return Machines[2].ReadFIFO();
            case RXF3:
                return Machines[3].ReadFIFO();
            case IRQ_REG:
                return Irq;
            case IRQ_FORCE:
                return 0;
            case INPUT_SYNC_BYPASS:
                return InputSyncBypass;
            case DBG_PADOUT:
                return PinValues;
            case DBG_PADOE:
                return PinDirections;
            case DBG_CFGINFO:
                return 0x200404;
        }

        // the cases worked out from irq_reg_offset (the RP2350's interrupt registers, 0x44 past the RP2040's)
        if (offset == INTR + IrqRegOffset)
        {
            return IntRaw;
        }

        if (offset == IRQ0_INTE + IrqRegOffset)
        {
            return Irq0IntEnable;
        }

        if (offset == IRQ0_INTF + IrqRegOffset)
        {
            return Irq0IntForce;
        }

        if (offset == IRQ0_INTS + IrqRegOffset)
        {
            return Irq0IntStatus;
        }

        if (offset == IRQ1_INTE + IrqRegOffset)
        {
            return Irq1IntEnable;
        }

        if (offset == IRQ1_INTF + IrqRegOffset)
        {
            return Irq1IntForce;
        }

        if (offset == IRQ1_INTS + IrqRegOffset)
        {
            return Irq1IntStatus;
        }

        if (offset == RP2350_GPIOBASE)
        {
            if (!IsRp2040)
            {
                return (uint)Gpiobase;
            }
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        if (offset >= INSTR_MEM0 && offset <= INSTR_MEM31)
        {
            var index = (offset - INSTR_MEM0) >> 2;
            Instructions[index] = bits & 0xffff;
            return;
        }

        if (offset >= SM0_CLKDIV && offset <= SM0_PINCTRL)
        {
            Machines[0].WriteUint32(offset - SM0_CLKDIV, value);
            return;
        }

        if (offset >= SM1_CLKDIV && offset <= SM1_PINCTRL)
        {
            Machines[1].WriteUint32(offset - SM1_CLKDIV, value);
            return;
        }

        if (offset >= SM2_CLKDIV && offset <= SM2_PINCTRL)
        {
            Machines[2].WriteUint32(offset - SM2_CLKDIV, value);
            return;
        }

        if (offset >= SM3_CLKDIV && offset <= SM3_PINCTRL)
        {
            Machines[3].WriteUint32(offset - SM3_CLKDIV, value);
            return;
        }

        switch (offset)
        {
            case CTRL:
            {
                for (var index = 0; index < 4; index++)
                {
                    Machines[index].Enabled = (bits & (1u << index)) != 0;
                    if ((bits & (1u << (4 + index))) != 0)
                    {
                        Machines[index].Restart();
                    }

                    if ((bits & (1u << (8 + index))) != 0)
                    {
                        Machines[index].ClkDivRestart();
                    }
                }

                if (!IsRp2040)
                {
                    // RP2350 functionality to restart "neighboring" PIO machines synchronously
                    var enableSm = (bits & (1u << 24)) != 0;
                    var disableSm = (bits & (1u << 25)) != 0;
                    var clkDivRestart = (bits & (1u << 26)) != 0;

                    // consider "previous" PIO on first for loop
                    var pioCount = Rpchip.Pio.Count;
                    var affectedPio = Rpchip.Pio[(Index + pioCount - 1) % pioCount];
                    var affectedMachines = bits >> 16;
                    for (var prevNext = 0; prevNext <= 1; prevNext++)
                    {
                        for (var index = 0; index < 4; index++)
                        {
                            if ((affectedMachines & (1u << index)) != 0)
                            {
                                if (enableSm)
                                {
                                    affectedPio.Machines[index].Enabled = true;
                                }

                                if (disableSm)
                                {
                                    affectedPio.Machines[index].Enabled = false;
                                }

                                if (clkDivRestart)
                                {
                                    affectedPio.Machines[index].ClkDivRestart();
                                }
                            }
                        }

                        // consider "next" PIO on second for loop
                        affectedPio = Rpchip.Pio[(Index + 1) % pioCount];
                        affectedMachines = bits >> 20;
                    }
                }

                break;
            }

            case FDEBUG:
                Fdebug &= ~unchecked((uint)RawWriteValue);
                break;
            case TXF0:
                Machines[0].WriteFIFO(bits);
                break;
            case TXF1:
                Machines[1].WriteFIFO(bits);
                break;
            case TXF2:
                Machines[2].WriteFIFO(bits);
                break;
            case TXF3:
                Machines[3].WriteFIFO(bits);
                break;
            case IRQ_REG:
                Irq &= ~unchecked((uint)RawWriteValue);
                IrqUpdated();
                break;
            case INPUT_SYNC_BYPASS:
                InputSyncBypass = bits;
                break;
            case IRQ_FORCE:
                Irq |= bits;
                IrqUpdated();
                break;
            default:
                if (offset == IRQ0_INTE + IrqRegOffset)
                {
                    Irq0IntEnable = bits & 0xfff;
                    CheckInterrupts();
                }
                else if (offset == IRQ0_INTF + IrqRegOffset)
                {
                    Irq0IntForce = bits & 0xfff;
                    CheckInterrupts();
                }
                else if (offset == IRQ1_INTE + IrqRegOffset)
                {
                    Irq1IntEnable = bits & 0xfff;
                    CheckInterrupts();
                }
                else if (offset == IRQ1_INTF + IrqRegOffset)
                {
                    Irq1IntForce = bits & 0xfff;
                    CheckInterrupts();
                }
                else if (offset == RP2350_GPIOBASE)
                {
                    // rp2040 has no GPIOBASE register, so it takes the same path as an unknown offset.
                    if (Rpchip.Identifier != "rp2040")
                    {
                        Gpiobase = (int)(bits & 16);
                    }
                    else
                    {
                        base.WriteUint32(offset, value);
                    }
                }
                else
                {
                    base.WriteUint32(offset, value);
                }

                break;
        }
    }

    public bool GetPinValue(int chip_gpio_index)
    {
        var index = chip_gpio_index - Gpiobase;
        if (index < 0 || index > 31)
        {
            return false;
        }

        return (PinValues & (1u << index)) != 0;
    }

    public bool GetPinOutputEnabled(int chip_gpio_index)
    {
        var index = chip_gpio_index - Gpiobase;
        if (index < 0 || index > 31)
        {
            return false;
        }

        return (PinDirections & (1u << index)) != 0;
    }

    // ((1 << count) - 1) << firstPin, with JavaScript's int32 arithmetic (a count of 31 gives 0x7fffffff)
    private static uint PinMask(int count, int firstPin) =>
        count > 31 ? 0xffffffff : unchecked((uint)(((1 << count) - 1) << firstPin));

    // kept from rp2350js: the pins of an OUT, SET or side-set past pin 31 (from GPIOBASE) are dropped, not wrapped
    // modulo 32 as the silicon wraps them (RP2350 datasheet 11.5)
    public void PinValuesChanged(uint value, int firstPin, int count)
    {
        // TODO: wrapping after pin 31
        var mask = PinMask(count, firstPin);
        var newValue =
            ((PinValues & ~mask) | ((value << firstPin) & mask)) &
            (IsRp2040 ? 0x3fffffffu : 0xffffffff);
        PinValues = newValue;
    }

    public void PinDirectionsChanged(uint value, int firstPin, int count)
    {
        // TODO: wrapping after pin 31
        var mask = PinMask(count, firstPin);
        var newValue =
            ((PinDirections & ~mask) | ((value << firstPin) & mask)) &
            (IsRp2040 ? 0x3fffffffu : 0xffffffff);
        PinDirections = newValue;
    }

    public void CheckInterrupts()
    {
        var firstIrq = FirstIrq;
        Rpchip.SetInterrupt(firstIrq, Irq0IntStatus != 0);
        Rpchip.SetInterrupt(firstIrq + 1, Irq1IntStatus != 0);
    }

    public void IrqUpdated()
    {
        foreach (var machine in Machines)
        {
            machine.CheckWait();
        }

        CheckInterrupts();
    }

    public void CheckChangedPins()
    {
        var changedPins =
            (OldPinDirections ^ PinDirections) | (OldPinValues ^ PinValues);
        if (changedPins != 0)
        {
            OldPinDirections = PinDirections;
            OldPinValues = PinValues;

            // Notify GPIO about the changed pins: Walks only the set bits
            var gpio = Rpchip.Gpio;
            var remaining = changedPins;
            while (remaining != 0)
            {
                var lowest = remaining & unchecked(0 - remaining);
                gpio[31 - BitOperations.LeadingZeroCount(lowest) + Gpiobase].CheckForUpdates();
                remaining ^= lowest;
            }
        }
    }

    public void Step()
    {
        if (Stopped)
        {
            return;
        }

        // `machinesRunning` (synced with each machine's `enabled` setter) skips disabled
        // machines without calling StateMachine.step().
        for (var i = 0; i < Machines.Length; i++)
        {
            if ((MachinesRunning & (1u << i)) != 0)
            {
                Machines[i].StepUnchecked();
            }
        }

        CheckChangedPins();
    }

    public void Stop()
    {
        foreach (var machine in Machines)
        {
            machine.Enabled = false;
        }
    }
}
