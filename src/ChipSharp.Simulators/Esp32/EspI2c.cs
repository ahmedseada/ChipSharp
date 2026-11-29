using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// An ESP32 I2C controller (I2C0 at 0x3FF5_3000, I2C1 at 0x3FF6_7000; TRM v5, chapter 21; registers by the SVD) as a
/// controller (master), driving an <see cref="I2cBus"/> and its devices. A list of up to 16 commands in COMD0-15 runs when
/// CTR's TRANS_START is written (it reads 0 again at once), with the ESP32's op_codes (21.3.4): RSTART (0: a start, or a
/// repeated start), WRITE (1: n bytes from the TX FIFO, the first after RSTART the address byte, whose device answers or
/// not; with ack_en a byte not acknowledged as ack_exp says raises ACK_ERR and the controller stops the list there, the bus
/// still taken: 21.3.5), READ (2: n bytes into the RX FIFO), STOP (3: the stop, TRANS_COMPLETE), END (4: END_DETECT, the
/// bus held for the next list). A command run reads with its done bit (31) set. The FIFOs hold 32 bytes each: DATA (0x1C)
/// takes a byte into the TX FIFO when written, through its DPORT or its AHB address (the chip maps both here), and gives
/// the RX FIFO's next one when read; FIFO_CONF's TX_FIFO_RST and RX_FIFO_RST empty them. SR has BUS_BUSY (a transfer holds
/// the bus: from its start to its stop, also across an END and after a refused byte), RXFIFO_CNT and TXFIFO_CNT. The list
/// takes the time of its clocks (nine a byte), SCL's period being the APB's SCL_LOW_PERIOD + 1 plus SCL_HIGH_PERIOD + 7
/// cycles, or + 8 with the SCL filter on and a threshold up to 2, + 6 + the threshold above (Table 21.3-1); INT_RAW shows
/// how it ended once that time has passed. A device that holds the clock low ends the list with TIME_OUT after the TO
/// register's APB cycles (20 bits), nothing else. The controller drives the bus only while both its SCL and SDA output
/// signals reach a pin through the GPIO matrix and its input signals read them back (<see cref="PinsConnected"/>):
/// otherwise every address goes unanswered. DPORT's reset of the controller (<see cref="Reset"/>) ends a transfer on the
/// bus and empties everything.
/// </summary>
internal sealed class EspI2c(SimulatedChip chip, I2cBus bus, Func<long> apbHertz)
{
    private const uint SclLow = 0x00, Ctr = 0x04, Sr = 0x08, To = 0x0C, FifoConf = 0x18, Data = 0x1C, IntRaw = 0x20,
        IntClr = 0x24, IntEna = 0x28, IntStatus = 0x2C, SclHigh = 0x38, SclFilter = 0x50, Comd0 = 0x58;
    private const uint TransStart = 1 << 5, RxReset = 1 << 12, TxReset = 1 << 13, Done = 1u << 31;
    private const uint EndDetect = 1 << 3, ArbitrationLost = 1 << 5, TransComplete = 1 << 7, TimeOut = 1 << 8, AckErr = 1 << 10;
    private const int FifoSize = 32, Commands = 16;

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Queue<byte> _send = new();
    private readonly Queue<byte> _receive = new();
    private uint _raw;
    private uint _pending;
    private long _doneAt;
    private bool _needAddress = true;
    private bool _open;
    private bool _busy;
    private bool _stuck;

    /// <summary>The bus the controller drives.</summary>
    public I2cBus Bus { get; } = bus;

    /// <summary>Whether SCL and SDA reach pins through the GPIO matrix, both ways.</summary>
    public Func<bool> PinsConnected { get; set; } = () => true;

    /// <summary>The controller's reset: a transfer on the bus ends, and the registers and FIFOs are as after start-up.</summary>
    public void Reset()
    {
        if (_open)
        {
            Bus.Stop();
            _open = false;
        }

        _registers.Clear();
        _send.Clear();
        _receive.Clear();
        _raw = 0;
        _pending = 0;
        _needAddress = true;
        _busy = false;
        _stuck = false;
    }

