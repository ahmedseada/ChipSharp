// Ported to C# from wokwi/rp2040js src/peripherals/usb.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); the
// class is sealed; the registers are kept as their 32 bits (uints: every use of them is a bitwise operator, a read or a
// remainder of one masked to 11 bits), but sieCtrl, intEpCtrl and the interrupt endpoints' address registers
// (intEpAddrCtrl, a long array), which keep the number written (a long: the debug messages print them, as a negative
// number when it is an int32's); intStatus is a uint property; the DPRAM is RP2040.UsbDPRAM, a byte array: its
// DataView's getUint32 and setUint32 are little-endian reads and writes of it (past its end they throw as the DataView
// does: "Offset is outside the bounds of the DataView"), its slices copies (clamped to its end, as slice is), its set a
// copy that throws as the Uint8Array's does ("offset is out of bounds") when it would run past the end; the buffers are
// byte arrays; the device mode callbacks are nullable Action properties (onEndpointWrite's buffer a byte array);
// readDelayMicroseconds, writeDelayMicroseconds and hostTransactionDelayMicroseconds are double properties;
// endpointReadDone's delay is a nullable optional parameter (null: readDelayMicroseconds, as its default); the two tables
// of SIE_STATUS bits to INTR bits are spans of pairs; the enum SIELineState is uint constants (SIELineState_J and the
// others); USBEndpointAlarm is a private nested class (its buffers a List, their shift a RemoveAt(0)); the class
// implements Rp2.IRp2UsbController (what rp2040-sim's usb-host.mjs uses of it, the seam Rp2/UsbHost.cs is built on). A
// hook: DPRAMUpdated is a delegate property (its own code DefaultDPRAMUpdated), which the memory map calls and a harness
// may replace and call the one it replaced, as usb-host.mjs replaces the object's method. Nothing else.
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

using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// rp2040js's RPUSBController: the USB controller, in device mode (the DPRAM's buffer controls, BUFF_STATUS, the SETUP
/// packets the harness hands it, a bus reset) and in host mode (SOF, the transactions to a simulated device).
/// </summary>
public sealed class RPUSBController : BasePeripheral, IRp2UsbController
{
    private const int ENDPOINT_COUNT = 16;
    private const int USB_HOST_INTERRUPT_ENDPOINTS = 15;

    // USB DPSRAM Registers - Device mode
    private const int EP1_IN_CONTROL = 0x8;
    private const int EP0_IN_BUFFER_CONTROL = 0x80;
    private const int EP0_OUT_BUFFER_CONTROL = 0x84;
    private const int EP15_OUT_BUFFER_CONTROL = 0xfc;

    // USB DPRAM Registers - Host mode
    // Host DPRAM layout (from pico-sdk hardware/structs/usb.h):
    // 0x00-0x07: setup_packet (8 bytes)
    // 0x08-0x7f: int_ep_ctrl[15] (15 × 8 bytes, ctrl + spare per entry)
    // 0x80: epx_buf_ctrl (4 bytes)
    // 0x84: _spare0 (4 bytes)
    // 0x88-0xff: int_ep_buffer_ctrl[15] (15 × 8 bytes, ctrl + spare per entry)
    // 0x100: epx_ctrl (4 bytes)
    // 0x104-0x17f: _spare1 (124 bytes)
    // 0x180+: epx_data buffer (up to end of DPRAM)
    private const int HOST_SETUP_PACKET = 0x00;
    private const int HOST_INT_EP_CTRL_BASE = 0x08; // int_ep_ctrl[0] at 0x08, stride 8
    private const int HOST_INT_EP_BUF_CTRL_BASE = 0x88; // int_ep_buffer_ctrl[0] at 0x88, stride 8
    private const int HOST_EPX_BUF_CTRL = 0x80;
    private const int HOST_EPX_DATA = 0x180;

    // Endpoint Control bits
    private const uint USB_CTRL_DOUBLE_BUF = 1u << 30;
    private const uint USB_CTRL_INTERRUPT_PER_TRANSFER = 1u << 29;
    private const uint EP_CTRL_ENABLE_BITS = 1u << 31;
    private const int EP_CTRL_BUFFER_TYPE_LSB = 26;
    private const int EP_CTRL_HOST_INTERRUPT_INTERVAL_LSB = 16;

    // Buffer Control bits
    private const uint USB_BUF_CTRL_AVAILABLE = 1u << 10;
    private const uint USB_BUF_CTRL_FULL = 1u << 15;
    private const uint USB_BUF_CTRL_LEN_MASK = 0x3ff;
    private const uint USB_BUF_CTRL_DATA1_PID = 1u << 13;
    private const uint USB_BUF_CTRL_LAST = 1u << 14;

    // Buffer1
    private const int USB_BUF1_SHIFT = 16;
    private const int USB_BUF1_OFFSET = 64;

