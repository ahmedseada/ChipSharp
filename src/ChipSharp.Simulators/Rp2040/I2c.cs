// Ported to C# from wokwi/rp2040js src/peripherals/i2c.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// registers are kept as their 32 bits (uints: every use of them is a bitwise operator, a read or a sum), but spikelen, a
// number that IC_FS_SPKLEN's write compares with 0, which is the written long; the user callbacks are Action properties
// (onConnect's address an int, onWriteByte's byte a uint), set to their defaults in the constructor; completeRead takes
// the byte as a uint, completeConnect's nackByte an int; the protected methods (clearInterrupts, setInterrupts, abort,
// nextCommand, pushRX) are private, as the class is sealed; the I2CState enum is private to the class; the class
// implements Rp2.IRp2I2c (what rp2040-sim's devices/buses.mjs uses of it, the seam Rp2/Rp2Buses.cs is built on, which the
// members above already are). Hooks for rp2040-sim's device-mode.mjs: rxFIFO and txFIFO, private in the TypeScript, are
// readable; ResetTransferState does its reset of the private state, busy, stop and pendingRestart. Nothing else.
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

/* Connection parameters */
public enum I2CMode
{
    Write,
    Read,
}

public enum I2CSpeed
{
    Invalid,

    /* standard mode (100 kbit/s) */
    Standard,

    /* fast mode (<=400 kbit/s) or fast mode plus (<=1000Kbit/s) */
    FastMode,

    /*  high speed mode (3.4 Mbit/s) */
    HighSpeedMode,
}

/// <summary>
/// rp2040js's I2C controller (a Synopsys DW_apb_i2c in controller mode): each command the program puts in the TX FIFO is
/// handed to the user callbacks (<see cref="OnStart"/>, <see cref="OnConnect"/>, <see cref="OnWriteByte"/>,
/// <see cref="OnReadByte"/>, <see cref="OnStop"/>), which answer through the Complete methods; with none set, nothing
/// answers (a NACK).
/// </summary>
public sealed class RPI2C : BasePeripheral, Rp2.IRp2I2c
{
    private const uint IC_CON = 0x00; // I2C Control Register
    private const uint IC_TAR = 0x04; // I2C Target Address Register
    private const uint IC_SAR = 0x08; // I2C Slave Address Register
    private const uint IC_DATA_CMD = 0x10; // I2C Rx/Tx Data Buffer and Command Register
    private const uint IC_SS_SCL_HCNT = 0x14; // Standard Speed I2C Clock SCL High Count Register
    private const uint IC_SS_SCL_LCNT = 0x18; // Standard Speed I2C Clock SCL Low Count Register
    private const uint IC_FS_SCL_HCNT = 0x1c; // Fast Mode or Fast Mode Plus I2C Clock SCL High Count Register
    private const uint IC_FS_SCL_LCNT = 0x20; // Fast Mode or Fast Mode Plus I2C Clock SCL Low Count Register
    private const uint IC_INTR_STAT = 0x2c; // I2C Interrupt Status Register
    private const uint IC_INTR_MASK = 0x30; // I2C Interrupt Mask Register
    private const uint IC_RAW_INTR_STAT = 0x34; // I2C Raw Interrupt Status Register
    private const uint IC_RX_TL = 0x38; // I2C Receive FIFO Threshold Register
    private const uint IC_TX_TL = 0x3c; // I2C Transmit FIFO Threshold Register
    private const uint IC_CLR_INTR = 0x40; // Clear Combined and Individual Interrupt Register
    private const uint IC_CLR_RX_UNDER = 0x44; // Clear RX_UNDER Interrupt Register
    private const uint IC_CLR_RX_OVER = 0x48; // Clear RX_OVER Interrupt Register
    private const uint IC_CLR_TX_OVER = 0x4c; // Clear TX_OVER Interrupt Register
    private const uint IC_CLR_RD_REQ = 0x50; // Clear RD_REQ Interrupt Register
    private const uint IC_CLR_TX_ABRT = 0x54; // Clear TX_ABRT Interrupt Register
    private const uint IC_CLR_RX_DONE = 0x58; // Clear RX_DONE Interrupt Register
    private const uint IC_CLR_ACTIVITY = 0x5c; // Clear ACTIVITY Interrupt Register
    private const uint IC_CLR_STOP_DET = 0x60; // Clear STOP_DET Interrupt Register
    private const uint IC_CLR_START_DET = 0x64; // Clear START_DET Interrupt Register
    private const uint IC_CLR_GEN_CALL = 0x68; // Clear GEN_CALL Interrupt Register
    private const uint IC_ENABLE = 0x6c; // I2C ENABLE Register
    private const uint IC_STATUS = 0x70; // I2C STATUS Register
    private const uint IC_TXFLR = 0x74; // I2C Transmit FIFO Level Register
    private const uint IC_RXFLR = 0x78; // I2C Receive FIFO Level Register
    private const uint IC_SDA_HOLD = 0x7c; // I2C SDA Hold Time Length Register
    private const uint IC_TX_ABRT_SOURCE = 0x80; // I2C Transmit Abort Source Register
    private const uint IC_ENABLE_STATUS = 0x9c; // I2C Enable Status Register
    private const uint IC_FS_SPKLEN = 0xa0; // I2C SS, FS or FM+ spike suppression limit
    private const uint IC_COMP_PARAM_1 = 0xf4; // Component Parameter Register 1
    private const uint IC_COMP_VERSION = 0xf8; // I2C Component Version Register
    private const uint IC_COMP_TYPE = 0xfc; // I2C Component Type Register

