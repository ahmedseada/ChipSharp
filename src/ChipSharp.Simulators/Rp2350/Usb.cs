// Ported to C# from c1570/rp2350js src/peripherals/usb.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values); the
// class is sealed; the registers are kept as their 32 bits (uints: every use of them is a bitwise operator or a read);
// intStatus is a uint property; the DPRAM is the chip's UsbDPRAM, a byte array: its DataView's getUint32, setUint32 and
// setUint8 are little-endian reads and writes of it (past its end they throw as the DataView does: "Offset is outside
// the bounds of the DataView"); a read of the DPRAM past its end, which a typed array answers with undefined, copies 0,
// and a write past a 1024-byte slot's end, which a typed array ignores, is left out; the enum SIELineState is uint
// constants (SIELineState_J and the others); USBEndpointAlarm is a private nested class (its slots byte arrays, its
// lengths an int array; its clockAlarm's callback its Fire), and schedule's full queue throws an
// InvalidOperationException with the Error's message; the device mode callbacks are nullable Action properties
// (onEndpointWrite's buffer a byte array, the slot, with its length); readDelayMicroseconds and writeDelayMicroseconds
// are double properties; endpointReadDone's delay is a nullable optional parameter (null: readDelayMicroseconds, as its
// default); sendSetupPacket copies 0 for a byte the packet does not have (setUint8 of undefined); the save state
// (transferState) is not ported. A hook: DPRAMUpdated is a delegate property (its own code DefaultDPRAMUpdated), which
// the memory map calls and a harness may replace and call the one it replaced, as rp2040-sim's usb-host.mjs replaces the
// object's method. Rp2/Rp2350UsbController.cs puts the class on the shared USB host's seam (Rp2.IRp2UsbController).
// Nothing else.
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

using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's USB controller, in device mode: a buffer the program makes AVAILABLE in the DPRAM is taken at once (an IN
/// buffer's bytes go to <see cref="OnEndpointWrite"/> some microseconds later, an OUT buffer's length to
/// <see cref="OnEndpointRead"/>, whose bytes <see cref="EndpointReadDone"/> brings); the host's bus reset and SETUP
/// packets come through <see cref="ResetDevice"/> and <see cref="SendSetupPacket"/>. It has no host mode.
/// </summary>
public sealed class RPUSBController : BasePeripheral<IRPChip>
{
    private const int ENDPOINT_COUNT = 16;

    // USB DPSRAM Registers
    private const int EP1_IN_CONTROL = 0x8;
    private const int EP0_IN_BUFFER_CONTROL = 0x80;
    private const int EP0_OUT_BUFFER_CONTROL = 0x84;
    private const int EP15_OUT_BUFFER_CONTROL = 0xfc;

    // Endpoint Control bits
    private const uint USB_CTRL_DOUBLE_BUF = 1 << 30;
    private const uint USB_CTRL_INTERRUPT_PER_TRANSFER = 1 << 29;

    // Buffer Control bits
    private const uint USB_BUF_CTRL_AVAILABLE = 1 << 10;
    private const uint USB_BUF_CTRL_FULL = 1 << 15;
    private const uint USB_BUF_CTRL_LEN_MASK = 0x3ff;

    // Buffer1
    private const int USB_BUF1_SHIFT = 16;
    private const int USB_BUF1_OFFSET = 64;

    // USB Peripheral Register
    private const uint MAIN_CTRL = 0x40;
    private const uint SIE_STATUS = 0x50;
    private const uint BUFF_STATUS = 0x58;
    private const uint BUFF_CPU_SHOULD_HANDLE = 0x5c;
    private const uint USB_MUXING = 0x74;
    private const uint INTR = 0x8c;
    private const uint INTE = 0x90;
    private const uint INTF = 0x94;
    private const uint INTS = 0x98;

    // MAIN_CTRL bits
    private const uint SIM_TIMING = 1u << 31;
    private const uint HOST_NDEVICE = 1 << 1;
    private const uint CONTROLLER_EN = 1 << 0;

