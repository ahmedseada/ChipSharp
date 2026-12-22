// Ported to C# from wokwi/rp2040js src/peripherals/pio.ts at v1.4.1 (8693315df527adce8bf2bc315aeb4a1ca61c02a3),
// changed: C# names and types (see peripheral.ts's port for the values); the module's register and bit constants are
// the classes', its functions bitReverse and irqIndex StateMachine's, and its DREQ tables RPPIO's (each PIO builds its
// own); WaitType's members are PascalCase (rxFIFO is RxFIFO, txFIFO TxFIFO); a state machine's x, y, shift registers,
// execOpcode, execCtrl, shiftCtrl, pinCtrl, out pins and waitIndex, and the PIO's irq, fdebug, stalls, pins and
// interrupt registers, are kept as their 32 bits (uints: every use of them is a bitwise operator, a test for zero or
// equality, a store into a Uint32Array or a read), as the written values are; cycles is a long; the FIFO write takes
// the value's uint32, which the Uint32Array stores; an error's offset is written in decimal, as JavaScript's template
// writes the number. Hooks for rp2040-sim's harness, which replaces two methods on the JavaScript objects (pio.mjs):
// RPPIO.ReplacedRun (pio.run, which CTRL's write and the run's own setTimeout call through) and
// StateMachine.ReplacedRestart (machine.restart, which CTRL's write calls through); and RPPIO.Timeout, the
// setTimeout(() => this.run(), 0) of run, which returns its clearTimeout: C# has no event loop, so a run that never
// yields to one (as Node's never does in a script that runs to its end) has none (null: not scheduled). Nothing else.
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

namespace ChipSharp.Simulators.Rp2040;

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