    // (i2c.ts's other register offsets, IC_SLV_DATA_NACK_ONLY to IC_CLR_RESTART_DET, and its IC_CON, IC_TAR and abort
    // source bits that it never reads, are left out: no line of it uses them)

    // IC_CON bits:
    private const uint IC_SLAVE_DISABLE = 1 << 6;
    private const uint IC_RESTART_EN = 1 << 5;
    private const uint IC_10BITADDR_MASTER = 1 << 4;
    private const int SPEED_SHIFT = 1;
    private const uint SPEED_MASK = 0x3;
    private const uint MASTER_MODE = 1 << 0;

    // IC_STATUS bits:
    private const uint MST_ACTIVITY = 1 << 5;
    private const uint RFF = 1 << 4;
    private const uint RFNE = 1 << 3;
    private const uint TFE = 1 << 2;
    private const uint TFNF = 1 << 1;
    private const uint ACTIVITY = 1 << 0;

    // IC_ENABLE bits:
    private const uint TX_CMD_BLOCK = 1 << 2;
    private const uint ABORT = 1 << 1;
    private const uint ENABLE = 1 << 0;

    // IC_TX_ABRT_SOURCE bits:
    private const uint TX_FLUSH_CNT_MASK = 0x1ff;
    private const int TX_FLUSH_CNT_SHIFT = 23;
    private const uint ABRT_USER_ABRT = 1 << 16;
    private const uint ARB_LOST = 1 << 12;
    private const uint ABRT_SBYTE_NORSTRT = 1 << 9;
    private const uint ABRT_GCALL_NOACK = 1 << 4;
    private const uint ABRT_TXDATA_NOACK = 1 << 3;
    private const uint ABRT_10ADDR2_NOACK = 1 << 2;
    private const uint ABRT_10ADDR1_NOACK = 1 << 1;
    private const uint ABRT_7B_ADDR_NOACK = 1 << 0;

    // Interrupts
    private const uint R_GEN_CALL = 1 << 11;
    private const uint R_START_DET = 1 << 10;
    private const uint R_STOP_DET = 1 << 9;
    private const uint R_ACTIVITY = 1 << 8;
    private const uint R_RX_DONE = 1 << 7;
    private const uint R_TX_ABRT = 1 << 6;
    private const uint R_RD_REQ = 1 << 5;
    private const uint R_TX_EMPTY = 1 << 4;
    private const uint R_TX_OVER = 1 << 3;
    private const uint R_RX_FULL = 1 << 2;
    private const uint R_RX_OVER = 1 << 1;
    private const uint R_RX_UNDER = 1 << 0;