    // SIE_STATUS bits
    private const uint SIE_DATA_SEQ_ERROR = 1u << 31;
    private const uint SIE_ACK_REC = 1 << 30;
    private const uint SIE_STALL_REC = 1 << 29;
    private const uint SIE_NAK_REC = 1 << 28;
    private const uint SIE_RX_TIMEOUT = 1 << 27;
    private const uint SIE_RX_OVERFLOW = 1 << 26;
    private const uint SIE_BIT_STUFF_ERROR = 1 << 25;
    private const uint SIE_CRC_ERROR = 1 << 24;
    private const uint SIE_BUS_RESET = 1 << 19;
    private const uint SIE_TRANS_COMPLETE = 1 << 18;
    private const uint SIE_SETUP_REC = 1 << 17;
    private const uint SIE_CONNECTED = 1 << 16;
    private const uint SIE_RESUME = 1 << 11;
    private const uint SIE_SUSPENDED = 1 << 4;
    private const uint SIE_LINE_STATE_MASK = 0x3;
    private const int SIE_LINE_STATE_SHIFT = 2;
    private const uint SIE_VBUS_DETECTED = 1 << 0;

    // USB_MUXING bits
    private const uint TO_DIGITAL_PAD = 1 << 2;
    private const uint TO_PHY = 1 << 0;

    // INTR bits
    private const uint INTR_BUFF_STATUS = 1 << 4;

    // SIE Line states (usb.ts's enum SIELineState; only J is used)
    private const uint SIELineState_J = 0b01;

    // (usb.ts's SIE_VBUS_OVER_CURR, SIE_SPEED, SOFTCON, TO_EXTPHY and the line states SE0, K and SE1 are left out: no
    // line of it uses them)

    private const uint SIE_WRITECLEAR_MASK =
        SIE_DATA_SEQ_ERROR |
        SIE_ACK_REC |
        SIE_STALL_REC |
        SIE_NAK_REC |
        SIE_RX_TIMEOUT |
        SIE_RX_OVERFLOW |
        SIE_BIT_STUFF_ERROR |
        SIE_CONNECTED |
        SIE_CRC_ERROR |
        SIE_BUS_RESET |
        SIE_TRANS_COMPLETE |
        SIE_SETUP_REC |
        SIE_RESUME;

    // Fixed capacity for USBEndpointAlarm's pending-buffer queue. In practice at
    // most 1-2 buffers are ever pending between a schedule() and the alarm firing;
    // this is a generous ceiling, not a real expected depth.
    private const int MAX_PENDING_BUFFERS = 8;

    // Largest transfer the buffer-control length field can express (0x3ff), rounded
    // up. USBEndpointAlarm's pool slots are sized to this.
    private const int MAX_BUFFER_SIZE = 1024;

    private uint _mainCtrl;
    private uint _intRaw;
    private uint _intEnable;
    private uint _intForce;
    private uint _sieStatus;
    private uint _buffStatus;

    private readonly USBEndpointAlarm[] _endpointReadAlarms = new USBEndpointAlarm[ENDPOINT_COUNT];
    private readonly USBEndpointAlarm[] _endpointWriteAlarms = new USBEndpointAlarm[ENDPOINT_COUNT];
    private readonly IAlarm _resetAlarm;

    public RPUSBController(IRPChip rpchip, string name, int usbctrlIrq)
        : base(rpchip, name)
    {
        UsbctrlIrq = usbctrlIrq;
        DPRAMUpdated = DefaultDPRAMUpdated;
        var clock = rpchip.Clock;
        for (var i = 0; i < ENDPOINT_COUNT; ++i)
        {
            var readAlarm = new USBEndpointAlarm(this, i, false);
            readAlarm.ClockAlarm = clock.CreateAlarm(readAlarm.Fire);
            _endpointReadAlarms[i] = readAlarm;

            var writeAlarm = new USBEndpointAlarm(this, i, true);
            writeAlarm.ClockAlarm = clock.CreateAlarm(writeAlarm.Fire);
            _endpointWriteAlarms[i] = writeAlarm;
        }

        _resetAlarm = clock.CreateAlarm(Fire);
    }

    /// <summary>The controller's interrupt (usbctrl_irq).</summary>
    public int UsbctrlIrq { get; }

