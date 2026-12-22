// Ported to C# from c1570/rp2350js src/peripherals/dma_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values);
// the module's register and bit constants are the classes'; its DREQChannel2350 enum is the static class
// DREQChannel2350 (DreqChannel2350.cs, int constants: the blocks pass DREQ numbers as ints), its TREQ enum internal; a
// channel's ctrl and the DMA's interrupt registers and pacing timers are kept as their 32 bits (uints: every use of
// them is a bitwise operator or a read); readAddr, writeAddr and transCount are longs, which hold JavaScript's numbers
// exactly as they are written and worked out (a written value as the library passes it, an address that a transfer adds
// to without wrapping, a count that runs below 0), and an address goes to the bus as its 32 bits (the C# bus takes uint
// addresses; rp2350js's bus methods reach the same word for an address past 4294967295 or below 0); a transfer's value
// goes to the bus as the bus gives it (a peripheral's read, which the C# bus gives as its uint32 where JavaScript may
// give a negative number, is copied as that uint32), but for a byte-swapped word's, which JavaScript works out as an
// int32 and hands to writeUint32 as that number: the channel does the same through IRPChip's WriteUint32 with a long;
// the channel's AlarmCallback (its fire) is the Action its alarm is given; the dreq array is a bool array (JavaScript's
// array of DREQ_MAX holes, each undefined until set, which every use reads as false); intNumFromOffset's division is
// worked out in doubles, as JavaScript's; no save-state code (transferState). Nothing else.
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

using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>TREQ_SEL's values beyond the DREQs: the pacing timers and the permanent request.</summary>
internal enum TREQ2350
{
    Timer0 = 0x3b,
    Timer1 = 0x3c,
    Timer2 = 0x3d,
    Timer3 = 0x3e,
    Permanent = 0x3f,
}

/// <summary>
/// Which transfer function fire() uses: resolved once when CTRL is written (matching real hardware, which captures it
/// then rather than re-checking BSWAP on every fire()).
/// </summary>
internal enum TransferKind
{
    Direct8,
    Direct16,
    Swap16,
    Direct32,
    Swap32,
}