/// <summary>
/// rp2040js's PIO state machine: its registers, its FIFOs, and its instructions, run one a step (rp2040js counts their
/// delays in <see cref="Cycles"/> but does not wait them out); a stalled instruction waits in <see cref="Waiting"/>.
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
    private const uint SHIFTCTRL_AUTOPUSH = 1 << 16;
    private const uint SHIFTCTRL_AUTOPULL = 1 << 17;
    private const uint SHIFTCTRL_IN_SHIFTDIR = 1 << 18; // 1 = shift input shift register to right (data enters from left). 0 = to left
    private const uint SHIFTCTRL_OUT_SHIFTDIR = 1 << 19; // 1 = shift out of output shift register to right. 0 = to left

    // EXECCTRL bits
    private const uint EXECCTRL_STATUS_SEL = 1 << 4;
    private const uint EXECCTRL_SIDE_PINDIR = 1 << 29;
    private const uint EXECCTRL_SIDE_EN = 1 << 30;
    private const uint EXECCTRL_EXEC_STALLED = 1u << 31;

    public StateMachine(RP2040 rp2040, RPPIO pio, int index)
    {
        ArgumentNullException.ThrowIfNull(pio);
        Rp2040 = rp2040;
        Pio = pio;
        Index = index;
        DreqRx = pio.DreqRx[index];
        DreqTx = pio.DreqTx[index];
        UpdateDMARx();
        UpdateDMATx();
    }

    public RP2040 Rp2040 { get; }

    public RPPIO Pio { get; }

    public int Index { get; }

    public bool Enabled { get; set; }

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

    public bool UpdatePC { get; set; } = true;

    public int ClockDivInt { get; set; } = 1;

    public int ClockDivFrac { get; set; }

    public uint ExecCtrl { get; set; } = 0x1f << 12;

    public uint ShiftCtrl { get; set; } = 0b11 << 18;

    public uint PinCtrl { get; set; } = 0x5 << 26;

    // kept from rp2040js: the FIFOs stay 4 deep, as SHIFTCTRL's FJOIN_RX and FJOIN_TX are not modelled (the silicon
    // joins them into one 8 deep: RP2040 datasheet 3.5.3)
    public FIFO RxFIFO { get; } = new(4);

    public FIFO TxFIFO { get; } = new(4);

    public uint OutPinValues { get; set; }

    public uint OutPinDirection { get; set; }

    public bool Waiting { get; set; }

    public WaitType WaitType { get; set; } = WaitType.None;

    public uint WaitIndex { get; set; }

    public bool WaitPolarity { get; set; }

    public int WaitDelay { get; set; } = -1;

    public DREQChannel DreqRx { get; }

    public DREQChannel DreqTx { get; }

    /// <summary>
    /// The harness's replacement of restart (rp2040-sim's pio.mjs assigns the JavaScript object's method): when set,
    /// CTRL's SM_RESTART bits call it instead of <see cref="Restart"/>, which a replacement calls. Not rp2040js's: a
    /// hook.
    /// </summary>
    public Action? ReplacedRestart { get; set; }

    private void UpdateDMATx()
    {
        if (TxFIFO.Full)
        {
            Rp2040.Dma.ClearDREQ(DreqTx);
        }
        else
        {
            Rp2040.Dma.SetDREQ(DreqTx);
        }
    }

    private void UpdateDMARx()
    {
        if (RxFIFO.Empty)
        {
            Rp2040.Dma.ClearDREQ(DreqRx);
        }
        else
        {
            Rp2040.Dma.SetDREQ(DreqRx);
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
        Pio.TxStall &= ~(FDEBUG_TXSTALL << Index);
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
        Pio.RxStall &= ~(FDEBUG_RXSTALL << Index);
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
                var gpio = Rp2040.Gpio;
                var jmpPin = JmpPin;
                return jmpPin < gpio.Length ? gpio[jmpPin].InputValue : false;
            }

            // !OSRE: output shift register not empty
            case 0b111:
                return OutputShiftCount < PullThreshold;
        }

        Pio.Error($"jmpCondition with unsupported condition: {condition.ToString(CultureInfo.InvariantCulture)}");
        return false;
    }

    public uint InPins
    {
        get
        {
            var gpioValues = Rp2040.GpioValues;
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
                return InPins;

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
                Pc = (int)(value & 0x1f);
                UpdatePC = false;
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
        switch (opcode >> 13)
        {
            /* JMP */
            case 0b000:
                if (JmpCondition(arg >> 5))
                {
                    Pc = arg & 0x1f;
                    UpdatePC = false;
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
                        Wait(WaitType.IRQ, polarity, (uint)IrqIndex(index, Index));
                        break;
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
                        Pio.RxStall |= FDEBUG_RXSTALL << Index;
                        Pio.Fdebug |= Pio.RxStall;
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
                        Pio.TxStall |= FDEBUG_TXSTALL << Index;
                        Pio.Fdebug |= Pio.TxStall;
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
                        Pio.TxStall |= FDEBUG_TXSTALL << Index;
                        Pio.Fdebug |= Pio.TxStall;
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
                        Pio.RxStall |= FDEBUG_RXSTALL << Index;
                        Pio.Fdebug |= Pio.RxStall;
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
                var irq = IrqIndex(arg & 0x1f, Index);
                if (clear)
                {
                    Pio.Irq &= ~(1u << irq);
                    Pio.IrqUpdated();
                }
                else
                {
                    Pio.Irq |= 1u << irq;
                    Pio.IrqUpdated();
                    if (wait)
                    {
                        Wait(WaitType.IRQ, false, (uint)irq);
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

        Cycles++;

        var sidesetCount = SidesetCount;
        var execCtrl = ExecCtrl;
        var delaySideset = (int)((opcode >> 8) & 0x1f);
        var sideEn = (execCtrl & EXECCTRL_SIDE_EN) != 0;
        // JavaScript's 1 << n and >> n take n modulo 32, as C#'s do for an int (a SIDESET_COUNT of 6 or 7 shifts by -1
        // or -2), and (1 << 31) - 1 is 2147483647 as a bitwise operand in both
        var delay = delaySideset & unchecked((1 << (5 - sidesetCount)) - 1);

        if (sidesetCount != 0 && (!sideEn || (delaySideset & 0x10) != 0))
        {
            var sideset = delaySideset >> (5 - sidesetCount);
            SetSideset((uint)sideset, sideEn ? sidesetCount - 1 : sidesetCount);
        }

        if (ExecValid)
        {
            ExecValid = false;
            ExecuteInstruction(ExecOpcode);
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
            Cycles += delay;
        }
    }

    public void Wait(WaitType type, bool polarity, uint index)
    {
        Waiting = true;
        WaitType = type;
        WaitPolarity = polarity;
        WaitIndex = index;
        WaitDelay = -1;
        UpdatePC = false;
    }

    public void NextPC()
    {
        if (Pc == WrapTop)
        {
            Pc = WrapBottom;
        }
        else
        {
            Pc = (Pc + 1) & 0x1f;
        }
    }

    public void Step()
    {
        if (Waiting)
        {
            CheckWait();
            if (Waiting)
            {
                return;
            }
        }

        UpdatePC = true;
        ExecuteInstruction(Pio.Instructions[Pc]);
        if (UpdatePC)
        {
            NextPC();
        }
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

    public uint TransformMovValue(uint value, int op)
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
                Pc = (int)(value & 0x1f);
                UpdatePC = false;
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
                return ((uint)ClockDivInt << 16) | ((uint)ClockDivFrac << 8);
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
                ClockDivFrac = (int)((bits >> 8) & 0xff);
                ClockDivInt = (int)(bits >> 16);
                break;
            case SM0_EXECCTRL:
                ExecCtrl = (bits & 0x7fffffff) | (ExecCtrl & 0x80000000);
                break;
            case SM0_SHIFTCTRL:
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

    public uint FifoStat
    {
        get
        {
            var result =
                (TxFIFO.Empty ? FSTAT_TXEMPTY : 0) |
                (TxFIFO.Full ? FSTAT_TXFULL : 0) |
                (RxFIFO.Empty ? FSTAT_RXEMPTY : 0) |
                (RxFIFO.Full ? FSTAT_RXFULL : 0);
            return result << Index;
        }
    }

    public void Restart()
    {
        Cycles = 0;
        InputShiftCount = 0;
        OutputShiftCount = 32;
        InputShiftReg = 0;
        Waiting = false;
        // TODO any pin write left asserted due to OUT_STICKY.
    }

    public void ClkDivRestart()
    {
        // kept from rp2040js: CTRL's CLKDIV_RESTART does nothing but warn (the silicon restarts the divider's phase:
        // RP2040 datasheet 3.7, CTRL)
        Pio.Warn("clkDivRestart not implemented");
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
                var irqValue = (Pio.Irq & (1u << (int)WaitIndex)) != 0;
                if (irqValue == WaitPolarity)
                {
                    Waiting = false;
                    if (irqValue)
                    {
                        Pio.Irq &= ~(1u << (int)WaitIndex);
                    }
                }

                break;
            }

            case WaitType.Pin:
            {
                if (
                    WaitIndex < Rp2040.Gpio.Length &&
                    Rp2040.Gpio[WaitIndex].InputValue == WaitPolarity)
                {
                    Waiting = false;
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
            NextPC();
            Cycles += WaitDelay;
            ExecCtrl &= ~EXECCTRL_EXEC_STALLED;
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

    private static int IrqIndex(int irq, int machineIndex)
    {
        var rel = (irq & 0x10) != 0;
        return rel ? (irq & 0x4) | (((irq & 0x3) + machineIndex) & 0x3) : irq & 0x7;
    }
}

/// <summary>
/// rp2040js's PIO block (datasheet 3): its instruction memory, four state machines, the IRQ flags and interrupts, and
/// the pins the state machines drive, which the GPIOs read when their function is the PIO's.
/// </summary>
public sealed class RPPIO : BasePeripheral
{
    // Generic registers
    private const uint CTRL = 0x000;
    private const uint FSTAT = 0x004;
    private const uint FDEBUG = 0x008;
    private const uint FLEVEL = 0x00c;
    private const uint IRQ = 0x030;
    private const uint IRQ_FORCE = 0x034;
    private const uint INPUT_SYNC_BYPASS = 0x038;
    private const uint DBG_PADOUT = 0x03c;
    private const uint DBG_PADOE = 0x040;
    private const uint DBG_CFGINFO = 0x044;
    private const uint INSTR_MEM0 = 0x48;
    private const uint INSTR_MEM31 = 0x0c4;

    private const uint INTR = 0x128; // Raw Interrupts
    private const uint IRQ0_INTE = 0x12c; // Interrupt Enable for irq0
    private const uint IRQ0_INTF = 0x130; // Interrupt Force for irq0
    private const uint IRQ0_INTS = 0x134; // Interrupt status after masking & forcing for irq0
    private const uint IRQ1_INTE = 0x138; // Interrupt Enable for irq1
    private const uint IRQ1_INTF = 0x13c; // Interrupt Force for irq1
    private const uint IRQ1_INTS = 0x140; // Interrupt status after masking & forcing for irq1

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

    private Action? _runTimer;

    public RPPIO(RP2040 rp2040, string name, int firstIrq, int index)
        : base(rp2040, name)
    {
        FirstIrq = firstIrq;
        Index = index;
        DreqRx = Index != 0
            ?
            [
                DREQChannel.DREQ_PIO1_RX0,
                DREQChannel.DREQ_PIO1_RX1,
                DREQChannel.DREQ_PIO1_RX2,
                DREQChannel.DREQ_PIO1_RX3,
            ]
            :
            [
                DREQChannel.DREQ_PIO0_RX0,
                DREQChannel.DREQ_PIO0_RX1,
                DREQChannel.DREQ_PIO0_RX2,
                DREQChannel.DREQ_PIO0_RX3,
            ];
        DreqTx = Index != 0
            ?
            [
                DREQChannel.DREQ_PIO1_TX0,
                DREQChannel.DREQ_PIO1_TX1,
                DREQChannel.DREQ_PIO1_TX2,
                DREQChannel.DREQ_PIO1_TX3,
            ]
            :
            [
                DREQChannel.DREQ_PIO0_TX0,
                DREQChannel.DREQ_PIO0_TX1,
                DREQChannel.DREQ_PIO0_TX2,
                DREQChannel.DREQ_PIO0_TX3,
            ];
        Machines =
        [
            new StateMachine(Rp2040, this, 0),
            new StateMachine(Rp2040, this, 1),
            new StateMachine(Rp2040, this, 2),
            new StateMachine(Rp2040, this, 3),
        ];
    }

    public int FirstIrq { get; }

    public int Index { get; }

    public uint[] Instructions { get; } = new uint[32];

    public DREQChannel[] DreqRx { get; }

    public DREQChannel[] DreqTx { get; }

    public StateMachine[] Machines { get; }

    public bool Stopped { get; set; } = true;

    public uint Fdebug { get; set; }

    public uint TxStall { get; set; }

    public uint RxStall { get; set; }

    public uint InputSyncBypass { get; set; }

    public uint Irq { get; set; }

    public uint PinValues { get; set; }

    public uint PinDirections { get; set; }

    public uint OldPinValues { get; set; }

    public uint OldPinDirections { get; set; }

    public uint Irq0IntEnable { get; set; }

    public uint Irq0IntForce { get; set; }

    public uint Irq1IntEnable { get; set; }

    public uint Irq1IntForce { get; set; }

    /// <summary>
    /// The harness's replacement of run (rp2040-sim's pio.mjs assigns the JavaScript object's method a function that
    /// does nothing, and runs the state machines itself): when set, CTRL's write and run's next turn call it instead of
    /// <see cref="Run"/>. Not rp2040js's: a hook.
    /// </summary>
    public Action? ReplacedRun { get; set; }

    /// <summary>
    /// JavaScript's setTimeout(callback, 0), which run calls for its next turn, returning its clearTimeout (stop calls
    /// it). Null (the default): the next turn is not scheduled, as C# has no event loop (and a Node script that runs to
    /// its end without yielding never reaches its own). Not rp2040js's: a hook for a host that has an event loop.
    /// </summary>
    public Func<Action, Action>? Timeout { get; set; }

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
                return
                    (Machines[0].Enabled ? 1u << 0 : 0) |
                    (Machines[1].Enabled ? 1u << 1 : 0) |
                    (Machines[2].Enabled ? 1u << 2 : 0) |
                    (Machines[3].Enabled ? 1u << 3 : 0);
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
            case IRQ:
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
            case INTR:
                return IntRaw;
            case IRQ0_INTE:
                return Irq0IntEnable;
            case IRQ0_INTF:
                return Irq0IntForce;
            case IRQ0_INTS:
                return Irq0IntStatus;
            case IRQ1_INTE:
                return Irq1IntEnable;
            case IRQ1_INTF:
                return Irq1IntForce;
            case IRQ1_INTS:
                return Irq1IntStatus;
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
                    var machine = Machines[index];
                    machine.Enabled = (bits & (1u << index)) != 0;
                    if ((bits & (1u << (4 + index))) != 0)
                    {
                        if (machine.ReplacedRestart is { } restart)
                        {
                            restart();
                        }
                        else
                        {
                            machine.Restart();
                        }
                    }

                    if ((bits & (1u << (8 + index))) != 0)
                    {
                        machine.ClkDivRestart();
                    }
                }

                var shouldRun = bits & 0xf;
                if (Stopped && shouldRun != 0)
                {
                    Stopped = false;
                    CallRun();
                }

                if (shouldRun == 0)
                {
                    Stopped = true;
                }

                break;
            }
            case FDEBUG:
                Fdebug &= ~unchecked((uint)RawWriteValue);
                Fdebug |= TxStall | RxStall;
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
            case IRQ:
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
            case IRQ0_INTE:
                Irq0IntEnable = bits & 0xfff;
                CheckInterrupts();
                break;
            case IRQ0_INTF:
                Irq0IntForce = bits & 0xfff;
                CheckInterrupts();
                break;
            case IRQ1_INTE:
                Irq1IntEnable = bits & 0xfff;
                CheckInterrupts();
                break;
            case IRQ1_INTF:
                Irq1IntForce = bits & 0xfff;
                CheckInterrupts();
                break;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }

    public void PinValuesChanged(uint value, int firstPin, int count)
    {
        // kept from rp2040js: pins past 31 are dropped, in this and PinDirectionsChanged (the silicon's pin numbers
        // wrap from 31 to 0: RP2040 datasheet 3.5.6) TODO: wrapping after pin 31
        var mask = count > 31 ? 0xffffffff : ((1u << count) - 1) << firstPin;
        var newValue = ((PinValues & ~mask) | ((value << firstPin) & mask)) & 0x3fffffff;
        PinValues = newValue;
    }

    public void PinDirectionsChanged(uint value, int firstPin, int count)
    {
        // TODO: wrapping after pin 31
        var mask = count > 31 ? 0xffffffff : ((1u << count) - 1) << firstPin;
        var newValue = ((PinDirections & ~mask) | ((value << firstPin) & mask)) & 0x3fffffff;
        PinDirections = newValue;
    }

    public void CheckInterrupts()
    {
        var firstIrq = FirstIrq;
        Rp2040.SetInterrupt(firstIrq, Irq0IntStatus != 0);
        Rp2040.SetInterrupt(firstIrq + 1, Irq1IntStatus != 0);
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
        var changedPins = (OldPinDirections ^ PinDirections) | (OldPinValues ^ PinValues);
        if (changedPins != 0)
        {
            OldPinDirections = PinDirections;
            OldPinValues = PinValues;

            // Notify GPIO about the changed pins
            var gpio = Rp2040.Gpio;
            for (var gpioIndex = 0; gpioIndex < gpio.Length; gpioIndex++)
            {
                if ((changedPins & (1u << gpioIndex)) != 0)
                {
                    gpio[gpioIndex].CheckForUpdates();
                }
            }
        }
    }

    public void Step()
    {
        // kept from rp2040js: every state machine steps, enabled or not (the silicon runs only those CTRL's SM_ENABLE
        // enables: RP2040 datasheet 3.7, CTRL); rp2040-sim's pio.mjs, which runs them in run.mjs, steps only the
        // enabled
        foreach (var machine in Machines)
        {
            machine.Step();
        }

        CheckChangedPins();
    }

    public void Run()
    {
        for (var i = 0; i < 1000 && !Stopped; i++)
        {
            Step();
        }

        if (!Stopped)
        {
            _runTimer = Timeout?.Invoke(CallRun);
        }
    }

    public void Stop()
    {
        foreach (var machine in Machines)
        {
            machine.Enabled = false;
        }

        Stopped = true;
        if (_runTimer is not null)
        {
            _runTimer();
            _runTimer = null;
        }
    }

    // this.run(): the method on the object, which the harness may have replaced
    private void CallRun()
    {
        if (ReplacedRun is { } replaced)
        {
            replaced();
        }
        else
        {
            Run();
        }
    }
}