    // FIFO entry bits
    private const uint FIRST_DATA_BYTE = 1 << 10;
    private const uint RESTART = 1 << 10;
    private const uint STOP = 1 << 9;
    private const uint CMD = 1 << 8; // 0 for write, 1 for read

    private I2CState _state = I2CState.Idle;
    private bool _busy;
    private bool _stop;
    private bool _pendingRestart;
    private bool _firstByte;
    private long _spikelen = 0x07;

    public RPI2C(RP2040 rp2040, string name, int irq)
        : base(rp2040, name)
    {
        Irq = irq;

        // user provided callbacks
        OnStart = _ => CompleteStart();
        OnConnect = (_, _) => CompleteConnect(false);
        OnWriteByte = _ => CompleteWrite(false);
        OnReadByte = _ => CompleteRead(0xff);
        OnStop = () => CompleteStop();
    }

    private enum I2CState
    {
        Idle,
        Start,
        Connect,
        Connected,
        Stop,
    }

    public int Irq { get; }

    /// <summary>The receive FIFO: rp2040js's rxFIFO, private in the TypeScript, readable here for device-mode.mjs.</summary>
    public FIFO RxFIFO { get; } = new(16);

    /// <summary>The transmit FIFO: rp2040js's txFIFO, private in the TypeScript, readable here for device-mode.mjs.</summary>
    public FIFO TxFIFO { get; } = new(16);

    // user provided callbacks
    public Action<bool> OnStart { get; set; }

    public Action<int, I2CMode> OnConnect { get; set; }

    public Action<uint> OnWriteByte { get; set; }

    public Action<bool> OnReadByte { get; set; }

    public Action OnStop { get; set; }

    public uint Enable { get; set; }

    public uint RxThreshold { get; set; }

    public uint TxThreshold { get; set; }

    public uint Control { get; set; } = IC_SLAVE_DISABLE | IC_RESTART_EN | ((uint)I2CSpeed.FastMode << SPEED_SHIFT) | MASTER_MODE;

    public uint SsClockHighPeriod { get; set; } = 0x0028;

    public uint SsClockLowPeriod { get; set; } = 0x002f;

    public uint FsClockHighPeriod { get; set; } = 0x0006;

    public uint FsClockLowPeriod { get; set; } = 0x000d;

    public uint TargetAddress { get; set; } = 0x55;

    public uint SlaveAddress { get; set; } = 0x55;

    public uint AbortSource { get; set; }

    public uint IntRaw { get; set; }

    public uint IntEnable { get; set; }

    public uint IntStatus => IntRaw & IntEnable;

    public I2CSpeed Speed => (I2CSpeed)((Control >> SPEED_SHIFT) & SPEED_MASK);

    public uint SclLowPeriod => Speed == I2CSpeed.Standard ? SsClockLowPeriod : FsClockLowPeriod;

    public uint SclHighPeriod => Speed == I2CSpeed.Standard ? SsClockHighPeriod : FsClockHighPeriod;

    public int MasterBits => (Control & IC_10BITADDR_MASTER) != 0 ? 10 : 7;

    /// <summary>
    /// The private state, busy, stop and pendingRestart as at power-up (Idle, false, false, false), as rp2040-sim's
    /// device-mode.mjs assigns them when RESETS resets the block. Not rp2040js's: a hook.
    /// </summary>
    public void ResetTransferState()
    {
        _state = I2CState.Idle;
        _busy = false;
        _stop = false;
        _pendingRestart = false;
    }

    public void CheckInterrupts()
    {
        Rp2040.SetInterrupt(Irq, IntStatus != 0);
    }

    private uint ClearInterrupts(uint mask)
    {
        if ((IntRaw & mask) != 0)
        {
            IntRaw &= ~mask;
            CheckInterrupts();
            return 1;
        }
        else
        {
            return 0;
        }
    }