    // USB Peripheral Registers
    private const uint ADDR_ENDP = 0x0;
    private const uint ADDR_ENDP1 = 0x04;
    private const uint ADDR_ENDP15 = 0x3c;
    private const uint MAIN_CTRL = 0x40;
    private const uint SOF_WR = 0x44;
    private const uint SOF_RD = 0x48;
    private const uint SIE_CTRL = 0x4c;
    private const uint SIE_STATUS = 0x50;
    private const uint INT_EP_CTRL = 0x54;
    private const uint BUFF_STATUS = 0x58;
    private const uint BUFF_CPU_SHOULD_HANDLE = 0x5c;
    private const uint EP_ABORT = 0x60;
    private const uint EP_ABORT_DONE = 0x64;
    private const uint EP_STALL_ARM = 0x68;
    private const uint NAK_POLL = 0x6c;
    private const uint EP_STATUS_STALL_NAK = 0x70;
    private const uint USB_MUXING = 0x74;
    private const uint USB_PWR = 0x78;
    private const uint USBPHY_DIRECT = 0x7c;
    private const uint USBPHY_DIRECT_OVERRIDE = 0x80;
    private const uint USBPHY_TRIM = 0x84;
    private const uint INTR = 0x8c;
    private const uint INTE = 0x90;
    private const uint INTF = 0x94;
    private const uint INTS = 0x98;

    // MAIN_CTRL bits
    private const uint SIM_TIMING = 1u << 31;
    private const uint HOST_NDEVICE = 1 << 1;
    private const uint CONTROLLER_EN = 1 << 0;

    // SIE_CTRL bits (host mode)
    private const uint SIE_CTRL_EP0_INT_STALL = 1u << 31;
    private const uint SIE_CTRL_EP0_DOUBLE_BUF = 1 << 30;
    private const uint SIE_CTRL_EP0_INT_1BUF = 1 << 29;
    private const uint SIE_CTRL_EP0_INT_2BUF = 1 << 28;
    private const uint SIE_CTRL_EP0_INT_NAK = 1 << 27;
    private const uint SIE_CTRL_DIRECT_EN = 1 << 26;
    private const uint SIE_CTRL_DIRECT_DP = 1 << 25;
    private const uint SIE_CTRL_DIRECT_DM = 1 << 24;
    private const uint SIE_CTRL_TRANSCEIVER_PD = 1 << 18;
    private const uint SIE_CTRL_RPU_OPT = 1 << 17;
    private const uint SIE_CTRL_PULLUP_EN = 1 << 16;
    private const uint SIE_CTRL_PULLDOWN_EN = 1 << 15;
    private const uint SIE_CTRL_RESET_BUS = 1 << 13;
    private const uint SIE_CTRL_RESUME = 1 << 12;
    private const uint SIE_CTRL_VBUS_EN = 1 << 11;
    private const uint SIE_CTRL_KEEP_ALIVE_EN = 1 << 10;
    private const uint SIE_CTRL_SOF_EN = 1 << 9;
    private const uint SIE_CTRL_SOF_SYNC = 1 << 8;
    private const uint SIE_CTRL_PREAMBLE_EN = 1 << 6;
    private const uint SIE_CTRL_STOP_TRANS = 1 << 4;
    private const uint SIE_CTRL_RECEIVE_DATA = 1 << 3;
    private const uint SIE_CTRL_SEND_DATA = 1 << 2;
    private const uint SIE_CTRL_SEND_SETUP = 1 << 1;
    private const uint SIE_CTRL_START_TRANS = 1 << 0;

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
    private const uint SIE_VBUS_OVER_CURR = 1 << 10;
    private const uint SIE_SPEED = 1 << 9;
    private const uint SIE_SPEED_LS_VALUE = 1; // Low speed
    private const uint SIE_SPEED_FS_VALUE = 2; // Full speed
    private const uint SIE_SUSPENDED = 1 << 4;
    private const uint SIE_LINE_STATE_MASK = 0x3;
    private const int SIE_LINE_STATE_SHIFT = 2;
    private const uint SIE_VBUS_DETECTED = 1 << 0;

    // USB_MUXING bits
    private const uint SOFTCON = 1 << 3;
    private const uint TO_DIGITAL_PAD = 1 << 2;
    private const uint TO_EXTPHY = 1 << 1;
    private const uint TO_PHY = 1 << 0;

    // USB_PWR bits
    private const uint PWR_VBUS_DETECT = 1 << 3;
    private const uint PWR_VBUS_DETECT_OVERRIDE_EN = 1 << 2;
    private const uint PWR_OVERCURR_DETECT = 1 << 1;
    private const uint PWR_OVERCURR_DETECT_EN = 1 << 0;

    // INTR bits (directly from RP2040 datasheet)
    private const uint INTR_EP_STALL_NAK = 1 << 19;
    private const uint INTR_ABORT_DONE = 1 << 18;
    private const uint INTR_DEV_SOF = 1 << 17;
    private const uint INTR_SETUP_REQ = 1 << 16;
    private const uint INTR_DEV_RESUME_FROM_HOST = 1 << 15;
    private const uint INTR_DEV_SUSPEND = 1 << 14;
    private const uint INTR_DEV_CONN_DIS = 1 << 13;
    private const uint INTR_BUS_RESET = 1 << 12;
    private const uint INTR_VBUS_DETECT = 1 << 11;
    private const uint INTR_STALL = 1 << 10;
    private const uint INTR_ERROR_CRC = 1 << 9;
    private const uint INTR_ERROR_BIT_STUFF = 1 << 8;
    private const uint INTR_ERROR_RX_OVERFLOW = 1 << 7;
    private const uint INTR_ERROR_RX_TIMEOUT = 1 << 6;
    private const uint INTR_ERROR_DATA_SEQ = 1 << 5;
    private const uint INTR_BUFF_STATUS = 1 << 4;
    private const uint INTR_TRANS_COMPLETE = 1 << 3;
    private const uint INTR_HOST_SOF = 1 << 2;
    private const uint INTR_HOST_RESUME = 1 << 1;
    private const uint INTR_HOST_CONN_DIS = 1 << 0;