    public Action? OnUSBEnabled { get; set; }

    public Action? OnResetReceived { get; set; }

    // Buffers handed to callbacks are USBEndpointAlarm pool slots, valid only for
    // the duration of the callback.
    public Action<int, byte[], int>? OnEndpointWrite { get; set; }

    public Action<int, int>? OnEndpointRead { get; set; }

    public double ReadDelayMicroseconds { get; set; } = 10;

    public double WriteDelayMicroseconds { get; set; } = 10; // Determined empirically

    /// <summary>
    /// What the memory map calls after a write of the DPRAM (rp2350js's DPRAMUpdated method): <see cref="DefaultDPRAMUpdated"/>
    /// unless a harness replaced it (rp2040-sim's usb-host.mjs assigns the JavaScript object's method, and calls the one it
    /// replaced). Not rp2350js's: a hook.
    /// </summary>
    public Action<uint, uint> DPRAMUpdated { get; set; }

    public uint IntStatus => (_intRaw & _intEnable) | _intForce;

    /// <summary>The bus reset's alarm (the controller's own fire): BUS_RESET is set.</summary>
    public void Fire()
    {
        _sieStatus |= SIE_BUS_RESET;
        SieStatusUpdated();
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case MAIN_CTRL:
                return _mainCtrl;
            case SIE_STATUS:
                return _sieStatus;
            case BUFF_STATUS:
                return _buffStatus;
            case BUFF_CPU_SHOULD_HANDLE:
                return 0;
            case INTR:
                return _intRaw;
            case INTE:
                return _intEnable;
            case INTF:
                return _intForce;
            case INTS:
                return IntStatus;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        var raw = unchecked((uint)RawWriteValue);
        switch (offset)
        {
            case MAIN_CTRL:
                // kept from rp2350js: HOST_NDEVICE is only kept; the controller has no host mode (the silicon's is a USB
                // host then: RP2350 datasheet 12.7; rp2040js v1.4.1 models one)
                _mainCtrl = bits & (SIM_TIMING | CONTROLLER_EN | HOST_NDEVICE);
                if ((bits & CONTROLLER_EN) != 0 && (bits & HOST_NDEVICE) == 0)
                {
                    OnUSBEnabled?.Invoke();
                }

                break;
            case BUFF_STATUS:
                _buffStatus &= ~raw;
                BuffStatusUpdated();
                break;
            case USB_MUXING:
                // kept from rp2350js: TO_DIGITAL_PAD without TO_PHY sets SIE_STATUS's CONNECTED (the silicon's comes from the
                // bus); usb-host.mjs takes TO_PHY as the controller on the PHY
                // Workaround for busy wait in hw_enumeration_fix_force_ls_j() / hw_enumeration_fix_finish():
                if ((bits & TO_DIGITAL_PAD) != 0 && (bits & TO_PHY) == 0)
                {
                    _sieStatus |= SIE_CONNECTED;
                }

                break;
            case SIE_STATUS:
                _sieStatus &= ~(raw & SIE_WRITECLEAR_MASK);
                if ((raw & SIE_BUS_RESET) != 0)
                {
                    // kept from rp2350js: clearing BUS_RESET also sets the line state J and CONNECTED (the silicon's follow
                    // the bus)
                    OnResetReceived?.Invoke();
                    _sieStatus &= ~(SIE_LINE_STATE_MASK << SIE_LINE_STATE_SHIFT);
                    _sieStatus |= (SIELineState_J << SIE_LINE_STATE_SHIFT) | SIE_CONNECTED;
                }

                SieStatusUpdated();
                break;
            case INTE:
                _intEnable = bits & 0xfffff;
                CheckInterrupts();
                break;
            case INTF:
                _intForce = bits & 0xfffff;
                CheckInterrupts();
                break;

            default:
                base.WriteUint32(offset, value);
                break;
        }
    }

    private uint ReadEndpointControlReg(int endpoint, bool @out)
    {
        var controlRegOffset = EP1_IN_CONTROL + 8 * (endpoint - 1) + (@out ? 4 : 0);
        return GetUint32(controlRegOffset);
    }