    private void SetInterrupts(uint mask)
    {
        if ((IntRaw & mask) == 0)
        {
            IntRaw |= mask;
            CheckInterrupts();
        }
    }

    private void Abort(uint reason)
    {
        // kept from rp2040js: the mask clears bits 8:0, the abort reasons, not TX_FLUSH_CNT (bits 31:23), which each abort
        // ORs its count into (the silicon's TX_FLUSH_CNT is the count of the last abort)
        AbortSource &= ~TX_FLUSH_CNT_MASK;
        AbortSource |= reason | ((uint)TxFIFO.ItemCount << TX_FLUSH_CNT_SHIFT);
        TxFIFO.Reset();
        SetInterrupts(R_TX_ABRT);
    }

    private void NextCommand()
    {
        var enabled = Enable & ENABLE;
        var blocked = Enable & TX_CMD_BLOCK;
        if (TxFIFO.Empty || _busy || blocked != 0 || enabled == 0)
        {
            return;
        }

        _busy = true;
        var restart = (TxFIFO.Peek() & RESTART) != 0 && !_pendingRestart && !_stop;
        if (_state == I2CState.Idle || restart)
        {
            _pendingRestart = restart;
            _stop = false;
            _state = I2CState.Start;
            OnStart(restart);
            return;
        }

        _pendingRestart = false;
        var cmd = TxFIFO.Pull();
        var readMode = (cmd & CMD) != 0;
        _stop = (cmd & STOP) != 0;
        if (readMode)
        {
            OnReadByte(!_stop);
        }
        else
        {
            OnWriteByte(cmd & 0xff);
        }

        if (TxFIFO.ItemCount <= TxThreshold)
        {
            SetInterrupts(R_TX_EMPTY);
        }
    }

    private void PushRX(uint value)
    {
        if (RxFIFO.Full)
        {
            SetInterrupts(R_RX_OVER);
            return;
        }

        RxFIFO.Push(value);
        if (RxFIFO.ItemCount > RxThreshold)
        {
            SetInterrupts(R_RX_FULL);
        }
    }

    public void CompleteStart()
    {
        if (TxFIFO.Empty || _state != I2CState.Start || _stop)
        {
            OnStop();
            return;
        }

        var mode = (TxFIFO.Peek() & CMD) != 0 ? I2CMode.Read : I2CMode.Write;
        _state = I2CState.Connect;
        SetInterrupts(R_START_DET);
        var addressMask = MasterBits == 10 ? 0x3ffu : 0xffu;
        OnConnect((int)(TargetAddress & addressMask), mode);
    }

    public void CompleteConnect(bool ack, int nackByte = 0)
    {
        if (!ack || _stop)
        {
            if (!ack)
            {
                if (TargetAddress == 0)
                {
                    Abort(ABRT_GCALL_NOACK);
                }
                else if ((Control & IC_10BITADDR_MASTER) != 0)
                {
                    Abort(nackByte == 0 ? ABRT_10ADDR1_NOACK : ABRT_10ADDR2_NOACK);
                }
                else
                {
                    Abort(ABRT_7B_ADDR_NOACK);
                }
            }

            _state = I2CState.Stop;
            OnStop();
            return;
        }

        _state = I2CState.Connected;
        _busy = false;
        _firstByte = true;
        NextCommand();
    }

    public void CompleteWrite(bool ack)
    {
        if (!ack || _stop)
        {
            if (!ack)
            {
                Abort(ABRT_TXDATA_NOACK);
            }

            _state = I2CState.Stop;
            OnStop();
            return;
        }

        _busy = false;
        NextCommand();
    }

    public void CompleteRead(uint value)
    {
        PushRX(value | (_firstByte ? FIRST_DATA_BYTE : 0));
        if (_stop)
        {
            _state = I2CState.Stop;
            OnStop();
            return;
        }

        _firstByte = false;
        _busy = false;
        NextCommand();
    }

