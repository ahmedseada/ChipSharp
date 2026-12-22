// Ported to C# from wokwi/rp2040js src/peripherals/dma.ts at v1.4.1 (8693315df527adce8bf2bc315aeb4a1ca61c02a3),
// changed: C# names and types (see peripheral.ts's port for the values); the module's register and bit constants are
// the classes'; the module's TREQ enum is internal, and the pacing timer's TREQ_SEL an int (getTimer takes the number);
// a channel's ctrl and the DMA's interrupt registers and pacing timers are kept as their 32 bits (uints: every use of
// them is a bitwise operator or a read); readAddr, writeAddr, transCount and transCountReload are longs, which hold
// JavaScript's numbers exactly as they are written and worked out (a written value as the library passes it, an address
// that a transfer adds to without wrapping, a count that a write through an atomic alias can make negative), and an
// address goes to the bus as its 32 bits (the C# bus takes uint addresses; rp2040js's reads and writes take x >>> 0 of
// it but for flash and RAM, which only an address past 4294967295 would reach differently); a transfer's value goes to
// the bus as its 32 bits (the C# bus takes uint values), but for a byte-swapped word's, which JavaScript works out as
// an int32 and rp2040.ts's writeUint32 hands to a peripheral as that number: the channel's BusWriteUint32 does the same
// (a peripheral's read, which the C# bus gives as its uint32 where JavaScript may give a negative number, is copied as
// that uint32); the transfer functions are methods, and transferFn an Action set to one of them; dreq is a
// bool array (JavaScript's array of DREQ_MAX holes, each undefined until set), read as false past its end (a TREQ_SEL
// of a timer or of 40 to 63 reads undefined there); a chain to a channel past the twelfth does nothing, as ?.start() on
// undefined does. Nothing else.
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

/// <summary>rp2040js's DMA request lines (dma.ts's DREQChannel), by number: the DREQ a block raises for the DMA.</summary>
public enum DREQChannel
{
    DREQ_PIO0_TX0,
    DREQ_PIO0_TX1,
    DREQ_PIO0_TX2,
    DREQ_PIO0_TX3,
    DREQ_PIO0_RX0,
    DREQ_PIO0_RX1,
    DREQ_PIO0_RX2,
    DREQ_PIO0_RX3,
    DREQ_PIO1_TX0,
    DREQ_PIO1_TX1,
    DREQ_PIO1_TX2,
    DREQ_PIO1_TX3,
    DREQ_PIO1_RX0,
    DREQ_PIO1_RX1,
    DREQ_PIO1_RX2,
    DREQ_PIO1_RX3,
    DREQ_SPI0_TX,
    DREQ_SPI0_RX,
    DREQ_SPI1_TX,
    DREQ_SPI1_RX,
    DREQ_UART0_TX,
    DREQ_UART0_RX,
    DREQ_UART1_TX,
    DREQ_UART1_RX,
    DREQ_PWM_WRAP0,
    DREQ_PWM_WRAP1,
    DREQ_PWM_WRAP2,
    DREQ_PWM_WRAP3,
    DREQ_PWM_WRAP4,
    DREQ_PWM_WRAP5,
    DREQ_PWM_WRAP6,
    DREQ_PWM_WRAP7,
    DREQ_I2C0_TX,
    DREQ_I2C0_RX,
    DREQ_I2C1_TX,
    DREQ_I2C1_RX,
    DREQ_ADC,
    DREQ_XIP_STREAM,
    DREQ_XIP_SSITX,
    DREQ_XIP_SSIRX,
    DREQ_MAX,
}

/// <summary>TREQ_SEL's values beyond the DREQs: the pacing timers and the permanent request.</summary>
internal enum TREQ
{
    Timer0 = 0x3b,
    Timer1 = 0x3c,
    Timer2 = 0x3d,
    Timer3 = 0x3e,
    Permanent = 0x3f,
}