    private int GetEndpointBufferOffset(int endpoint, bool @out)
    {
        if (endpoint == 0)
        {
            return 0x100;
        }

        return (int)(ReadEndpointControlReg(endpoint, @out) & 0xffc0);
    }

    /// <summary>rp2350js's DPRAMUpdated: a write of the DPRAM, which starts a transfer when it makes a buffer AVAILABLE.</summary>
    public void DefaultDPRAMUpdated(uint offset, uint value)
    {
        // kept from rp2350js: a buffer made AVAILABLE is taken at once, whatever the host does (BUFF_STATUS at once; an IN
        // buffer's bytes to onEndpointWrite 10 microseconds later, an OUT buffer's length to onEndpointRead), and the device's
        // address, the buffer's DATA PID, a STALL and LAST are not looked at (the silicon sends or fills a buffer when the
        // host's token for it comes: RP2350 datasheet 12.7); a double-buffered IN endpoint's buffer 0 sets BUFF_STATUS
        // only when its control has INTERRUPT_PER_BUFF (bit 29), its buffer 1 always
        if (
            (value & USB_BUF_CTRL_AVAILABLE) != 0 &&
            offset >= EP0_IN_BUFFER_CONTROL &&
            offset <= EP15_OUT_BUFFER_CONTROL)
        {
            var endpoint = (int)((offset - EP0_IN_BUFFER_CONTROL) >> 3);
            var bufferOut = (offset & 4) != 0;
            var doubleBuffer = false;
            var interrupt = true;
            if (endpoint != 0)
            {
                var control = ReadEndpointControlReg(endpoint, bufferOut);
                doubleBuffer = (control & USB_CTRL_DOUBLE_BUF) != 0;
                interrupt = (control & USB_CTRL_INTERRUPT_PER_TRANSFER) != 0;
            }

            if (doubleBuffer && ((value >> USB_BUF1_SHIFT) & USB_BUF_CTRL_AVAILABLE) != 0)
            {
                var buffer1Length = (int)((value >> USB_BUF1_SHIFT) & USB_BUF_CTRL_LEN_MASK);
                var buffer1Offset = GetEndpointBufferOffset(endpoint, bufferOut) + USB_BUF1_OFFSET;
                Debug(
                    $"Start USB transfer, endPoint={endpoint.ToString(CultureInfo.InvariantCulture)}, direction={(
                        bufferOut ? "out" : "in")} buffer={Hex(buffer1Offset)} length={buffer1Length.ToString(CultureInfo.InvariantCulture)}");
                value &= ~(USB_BUF_CTRL_AVAILABLE << USB_BUF1_SHIFT);
                SetUint32((int)offset, value);
                if (bufferOut)
                {
                    OnEndpointRead?.Invoke(endpoint, buffer1Length);
                }
                else
                {
                    value &= ~(USB_BUF_CTRL_FULL << USB_BUF1_SHIFT);
                    SetUint32((int)offset, value);
                    IndicateBufferReady(endpoint, false);
                    _endpointWriteAlarms[endpoint].Schedule(
                        Rpchip.UsbDPRAM,
                        buffer1Offset,
                        buffer1Length,
                        WriteDelayMicroseconds * 1000.0);
                }
            }

            var bufferLength = (int)(value & USB_BUF_CTRL_LEN_MASK);
            var bufferOffset = GetEndpointBufferOffset(endpoint, bufferOut);
            Debug(
                $"Start USB transfer, endPoint={endpoint.ToString(CultureInfo.InvariantCulture)}, direction={(
                    bufferOut ? "out" : "in")} buffer={Hex(bufferOffset)} length={bufferLength.ToString(CultureInfo.InvariantCulture)}");
            value &= ~USB_BUF_CTRL_AVAILABLE;
            SetUint32((int)offset, value);
            if (bufferOut)
            {
                OnEndpointRead?.Invoke(endpoint, bufferLength);
            }
            else
            {
                value &= ~USB_BUF_CTRL_FULL;
                SetUint32((int)offset, value);
                if (interrupt || !doubleBuffer)
                {
                    IndicateBufferReady(endpoint, false);
                }

                _endpointWriteAlarms[endpoint].Schedule(
                    Rpchip.UsbDPRAM,
                    bufferOffset,
                    bufferLength,
                    WriteDelayMicroseconds * 1000.0);
            }
        }
    }

    /// <summary>
    /// An OUT buffer's bytes from the host: the first <paramref name="length"/> of <paramref name="src"/>, put in the
    /// endpoint's buffer <paramref name="delay"/> microseconds from now (null: <see cref="ReadDelayMicroseconds"/>).
    /// </summary>
    public void EndpointReadDone(int endpoint, byte[] src, int length, double? delay = null)
    {
        // kept from rp2350js: an endpointReadDone before the endpoint's last one has landed moves its alarm to the new time
        // (the alarm is scheduled again), and each time it fires it hands over one buffer (an IN endpoint's alarm, moved
        // the same way, hands over all it holds)
        _endpointReadAlarms[endpoint].Schedule(src, 0, length, (delay ?? ReadDelayMicroseconds) * 1000.0);
    }

    /// <summary>The OUT buffer's bytes land: in the endpoint's buffer, no more than it asked for, with FULL and BUFF_STATUS.</summary>
    public void FinishRead(int endpoint, byte[] buffer, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var bufferOffset = GetEndpointBufferOffset(endpoint, true);
        var bufControlReg = EP0_OUT_BUFFER_CONTROL + endpoint * 8;
        var bufControl = GetUint32(bufControlReg);
        var requestedLength = (int)(bufControl & USB_BUF_CTRL_LEN_MASK);
        var newLength = Math.Min(length, requestedLength);
        bufControl |= USB_BUF_CTRL_FULL;
        bufControl = (bufControl & ~USB_BUF_CTRL_LEN_MASK) | (unchecked((uint)newLength) & USB_BUF_CTRL_LEN_MASK);
        SetUint32(bufControlReg, bufControl);
        for (var i = 0; i < newLength; i++)
        {
            SetUint8(bufferOffset + i, buffer[i]);
        }

        IndicateBufferReady(endpoint, true);
    }

    private void CheckInterrupts()
    {
        var intStatus = IntStatus;
        Rpchip.SetInterrupt(UsbctrlIrq, intStatus != 0);
    }

    public void ResetDevice()
    {
        _resetAlarm.Schedule(10_000_000); // USB reset takes ~10ms
    }

    public void SendSetupPacket(byte[] setupPacket)
    {
        ArgumentNullException.ThrowIfNull(setupPacket);

        // Setup packets are fixed 8 bytes per the USB spec (createSetupPacket's size).
        for (var i = 0; i < 8; i++)
        {
            SetUint8(i, i < setupPacket.Length ? setupPacket[i] : (byte)0);
        }

        _sieStatus |= SIE_SETUP_REC;
        SieStatusUpdated();
    }

    private void IndicateBufferReady(int endpoint, bool @out)
    {
        _buffStatus |= 1u << (endpoint * 2 + (@out ? 1 : 0));
        BuffStatusUpdated();
    }

    private void BuffStatusUpdated()
    {
        if (_buffStatus != 0)
        {
            _intRaw |= INTR_BUFF_STATUS;
        }
        else
        {
            _intRaw &= ~INTR_BUFF_STATUS;
        }

        CheckInterrupts();
    }

    private void MirrorSieBit(uint sieBit, uint intRawBit)
    {
        if ((_sieStatus & sieBit) != 0)
        {
            _intRaw |= intRawBit;
        }
        else
        {
            _intRaw &= ~intRawBit;
        }
    }

    private void SieStatusUpdated()
    {
        MirrorSieBit(SIE_SETUP_REC, 1 << 16);
        MirrorSieBit(SIE_RESUME, 1 << 15);
        MirrorSieBit(SIE_SUSPENDED, 1 << 14);
        MirrorSieBit(SIE_CONNECTED, 1 << 13);
        MirrorSieBit(SIE_BUS_RESET, 1 << 12);
        MirrorSieBit(SIE_VBUS_DETECTED, 1 << 11);
        MirrorSieBit(SIE_STALL_REC, 1 << 10);
        MirrorSieBit(SIE_CRC_ERROR, 1 << 9);
        MirrorSieBit(SIE_BIT_STUFF_ERROR, 1 << 8);
        MirrorSieBit(SIE_RX_OVERFLOW, 1 << 7);
        MirrorSieBit(SIE_RX_TIMEOUT, 1 << 6);
        MirrorSieBit(SIE_DATA_SEQ_ERROR, 1 << 5);
        CheckInterrupts();
    }

    // usbDPRAMView.getUint32(offset, true)
    private uint GetUint32(int offset)
    {
        var dpram = Rpchip.UsbDPRAM;
        if (offset < 0 || offset + 4 > dpram.Length)
        {
            throw new InvalidOperationException("Offset is outside the bounds of the DataView");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(dpram.AsSpan(offset));
    }

    // usbDPRAMView.setUint32(offset, value, true)
    private void SetUint32(int offset, uint value)
    {
        var dpram = Rpchip.UsbDPRAM;
        if (offset < 0 || offset + 4 > dpram.Length)
        {
            throw new InvalidOperationException("Offset is outside the bounds of the DataView");
        }

        BinaryPrimitives.WriteUInt32LittleEndian(dpram.AsSpan(offset), value);
    }

    // usbDPRAMView.setUint8(offset, value)
    private void SetUint8(int offset, byte value)
    {
        var dpram = Rpchip.UsbDPRAM;
        if (offset < 0 || offset + 1 > dpram.Length)
        {
            throw new InvalidOperationException("Offset is outside the bounds of the DataView");
        }

        dpram[offset] = value;
    }

    private sealed class USBEndpointAlarm(RPUSBController usb, int endpoint, bool isWrite)
    {
        // Fixed-capacity queue of lazily-allocated, reused buffers (no per-transfer
        // allocation): schedule() copies the source bytes into the next slot and
        // fire() hands the slot to the callback, which must consume it synchronously —
        // the slot is reused by the next schedule() after that.
        private readonly byte[]?[] _buffers = new byte[MAX_PENDING_BUFFERS][];
        private readonly int[] _lengths = new int[MAX_PENDING_BUFFERS];
        private int _bufferCount;

        public IAlarm ClockAlarm { get; set; } = null!;

        private byte[] BufferSlot(int index)
        {
            var buffer = _buffers[index];
            if (buffer is null)
            {
                buffer = new byte[MAX_BUFFER_SIZE];
                _buffers[index] = buffer;
            }

            return buffer;
        }

        public void Schedule(byte[] src, int srcOffset, int length, double delayNanos)
        {
            if (_bufferCount >= MAX_PENDING_BUFFERS)
            {
                throw new InvalidOperationException(
                    $"USBEndpointAlarm: pending buffer queue full (> {MAX_PENDING_BUFFERS.ToString(CultureInfo.InvariantCulture)})");
            }

            var slot = BufferSlot(_bufferCount);
            for (var i = 0; i < length; i++)
            {
                // a byte past the source's end is undefined in JavaScript (0 in the slot), one past the slot's is dropped
                var at = (long)srcOffset + i;
                if (i < slot.Length)
                {
                    slot[i] = at < src.Length ? src[at] : (byte)0;
                }
            }

            _lengths[_bufferCount] = length;
            _bufferCount++;
            ClockAlarm.Schedule(delayNanos);
        }

        public void Fire()
        {
            if (isWrite)
            {
                for (var i = 0; i < _bufferCount; i++)
                {
                    usb.OnEndpointWrite?.Invoke(endpoint, _buffers[i]!, _lengths[i]);
                }

                _bufferCount = 0;
            }
            else if (_bufferCount > 0)
            {
                var buffer = _buffers[0]!;
                var length = _lengths[0];
                for (var i = 0; i < _bufferCount - 1; i++)
                {
                    _buffers[i] = _buffers[i + 1];
                    _lengths[i] = _lengths[i + 1];
                }

                _bufferCount--;

                // Return the delivered slot's array to the vacated tail so it can be
                // reused by the next schedule() without aliasing queued entries.
                _buffers[_bufferCount] = buffer;
                _lengths[_bufferCount] = length;
                usb.FinishRead(endpoint, buffer, length);
            }
        }
    }
}
