using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32c5;

/// <summary>
/// The ESP32-C5's I2C controller (TRM chapter 27; registers by the SVD, behaviour as ESP-IDF's i2c_ll.h drives it) as a
/// controller (master) at 0x6000_4000, driving an <see cref="I2cBus"/> and its devices. A list of up to 8 commands in
/// COMD0-7 runs when CTR's TRANS_START is written (CONF_UPGATE and TRANS_START read 0 again at once): RESTART (a start,
/// or a repeated start), WRITE (n bytes from the send FIFO, the first after a RESTART being the address byte, whose
/// device answers or does not: NACK when the command checks the acknowledgement), READ (n bytes into the receive FIFO),
/// STOP, END (the controller waits there, the clock held low, for the next list). The list runs against the bus when it
/// starts and its time is the bytes' (nine clocks each, the clock from the crystal over the divider of
/// PCR_I2C_SCLK_CONF, and SCL_LOW_PERIOD, SCL_HIGH_PERIOD): INT_RAW shows its end (TRANS_COMPLETE after a STOP, END_DETECT
/// after an END), a refused address or byte (NACK: the list stops there and the controller sends a STOP itself, the TRM's
/// "the master will generate an I2C_NACK_INT interrupt and a STOP condition"; SR's BUS_BUSY until that STOP is done), or a
/// device that holds the clock low (the TIME_OUT of the TO register's 2^n source clocks, no end). A command the controller
/// does not have (an op_code other than 1, 2, 3, 4 and 6), or a list of 8 without a STOP or an END ("there must be a STOP
/// or an END command in the eight command registers"), never ends: no TRANS_COMPLETE, the controller busy, and a line
/// that says why. The registers the TRM's 27.4.5 lists as synchronized into the controller's clock domain (CTR's
/// MS_MODE among them, TO, SCL_LOW_PERIOD, SCL_HIGH_PERIOD, ...) take effect only with CONF_UPGATE: until then the
/// controller works with what it took before (after reset: not a master, and TRANS_START runs nothing). FSM_RST resets
/// the state machine (and stops a transfer on the bus), as the controller's reset does; either, while a list is still on
/// the bus, prints a line (the bus left without its STOP). A FIFO's reset empties it. The ESP32-S3's I2C0 and I2C1 are
/// the same controller (their SVD's registers at the same offsets, with the same fields), their clock in their own
/// CLK_CONF (0x54: SCLK_DIV_NUM, SCLK_SEL) where the C5's is in PCR: <paramref name="sourceHertz"/> is given CLK_CONF and
/// says the clock the controller counts.
/// </summary>
internal sealed class Esp32c5I2c(SimulatedChip chip, I2cBus bus, Func<uint, double> sourceHertz)
{
    private const uint SclLow = 0x00, Ctr = 0x04, Sr = 0x08, To = 0x0C, FifoConf = 0x18, Data = 0x1C, IntRaw = 0x20,
        IntClr = 0x24, IntEna = 0x28, IntStatus = 0x2C, SclHigh = 0x38, ClkConf = 0x54, Comd0 = 0x58;
    private const uint TransStart = 1 << 5, FsmRst = 1 << 10, ConfUpgate = 1 << 11, RxReset = 1 << 12, TxReset = 1 << 13,
        MsMode = 1 << 4;
    private const uint EndDetect = 1 << 3, TransComplete = 1 << 7, TimeOut = 1 << 8, Nack = 1 << 10, FifoUnderflow = 1 << 6;
    private const int FifoSize = 32;

    // the registers of the TRM's table 27.4-1 (synchronized with CONF_UPGATE) that the model uses
    private static readonly uint[] Synchronized = [SclLow, Ctr, To, SclHigh];

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Dictionary<uint, uint> _taken = [];
    private readonly Queue<byte> _send = new();
    private readonly Queue<byte> _receive = new();
    private uint _raw;
    private uint _pending;
    private long _doneAt;
    private uint _late;
    private long _lateAt;
    private bool _needAddress = true;
    private bool _open;
    private bool _stuck;

    /// <summary>The bus the controller drives: I2C0.</summary>
    public I2cBus Bus { get; } = bus;

    /// <summary>
    /// The clock of the C5's controller from PCR_I2C_SCLK_CONF (<paramref name="configuration"/>): the crystal (or RC_FAST,
    /// SCLK_SEL bit 20) over the divider (bits 12-19) plus 1.
    /// </summary>
    public static double PcrSourceHertz(uint configuration) =>
        (double)((configuration & (1u << 20)) != 0 ? Esp32c5Map.RcFastHz : Esp32c5Map.XtalHz) / (((configuration >> 12) & 0xFF) + 1);