/// <summary>
/// rp2040js's DMA channel: its addresses, count and control; a transfer is an alarm of the clock, due at once while its
/// DREQ is raised (or for TREQ_SEL's permanent request), or after a pacing timer's period.
/// </summary>
public sealed class RPDMAChannel
{
    // Per-channel registers
    private const uint CHn_READ_ADDR = 0x000; // DMA Channel n Read Address pointer
    private const uint CHn_WRITE_ADDR = 0x004; // DMA Channel n Write Address pointer
    private const uint CHn_TRANS_COUNT = 0x008; // DMA Channel n Transfer Count
    private const uint CHn_CTRL_TRIG = 0x00c; // DMA Channel n Control and Status
    private const uint CHn_AL1_CTRL = 0x010; // Alias for channel n CTRL register
    private const uint CHn_AL1_READ_ADDR = 0x014; // Alias for channel n READ_ADDR register
    private const uint CHn_AL1_WRITE_ADDR = 0x018; // Alias for channel n WRITE_ADDR register
    private const uint CHn_AL1_TRANS_COUNT_TRIG = 0x01c; // Alias for channel n TRANS_COUNT register
    private const uint CHn_AL2_CTRL = 0x020; // Alias for channel n CTRL register
    private const uint CHn_AL2_TRANS_COUNT = 0x024; // Alias for channel n TRANS_COUNT register
    private const uint CHn_AL2_READ_ADDR = 0x028; // Alias for channel n READ_ADDR register
    private const uint CHn_AL2_WRITE_ADDR_TRIG = 0x02c; // Alias for channel n WRITE_ADDR register
    private const uint CHn_AL3_CTRL = 0x030; // Alias for channel n CTRL register
    private const uint CHn_AL3_WRITE_ADDR = 0x034; // Alias for channel n WRITE_ADDR register
    private const uint CHn_AL3_TRANS_COUNT = 0x038; // Alias for channel n TRANS_COUNT register
    private const uint CHn_AL3_READ_ADDR_TRIG = 0x03c; // Alias for channel n READ_ADDR register
    private const uint CHn_DBG_CTDREQ = 0x800;
    private const uint CHn_DBG_TCR = 0x804;

    // CHn_CTRL_TRIG bits
    private const uint AHB_ERROR = 1u << 31;
    private const uint READ_ERROR = 1 << 30;
    private const uint WRITE_ERROR = 1 << 29;
    private const uint BUSY = 1 << 24;
    private const uint SNIFF_EN = 1 << 23;
    private const uint BSWAP = 1 << 22;
    private const uint IRQ_QUIET = 1 << 21;
    private const uint TREQ_SEL_MASK = 0x3f;
    private const int TREQ_SEL_SHIFT = 15;
    private const uint CHAIN_TO_MASK = 0xf;
    private const int CHAIN_TO_SHIFT = 11;
    private const uint RING_SEL = 1 << 10;
    private const uint RING_SIZE_MASK = 0xf;
    private const int RING_SIZE_SHIFT = 6;
    private const uint INCR_WRITE = 1 << 5;
    private const uint INCR_READ = 1 << 4;
    private const uint DATA_SIZE_MASK = 0x3;
    private const int DATA_SIZE_SHIFT = 2;
    private const uint HIGH_PRIORITY = 1 << 1;
    private const uint EN = 1 << 0;
    private const uint CHn_CTRL_TRIG_WRITE_MASK = 0xffffff;
    private const uint CHn_CTRL_TRIG_WC_MASK = READ_ERROR | WRITE_ERROR;

    private readonly Action _transfer8;
    private readonly Action _transfer16;
    private readonly Action _transferSwap16;
    private readonly Action _transfer32;
    private readonly Action _transferSwap32;
    private readonly IAlarm _transferAlarm;

    private uint _ctrl;
    private long _readAddr;
    private long _writeAddr;
    private long _transCount;
    private uint _dreqCounter;
    private long _transCountReload;
    private int _treqValue;
    private int _dataSize = 1;
    private int _chainTo;
    private int _ringMask;
    private Action _transferFn = () => { };

    public RPDMAChannel(RPDMA dma, RP2040 rp2040, int index)
    {
        ArgumentNullException.ThrowIfNull(rp2040);
        Dma = dma;
        Rp2040 = rp2040;
        Index = index;
        _transfer8 = Transfer8;
        _transfer16 = Transfer16;
        _transferSwap16 = TransferSwap16;
        _transfer32 = Transfer32;
        _transferSwap32 = TransferSwap32;
        _transferAlarm = rp2040.Clock.CreateAlarm(Transfer);
        Reset();
    }

    public RPDMA Dma { get; }

    public RP2040 Rp2040 { get; }

    public int Index { get; }

