using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Ch32v003;

/// <summary>
/// I2C1 of the CH32V003 (RM V1.6, chapter 14: ST's STM32F1 and STM8 controller under WCH's names) as the bus's controller,
/// driving an <see cref="I2cBus"/> and its devices, its registers 32-bit words with 16 bits each: CTLR1 (PE; START, STOP,
/// ACK, POS, SWRST), CTLR2 (FREQ; ITERREN, ITEVTEN, ITBUFEN: the interrupts I2C1_EV, 30, and I2C1_ER, 31), OADDR1 and
/// OADDR2 (kept), DATAR, STAR1 (SB, ADDR, BTF, RxNE, TxE; AF, rc_w0), STAR2 (MSL, BUSY, TRA) and CKCFGR (the clock: PCLK1,
/// which is HCLK, over 2 * CCR in standard mode, 3 * CCR in fast mode (F/S), 25 * CCR with DUTY). Each step takes its
/// bits' time at the bus's clock: a start a bit, the address and each byte nine (eight and the acknowledgement).
/// <para>
/// As the STM32F1's sequences have it: START makes a start (or a repeated start) and sets SB; DATAR written then is the
/// address, which the device answers (ADDR, and TRA for a write) or does not (AF); reading STAR2 after STAR1 clears ADDR.
/// As transmitter each byte written to DATAR goes out once the one before has (TxE again at once), the device takes it
/// or refuses it (AF), and BTF is set when the last is out and DATAR empty. As receiver the controller takes bytes one
/// after the other from ADDR's clearing on, each acknowledged when ACK is set as it ends (with POS, when ACK was set as
/// the one before ended), and stops taking them after one it did not acknowledge; a byte that comes while DATAR is full
/// waits behind it (BTF, the clock held low) until DATAR is read. STOP makes the stop after the byte going on, or at once.
/// A device that holds the clock low never ends its step; SWRST resets the controller, the bus free.
/// </para>
/// <para>
/// The bus's pins: SCL on PC2 and SDA on PC1 (AFIO's remaps are not modeled: the chip stops the run when a program sets
/// one). While either is not an alternate-function output (CFGLR's MODE not 00, CNF 1x), the devices see nothing of the
/// controller's: no address is answered, as with the pins left as inputs on the chip (and that is printed, once).
/// </para>
/// </summary>
internal sealed class Ch32v003I2c(SimulatedChip chip, I2cBus bus, Func<long> pclk)
{
    private const uint Pe = 1, Start = 1 << 8, StopBit = 1 << 9, Ack = 1 << 10, Pos = 1 << 11, Swrst = 1 << 15;
    private const uint Sb = 1, Addr = 2, Btf = 4, Rxne = 0x40, Txe = 0x80, Af = 0x400;
    private const uint Msl = 1, Busy = 2, Tra = 4;
    private const uint ItErrEn = 1 << 8, ItEvtEn = 1 << 9, ItBufEn = 1 << 10;

    private enum Step
    {
        None,
        Start,
        Address,
        Transmit,
        Receive,
        Stop,
        Stuck,
    }

    private uint _ctlr1;
    private uint _ctlr2;
    private uint _oaddr1;
    private uint _oaddr2;
    private uint _ckcfgr;
    private uint _star1;
    private uint _star2;
    private Step _step;
    private long _end = long.MaxValue;
    private byte _shifting;
    private byte? _pending;
    private byte _data;
    private byte? _held;
    private bool _heldAcknowledged;
    private bool _receiving;
    private bool _latchedAck;
    private bool _stopAsked;
    private bool _toldPins;

    /// <summary>The bus the controller drives: I2C0.</summary>
    public I2cBus Bus { get; } = bus;

    /// <summary>Whether SCL and SDA are alternate-function outputs: the controller reaches the bus's devices.</summary>
    public Func<bool> PinsConnected { get; set; } = () => true;

    /// <summary>Called when an interrupt line or the next event may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>The tick the step going on ends, or long.MaxValue.</summary>
    public long NextEvent => _step is Step.None or Step.Stuck ? long.MaxValue : _end;

    /// <summary>I2C1_EV: SB, ADDR, BTF with ITEVTEN, TxE and RxNE with ITBUFEN too.</summary>
    public bool EventPending => (_ctlr2 & ItEvtEn) != 0 &&
        ((_star1 & (Sb | Addr | Btf)) != 0 || ((_ctlr2 & ItBufEn) != 0 && (_star1 & (Txe | Rxne)) != 0));

    /// <summary>I2C1_ER: AF with ITERREN.</summary>
    public bool ErrorPending => (_ctlr2 & ItErrEn) != 0 && (_star1 & Af) != 0;

