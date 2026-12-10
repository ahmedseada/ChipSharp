namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// The USB Serial/JTAG controller's serial port (TRM v1.1, chapter USB Serial/JTAG Controller; the SVD's USB_DEVICE),
/// the console the devkit's USB port shows, with a host that has the port open: EP1 (a write adds a byte to the 64-byte
/// IN FIFO, a read takes one from the OUT FIFO), EP1_CONF (WR_DONE sends what the IN FIFO holds; SERIAL_IN_EP_DATA_FREE
/// while it has room; SERIAL_OUT_EP_DATA_AVAIL while the OUT FIFO has bytes) and the interrupts (INT_RAW, INT_ST,
/// INT_ENA, INT_CLR) SERIAL_IN_EMPTY (the IN FIFO was taken by the host) and SERIAL_OUT_RECV_PKT (bytes came from the
/// host); INT_ST is the interrupt source USB_SERIAL_JTAG (54). The host takes a packet (what WR_DONE sent, or 64 bytes
/// once the FIFO is full) <see cref="PacketTicks"/> after it is ready: the FIFO has no room until then. WR_DONE with the
/// FIFO empty and free sends a zero-length packet; while a packet waits for the host it does nothing (ESP-IDF's
/// usb_serial_jtag_ll_txfifo_flush: "When fifo is full (with 64 byte), HW will flush the buffer automatically, if this
/// function is called directly after, this effectively turns into a no-op"). The host is a CDC-ACM driver: a packet of
/// the endpoint's full size (64 bytes) does not end a transfer, so the host keeps its bytes from the program reading the
/// port until a shorter packet (a zero-length one too) ends it (usb_serial_jtag_ll.h: "a 64-byte packet will be
/// interpreted as a not-complete USB transaction"), and only then are they printed ("USB: Hello"). Bytes the program
/// never sends (no WR_DONE, the FIFO not full), and full packets no shorter one followed, are not printed, as the program
/// at the PC would not see them. --send's bytes for the port (USB=...) come a microsecond apart and wait at the host while
/// the OUT FIFO (64 bytes) is full: USB loses none. The PHY runs on the PLL's 48 MHz (TRM 37.2): while
/// <paramref name="phyClocked"/> says the PLL is down (<see cref="Esp32c5Chip.PllRunning"/>) the host takes no packet
/// and sends no byte ("If this PLL is disabled, the USB communication will cease to function", 37.5), until it runs again.
/// The host's USB sends a start of frame every millisecond (<see cref="FrameTicks"/>) while the PHY is clocked: INT_RAW's
/// SOF bit is set by the first frame after INT_CLR cleared it (a raw bit only: no interrupt is taken on it here), which is
/// how a program tells that a PC is there (ChipSharp.Hardware.ConsolePort). The ESP32-S3's USB Serial/JTAG controller is
/// the same IP: <paramref name="date"/> is what its DATE register reads.
/// </summary>
internal sealed class Esp32c5UsbSerialJtag(SimulatedChip chip, Func<bool> phyClocked, uint date = 0x0231_1240) : ISerialInput
{
    private const int FifoSize = 64;
    private const uint Sof = 1 << 1, OutReceived = 1 << 2, InEmpty = 1 << 3;

    /// <summary>How long the host takes to fetch a packet: 50 microseconds.</summary>
    public const long PacketTicks = SimulatedChip.TicksPerSecond / 20_000;

    /// <summary>How often the host sends a start of frame: every millisecond, a full-speed bus's frame.</summary>
    public const long FrameTicks = SimulatedChip.TicksPerSecond / 1_000;

    private readonly List<byte> _in = [];
    private readonly List<byte> _transfer = [];
    private readonly Queue<byte> _out = new();
    private readonly Queue<byte> _host = new();
    private readonly Dictionary<uint, uint> _other = [];
    private bool _ready;               // a packet waits for the host
    private long _sendAt = long.MaxValue; // when the host takes it (long.MaxValue while the PHY has no clock)
    private uint _raw = InEmpty;
    private uint _enable;
    private long _sofCleared = -FrameTicks; // when INT_CLR last cleared SOF (none yet): a frame since sets it again