    public void Start()
    {
        if ((_ctrl & EN) == 0 || (_ctrl & BUSY) != 0)
        {
            return;
        }

        _ctrl |= BUSY;
        _transCount = _transCountReload;
        if (_transCount != 0)
        {
            ScheduleTransfer();
        }
    }

    public int Treq => _treqValue;

    public bool Active => (_ctrl & EN) != 0 && (_ctrl & BUSY) != 0;

    public void Transfer8()
    {
        var rp2040 = Rp2040;
        var writeAddr = _writeAddr;
        rp2040.WriteUint8(unchecked((uint)writeAddr), rp2040.ReadUint8(unchecked((uint)_readAddr)));
    }

    public void Transfer16()
    {
        var rp2040 = Rp2040;
        var writeAddr = _writeAddr;
        rp2040.WriteUint16(unchecked((uint)writeAddr), rp2040.ReadUint16(unchecked((uint)_readAddr)));
    }

    public void TransferSwap16()
    {
        var rp2040 = Rp2040;
        var input = rp2040.ReadUint16(unchecked((uint)_readAddr));
        rp2040.WriteUint16(unchecked((uint)_writeAddr), ((input & 0xff) << 8) | (input >> 8));
    }

    public void Transfer32()
    {
        var rp2040 = Rp2040;
        var writeAddr = _writeAddr;
        rp2040.WriteUint32(unchecked((uint)writeAddr), rp2040.ReadUint32(unchecked((uint)_readAddr)));
    }

    public void TransferSwap32()
    {
        var rp2040 = Rp2040;
        var input = rp2040.ReadUint32(unchecked((uint)_readAddr));
        // JavaScript's | and << give an int32: a word with bit 31 set is a negative number, which a peripheral is given
        BusWriteUint32(
            unchecked((uint)_writeAddr),
            unchecked((int)(
                ((input & 0x000000ff) << 24) |
                ((input & 0x0000ff00) << 8) |
                ((input & 0x00ff0000) >> 8) |
                ((input >> 24) & 0xff))));
    }

    // rp2040.writeUint32(address, value) with JavaScript's number: a peripheral's writeUint32Atomic takes the number as
    // it is, as rp2040.ts's writeUint32 passes it (the C# bus's WriteUint32 takes a uint, the 32 bits every other place
    // there stores)
    private void BusWriteUint32(uint address, long value)
    {
        var rp2040 = Rp2040;
        var peripheral = rp2040.FindPeripheral(address);
        if (peripheral is not null)
        {
            var atomicType = (address & 0x3000) >> 12;
            var offset = address & 0xfff;
            peripheral.WriteUint32Atomic(offset, value, atomicType);
        }
        else
        {
            rp2040.WriteUint32(address, unchecked((uint)value));
        }
    }

    public void Transfer()
    {
        var ctrl = _ctrl;
        var dataSize = _dataSize;
        var ringMask = _ringMask;
        _transferFn();
        if ((ctrl & INCR_READ) != 0)
        {
            if (ringMask != 0 && (ctrl & RING_SEL) == 0)
            {
                _readAddr = unchecked(((int)_readAddr & ~ringMask) | ((int)(_readAddr + dataSize) & ringMask));
            }
            else
            {
                _readAddr += dataSize;
            }
        }

        if ((ctrl & INCR_WRITE) != 0)
        {
            if (ringMask != 0 && (ctrl & RING_SEL) != 0)
            {
                _writeAddr = unchecked(((int)_writeAddr & ~ringMask) | ((int)(_writeAddr + dataSize) & ringMask));
            }
            else
            {
                _writeAddr += dataSize;
            }
        }

        _transCount--;
        if (_transCount > 0)
        {
            ScheduleTransfer();
        }
        else
        {
            _ctrl &= ~BUSY;
            if ((_ctrl & IRQ_QUIET) == 0)
            {
                Dma.IntRaw |= 1u << Index;
                Dma.CheckInterrupts();
            }

            if (_chainTo != Index)
            {
                // this.dma.channels[this.chainTo]?.start(): channels 12 to 15 are undefined
                if (_chainTo < Dma.Channels.Length)
                {
                    Dma.Channels[_chainTo].Start();
                }
            }
        }
    }