    public uint Read(uint offset)
    {
        Advance();
        switch (offset)
        {
            case 0x00:
                return _ctlr1;
            case 0x04:
                return _ctlr2;
            case 0x08:
                return _oaddr1;
            case 0x0C:
                return _oaddr2;
            case 0x10:
                return ReadData();
            case 0x14:
                return _star1;
            case 0x18:
                var star2 = _star2;
                if ((_star1 & Addr) != 0)
                {
                    AddressCleared(); // STAR1 read, then STAR2: ADDR clears
                }

                return star2;
            case 0x1C:
                return _ckcfgr;
            default:
                return 0;
        }
    }

    public void Write(uint offset, uint value)
    {
        Advance();
        value &= 0xFFFF;
        switch (offset)
        {
            case 0x00:
                WriteControl(value);
                break;
            case 0x04:
                _ctlr2 = value & 0x1F3F;
                break;
            case 0x08:
                _oaddr1 = value & 0xC3FF;
                break;
            case 0x0C:
                _oaddr2 = value & 0xFF;
                break;
            case 0x10:
                WriteData((byte)value);
                break;
            case 0x14:
                _star1 &= value | ~0xDF00u; // the error flags: rc_w0
                break;
            case 0x1C:
                _ckcfgr = value & 0xCFFF;
                break;
        }

        Changed?.Invoke();
    }

    /// <summary>Its registers to their reset values (RCC_APB1PRSTR's I2C1RST).</summary>
    public void Reset()
    {
        if ((_star2 & Msl) != 0)
        {
            Bus.Stop();
        }

        (_ctlr1, _ctlr2, _oaddr1, _oaddr2, _ckcfgr) = (0, 0, 0, 0, 0);
        Idle();
        Changed?.Invoke();
    }

    /// <summary>Lets the step going on end when it is due (each step after the one before, at its own tick).</summary>
    public void Advance()
    {
        while (_step is not (Step.None or Step.Stuck) && _end <= chip.Ticks)
        {
            var now = chip.Ticks;
            var end = _end;
            chip.SetTime(end); // when the step ended, for what the bus prints
            var done = _step;
            _step = Step.None;
            _end = long.MaxValue;
            Complete(done, end);
            chip.SetTime(now);
            Changed?.Invoke();
        }
    }

    /// <summary>The bus's clock as CKCFGR gives it, in hertz.</summary>
    private int Hertz => (int)Math.Round((double)pclk() / PeriodClocks);

    /// <summary>PCLK1 cycles a bit takes.</summary>
    private long PeriodClocks
    {
        get
        {
            var ccr = Math.Max(_ckcfgr & 0xFFF, 1);
            return (_ckcfgr & 0x8000) == 0 ? 2L * ccr : (_ckcfgr & 0x4000) != 0 ? 25L * ccr : 3L * ccr;
        }
    }

    private bool Enabled => (_ctlr1 & Pe) != 0;

    private void Begin(Step step, int bits, long from)
    {
        _step = step;
        _end = from + Math.Max(1, (long)Math.Round(bits * PeriodClocks * (double)SimulatedChip.TicksPerSecond / pclk()));
        Changed?.Invoke();
    }

    private void WriteControl(uint value)
    {
        if ((value & Swrst) != 0)
        {
            // the controller starts again: what it was doing ends, and the bus is free
            if ((_star2 & Msl) != 0)
            {
                Bus.Stop();
            }

            _ctlr1 = Swrst;
            Idle();
            return;
        }

        var before = _ctlr1;
        _ctlr1 = value & 0x3FFB;
        if (!Enabled)
        {
            _ctlr1 &= ~(Start | StopBit);
            if ((before & Pe) != 0)
            {
                Idle();
            }

            return;
        }

        if ((value & Start) != 0 && (before & Start) == 0 && _step is Step.None)
        {
            Begin(Step.Start, 1, chip.Ticks);
        }

        if ((value & StopBit) != 0 && (before & StopBit) == 0)
        {
            _stopAsked = true;
            if (_step is Step.None)
            {
                Begin(Step.Stop, 1, chip.Ticks);
            }
        }
    }

    private void WriteData(byte value)
    {
        if (!Enabled)
        {
            return;
        }

        if ((_star1 & Sb) != 0)
        {
            // the address and the direction, after SB: SB clears
            _star1 &= ~Sb;
            _shifting = value;
            Begin(Step.Address, 9, chip.Ticks);
            return;
        }

        if ((_star2 & (Msl | Tra)) != (Msl | Tra))
        {
            _data = value;
            return;
        }

        _star1 &= ~Btf;
        if (_step is Step.None)
        {
            _shifting = value;
            _star1 |= Txe; // it moves to the shift register at once: DATAR is empty again
            Begin(Step.Transmit, 9, chip.Ticks);
        }
        else
        {
            _pending = value;
            _star1 &= ~Txe;
        }
    }

