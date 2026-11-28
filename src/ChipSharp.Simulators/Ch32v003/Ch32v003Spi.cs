using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Ch32v003;

/// <summary>
/// SPI1 of the CH32V003 (RM V1.6, chapter 13) as the bus's controller, driving an <see cref="SpiBus"/> and its devices:
/// CTLR1 (CPHA and CPOL, the mode; MSTR; BR, PCLK2 (HCLK) / 2^(BR + 1); SPE; LSBFIRST; SSI and SSM; DFF, whose 16-bit
/// frames are not modeled), CTLR2 (SSOE; TXEIE, RXNEIE, ERRIE: the interrupt SPI1, 33), STATR (RXNE, TXE, OVR, MODF, BSY;
/// reset 0x0002), DATAR, and CRCR, HSCR kept. A byte written to DATAR goes to the shift register when it is empty (TXE
/// again at once) and out in eight bits of SCK; at its end the byte the devices sent back is in DATAR (RXNE; OVR when the
/// one before has not been read, and this one is lost), and the next waiting one goes out. A controller whose NSS is low
/// (SSM with SSI 0, or NSS's pin PC1 low without SSM and SSOE) has a mode fault: MODF, and MSTR and SPE cleared. SCK is
/// PC5 (SPI1_RM moves only NSS): while it is not an alternate-function output the devices get no clock, and nothing
/// moves between them and the controller (a byte goes out all the same, and 0 comes back; that is printed, once).
/// </summary>
internal sealed class Ch32v003Spi(SimulatedChip chip, SpiBus bus, Func<long> pclk)
{
    private const uint Mstr = 1 << 2, Spe = 1 << 6, LsbFirst = 1 << 7, Ssi = 1 << 8, Ssm = 1 << 9, Dff = 1 << 11;
    private const uint Rxne = 1, Txe = 2, Modf = 0x20, Ovr = 0x40, Bsy = 0x80;
    private const uint Ssoe = 4, ErrIe = 0x20, RxneIe = 0x40, TxeIe = 0x80;

    private uint _ctlr1;
    private uint _ctlr2;
    private uint _status = Txe;
    private uint _crcr = 7;
    private uint _hscr;
    private uint _received;
    private byte _shifting;
    private byte? _pending;
    private long _end = long.MaxValue;
    private bool _toldClock;

    /// <summary>The bus the controller drives: SPI0.</summary>
    public SpiBus Bus { get; } = bus;

    /// <summary>Whether SCK (PC5) is an alternate-function output: the devices get the clock.</summary>
    public Func<bool> ClockConnected { get; set; } = () => true;

    /// <summary>The level of NSS's pin, PC1 (high when nothing drives it low).</summary>
    public Func<bool> SelectHigh { get; set; } = () => true;

    /// <summary>Called with why when the program uses SPI1 in a way the simulator does not model.</summary>
    public Action<string>? Unmodeled { get; set; }

    /// <summary>Called when the interrupt line or the next event may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>The tick the byte going out ends, or long.MaxValue.</summary>
    public long NextEvent => _end;

    /// <summary>The interrupt SPI1: TXE with TXEIE, RXNE with RXNEIE, OVR or MODF with ERRIE.</summary>
    public bool InterruptPending => ((_status & Txe) != 0 && (_ctlr2 & TxeIe) != 0) ||
        ((_status & Rxne) != 0 && (_ctlr2 & RxneIe) != 0) || ((_status & (Ovr | Modf)) != 0 && (_ctlr2 & ErrIe) != 0);

    /// <summary>The SPI mode, CPOL * 2 + CPHA: CTLR1's bits 1 and 0.</summary>
    private int Mode => (int)(_ctlr1 & 3);