    // kept from rp2040js: a transfer takes no simulated time (its alarm is due at once while the DREQ is raised), and
    // the DREQ's counter is not modelled (CHn_DBG_CTDREQ reads 0): the silicon's DMA counts each DREQ pulse and moves
    // one transfer for each, over the bus (RP2040 datasheet 2.5.3)
    public void ScheduleTransfer()
    {
        if (Dma.DreqAt(_treqValue) || _treqValue == (int)TREQ.Permanent)
        {
            _transferAlarm.Schedule(0);
        }
        else
        {
            var delay = Dma.GetTimer(_treqValue);
            if (delay != 0)
            {
                _transferAlarm.Schedule(delay * 1000);
            }
        }
    }

    public void Abort()
    {
        _ctrl &= ~BUSY;
        _transferAlarm.Cancel();
    }

    public uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case CHn_READ_ADDR:
            case CHn_AL1_READ_ADDR:
            case CHn_AL2_READ_ADDR:
            case CHn_AL3_READ_ADDR_TRIG:
                return unchecked((uint)_readAddr);

            case CHn_WRITE_ADDR:
            case CHn_AL1_WRITE_ADDR:
            case CHn_AL2_WRITE_ADDR_TRIG:
            case CHn_AL3_WRITE_ADDR:
                return unchecked((uint)_writeAddr);

            case CHn_TRANS_COUNT:
            case CHn_AL1_TRANS_COUNT_TRIG:
            case CHn_AL2_TRANS_COUNT:
            case CHn_AL3_TRANS_COUNT:
                return unchecked((uint)_transCount);

            case CHn_CTRL_TRIG:
            case CHn_AL1_CTRL:
            case CHn_AL2_CTRL:
            case CHn_AL3_CTRL:
                return _ctrl;

            case CHn_DBG_CTDREQ:
                return _dreqCounter;

            case CHn_DBG_TCR:
                return unchecked((uint)_transCountReload);
        }

        return 0;
    }

    public void WriteUint32(uint offset, long value)
    {
        switch (offset)
        {
            case CHn_READ_ADDR:
            case CHn_AL1_READ_ADDR:
            case CHn_AL2_READ_ADDR:
            case CHn_AL3_READ_ADDR_TRIG:
                _readAddr = value;
                break;

            case CHn_WRITE_ADDR:
            case CHn_AL1_WRITE_ADDR:
            case CHn_AL2_WRITE_ADDR_TRIG:
            case CHn_AL3_WRITE_ADDR:
                _writeAddr = value;
                break;

            case CHn_TRANS_COUNT:
            case CHn_AL1_TRANS_COUNT_TRIG:
            case CHn_AL2_TRANS_COUNT:
            case CHn_AL3_TRANS_COUNT:
                _transCountReload = value;
                break;

            case CHn_CTRL_TRIG:
            case CHn_AL1_CTRL:
            case CHn_AL2_CTRL:
            case CHn_AL3_CTRL:
            {
                var bits = unchecked((uint)value);
                _ctrl = (_ctrl & ~CHn_CTRL_TRIG_WRITE_MASK) | (bits & CHn_CTRL_TRIG_WRITE_MASK);
                _ctrl &= ~(bits & CHn_CTRL_TRIG_WC_MASK); // Handle write-clear (WC) bits
                _treqValue = (int)((_ctrl >> TREQ_SEL_SHIFT) & TREQ_SEL_MASK);
                _chainTo = (int)((_ctrl >> CHAIN_TO_SHIFT) & CHAIN_TO_MASK);
                var ringSize = (int)((_ctrl >> RING_SIZE_SHIFT) & RING_SIZE_MASK);
                _ringMask = ringSize != 0 ? (1 << ringSize) - 1 : 0;
                switch ((_ctrl >> DATA_SIZE_SHIFT) & DATA_SIZE_MASK)
                {
                    case 1:
                        _dataSize = 2;
                        _transferFn = (_ctrl & BSWAP) != 0 ? _transferSwap16 : _transfer16;
                        break;
                    case 2:
                        _dataSize = 4;
                        _transferFn = (_ctrl & BSWAP) != 0 ? _transferSwap32 : _transfer32;
                        break;
                    case 0:
                    default:
                        _transferFn = _transfer8;
                        _dataSize = 1;
                        break;
                }

                if ((_ctrl & EN) != 0 && (_ctrl & BUSY) != 0)
                {
                    ScheduleTransfer();
                }

                if ((_ctrl & EN) == 0)
                {
                    _transferAlarm.Cancel();
                }

                break;
            }

            case CHn_DBG_CTDREQ:
                _dreqCounter = 0;
                break;
        }

        if (
            offset == CHn_AL3_READ_ADDR_TRIG ||
            offset == CHn_AL2_WRITE_ADDR_TRIG ||
            offset == CHn_AL1_TRANS_COUNT_TRIG ||
            offset == CHn_CTRL_TRIG)
        {
            if (value != 0)
            {
                Start();
            }
            else if ((_ctrl & IRQ_QUIET) != 0)
            {
                // Null trigger interrupts
                Dma.IntRaw |= 1u << Index;
                Dma.CheckInterrupts();
            }
        }
    }

    public void Reset()
    {
        WriteUint32(CHn_CTRL_TRIG, Index << CHAIN_TO_SHIFT);
    }
}