    private uint ReadData()
    {
        var value = _data;
        _star1 &= ~Rxne;
        if (_held is { } held)
        {
            // the byte behind it moves into DATAR, and the clock goes on
            _held = null;
            _data = held;
            _star1 = (_star1 | Rxne) & ~Btf;
            if (_heldAcknowledged)
            {
                ReceiveNext(chip.Ticks);
            }
            else if (_stopAsked && _step is Step.None)
            {
                Begin(Step.Stop, 1, chip.Ticks);
            }
        }

        Changed?.Invoke();
        return value;
    }

    // ADDR cleared: a transmitter's DATAR is empty; a receiver takes its first byte
    private void AddressCleared()
    {
        _star1 &= ~Addr;
        if ((_star2 & Tra) != 0)
        {
            _star1 |= Txe;
            return;
        }

        _receiving = true;
        _latchedAck = (_ctlr1 & Ack) != 0;
        ReceiveNext(chip.Ticks);
    }

    private void ReceiveNext(long from)
    {
        if (_stopAsked || !_receiving)
        {
            if (_step is Step.None)
            {
                Begin(Step.Stop, 1, from);
            }

            return;
        }

        Begin(Step.Receive, 9, from);
    }

    private void Complete(Step step, long end)
    {
        switch (step)
        {
            case Step.Start:
                _ctlr1 &= ~Start;
                _star1 = (_star1 & Af) | Sb;
                _star2 = Msl | Busy;
                _receiving = false;
                _held = null;
                Bus.Start();
                break;
            case Step.Address:
                var read = (_shifting & 1) != 0;
                switch (Connected() ? Bus.Connect(_shifting >> 1, read, Hertz) : false)
                {
                    case null:
                        _step = Step.Stuck; // the device holds the clock low
                        return;
                    case true:
                        _star1 |= Addr;
                        _star2 = Msl | Busy | (read ? 0 : Tra);
                        break;
                    default:
                        _star1 |= Af;
                        break;
                }

                break;
            case Step.Transmit:
                if (!Bus.Write(_shifting))
                {
                    _star1 |= Af;
                    _pending = null;
                }
                else if (_pending is { } next)
                {
                    _pending = null;
                    _shifting = next;
                    _star1 |= Txe;
                    Begin(Step.Transmit, 9, end);
                    return;
                }
                else
                {
                    _star1 |= Txe | Btf;
                }

                break;
            case Step.Receive:
                var value = Bus.Read();
                var acknowledged = (_ctlr1 & Pos) != 0 ? _latchedAck : (_ctlr1 & Ack) != 0;
                _latchedAck = (_ctlr1 & Ack) != 0;
                _receiving = acknowledged;
                if ((_star1 & Rxne) == 0)
                {
                    _data = value;
                    _star1 |= Rxne;
                    if (acknowledged && !_stopAsked)
                    {
                        Begin(Step.Receive, 9, end);
                        return;
                    }
                }
                else
                {
                    _held = value;
                    _heldAcknowledged = acknowledged;
                    _star1 |= Btf;
                    return; // the clock waits for DATAR to be read
                }

                break;
            case Step.Stop:
                _ctlr1 &= ~(StopBit | Start | Pos);
                _star1 &= Rxne | Af;
                _star2 = 0;
                _stopAsked = false;
                _receiving = false;
                _pending = null;
                Bus.Stop();
                return;
        }

        // the stop asked for, once nothing else goes on
        if (_stopAsked && _step is Step.None && _held is null)
        {
            Begin(Step.Stop, 1, end);
        }
    }

    /// <summary>Whether the pins reach the bus; when they do not, that is printed the first time.</summary>
    private bool Connected()
    {
        if (PinsConnected())
        {
            return true;
        }

        if (!_toldPins)
        {
            _toldPins = true;
            chip.Print($"{Bus.Name}'s pins (SDA PC1, SCL PC2) are not alternate-function outputs: the devices on the bus see " +
                "nothing of I2C1");
        }

        return false;
    }

    private void Idle()
    {
        _step = Step.None;
        _end = long.MaxValue;
        _star1 = 0;
        _star2 = 0;
        _pending = null;
        _held = null;
        _receiving = false;
        _stopAsked = false;
    }
}