    /// <summary>PCLK2 cycles a bit takes.</summary>
    private long BitClocks => 2L << (int)((_ctlr1 >> 3) & 7);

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
                return _status;
            case 0x0C:
                _status &= ~Rxne;
                Changed?.Invoke();
                return _received;
            case 0x10:
                return _crcr;
            case 0x24:
                return _hscr;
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
                _ctlr2 = value & 0xE7;
                break;
            case 0x08:
                _status &= value | ~0x10u; // CRCERR: rc_w0
                break;
            case 0x0C:
                WriteData((byte)value);
                break;
            case 0x10:
                _crcr = value;
                break;
            case 0x24:
                _hscr = value & 1;
                break;
        }

        Changed?.Invoke();
    }

    /// <summary>Its registers to their reset values (RCC_APB2PRSTR's SPI1RST).</summary>
    public void Reset()
    {
        (_ctlr1, _ctlr2, _status, _crcr, _hscr, _received) = (0, 0, Txe, 7, 0, 0);
        _pending = null;
        _end = long.MaxValue;
        Changed?.Invoke();
    }

    /// <summary>Lets the byte going out end when it is due, and the next one start.</summary>
    public void Advance()
    {
        while (_end <= chip.Ticks)
        {
            var now = chip.Ticks;
            var end = _end;
            chip.SetTime(end);
            var lsbFirst = (_ctlr1 & LsbFirst) != 0;
            var hertz = (int)Math.Round((double)pclk() / BitClocks);
            var answer = Connected() ? Bus.Transfer(lsbFirst ? Reverse(_shifting) : _shifting, Mode, hertz) : (byte)0;
            chip.SetTime(now);
            if ((_status & Rxne) != 0)
            {
                _status |= Ovr;
            }
            else
            {
                _received = lsbFirst ? Reverse(answer) : answer;
                _status |= Rxne;
            }

            _end = long.MaxValue;
            if (_pending is { } next)
            {
                _pending = null;
                Shift(next, end);
            }
            else
            {
                _status &= ~Bsy;
            }

            Changed?.Invoke();
        }
    }

    /// <summary>Whether SCK reaches the bus; when it does not, that is printed the first time.</summary>
    private bool Connected()
    {
        if (ClockConnected())
        {
            return true;
        }

        if (!_toldClock)
        {
            _toldClock = true;
            chip.Print($"{Bus.Name}'s SCK (PC5) is not an alternate-function output: the devices on the bus get no clock");
        }

        return false;
    }

    private void WriteControl(uint value)
    {
        _ctlr1 = value;
        _status &= ~Modf; // STATR read, then CTLR1 written: MODF clears
        if ((value & Dff) != 0)
        {
            Unmodeled?.Invoke("the program set SPI1's 16-bit frames (CTLR1's DFF), which the simulator does not model");
            return;
        }

        if ((value & (Mstr | Spe)) == (Mstr | Spe) && ((value & Ssm) != 0 ? (value & Ssi) == 0 : (_ctlr2 & Ssoe) == 0 && !SelectHigh()))
        {
            // NSS low while the controller is the bus's: another controller would be driving it
            _status |= Modf;
            _ctlr1 &= ~(Mstr | Spe);
        }

        if ((_ctlr1 & Spe) == 0)
        {
            _pending = null;
            _end = long.MaxValue;
            _status &= ~Bsy;
            _status |= Txe;
        }
    }

    private void WriteData(byte value)
    {
        if ((_ctlr1 & (Spe | Mstr)) != (Spe | Mstr))
        {
            return;
        }

        if ((_status & Bsy) != 0)
        {
            _pending = value;
            _status &= ~Txe;
        }
        else
        {
            Shift(value, chip.Ticks);
        }
    }

    private void Shift(byte value, long from)
    {
        _shifting = value;
        _status |= Txe | Bsy;
        _end = from + Math.Max(1, (long)Math.Round(8 * BitClocks * (double)SimulatedChip.TicksPerSecond / pclk()));
    }

    private static byte Reverse(byte value)
    {
        var reversed = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            reversed |= ((value >> bit) & 1) << (7 - bit);
        }

        return (byte)reversed;
    }
}