    public string Name => "USB";

    /// <summary>The bytes a microsecond apart: what 10 bits a byte at 10 MBd gives --send's schedule.</summary>
    public int BaudRate => 10_000_000;

    public SerialMonitor Output { get; } = new(chip, "USB");

    /// <summary>Called when a byte arrived from the host.</summary>
    public Action? Changed { get; set; }

    /// <summary>The interrupt source USB_SERIAL_JTAG: INT_ST.</summary>
    public bool InterruptPending => (_raw & _enable) != 0;

    public bool ReceiveInterrupts => (_enable & OutReceived) != 0;

    /// <summary>The tick the host takes the IN FIFO's packet, or long.MaxValue.</summary>
    public long NextEvent => _sendAt;

    private bool InFree => !_ready && _in.Count < FifoSize;

    /// <summary>The PLL went down or came back: the host stops or goes on taking packets and sending bytes.</summary>
    public void PhyClockChanged()
    {
        if (!phyClocked())
        {
            _sendAt = long.MaxValue;
            return;
        }

        if (_ready && _sendAt == long.MaxValue)
        {
            _sendAt = chip.Ticks + PacketTicks;
        }

        Fill();
    }

    public void Receive(byte value)
    {
        _host.Enqueue(value);
        Fill();
        Changed?.Invoke();
    }

    public void Advance()
    {
        if (!_ready || _sendAt > chip.Ticks)
        {
            return;
        }

        // the packet is the host's; a short one ends the transfer, which the program at the PC then reads
        _transfer.AddRange(_in);
        if (_in.Count < FifoSize)
        {
            foreach (var b in _transfer)
            {
                Output.Write(b);
            }

            _transfer.Clear();
        }

        _in.Clear();
        _ready = false;
        _sendAt = long.MaxValue;
        _raw |= InEmpty;
    }

    public uint Read(uint offset)
    {
        switch (offset)
        {
            case 0x00:
                var value = _out.Count > 0 ? _out.Dequeue() : 0u;
                Fill();
                return value;
            case 0x04:
                return (InFree ? 2u : 0) | (_out.Count > 0 ? 4u : 0);
            case 0x08:
                return _raw | (FrameSinceClear ? Sof : 0);
            case 0x0C:
                return _raw & _enable;
            case 0x10:
                return _enable;
            case 0x18:
                return _other.GetValueOrDefault(offset, 0x4200u);
            case 0x80:
                return date;
            default:
                return _other.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case 0x00:
                if (InFree)
                {
                    _in.Add((byte)value);
                    if (_in.Count == FifoSize)
                    {
                        Send();
                    }
                }

                break;
            case 0x04:
                // WR_DONE: what the FIFO holds is a packet, a zero-length one when it holds nothing
                if ((value & 1) != 0 && !_ready)
                {
                    Send();
                }

                break;
            case 0x08:
                _raw = value & 0xFFFF & ~Sof;
                break;
            case 0x10:
                _enable = value & 0xFFFF;
                break;
            case 0x14:
                _raw &= ~value;
                if ((value & Sof) != 0)
                {
                    _sofCleared = chip.Ticks;
                }

                break;
            default:
                _other[offset] = value;
                break;
        }
    }

    /// <summary>A start of frame has come since INT_CLR last cleared SOF: a frame boundary after it, the PHY clocked.</summary>
    private bool FrameSinceClear => phyClocked() && chip.Ticks / FrameTicks > _sofCleared / FrameTicks;

    private void Send()
    {
        _ready = true;
        _sendAt = phyClocked() ? chip.Ticks + PacketTicks : long.MaxValue;
        _raw &= ~InEmpty;
    }

    /// <summary>The host's bytes go into the OUT FIFO while it has room.</summary>
    private void Fill()
    {
        if (!phyClocked())
        {
            return;
        }

        var any = false;
        while (_host.Count > 0 && _out.Count < FifoSize)
        {
            _out.Enqueue(_host.Dequeue());
            any = true;
        }

        if (any)
        {
            _raw |= OutReceived;
        }
    }
}