/// <summary>
/// rp2040js's DMA (datasheet 2.5): twelve channels, their interrupts (DMA_IRQ_0 and DMA_IRQ_1), the pacing timers, and the
/// DREQs the other blocks raise and lower.
/// </summary>
public sealed class RPDMA : BasePeripheral
{
    private const uint CHANNEL_REGISTERS_SIZE = 12 * 0x40;
    private const uint CHANNEL_REGISTERS_MASK = 0x83f;

    // General DMA registers
    private const uint INTR = 0x400; // Interrupt Status (raw)
    private const uint INTE0 = 0x404; // Interrupt Enables for IRQ 0
    private const uint INTF0 = 0x408; // Force Interrupts
    private const uint INTS0 = 0x40c; // Interrupt Status for IRQ 0
    private const uint INTE1 = 0x414; // Interrupt Enables for IRQ 1
    private const uint INTF1 = 0x418; // Force Interrupts for IRQ 1
    private const uint INTS1 = 0x41c; // Interrupt Status (masked) for IRQ 1
    private const uint TIMER0 = 0x420; // Pacing (X/Y) Fractional Timer
    private const uint TIMER1 = 0x424; // Pacing (X/Y) Fractional Timer
    private const uint TIMER2 = 0x428; // Pacing (X/Y) Fractional Timer
    private const uint TIMER3 = 0x42c; // Pacing (X/Y) Fractional Timer
    private const uint MULTI_CHAN_TRIGGER = 0x430; // Trigger one or more channels simultaneously
    private const uint SNIFF_CTRL = 0x434; // Sniffer Control
    private const uint SNIFF_DATA = 0x438; // Data accumulator for sniff hardware
    private const uint FIFO_LEVELS = 0x440; // Debug RAF, WAF, TDF levels
    private const uint CHAN_ABORT = 0x444; // Abort an in-progress transfer sequence on one or more channels
    private const uint N_CHANNELS = 0x448;

    private uint _intEnable0;
    private uint _intForce0;
    private uint _intEnable1;
    private uint _intForce1;
    private uint _timer0;
    private uint _timer1;
    private uint _timer2;
    private uint _timer3;

    public RPDMA(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        Channels =
        [
            new RPDMAChannel(this, Rp2040, 0),
            new RPDMAChannel(this, Rp2040, 1),
            new RPDMAChannel(this, Rp2040, 2),
            new RPDMAChannel(this, Rp2040, 3),
            new RPDMAChannel(this, Rp2040, 4),
            new RPDMAChannel(this, Rp2040, 5),
            new RPDMAChannel(this, Rp2040, 6),
            new RPDMAChannel(this, Rp2040, 7),
            new RPDMAChannel(this, Rp2040, 8),
            new RPDMAChannel(this, Rp2040, 9),
            new RPDMAChannel(this, Rp2040, 10),
            new RPDMAChannel(this, Rp2040, 11),
        ];
    }

    public RPDMAChannel[] Channels { get; }

    public uint IntRaw { get; set; }

    public bool[] Dreq { get; } = new bool[(int)DREQChannel.DREQ_MAX];

    public uint IntStatus0 => (IntRaw & _intEnable0) | _intForce0;

    public uint IntStatus1 => (IntRaw & _intEnable1) | _intForce1;

    /// <summary>dreq[treq]: false past the array's end, where JavaScript's array reads undefined.</summary>
    public bool DreqAt(int treq) => (uint)treq < (uint)Dreq.Length && Dreq[treq];