    // SIE Line states (enum SIELineState)
    private const uint SIELineState_SE0 = 0b00;
    private const uint SIELineState_J = 0b01;
    private const uint SIELineState_K = 0b10;
    private const uint SIELineState_SE1 = 0b11;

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

    // Common registers
    private uint _addrEndp;
    private uint _mainCtrl;
    private uint _intRaw;
    private uint _intEnable;
    private uint _intForce;
    private uint _sieStatus;
    private uint _buffStatus;

    // Host mode registers
    private long _sieCtrl; // (the number written: the host transaction's debug message prints it)
    private uint _sofFrameNumber;
    private uint _devAddrCtrl; // Device address and endpoint for non-interrupt transfers
    private readonly long[] _intEpAddrCtrl = new long[USB_HOST_INTERRUPT_ENDPOINTS]; // (the numbers written, as the debug messages print them)
    private long _intEpCtrl; // Interrupt endpoint control (enable bits)
    private uint _usbPwr;
    private uint _nakPoll;
    private uint _epAbort;
    private uint _epAbortDone;
    private uint _epStallArm;
    private uint _epStatusStallNak;

    // Host mode state
    private bool _hostMode;
    private bool _sofEnabled;
    private IUSBDevice? _connectedDevice;
    private byte[]? _pendingSetupResponse;
    private int _controlDataPid = 1; // DATA0/DATA1 toggle for control transfers
    private bool _expectingStatusPhase; // True when expecting IN status for control OUT

    // Alarms
    private readonly USBEndpointAlarm[] _endpointReadAlarms;
    private readonly USBEndpointAlarm[] _endpointWriteAlarms;
    private readonly IAlarm _resetAlarm;
    private readonly IAlarm _sofAlarm;
    private readonly IAlarm _hostTransactionAlarm;

    public RPUSBController(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
        ArgumentNullException.ThrowIfNull(rp2040);
        DPRAMUpdated = DefaultDPRAMUpdated;
        var clock = rp2040.Clock;
        _endpointReadAlarms = new USBEndpointAlarm[ENDPOINT_COUNT];
        _endpointWriteAlarms = new USBEndpointAlarm[ENDPOINT_COUNT];
        for (var i = 0; i < ENDPOINT_COUNT; ++i)
        {
            var endpoint = i;
            _endpointReadAlarms[i] =
                new USBEndpointAlarm(
                    clock.CreateAlarm(() =>
                    {
                        var buffers = _endpointReadAlarms[endpoint].Buffers;
                        if (buffers.Count > 0)
                        {
                            var buffer = buffers[0];
                            buffers.RemoveAt(0);
                            FinishRead(endpoint, buffer);
                        }
                    }));
            _endpointWriteAlarms[i] =
                new USBEndpointAlarm(
                    clock.CreateAlarm(() =>
                    {
                        foreach (var buffer in _endpointWriteAlarms[endpoint].Buffers)
                        {
                            OnEndpointWrite?.Invoke(endpoint, buffer);
                        }

                        _endpointWriteAlarms[endpoint].Buffers = [];
                    }));
        }

        _resetAlarm = clock.CreateAlarm(() =>
        {
            _sieStatus |= SIE_BUS_RESET;
            SieStatusUpdated();
        });

        // Host mode alarms
        _sofAlarm = clock.CreateAlarm(() =>
        {
            GenerateSOF();
        });
        _hostTransactionAlarm = clock.CreateAlarm(() =>
        {
            CompleteHostTransaction();
        });
    }

    // Device mode callbacks
    public Action? OnUSBEnabled { get; set; }

    public Action? OnResetReceived { get; set; }

    public Action<int, byte[]>? OnEndpointWrite { get; set; }

    public Action<int, int>? OnEndpointRead { get; set; }

    public double ReadDelayMicroseconds { get; set; } = 10;

    public double WriteDelayMicroseconds { get; set; } = 10; // Determined empirically

    public double HostTransactionDelayMicroseconds { get; set; } = 5; // Host transaction delay

    /// <summary>
    /// What the memory map calls after a write of the DPRAM (rp2040js's DPRAMUpdated method): <see cref="DefaultDPRAMUpdated"/>
    /// unless a harness replaced it (rp2040-sim's usb-host.mjs assigns the JavaScript object's method, and calls the one it
    /// replaced). Not rp2040js's: a hook.
    /// </summary>
    public Action<uint, uint> DPRAMUpdated { get; set; }

    public uint IntStatus => (_intRaw & _intEnable) | _intForce;