    /// <summary>The controller's reset (the S3's SYSTEM_PERIP_RST_EN0 bit): its registers and FIFOs as after start-up.</summary>
    public void Reset()
    {
        ResetStateMachine("reset");
        _registers.Clear();
        _taken.Clear();
        _send.Clear();
        _receive.Clear();
        _raw = 0;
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
                return ((uint)_receive.Count << 8) | ((uint)_send.Count << 18) | (Busy ? 1u << 4 : 0u);
            case Ctr:
                return _registers.GetValueOrDefault(Ctr) & ~(TransStart | ConfUpgate | FsmRst);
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
                _registers[offset] = value & ~(TransStart | ConfUpgate | FsmRst);
                if ((value & ConfUpgate) != 0)
                {
                    foreach (var register in Synchronized)
                    {
                        _taken[register] = _registers.GetValueOrDefault(register);
                    }
                }

                if ((value & FsmRst) != 0)
                {
                    ResetStateMachine("FSM_RST");
                }

                if ((value & TransStart) != 0)
                {
                    Start();
                }

                return;
            case >= Comd0 and < Comd0 + 4 * 8:
                _registers[offset] = value & 0x3FFF; // the command's done bit is not modelled
                return;
            default:
                _registers[offset] = value;
                return;
        }
    }

    /// <summary>What the controller's time brings: the end of the list that ran (and, before it, a NACK's interrupt).</summary>
    private void Settle()
    {
        if (_late != 0 && chip.Ticks >= _lateAt)
        {
            _raw |= _late;
            _late = 0;
        }

        if (_pending != 0 && chip.Ticks >= _doneAt)
        {
            _raw |= _pending;
            _pending = 0;
        }
    }

    /// <summary>SR's BUS_BUSY: a list is still on the bus, or the controller holds it between lists (after an END).</summary>
    private bool Busy => _open || chip.Ticks < _doneAt;

    /// <summary>The state machine resets: a transfer on the bus ends, the list in progress is forgotten.</summary>
    private void ResetStateMachine(string how)
    {
        if (chip.Ticks < _doneAt)
        {
            chip.Print($"{Bus.Name} {how} while a list was still on the bus: it ends there, without its STOP");
        }

        if (_open)
        {
            Bus.Stop();
            _open = false;
        }

        _pending = 0;
        _late = 0;
        _doneAt = 0;
        _needAddress = true;
    }

    /// <summary>The controller's clock in hertz: the source over the divider (the C5's PCR_I2C_SCLK_CONF, the S3's CLK_CONF).</summary>
    private double SourceHertz => sourceHertz(_registers.GetValueOrDefault(ClkConf, 0x0020_0000u));

    /// <summary>A synchronized register as the controller took it with CONF_UPGATE.</summary>
    private uint Taken(uint offset) => _taken.GetValueOrDefault(offset);

    private void Start()
    {
        if ((Taken(Ctr) & MsMode) == 0)
        {
            chip.Print($"{Bus.Name} TRANS_START while not a master: CTR's MS_MODE, which the controller takes with " +
                "CONF_UPGATE, is 0, so no command runs");
            return;
        }

        var source = SourceHertz;
        var cycles = (Taken(SclLow) & 0x1FF) + 1u + (Taken(SclHigh) & 0x1FF) + ((Taken(SclHigh) >> 9) & 0x7F);
        var hertz = (int)Math.Round(source / cycles);
        var bitTicks = cycles * SimulatedChip.TicksPerSecond / source;
        double clocks = 0;
        uint events = 0;
        var nack = false;
        for (uint index = 0; index < 8 && events == 0 && !nack; index++)
        {
            var command = _registers.GetValueOrDefault(Comd0 + 4 * index);
            var count = (int)(command & 0xFF);
            var checkAcknowledge = (command & 0x100) != 0;
            switch ((command >> 11) & 7)
            {
                case 6: // RESTART
                    _needAddress = true;
                    clocks += 1;
                    break;
                case 1: // WRITE
                    events = Write(count, checkAcknowledge, hertz, ref clocks, source, bitTicks);
                    if (events == Nack)
                    {
                        // the NACK's interrupt now, then the STOP the controller sends itself
                        nack = true;
                        _late = Nack;
                        _lateAt = chip.Ticks + (long)(clocks * bitTicks);
                        Bus.Stop();
                        _open = false;
                        _needAddress = true;
                        clocks += 1;
                        events = 0;
                    }

                    break;
                case 3: // READ
                    for (var i = 0; i < count; i++)
                    {
                        _receive.Enqueue(_open ? Bus.Read() : (byte)0xFF);
                        clocks += 1;
                    }

                    break;
                case 2: // STOP
                    if (_open)
                    {
                        Bus.Stop();
                        _open = false;
                    }

                    _needAddress = true;
                    clocks += 1;
                    events = TransComplete;
                    break;
                case 4: // END
                    events = EndDetect;
                    break;
                default:
                    chip.Print($"{Bus.Name} command {index} has op_code {(command >> 11) & 7}, which the controller does " +
                        "not have: the list never ends");
                    _doneAt = long.MaxValue;
                    return;
            }
        }

        if (events == 0 && !nack && !_stuck)
        {
            chip.Print($"{Bus.Name} a list of 8 commands without a STOP or an END: it never ends");
            _doneAt = long.MaxValue;
            return;
        }

        // the list ends once its clocks have passed (a byte is nine), or, for a device that holds the clock, at the time-out
        if (_stuck)
        {
            _stuck = false;
            _doneAt = chip.Ticks + (long)(Math.Pow(2, Taken(To) & 0x1F) * SimulatedChip.TicksPerSecond / source);
            _pending |= TimeOut;
            return;
        }

        _doneAt = chip.Ticks + (long)(clocks * bitTicks);
        _pending |= events;
    }

    /// <summary>A WRITE command: <paramref name="count"/> bytes from the send FIFO; the events that end the list, or 0 to go on.</summary>
    private uint Write(int count, bool checkAcknowledge, int hertz, ref double clocks, double source, double bitTicks)
    {
        for (var i = 0; i < count; i++)
        {
            if (_send.Count == 0)
            {
                clocks += 1;
                return FifoUnderflow;
            }

            var value = _send.Dequeue();
            clocks += 9;
            if (_needAddress)
            {
                _needAddress = false;
                var answered = Bus.Connect(value >> 1, (value & 1) != 0, hertz);
                _open = true;
                if (answered is null)
                {
                    // a device holding the clock low: the controller's time-out, 2^TO source clocks, ends nothing
                    _stuck = true;
                    return TimeOut;
                }

                if (answered == false)
                {
                    return Nack; // the list stops at the address nothing answered
                }
            }
            else if (!Bus.Write(value) && checkAcknowledge)
            {
                return Nack;
            }
        }

        return 0;
    }
}