    public override uint ReadUint32(uint offset)
    {
        if ((offset & 0x7ff) < CHANNEL_REGISTERS_SIZE)
        {
            var channelIndex = (offset & 0x7ff) >> 6;
            return Channels[channelIndex].ReadUint32(offset & CHANNEL_REGISTERS_MASK);
        }

        switch (offset)
        {
            case TIMER0:
                return _timer0;
            case TIMER1:
                return _timer1;
            case TIMER2:
                return _timer2;
            case TIMER3:
                return _timer3;
            case INTR:
                return IntRaw;
            case INTE0:
                return _intEnable0;
            case INTF0:
                return _intForce0;
            case INTS0:
                return IntStatus0;
            case INTE1:
                return _intEnable1;
            case INTF1:
                return _intForce1;
            case INTS1:
                return IntStatus1;
            case N_CHANNELS:
                return (uint)Channels.Length;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if ((offset & 0x7ff) < CHANNEL_REGISTERS_SIZE)
        {
            var channelIndex = (offset & 0x7ff) >> 6;
            Channels[channelIndex].WriteUint32(offset & CHANNEL_REGISTERS_MASK, value);
            return;
        }

        var bits = unchecked((uint)value);
        switch (offset)
        {
            case TIMER0:
                _timer0 = bits;
                return;
            case TIMER1:
                _timer1 = bits;
                return;
            case TIMER2:
                _timer2 = bits;
                return;
            case TIMER3:
                _timer3 = bits;
                return;
            case INTR:
            case INTS0:
            case INTS1:
                IntRaw &= ~unchecked((uint)RawWriteValue);
                CheckInterrupts();
                return;
            case INTE0:
                _intEnable0 = bits & 0xffff;
                CheckInterrupts();
                return;
            case INTF0:
                _intForce0 = bits & 0xffff;
                CheckInterrupts();
                return;
            case INTE1:
                _intEnable1 = bits & 0xffff;
                CheckInterrupts();
                return;
            case INTF1:
                _intForce1 = bits & 0xffff;
                CheckInterrupts();
                return;
            case MULTI_CHAN_TRIGGER:
                foreach (var chan in Channels)
                {
                    if ((bits & (1u << chan.Index)) != 0)
                    {
                        chan.Start();
                    }
                }

                return;
            case CHAN_ABORT:
                foreach (var chan in Channels)
                {
                    if ((bits & (1u << chan.Index)) != 0)
                    {
                        chan.Abort();
                    }
                }

                return;
            default:
                base.WriteUint32(offset, value);
                return;
        }
    }

    public void SetDREQ(DREQChannel dreqChannel)
    {
        var dreq = Dreq;
        if (!dreq[(int)dreqChannel])
        {
            dreq[(int)dreqChannel] = true;
            foreach (var channel in Channels)
            {
                if (channel.Treq == (int)dreqChannel && channel.Active)
                {
                    channel.ScheduleTransfer();
                }
            }
        }
    }

    public void ClearDREQ(DREQChannel dreqChannel)
    {
        Dreq[(int)dreqChannel] = false;
    }

    /// <summary>
    /// Returns the number of microseconds for a cycle of the given DMA timer, or 0 if the timer is disabled.
    /// </summary>
    public double GetTimer(int treq)
    {
        uint dividend = 0,
            divisor = 1;
        switch ((TREQ)treq)
        {
            case TREQ.Permanent:
                dividend = 1;
                divisor = 1;
                break;
            case TREQ.Timer0:
                dividend = _timer0 >> 16;
                divisor = _timer0 & 0xffff;
                break;
            case TREQ.Timer1:
                dividend = _timer1 >> 16;
                divisor = _timer1 & 0xffff;
                break;
            case TREQ.Timer2:
                dividend = _timer2 >> 16;
                divisor = _timer2 & 0xffff;
                break;
            case TREQ.Timer3:
                // kept from rp2040js: timer3 >>> 36, which JavaScript shifts by 36 mod 32 = 4 (the silicon's TIMER3 has
                // its X in bits 31:16, as the other three: datasheet 2.5.7)
                dividend = _timer3 >> (36 & 31);
                divisor = _timer3 & 0xffff;
                break;
        }

        if (divisor == 0)
        {
            return 0;
        }

        return (((double)dividend / divisor) * 1e6) / Rp2040.ClkSys;
    }

    public void CheckInterrupts()
    {
        Rp2040.SetInterrupt(IRQ.DMA_IRQ0, IntStatus0 != 0);
        Rp2040.SetInterrupt(IRQ.DMA_IRQ1, IntStatus1 != 0);
    }
}