    public uint Read(uint offset)
    {
        Settle();
        switch (offset)
        {
            case Data:
                return _receive.Count > 0 ? _receive.Dequeue() : 0u;
            case IntRaw:
                return _raw;
            case IntStatus:
                return _raw & _registers.GetValueOrDefault(IntEna);
            case Sr:
                return ((uint)_receive.Count << 8) | ((uint)_send.Count << 18) | (_busy || chip.Ticks < _doneAt ? 1u << 4 : 0u);
            case Ctr:
                return _registers.GetValueOrDefault(Ctr, 0x3u) & ~TransStart;
            case FifoConf:
                return _registers.GetValueOrDefault(FifoConf, 0x0155_408Bu);
            default:
                return _registers.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        Settle();
        switch (offset)
        {
            case Data:
                if (_send.Count < FifoSize)
                {
                    _send.Enqueue((byte)value);
                }

                return;
            case IntClr:
                _raw &= ~value;
                return;
            case FifoConf:
                if ((value & TxReset) != 0)
                {
                    _send.Clear();
                }

                if ((value & RxReset) != 0)
                {
                    _receive.Clear();
                }

                _registers[offset] = value;
                return;
            case Ctr:
                _registers[offset] = value & ~TransStart;
                if ((value & TransStart) != 0)
                {
                    Start();
                }

                return;
            case >= Comd0 and < Comd0 + 4 * Commands:
                _registers[offset] = value & 0x3FFF;
                return;
            default:
                _registers[offset] = value;
                return;
        }
    }

    /// <summary>What the controller's time brings: the end of the list that ran.</summary>
    private void Settle()
    {
        if (_pending != 0 && chip.Ticks >= _doneAt)
        {
            _raw |= _pending;
            _pending = 0;
        }
    }

    /// <summary>The APB cycles of one SCL period (Table 21.3-1).</summary>
    private uint PeriodCycles
    {
        get
        {
            var filter = _registers.GetValueOrDefault(SclFilter);
            var threshold = filter & 7;
            var extra = (filter & 8) == 0 ? 7u : threshold <= 2 ? 8u : 6u + threshold;
            return (_registers.GetValueOrDefault(SclLow) & 0x3FFF) + 1u + (_registers.GetValueOrDefault(SclHigh) & 0x3FFF) + extra;
        }
    }

    private void Start()
    {
        double apb = apbHertz();
        var cycles = Math.Max(PeriodCycles, 2u);
        var hertz = (int)Math.Round(apb / cycles);
        var bitTicks = cycles * SimulatedChip.TicksPerSecond / apb;
        double clocks = 0;
        uint events = 0;
        for (uint index = 0; index < Commands && events == 0; index++)
        {
            var register = Comd0 + 4 * index;
            var command = _registers.GetValueOrDefault(register);
            _registers[register] = command | Done;
            var count = (int)(command & 0xFF);
            var ackCheck = (command & 0x100) != 0;
            var ackExpected = (command & 0x200) != 0;
            switch ((command >> 11) & 7)
            {
                case 0: // RSTART
                    _needAddress = true;
                    _busy = true;
                    clocks += 1;
                    break;
                case 1: // WRITE
                    events = Write(count, ackCheck, ackExpected, hertz, ref clocks);
                    break;
                case 2: // READ
                    for (var i = 0; i < count; i++)
                    {
                        var value = _open ? Bus.Read() : (byte)0xFF;
                        if (_receive.Count < FifoSize)
                        {
                            _receive.Enqueue(value);
                        }

                        clocks += 9;
                    }

                    break;
                case 3: // STOP
                    if (_open)
                    {
                        Bus.Stop();
                        _open = false;
                    }

                    _needAddress = true;
                    _busy = false;
                    clocks += 1;
                    events = TransComplete;
                    break;
                case 4: // END
                    events = EndDetect;
                    break;
                default:
                    events = ArbitrationLost; // not a command of the ESP32's: as the bus gone wrong
                    break;
            }
        }

        // a device holding the clock: the time-out, TO's APB cycles, and nothing else
        if (_stuck)
        {
            _stuck = false;
            _doneAt = chip.Ticks + (long)Math.Ceiling((_registers.GetValueOrDefault(To) & 0xF_FFFF) * SimulatedChip.TicksPerSecond / apb);
            _pending |= TimeOut;
            return;
        }

        _doneAt = chip.Ticks + (long)Math.Ceiling(clocks * bitTicks);
        _pending |= events;
    }

    /// <summary>A WRITE command: <paramref name="count"/> bytes from the TX FIFO; the events that end the list, or 0 to go on.</summary>
    private uint Write(int count, bool ackCheck, bool ackExpected, int hertz, ref double clocks)
    {
        for (var i = 0; i < count; i++)
        {
            var value = _send.Count > 0 ? _send.Dequeue() : (byte)0;
            clocks += 9;
            bool acknowledged;
            if (_needAddress)
            {
                _needAddress = false;
                if (!PinsConnected())
                {
                    acknowledged = false;
                }
                else
                {
                    var answered = Bus.Connect(value >> 1, (value & 1) != 0, hertz);
                    _open = true;
                    if (answered is null)
                    {
                        _stuck = true;
                        return TimeOut;
                    }

                    acknowledged = answered.Value;
                }
            }
            else
            {
                acknowledged = _open && Bus.Write(value);
            }

            // ack_exp 0 expects the device's ACK (SDA low); a NACK reads as 1
            if (ackCheck && acknowledged == ackExpected)
            {
                return AckErr;
            }
        }

        return 0;
    }
}