    public void CompleteStop()
    {
        _state = I2CState.Idle;
        SetInterrupts(R_STOP_DET);
        _busy = false;
        _pendingRestart = false;
        if ((Enable & ABORT) != 0)
        {
            Enable &= ~ABORT;
        }
        else
        {
            NextCommand();
        }
    }

    public void ArbitrationLost()
    {
        _state = I2CState.Idle;
        _busy = false;
        Abort(ARB_LOST);
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case IC_CON:
                return Control;
            case IC_TAR:
                return TargetAddress;
            case IC_SAR:
                return SlaveAddress;
            case IC_DATA_CMD:
                if (RxFIFO.Empty)
                {
                    SetInterrupts(R_RX_UNDER);
                    return 0;
                }

                ClearInterrupts(R_RX_FULL);
                return RxFIFO.Pull();
            case IC_SS_SCL_HCNT:
                return SsClockHighPeriod;
            case IC_SS_SCL_LCNT:
                return SsClockLowPeriod;
            case IC_FS_SCL_HCNT:
                return FsClockHighPeriod;
            case IC_FS_SCL_LCNT:
                return FsClockLowPeriod;
            case IC_INTR_STAT:
                return IntStatus;
            case IC_INTR_MASK:
                return IntEnable;
            case IC_RAW_INTR_STAT:
                return IntRaw;
            case IC_RX_TL:
                return RxThreshold;
            case IC_TX_TL:
                return TxThreshold;
            case IC_CLR_INTR:
                AbortSource &= ABRT_SBYTE_NORSTRT; // Clear IC_TX_ABRT_SOURCE, expect for bit 9
                return ClearInterrupts(
                    R_RX_UNDER |
                    R_RX_OVER |
                    R_TX_OVER |
                    R_RD_REQ |
                    R_TX_ABRT |
                    R_RX_DONE |
                    R_ACTIVITY |
                    R_STOP_DET |
                    R_START_DET |
                    R_GEN_CALL);
            case IC_CLR_RX_UNDER:
                return ClearInterrupts(R_RX_UNDER);
            case IC_CLR_RX_OVER:
                return ClearInterrupts(R_RX_OVER);
            case IC_CLR_TX_OVER:
                return ClearInterrupts(R_TX_OVER);
            case IC_CLR_RD_REQ:
                return ClearInterrupts(R_RD_REQ);
            case IC_CLR_TX_ABRT:
                AbortSource &= ABRT_SBYTE_NORSTRT; // Clear IC_TX_ABRT_SOURCE, expect for bit 9
                return ClearInterrupts(R_TX_ABRT);
            case IC_CLR_RX_DONE:
                return ClearInterrupts(R_RX_DONE);
            case IC_CLR_ACTIVITY:
                return ClearInterrupts(R_ACTIVITY);
            case IC_CLR_STOP_DET:
                return ClearInterrupts(R_STOP_DET);
            case IC_CLR_START_DET:
                return ClearInterrupts(R_START_DET);
            case IC_CLR_GEN_CALL:
                return ClearInterrupts(R_GEN_CALL);
            case IC_ENABLE:
                return Enable;
            case IC_STATUS:
                return
                    (_state != I2CState.Idle ? MST_ACTIVITY | ACTIVITY : 0) |
                    (RxFIFO.Full ? RFF : 0) |
                    (!RxFIFO.Empty ? RFNE : 0) |
                    (TxFIFO.Empty ? TFE : 0) |
                    (!TxFIFO.Full ? TFNF : 0);
            case IC_TXFLR:
                return (uint)TxFIFO.ItemCount;
            case IC_RXFLR:
                return (uint)RxFIFO.ItemCount;
            case IC_SDA_HOLD:
                return 0x01;
            case IC_TX_ABRT_SOURCE:
            {
                var value = AbortSource;
                AbortSource &= ABRT_SBYTE_NORSTRT; // Clear IC_TX_ABRT_SOURCE, expect for bit 9
                return value;
            }
            case IC_ENABLE_STATUS:
                // I2C status - read only. bit 0 reflects IC_ENABLE, bit 1,2 relate to i2c slave mode.
                return Enable & 0x1;
            case IC_FS_SPKLEN:
                return unchecked((uint)_spikelen) & 0xff;
            case IC_COMP_PARAM_1:
                // From the datasheet:
                // Note This register is not implemented and therefore reads as 0. If it was implemented it would be a constant read-only
                // register that contains encoded information about the component's parameter settings.
                return 0;
            case IC_COMP_VERSION:
                return 0x3230312a;
            case IC_COMP_TYPE:
                return 0x44570140;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case IC_CON:
                if ((I2CSpeed)((unchecked((int)value) >> SPEED_SHIFT) & (int)SPEED_MASK) == I2CSpeed.Invalid)
                {
                    value = (unchecked((int)value) & ~((int)SPEED_MASK << SPEED_SHIFT)) | ((int)I2CSpeed.HighSpeedMode << SPEED_SHIFT);
                }

                Control = unchecked((uint)value);
                return;

            case IC_TAR:
                TargetAddress = unchecked((uint)value) & 0x3ff;
                return;

            case IC_SAR:
                SlaveAddress = unchecked((uint)value) & 0x3ff;
                return;

            case IC_DATA_CMD:
                if (TxFIFO.Full)
                {
                    SetInterrupts(R_TX_OVER);
                }
                else
                {
                    TxFIFO.Push(unchecked((uint)value));
                    ClearInterrupts(R_TX_EMPTY);
                    NextCommand();
                }

                return;

            case IC_SS_SCL_HCNT:
                SsClockHighPeriod = unchecked((uint)value) & 0xffff;
                return;

            case IC_SS_SCL_LCNT:
                SsClockLowPeriod = unchecked((uint)value) & 0xffff;
                return;

            case IC_FS_SCL_HCNT:
                FsClockHighPeriod = unchecked((uint)value) & 0xffff;
                return;

            case IC_FS_SCL_LCNT:
                FsClockLowPeriod = unchecked((uint)value) & 0xffff;
                return;

            case IC_SDA_HOLD:
                if ((value & ENABLE) == 0)
                {
                    if (value != 0x1)
                    {
                        Warn("Unimplemented write to IC_SDA_HOLD");
                    }
                }

                return;

            case IC_RX_TL:
                RxThreshold = unchecked((uint)value) & 0xff;
                if (RxThreshold > RxFIFO.Size)
                {
                    RxThreshold = (uint)RxFIFO.Size;
                }

                return;

            case IC_TX_TL:
                TxThreshold = unchecked((uint)value) & 0xff;
                if (TxThreshold > TxFIFO.Size)
                {
                    TxThreshold = (uint)TxFIFO.Size;
                }

                return;

            case IC_ENABLE:
            {
                // ABORT bit can only be set by software, not cleared.
                var bits = unchecked((uint)value) | (Enable & ABORT);
                if ((bits & ABORT) != 0)
                {
                    if (_state == I2CState.Idle)
                    {
                        bits &= ~ABORT;
                    }
                    else
                    {
                        Abort(ABRT_USER_ABRT);
                        _stop = true;
                    }
                }

                if ((bits & ENABLE) == 0)
                {
                    TxFIFO.Reset();
                    RxFIFO.Reset();
                }

                Enable = bits;
                NextCommand(); // TX_CMD_BLOCK may have changed
                return;
            }

            case IC_FS_SPKLEN:
                if ((value & ENABLE) == 0 && value > 0)
                {
                    _spikelen = value;
                }

                return;

            default:
                // kept from rp2040js: IC_INTR_MASK has no write here, so the interrupt mask stays 0 and the I2C blocks
                // never raise their interrupts (the RP2040 datasheet's IC_INTR_MASK is read/write, 0x8ff after reset)
                base.WriteUint32(offset, value);
                return;
        }
    }
}