/// <summary>
/// rp2350js's DMA channel: its addresses, count and control; a transfer is an alarm of the clock, due at once while its
/// DREQ is raised (or for TREQ_SEL's permanent request), or after a pacing timer's period.
/// </summary>
public sealed class RP2350DMAChannel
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
    private const uint BUSY = 1 << 26;
    private const uint SNIFF_EN = 1 << 25;
    private const uint BSWAP = 1 << 24;
    private const uint IRQ_QUIET = 1 << 23;
    private const uint TREQ_SEL_MASK = 0x3f;
    private const int TREQ_SEL_SHIFT = 17;
    private const uint CHAIN_TO_MASK = 0xf;
    private const int CHAIN_TO_SHIFT = 13;
    private const uint RING_SEL = 1 << 12;
    private const uint RING_SIZE_MASK = 0xf;
    private const int RING_SIZE_SHIFT = 8;
    // kept from rp2350js: INCR_READ_REV and INCR_WRITE_REV are not modelled (the address always counts up), nor are
    // TRANS_COUNT's modes but 1 (TRIGGER_SELF) and 15 (ENDLESS); RP2350 datasheet 12.6, CH0_CTRL_TRIG and
    // CH0_TRANS_COUNT
    private const uint INCR_WRITE_REV = 1 << 7; //TODO
    private const uint INCR_WRITE = 1 << 6;
    private const uint INCR_READ_REV = 1 << 5; //TODO
    private const uint INCR_READ = 1 << 4;
    private const uint DATA_SIZE_MASK = 0x3;
    private const int DATA_SIZE_SHIFT = 2;
    private const uint HIGH_PRIORITY = 1 << 1;
    private const uint EN = 1 << 0;

    // kept from rp2350js: the RP2040's write mask (bits 23:0), so CTRL's BSWAP (24) and SNIFF_EN (25) cannot be set
    // and a transfer never swaps its bytes (the silicon has them writable: RP2350 datasheet 12.6, CH0_CTRL_TRIG)
    private const uint CHn_CTRL_TRIG_WRITE_MASK = 0xffffff;
    private const uint CHn_CTRL_TRIG_WC_MASK = READ_ERROR | WRITE_ERROR;

    private readonly IAlarm _transferAlarm;

    private uint _ctrl;
    private long _readAddr;
    private long _writeAddr;
    private long _transCount;
    private uint _dreqCounter;
    private int _transCountReload;
    private int _transMode;
    private int _treqValue;
    private int _dataSize = 1;
    private TransferKind _transferKind = TransferKind.Direct8;
    private int _chainTo;
    private int _ringMask;

    public RP2350DMAChannel(RP2350DMA dma, IRPChip rpchip, int index)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        Dma = dma;
        Rpchip = rpchip;
        Index = index;
        _transferAlarm = rpchip.Clock.CreateAlarm(Fire);
        Reset();
    }

    public RP2350DMA Dma { get; }

    public IRPChip Rpchip { get; }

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
        var rpchip = Rpchip;
        var writeAddr = _writeAddr;
        rpchip.WriteUint8(unchecked((uint)writeAddr), rpchip.ReadUint8(unchecked((uint)_readAddr)));
    }

    public void Transfer16()
    {
        var rpchip = Rpchip;
        var writeAddr = _writeAddr;
        rpchip.WriteUint16(unchecked((uint)writeAddr), rpchip.ReadUint16(unchecked((uint)_readAddr)));
    }

    public void TransferSwap16()
    {
        var rpchip = Rpchip;
        var input = rpchip.ReadUint16(unchecked((uint)_readAddr));
        rpchip.WriteUint16(unchecked((uint)_writeAddr), ((input & 0xff) << 8) | (input >> 8));
    }

    public void Transfer32()
    {
        var rpchip = Rpchip;
        var writeAddr = _writeAddr;
        rpchip.WriteUint32(unchecked((uint)writeAddr), rpchip.ReadUint32(unchecked((uint)_readAddr)));
    }

    public void TransferSwap32()
    {
        var rpchip = Rpchip;
        var input = rpchip.ReadUint32(unchecked((uint)_readAddr));
        // JavaScript's | and << give an int32: a word with bit 31 set is a negative number, which the bus is given
        rpchip.WriteUint32(
            unchecked((uint)_writeAddr),
            (long)unchecked((int)(
                ((input & 0x000000ff) << 24) |
                ((input & 0x0000ff00) << 8) |
                ((input & 0x00ff0000) >> 8) |
                ((input >> 24) & 0xff))));
    }

    public void Fire()
    {
        var ctrl = _ctrl;
        var dataSize = _dataSize;
        var ringMask = _ringMask;
        switch (_transferKind)
        {
            case TransferKind.Direct16:
                Transfer16();
                break;
            case TransferKind.Swap16:
                TransferSwap16();
                break;
            case TransferKind.Direct32:
                Transfer32();
                break;
            case TransferKind.Swap32:
                TransferSwap32();
                break;
            default:
                Transfer8();
                break;
        }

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

        if (_transMode != 0xf)
        {
            _transCount--;
        }

        if (_transCount > 0)
        {
            ScheduleTransfer();
        }
        else
        {
            if ((_ctrl & IRQ_QUIET) == 0)
            {
                Dma.IntRaw |= 1u << Index;
                Dma.CheckInterrupts();
            }

            if (_chainTo != Index)
            {
                // `chainTo` is masked to CHAIN_TO_MASK (0-15) and `channels` is a full
                // Array(CHANNEL_COUNT === 16), so this index is always valid
                Dma.Channels[_chainTo].Start();
            }

            if (_transMode == 1)
            {
                _transCount = _transCountReload;
                ScheduleTransfer();
            }
            else
            {
                _ctrl &= ~BUSY;
            }
        }
    }

    // kept from rp2350js: a transfer takes no simulated time (its alarm is due at once while the DREQ is raised), and
    // the DREQ's counter is not modelled (CHn_DBG_CTDREQ reads 0): the silicon's DMA counts each DREQ pulse and moves
    // one transfer for each, over the bus (RP2350 datasheet 12.6)
    public void ScheduleTransfer()
    {
        // treqValue can also name a timer or the permanent request: no DREQ channel, and
        // past the end of dreq[] (a harmless undefined in JS).
        if (
            (_treqValue < DREQChannel2350.DREQ_MAX && Dma.Dreq[_treqValue]) ||
            _treqValue == (int)TREQ2350.Permanent)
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
                return (uint)_transCountReload;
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
                _transCountReload = (int)(unchecked((uint)value) & 0x0fffffff);
                _transMode = (int)(unchecked((uint)value) >> 28);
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
                        _transferKind = (_ctrl & BSWAP) != 0 ? TransferKind.Swap16 : TransferKind.Direct16;
                        break;
                    case 2:
                        _dataSize = 4;
                        _transferKind = (_ctrl & BSWAP) != 0 ? TransferKind.Swap32 : TransferKind.Direct32;
                        break;
                    case 0:
                    default:
                        _dataSize = 1;
                        _transferKind = TransferKind.Direct8;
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
/// rp2350js's DMA (RP2350 datasheet 12.6): sixteen channels, their four interrupts (DMA_IRQ_0 to DMA_IRQ_3), the pacing
/// timers, and the DREQs the other blocks raise and lower.
/// </summary>
public sealed class RP2350DMA : BasePeripheral<IRPChip>
{
    private const int CHANNEL_COUNT = 16;
    private const uint REGISTERS_SIZE_PER_CHANNEL = 0x40;
    private const uint DEBUG_REGISTER_START = 0x800;

    // General DMA registers
    private const uint INTR = 0x400; // Interrupt Status (raw)
    private const uint INTE0 = 0x404; // Interrupt Enables for IRQ 0
    private const uint INTF0 = 0x408; // Force Interrupts
    private const uint INTS0 = 0x40c; // Interrupt Status for IRQ 0
    private const uint INTE1 = 0x414; // Interrupt Enables for IRQ 1
    private const uint INTF1 = 0x418; // Force Interrupts for IRQ 1
    private const uint INTS1 = 0x41c; // Interrupt Status (masked) for IRQ 1
    private const uint INTE2 = 0x424; // Interrupt Enables for IRQ 2
    private const uint INTF2 = 0x428; // Force Interrupts for IRQ 2
    private const uint INTS2 = 0x42c; // Interrupt Status (masked) for IRQ 2
    private const uint INTE3 = 0x434; // Interrupt Enables for IRQ 3
    private const uint INTF3 = 0x438; // Force Interrupts for IRQ 3
    private const uint INTS3 = 0x43c; // Interrupt Status (masked) for IRQ 3
    private const uint TIMER0 = 0x440; // Pacing (X/Y) Fractional Timer
    private const uint TIMER1 = 0x444; // Pacing (X/Y) Fractional Timer
    private const uint TIMER2 = 0x448; // Pacing (X/Y) Fractional Timer
    private const uint TIMER3 = 0x44c; // Pacing (X/Y) Fractional Timer
    private const uint MULTI_CHAN_TRIGGER = 0x450; // Trigger one or more channels simultaneously
    private const uint SNIFF_CTRL = 0x454; // Sniffer Control
    private const uint SNIFF_DATA = 0x458; // Data accumulator for sniff hardware
    private const uint FIFO_LEVELS = 0x460; // Debug RAF, WAF, TDF levels
    private const uint CHAN_ABORT = 0x464; // Abort an in-progress transfer sequence on one or more channels
    private const uint N_CHANNELS = 0x468;

    private readonly uint[] _intEnable = [0, 0, 0, 0];
    private readonly uint[] _intForce = [0, 0, 0, 0];
    private uint _timer0;
    private uint _timer1;
    private uint _timer2;
    private uint _timer3;

    public RP2350DMA(IRPChip rpchip, string name, int dma_irq_base)
        : base(rpchip, name)
    {
        Channels = new RP2350DMAChannel[CHANNEL_COUNT];
        for (var i = 0; i < CHANNEL_COUNT; i++)
        {
            Channels[i] = new RP2350DMAChannel(this, Rpchip, i);
        }

        DmaIrqBase = dma_irq_base;
    }

    public RP2350DMAChannel[] Channels { get; }

    public uint IntRaw { get; set; }

    public bool[] Dreq { get; } = new bool[DREQChannel2350.DREQ_MAX];

    public int DmaIrqBase { get; }

    public uint IntStatus(int intNum) => (IntRaw & _intEnable[intNum]) | _intForce[intNum];

    public static int IntNumFromOffset(uint offset) =>
        (int)Rp2.Js.ToUint32(((double)offset - INTE0) / (INTE1 - INTE0));

    public override uint ReadUint32(uint offset)
    {
        if (offset % DEBUG_REGISTER_START < CHANNEL_COUNT * REGISTERS_SIZE_PER_CHANNEL)
        {
            // this handles both the normal CHn registers (starting at 0x0) as well as the CHn_DBG registers (starting at DEBUG_REGISTER_START)
            var channelIndex = (offset % DEBUG_REGISTER_START) / REGISTERS_SIZE_PER_CHANNEL;
            return Channels[channelIndex].ReadUint32(
                offset & (DEBUG_REGISTER_START | (REGISTERS_SIZE_PER_CHANNEL - 1)));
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
            case INTE1:
            case INTE2:
            case INTE3:
                return _intEnable[IntNumFromOffset(offset)];
            case INTF0:
            case INTF1:
            case INTF2:
            case INTF3:
                return _intForce[IntNumFromOffset(offset)];
            case INTS0:
            case INTS1:
            case INTS2:
            case INTS3:
                return IntStatus(IntNumFromOffset(offset));
            case CHAN_ABORT:
                return 0;
            case N_CHANNELS:
                return (uint)Channels.Length;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset % DEBUG_REGISTER_START < CHANNEL_COUNT * REGISTERS_SIZE_PER_CHANNEL)
        {
            // this handles both the normal CHn registers (starting at 0x0) as well as the CHn_DBG registers (starting at DEBUG_REGISTER_START)
            var channelIndex = (offset % DEBUG_REGISTER_START) / REGISTERS_SIZE_PER_CHANNEL;
            Channels[channelIndex].WriteUint32(
                offset & (DEBUG_REGISTER_START | (REGISTERS_SIZE_PER_CHANNEL - 1)),
                value);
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
            case INTS2:
            case INTS3:
                IntRaw &= ~unchecked((uint)RawWriteValue);
                CheckInterrupts();
                return;
            case INTE0:
            case INTE1:
            case INTE2:
            case INTE3:
                _intEnable[IntNumFromOffset(offset)] = bits & 0xffff;
                CheckInterrupts();
                return;
            case INTF0:
            case INTF1:
            case INTF2:
            case INTF3:
                _intForce[IntNumFromOffset(offset)] = bits & 0xffff;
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

    public void SetDREQ(int dreqChannel)
    {
        var dreq = Dreq;
        if (!dreq[dreqChannel])
        {
            dreq[dreqChannel] = true;
            foreach (var channel in Channels)
            {
                if (channel.Treq == dreqChannel && channel.Active)
                {
                    channel.ScheduleTransfer();
                }
            }
        }
    }

    public void ClearDREQ(int dreqChannel)
    {
        Dreq[dreqChannel] = false;
    }

    /// <summary>
    /// Returns the number of microseconds for a cycle of the given DMA timer, or 0 if the timer is disabled.
    /// </summary>
    // kept from rp2350js: the period is X/Y cycles of clk_sys, where the silicon's timer requests at X/Y times clk_sys,
    // every Y/X cycles (RP2350 datasheet 12.6, TIMER0)
    public double GetTimer(int treq)
    {
        uint dividend = 0,
            divisor = 1;
        switch ((TREQ2350)treq)
        {
            case TREQ2350.Permanent:
                dividend = 1;
                divisor = 1;
                break;
            case TREQ2350.Timer0:
                dividend = _timer0 >> 16;
                divisor = _timer0 & 0xffff;
                break;
            case TREQ2350.Timer1:
                dividend = _timer1 >> 16;
                divisor = _timer1 & 0xffff;
                break;
            case TREQ2350.Timer2:
                dividend = _timer2 >> 16;
                divisor = _timer2 & 0xffff;
                break;
            case TREQ2350.Timer3:
                dividend = _timer3 >> 16;
                divisor = _timer3 & 0xffff;
                break;
        }

        if (divisor == 0)
        {
            return 0;
        }

        return (((double)dividend / divisor) * 1e6) / Rpchip.ClkSys;
    }

    public void CheckInterrupts()
    {
        Rpchip.SetInterrupt(DmaIrqBase + 0, IntStatus(0) != 0);
        Rpchip.SetInterrupt(DmaIrqBase + 1, IntStatus(1) != 0);
        Rpchip.SetInterrupt(DmaIrqBase + 2, IntStatus(2) != 0);
        Rpchip.SetInterrupt(DmaIrqBase + 3, IntStatus(3) != 0);
    }
}