    public override uint ReadUint32(uint offset)
    {
        // Handle interrupt endpoint address registers (ADDR_ENDP1 through ADDR_ENDP15)
        if (offset >= ADDR_ENDP1 && offset <= ADDR_ENDP15 && (offset & 0x3) == 0)
        {
            var epIndex = (offset - ADDR_ENDP1) >> 2;
            return unchecked((uint)_intEpAddrCtrl[epIndex]);
        }

        switch (offset)
        {
            case ADDR_ENDP:
                return _hostMode ? _devAddrCtrl : _addrEndp & 0b1111000000001111111;
            case MAIN_CTRL:
                return _mainCtrl;
            case SOF_WR:
                return 0; // Write-only
            case SOF_RD:
                return _sofFrameNumber & 0x7ff;
            case SIE_CTRL:
                return unchecked((uint)_sieCtrl);
            case SIE_STATUS:
                // In host mode, reading SIE_STATUS acknowledges the connection event
                // Clear HOST_CONN_DIS interrupt once firmware reads the status
                if (_hostMode && (_intRaw & INTR_HOST_CONN_DIS) != 0)
                {
                    _intRaw &= ~INTR_HOST_CONN_DIS;
                    CheckInterrupts();
                }

                return _sieStatus;
            case INT_EP_CTRL:
                return unchecked((uint)_intEpCtrl);
            case BUFF_STATUS:
                return _buffStatus;
            case BUFF_CPU_SHOULD_HANDLE:
                return 0;
            case EP_ABORT:
                return _epAbort;
            case EP_ABORT_DONE:
                return _epAbortDone;
            case EP_STALL_ARM:
                return _epStallArm;
            case NAK_POLL:
                return _nakPoll;
            case EP_STATUS_STALL_NAK:
                return _epStatusStallNak;
            case USB_PWR:
                return _usbPwr;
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
        var bits = unchecked((uint)value); // the operators' ToInt32 (and ToUint32) of the written number
        var raw = unchecked((uint)RawWriteValue);

        // Handle interrupt endpoint address registers (ADDR_ENDP1 through ADDR_ENDP15)
        if (offset >= ADDR_ENDP1 && offset <= ADDR_ENDP15 && (offset & 0x3) == 0)
        {
            var epIndex = (offset - ADDR_ENDP1) >> 2;
            _intEpAddrCtrl[epIndex] = value;
            return;
        }

        switch (offset)
        {
            case ADDR_ENDP:
                if (_hostMode)
                {
                    _devAddrCtrl = bits;
                }
                else
                {
                    _addrEndp = bits;
                }

                break;
            case MAIN_CTRL:
                _mainCtrl = bits & (SIM_TIMING | CONTROLLER_EN | HOST_NDEVICE);
                _hostMode = (bits & HOST_NDEVICE) != 0;
                if ((bits & CONTROLLER_EN) != 0)
                {
                    if (_hostMode)
                    {
                        Debug("USB Host mode enabled");
                        // In host mode, check if a device is already connected
                        if (_connectedDevice is not null)
                        {
                            OnDeviceConnected();
                        }
                    }
                    else
                    {
                        OnUSBEnabled?.Invoke();
                    }
                }

                break;
            case SOF_WR:
                _sofFrameNumber = bits & 0x7ff;
                break;
            case SIE_CTRL:
                HandleSieCtrlWrite(value);
                break;
            case INT_EP_CTRL:
                _intEpCtrl = value;
                break;
            case BUFF_STATUS:
                _buffStatus &= ~raw;
                BuffStatusUpdated();
                break;
            case EP_ABORT:
                _epAbort = bits;
                // Immediately mark as done
                _epAbortDone |= bits;
                break;
            case EP_ABORT_DONE:
                _epAbortDone &= ~raw;
                break;
            case EP_STALL_ARM:
                _epStallArm = bits;
                break;
            case NAK_POLL:
                _nakPoll = bits;
                break;
            case EP_STATUS_STALL_NAK:
                _epStatusStallNak &= ~raw;
                break;
            case USB_MUXING:
                // kept from rp2040js: TO_DIGITAL_PAD without TO_PHY sets SIE_STATUS's CONNECTED (the silicon's comes from the
                // bus); usb-host.mjs takes TO_PHY as the controller on the PHY
                // Workaround for busy wait in hw_enumeration_fix_force_ls_j() / hw_enumeration_fix_finish():
                if ((bits & TO_DIGITAL_PAD) != 0 && (bits & TO_PHY) == 0)
                {
                    _sieStatus |= SIE_CONNECTED;
                }

                break;
            case USB_PWR:
                _usbPwr = bits;
                // VBUS detect override - set VBUS detected in SIE_STATUS
                if ((bits & PWR_VBUS_DETECT_OVERRIDE_EN) != 0)
                {
                    if ((bits & PWR_VBUS_DETECT) != 0)
                    {
                        _sieStatus |= SIE_VBUS_DETECTED;
                    }
                    else
                    {
                        _sieStatus &= ~SIE_VBUS_DETECTED;
                    }
                }

                break;
            case SIE_STATUS:
                _sieStatus &= ~(raw & SIE_WRITECLEAR_MASK);
                if ((raw & SIE_BUS_RESET) != 0)
                {
                    // kept from rp2040js: clearing BUS_RESET also sets the line state J and CONNECTED (the silicon's follow
                    // the bus)
                    if (!_hostMode)
                    {
                        OnResetReceived?.Invoke();
                    }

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

    /// <summary>rp2040js's DPRAMUpdated: a write of the DPRAM, which starts a transfer when it makes a buffer AVAILABLE.</summary>
    public void DefaultDPRAMUpdated(uint offset, uint value)
    {
        // kept from rp2040js: a buffer made AVAILABLE is taken at once, whatever the host does (BUFF_STATUS at once; an IN
        // buffer's bytes to onEndpointWrite 10 microseconds later, an OUT buffer's length to onEndpointRead), and the device's
        // address, the buffer's DATA PID, a STALL and LAST are not looked at (the silicon sends or fills a buffer when the
        // host's token for it comes: RP2040 datasheet 4.1.2.5); a double-buffered IN endpoint's buffer 0 sets BUFF_STATUS
        // only when its control has INTERRUPT_PER_BUFF (bit 29), its buffer 1 always
        // Skip device-mode buffer control handling in host mode
        if (_hostMode)
        {
            return;
        }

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
                    var buffer1 = Slice(buffer1Offset, buffer1Offset + buffer1Length);
                    IndicateBufferReady(endpoint, false);
                    _endpointWriteAlarms[endpoint].Schedule(buffer1, WriteDelayMicroseconds * 1000);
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
                var buffer = Slice(bufferOffset, bufferOffset + bufferLength);
                if (interrupt || !doubleBuffer)
                {
                    IndicateBufferReady(endpoint, false);
                }

                _endpointWriteAlarms[endpoint].Schedule(buffer, WriteDelayMicroseconds * 1000);
            }
        }
    }

    public void EndpointReadDone(int endpoint, byte[] buffer, double? delay = null)
    {
        // kept from rp2040js: an endpointReadDone before the endpoint's last one has landed moves its alarm to the new time
        // (the alarm is scheduled again), and each time it fires it hands over one buffer
        _endpointReadAlarms[endpoint].Schedule(buffer, (delay ?? ReadDelayMicroseconds) * 1000);
    }

    private void FinishRead(int endpoint, byte[] buffer)
    {
        var bufferOffset = GetEndpointBufferOffset(endpoint, true);
        var bufControlReg = EP0_OUT_BUFFER_CONTROL + endpoint * 8;
        var bufControl = GetUint32(bufControlReg);
        var requestedLength = (int)(bufControl & USB_BUF_CTRL_LEN_MASK);
        var newLength = Math.Min(buffer.Length, requestedLength);
        bufControl |= USB_BUF_CTRL_FULL;
        bufControl = (bufControl & ~USB_BUF_CTRL_LEN_MASK) | ((uint)newLength & USB_BUF_CTRL_LEN_MASK);
        SetUint32(bufControlReg, bufControl);
        Set(buffer.AsSpan(0, newLength), bufferOffset);
        IndicateBufferReady(endpoint, true);
    }

    private void CheckInterrupts()
    {
        var intStatus = IntStatus;
        Rp2040.SetInterrupt(IRQ.USBCTRL, intStatus != 0);
    }

    public void ResetDevice()
    {
        _resetAlarm.Schedule(10_000_000); // USB reset takes ~10ms
    }

    public void SendSetupPacket(byte[] setupPacket)
    {
        ArgumentNullException.ThrowIfNull(setupPacket);
        Set(setupPacket, 0);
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

    // Host mode interrupt mapping: pairs of a SIE_STATUS bit and its INTR bit
    private static ReadOnlySpan<uint> HostIntRegisterMap =>
    [
        SIE_TRANS_COMPLETE, INTR_TRANS_COMPLETE,
        SIE_STALL_REC, INTR_STALL,
        SIE_CRC_ERROR, INTR_ERROR_CRC,
        SIE_BIT_STUFF_ERROR, INTR_ERROR_BIT_STUFF,
        SIE_RX_OVERFLOW, INTR_ERROR_RX_OVERFLOW,
        SIE_RX_TIMEOUT, INTR_ERROR_RX_TIMEOUT,
        SIE_DATA_SEQ_ERROR, INTR_ERROR_DATA_SEQ,
    ];

    // Device mode interrupt mapping: pairs of a SIE_STATUS bit and its INTR bit
    private static ReadOnlySpan<uint> DeviceIntRegisterMap =>
    [
        SIE_SETUP_REC, INTR_SETUP_REQ,
        SIE_RESUME, INTR_DEV_RESUME_FROM_HOST,
        SIE_SUSPENDED, INTR_DEV_SUSPEND,
        SIE_CONNECTED, INTR_DEV_CONN_DIS,
        SIE_BUS_RESET, INTR_BUS_RESET,
        SIE_VBUS_DETECTED, INTR_VBUS_DETECT,
        SIE_STALL_REC, INTR_STALL,
        SIE_CRC_ERROR, INTR_ERROR_CRC,
        SIE_BIT_STUFF_ERROR, INTR_ERROR_BIT_STUFF,
        SIE_RX_OVERFLOW, INTR_ERROR_RX_OVERFLOW,
        SIE_RX_TIMEOUT, INTR_ERROR_RX_TIMEOUT,
        SIE_DATA_SEQ_ERROR, INTR_ERROR_DATA_SEQ,
    ];

    private void SieStatusUpdated()
    {
        var intRegisterMap = _hostMode ? HostIntRegisterMap : DeviceIntRegisterMap;
        for (var pair = 0; pair < intRegisterMap.Length; pair += 2)
        {
            var sieBit = intRegisterMap[pair];
            var intRawBit = intRegisterMap[pair + 1];
            if ((_sieStatus & sieBit) != 0)
            {
                _intRaw |= intRawBit;
            }
            else
            {
                _intRaw &= ~intRawBit;
            }
        }

        CheckInterrupts();
    }

    // ============ Host Mode Methods ============

    /// <summary>Connect a simulated USB device to the host controller.</summary>
    public void ConnectDevice(IUSBDevice device)
    {
        _connectedDevice = device;
        if (_hostMode && (_mainCtrl & CONTROLLER_EN) != 0)
        {
            OnDeviceConnected();
        }
    }

    /// <summary>Disconnect the simulated USB device from the host controller.</summary>
    public void DisconnectDevice()
    {
        if (_connectedDevice is not null && _hostMode)
        {
            _connectedDevice = null;
            // Clear speed bits to indicate disconnection
            _sieStatus &= ~(0x3u << 8); // Clear speed bits
            _intRaw |= INTR_HOST_CONN_DIS;
            CheckInterrupts();
        }

        _connectedDevice = null;
    }

    private void OnDeviceConnected()
    {
        // Set full-speed device connected (value 2 in speed field, bits 9:8)
        _sieStatus &= ~(0x3u << 8);
        _sieStatus |= SIE_SPEED_FS_VALUE << 8;
        _intRaw |= INTR_HOST_CONN_DIS;
        CheckInterrupts();
        Debug("USB device connected (full-speed)");
    }

    private void HandleSieCtrlWrite(long number)
    {
        _sieCtrl = number;
        var value = unchecked((uint)number);

        // Handle SOF enable/disable
        if ((value & SIE_CTRL_SOF_EN) != 0 && !_sofEnabled)
        {
            _sofEnabled = true;
            ScheduleSofPacket();
            Debug("SOF generation enabled");
        }
        else if ((value & SIE_CTRL_SOF_EN) == 0 && _sofEnabled)
        {
            _sofEnabled = false;
            Debug("SOF generation disabled");
        }

        // Handle bus reset
        if ((value & SIE_CTRL_RESET_BUS) != 0)
        {
            Debug("USB bus reset initiated");
            _connectedDevice?.OnReset();
            _controlDataPid = 1; // Reset data toggle
        }

        // Handle start transaction
        if ((value & SIE_CTRL_START_TRANS) != 0)
        {
            StartHostTransaction();
        }
    }

    private void ScheduleSofPacket()
    {
        if (_sofEnabled)
        {
            // SOF every 1ms = 1,000,000 ns
            _sofAlarm.Schedule(1_000_000);
        }
    }

    private void GenerateSOF()
    {
        _sofFrameNumber = (_sofFrameNumber + 1) & 0x7ff;
        _intRaw |= INTR_HOST_SOF;
        CheckInterrupts();

        // Poll interrupt endpoints
        PollInterruptEndpoints();

        // Schedule next SOF
        ScheduleSofPacket();
    }

    private void PollInterruptEndpoints()
    {
        // Debug: log if any interrupt endpoints are enabled
        if (_intEpCtrl != 0 && _sofFrameNumber % 100 == 0) // (a number's truthiness: 0 is the only false one written)
        {
            Debug($"INT_EP poll: intEpCtrl=0x{Hex(_intEpCtrl)} sofFrame={_sofFrameNumber.ToString(CultureInfo.InvariantCulture)}");
        }

        // Check each enabled interrupt endpoint
        for (var i = 0; i < USB_HOST_INTERRUPT_ENDPOINTS; i++)
        {
            var epCtrlBit = 1u << (i + 1);
            if ((unchecked((uint)_intEpCtrl) & epCtrlBit) == 0)
            {
                continue;
            }

            var addrEndp = _intEpAddrCtrl[i];
            var addrEndpBits = unchecked((uint)addrEndp);
            var devAddr = (int)(addrEndpBits & 0x7f);
            var epNum = (int)((addrEndpBits >> 16) & 0xf);
            var isOut = (addrEndpBits & (1u << 25)) != 0; // INTEP_DIR bit

            // Debug: log endpoint config
            if (_sofFrameNumber % 500 == 0)
            {
                Debug(
                    $"INT_EP[{i.ToString(CultureInfo.InvariantCulture)}]: addrEndp=0x{Hex(addrEndp)} devAddr={devAddr.ToString(CultureInfo.InvariantCulture)} " +
                    $"epNum={epNum.ToString(CultureInfo.InvariantCulture)} connectedAddr={_connectedDevice?.Address.ToString(CultureInfo.InvariantCulture) ?? "undefined"}");
            }

            if (_connectedDevice is null || _connectedDevice.Address != devAddr)
            {
                continue;
            }

            // Get the endpoint control register for interval checking
            var epCtrlOffset = HOST_INT_EP_CTRL_BASE + i * 8;
            var epCtrl = GetUint32(epCtrlOffset);
            var interval = ((epCtrl >> EP_CTRL_HOST_INTERRUPT_INTERVAL_LSB) & 0x1ff) + 1;

            // Check if it's time to poll (simplified: poll every SOF for now)
            if (_sofFrameNumber % interval != 0)
            {
                continue;
            }

            // Get buffer control
            var bufCtrlOffset = HOST_INT_EP_BUF_CTRL_BASE + i * 8;
            var bufCtrl = GetUint32(bufCtrlOffset);

            // Debug: log buffer status
            if (_sofFrameNumber % 500 == 0)
            {
                Debug($"INT_EP[{i.ToString(CultureInfo.InvariantCulture)}]: bufCtrl=0x{Hex(bufCtrl)} available={((bufCtrl & USB_BUF_CTRL_AVAILABLE) != 0 ? "true" : "false")}");
            }

            // Only poll if buffer is available
            if ((bufCtrl & USB_BUF_CTRL_AVAILABLE) == 0)
            {
                continue;
            }

            // For IN endpoints, request data from device
            if (!isOut)
            {
                var epAddr = 0x80 | epNum; // IN endpoint
                var result = _connectedDevice.HandleDataIn(epAddr);

                if (result.Status == USBTransferStatus.Ack && result.Data is { } data)
                {
                    // Write data to the interrupt endpoint buffer
                    var bufferOffset = (int)(epCtrl & 0xffc0);
                    Set(data, bufferOffset);

                    // Update buffer control
                    var newBufCtrl = bufCtrl & ~USB_BUF_CTRL_AVAILABLE;
                    newBufCtrl |= USB_BUF_CTRL_FULL;
                    newBufCtrl =
                        (newBufCtrl & ~USB_BUF_CTRL_LEN_MASK) | ((uint)data.Length & USB_BUF_CTRL_LEN_MASK);
                    SetUint32(bufCtrlOffset, newBufCtrl);

                    // Set buffer status for this interrupt endpoint
                    // Interrupt EPs use bits 2+ in buff_status (bit 0 is epx IN, bit 1 is epx OUT)
                    _buffStatus |= 1u << ((i + 1) * 2);
                    BuffStatusUpdated();
                }
            }
        }
    }

    private void StartHostTransaction()
    {
        if (!_hostMode)
        {
            return;
        }

        var sieCtrl = unchecked((uint)_sieCtrl);
        var devAddr = (int)(_devAddrCtrl & 0x7f);
        var epNum = (int)((_devAddrCtrl >> 16) & 0xf);

        Debug(
            $"Host transaction: dev={devAddr.ToString(CultureInfo.InvariantCulture)} ep={epNum.ToString(CultureInfo.InvariantCulture)} sieCtrl=0x{Hex(_sieCtrl)}");

        if (_connectedDevice is null)
        {
            // No device connected - timeout
            _sieStatus |= SIE_RX_TIMEOUT;
            SieStatusUpdated();
            return;
        }

        // Determine transaction type
        if ((sieCtrl & SIE_CTRL_SEND_SETUP) != 0)
        {
            HandleSetupTransaction(devAddr);
        }
        else if ((sieCtrl & SIE_CTRL_RECEIVE_DATA) != 0)
        {
            HandleInTransaction(devAddr, epNum);
        }
        else if ((sieCtrl & SIE_CTRL_SEND_DATA) != 0)
        {
            HandleOutTransaction(devAddr, epNum);
        }
    }

    private void HandleSetupTransaction(int devAddr)
    {
        // Read setup packet from DPRAM
        var setupPacket = Slice(HOST_SETUP_PACKET, HOST_SETUP_PACKET + 8);
        var setup = UsbDeviceModule.ParseSetupPacket(setupPacket);

        Debug(
            $"SETUP: bmRequestType=0x{Hex(setup.BmRequestType)} bRequest={setup.BRequest.ToString(CultureInfo.InvariantCulture)} " +
            $"wValue=0x{Hex(setup.WValue)} wIndex={setup.WIndex.ToString(CultureInfo.InvariantCulture)} wLength={setup.WLength.ToString(CultureInfo.InvariantCulture)}");

        // Forward to device
        var result = _connectedDevice!.HandleSetupPacket(setupPacket);

        // Handle SET_ADDRESS specially
        if (setup.BRequest == UsbDeviceModule.StandardRequest.SetAddress && setup.Type == 0)
        {
            var newAddr = setup.WValue & 0x7f;
            _connectedDevice!.Address = newAddr;
            _connectedDevice!.OnAddressAssigned?.Invoke(newAddr);
            Debug($"Device address set to {newAddr.ToString(CultureInfo.InvariantCulture)}");
        }

        // Store response data for subsequent IN transaction
        if (setup.Direction == "in" && result.Data is not null)
        {
            _pendingSetupResponse = result.Data;
            _expectingStatusPhase = false;
        }
        else
        {
            _pendingSetupResponse = null;
            // Control OUT transfer - next IN will be status phase (zero-length ACK)
            _expectingStatusPhase = true;
        }

        // Reset data toggle for data phase
        _controlDataPid = 1;

        // SETUP always gets ACK (or STALL if error, but we handle that later)
        _sieStatus |= SIE_ACK_REC;

        // Schedule transaction completion
        _hostTransactionAlarm.Schedule(HostTransactionDelayMicroseconds * 1000);
    }

    private void HandleInTransaction(int devAddr, int epNum)
    {
        var epAddr = 0x80 | epNum;
        USBTransferResult result;

        if (epNum == 0 && _expectingStatusPhase)
        {
            // Control OUT status phase - return zero-length ACK
            result = new USBTransferResult(USBTransferStatus.Ack, []);
            _expectingStatusPhase = false;
            Debug("Control OUT status phase (ZLP)");
        }
        else if (epNum == 0 && _pendingSetupResponse is not null)
        {
            // Control IN - return pending setup response
            result = new USBTransferResult(USBTransferStatus.Ack, _pendingSetupResponse);

            // Get requested length from buffer control
            var bufCtrl = GetUint32(HOST_EPX_BUF_CTRL);
            var maxLen = (int)(bufCtrl & USB_BUF_CTRL_LEN_MASK);

            // Trim data to requested length
            if (result.Data is not null && result.Data.Length > maxLen)
            {
                result.Data = result.Data[..maxLen];
            }

            // Clear pending response if all data sent
            if (result.Data is null || result.Data.Length <= maxLen)
            {
                _pendingSetupResponse = null;
            }
        }
        else
        {
            result = _connectedDevice!.HandleDataIn(epAddr);
        }

        if (result.Status == USBTransferStatus.Ack && result.Data is { } data)
        {
            // Write data to EPX data buffer
            Set(data, HOST_EPX_DATA);

            // Update buffer control with actual length and FULL flag
            var bufCtrl = GetUint32(HOST_EPX_BUF_CTRL);
            bufCtrl &= ~USB_BUF_CTRL_LEN_MASK;
            bufCtrl |= (uint)data.Length & USB_BUF_CTRL_LEN_MASK;
            bufCtrl |= USB_BUF_CTRL_FULL;
            bufCtrl &= ~USB_BUF_CTRL_AVAILABLE;

            // Set DATA1 PID for control transfers
            if (_controlDataPid != 0)
            {
                bufCtrl |= USB_BUF_CTRL_DATA1_PID;
            }
            else
            {
                bufCtrl &= ~USB_BUF_CTRL_DATA1_PID;
            }

            _controlDataPid ^= 1;

            SetUint32(HOST_EPX_BUF_CTRL, bufCtrl);

            // Set buffer status
            _buffStatus |= 1; // Bit 0 for EPX
            BuffStatusUpdated();

            _sieStatus |= SIE_ACK_REC;
        }
        else if (result.Status == USBTransferStatus.Nak)
        {
            _sieStatus |= SIE_NAK_REC;
        }
        else if (result.Status == USBTransferStatus.Stall)
        {
            _sieStatus |= SIE_STALL_REC;
        }

        _hostTransactionAlarm.Schedule(HostTransactionDelayMicroseconds * 1000);
    }

    private void HandleOutTransaction(int devAddr, int epNum)
    {
        var epAddr = epNum; // OUT endpoint

        // Read data from EPX data buffer
        var bufCtrl = GetUint32(HOST_EPX_BUF_CTRL);
        var dataLen = (int)(bufCtrl & USB_BUF_CTRL_LEN_MASK);
        var data = Slice(HOST_EPX_DATA, HOST_EPX_DATA + dataLen);

        USBTransferResult result;
        if (epNum == 0 && dataLen == 0)
        {
            // Zero-length status phase for control transfer
            result = new USBTransferResult(USBTransferStatus.Ack);
        }
        else
        {
            result = _connectedDevice!.HandleDataOut(epAddr, data);
        }

        // Update buffer control
        var newBufCtrl = bufCtrl;
        newBufCtrl &= ~USB_BUF_CTRL_AVAILABLE;

        // Toggle DATA PID
        if (_controlDataPid != 0)
        {
            newBufCtrl |= USB_BUF_CTRL_DATA1_PID;
        }
        else
        {
            newBufCtrl &= ~USB_BUF_CTRL_DATA1_PID;
        }

        _controlDataPid ^= 1;

        SetUint32(HOST_EPX_BUF_CTRL, newBufCtrl);

        if (result.Status == USBTransferStatus.Ack)
        {
            _sieStatus |= SIE_ACK_REC;
            _buffStatus |= 1; // Bit 0 for EPX
            BuffStatusUpdated();
        }
        else if (result.Status == USBTransferStatus.Nak)
        {
            _sieStatus |= SIE_NAK_REC;
        }
        else if (result.Status == USBTransferStatus.Stall)
        {
            _sieStatus |= SIE_STALL_REC;
        }

        _hostTransactionAlarm.Schedule(HostTransactionDelayMicroseconds * 1000);
    }

    private void CompleteHostTransaction()
    {
        // Clear START_TRANS bit
        _sieCtrl = unchecked((int)_sieCtrl & ~(int)SIE_CTRL_START_TRANS);

        // Set transaction complete
        _sieStatus |= SIE_TRANS_COMPLETE;
        SieStatusUpdated();

        Debug("Host transaction complete");
    }

    // ---- the DPRAM, as rp2040js's usbDPRAM (a Uint8Array) and usbDPRAMView (a DataView) read and write it ----------------

    // usbDPRAMView.getUint32(offset, true)
    private uint GetUint32(int offset)
    {
        var dpram = Rp2040.UsbDPRAM;
        if (offset < 0 || offset + 4 > dpram.Length)
        {
            throw new InvalidOperationException("Offset is outside the bounds of the DataView");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(dpram.AsSpan(offset));
    }

    // usbDPRAMView.setUint32(offset, value, true)
    private void SetUint32(int offset, uint value)
    {
        var dpram = Rp2040.UsbDPRAM;
        if (offset < 0 || offset + 4 > dpram.Length)
        {
            throw new InvalidOperationException("Offset is outside the bounds of the DataView");
        }

        BinaryPrimitives.WriteUInt32LittleEndian(dpram.AsSpan(offset), value);
    }

    // usbDPRAM.slice(start, end): a copy, clamped to the array's end
    private byte[] Slice(int start, int end)
    {
        var dpram = Rp2040.UsbDPRAM;
        var from = Math.Min(start, dpram.Length);
        var to = Math.Min(end, dpram.Length);
        return to > from ? dpram.AsSpan(from, to - from).ToArray() : [];
    }

    // usbDPRAM.set(source, offset): a RangeError when the source would run past the end
    private void Set(ReadOnlySpan<byte> source, int offset)
    {
        var dpram = Rp2040.UsbDPRAM;
        if ((long)offset + source.Length > dpram.Length)
        {
            throw new InvalidOperationException("offset is out of bounds");
        }

        source.CopyTo(dpram.AsSpan(offset));
    }

    private sealed class USBEndpointAlarm(IAlarm alarm)
    {
        public List<byte[]> Buffers { get; set; } = [];

        public IAlarm Alarm { get; } = alarm;

        public void Schedule(byte[] buffer, double delayNanos)
        {
            Buffers.Add(buffer);
            Alarm.Schedule(delayNanos);
        }
    }
}
