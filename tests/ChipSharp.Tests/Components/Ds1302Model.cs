namespace ChipSharp.Tests.Components;

/// <summary>
/// A DS1302 on three pins, on .NET, as Maxim's datasheet (REV 120208) has it: it watches every change the driver makes,
/// takes a bit on each rising edge of SCLK while CE is high (the command byte first, bit 0 first), puts a bit of its
/// answer on I/O at each falling edge after a read command's last bit and lets go of I/O at each rising edge ("Data
/// Output"), and does a write when CE falls ("Clock/Calendar"): one register, or the eight of a clock burst only when
/// all eight came ("Burst Mode"), none while WP is set but the control register itself ("Write-Protect Bit", "Clock/
/// Calendar Burst Mode"), the RAM's bytes one or a burst. A clock burst read and every read take the registers as they
/// were when CE rose. It holds each time of the "AC Electrical Characteristics" at 2.0 V against the time the waits add
/// up to, and notes in <see cref="Faults"/> every one broken, every moment both sides drive I/O, and every read of I/O
/// that nothing drives (its 40 kOhm pull-down against the chip's pull-up: no sure level).
/// </summary>
internal sealed class Ds1302Model(int clk, int dat, int rst) : PinLog
{
    // the times at 2.0 V, in nanoseconds
    private const long DataSetup = 200;        // tDC
    private const long DataHold = 280;         // tCDH
    private const long DataDelay = 800;        // tCDD, at most
    private const long ClockLow = 1000;        // tCL
    private const long ClockHigh = 1000;       // tCH
    private const long SelectSetup = 4000;     // tCC
    private const long SelectHold = 240;       // tCCH
    private const long SelectInactive = 4000;  // tCWH

    private bool _ce, _sclk, _masterDrives, _masterLevel, _driving, _drivenLevel;
    private long _ceRose = long.MinValue / 2, _ceFell = long.MinValue / 2, _sclkRose = long.MinValue / 2;
    private long _sclkFell = long.MinValue / 2, _dataChanged = long.MinValue / 2;
    private bool _firstRise;
    private int _bits, _command, _sent, _shift, _shiftBits;
    private readonly List<byte> _written = [];
    private byte[] _snapshot = new byte[8];

    /// <summary>Seconds, minutes, hours, date, month, day, year, control (WP in bit 7): the clock registers, 0x80 to 0x8E.</summary>
    public byte[] Registers { get; } = [0x00, 0x00, 0x00, 0x01, 0x01, 0x07, 0x00, 0x00];

    /// <summary>The trickle-charge register: 0x5C at power-on.</summary>
    public byte Trickle { get; set; } = 0x5C;

    /// <summary>The 31 bytes of RAM.</summary>
    public byte[] Ram { get; } = new byte[31];

    /// <summary>False: no DS1302 on the pins (I/O reads high, the chip's pull-up).</summary>
    public bool Present { get; set; } = true;

    /// <summary>Every command byte taken, in order.</summary>
    public List<int> Commands { get; } = [];

    /// <summary>What broke the datasheet's rules, in order; empty when the driver kept every one.</summary>
    public List<string> Faults { get; } = [];

    /// <summary>The shortest SCLK high, SCLK low and CE high before the first rising edge seen, in nanoseconds.</summary>
    public long ShortestHigh { get; private set; } = long.MaxValue;

    public long ShortestLow { get; private set; } = long.MaxValue;

    public long ShortestSetup { get; private set; } = long.MaxValue;

    public override void Output(int pin)
    {
        base.Output(pin);
        if (pin == dat && !_masterDrives)
        {
            _masterDrives = true;
            DataChanged();
        }
    }

    public override void Release(int pin)
    {
        base.Release(pin);
        if (pin == dat && _masterDrives)
        {
            _masterDrives = false;
            DataChanged();
        }
    }

    public override void Write(int pin, bool high)
    {
        base.Write(pin, high);
        if (pin == dat)
        {
            if (high != _masterLevel)
            {
                _masterLevel = high;
                if (_masterDrives)
                {
                    DataChanged();
                }
            }
        }
        else if (pin == clk && high != _sclk)
        {
            _sclk = high;
            if (Present)
            {
                if (high)
                {
                    Rising();
                }
                else
                {
                    Falling();
                }
            }
        }
        else if (pin == rst && high != _ce)
        {
            _ce = high;
            if (Present)
            {
                if (high)
                {
                    SelectRose();
                }
                else
                {
                    SelectFell();
                }
            }
        }
    }

    public override bool Read(int pin)
    {
        base.Read(pin);
        if (pin != dat)
        {
            return Level(pin);
        }

        if (_masterDrives)
        {
            return _masterLevel;
        }

        if (!Present)
        {
            return true;                       // the chip's pull-up alone
        }

        if (!_driving)
        {
            Faults.Add($"{Nanoseconds} ns: I/O read while nothing drives it");
            return false;
        }

        if (Nanoseconds - _sclkFell < DataDelay)
        {
            Faults.Add($"{Nanoseconds} ns: I/O read {Nanoseconds - _sclkFell} ns after SCLK fell (tCDD {DataDelay})");
        }

        return _drivenLevel;
    }

    private void DataChanged()
    {
        if (_masterDrives && _driving)
        {
            Faults.Add($"{Nanoseconds} ns: both drive I/O");
        }

        if (_ce && _sclk && Nanoseconds - _sclkRose < DataHold)
        {
            Faults.Add($"{Nanoseconds} ns: I/O changed {Nanoseconds - _sclkRose} ns after SCLK rose (tCDH {DataHold})");
        }

        _dataChanged = Nanoseconds;
    }

    private void SelectRose()
    {
        if (_sclk)
        {
            Faults.Add($"{Nanoseconds} ns: CE rose while SCLK was high");
        }

        if (Nanoseconds - _ceFell < SelectInactive)
        {
            Faults.Add($"{Nanoseconds} ns: CE low only {Nanoseconds - _ceFell} ns (tCWH {SelectInactive})");
        }

        _ceRose = Nanoseconds;
        _firstRise = true;
        _bits = _command = _sent = _shift = _shiftBits = 0;
        _written.Clear();
        _snapshot = [.. Registers];
    }

    private void SelectFell()
    {
        if (Nanoseconds - _sclkRose < SelectHold)
        {
            Faults.Add($"{Nanoseconds} ns: CE fell {Nanoseconds - _sclkRose} ns after SCLK rose (tCCH {SelectHold})");
        }

        _ceFell = Nanoseconds;
        _driving = false;
        if (_bits == 8 && (_command & 1) == 0 && (_command & 0x80) != 0)
        {
            Commit();
        }
    }

    private void Rising()
    {
        if (!_ce)
        {
            return;
        }

        var low = Nanoseconds - _sclkFell;
        if (_firstRise)
        {
            ShortestSetup = Math.Min(ShortestSetup, Nanoseconds - _ceRose);
            if (Nanoseconds - _ceRose < SelectSetup)
            {
                Faults.Add($"{Nanoseconds} ns: SCLK rose {Nanoseconds - _ceRose} ns after CE (tCC {SelectSetup})");
            }

            _firstRise = false;
        }
        else
        {
            ShortestLow = Math.Min(ShortestLow, low);
            if (low < ClockLow)
            {
                Faults.Add($"{Nanoseconds} ns: SCLK low {low} ns (tCL {ClockLow})");
            }
        }

        _sclkRose = Nanoseconds;
        _driving = false;                      // tri-stated on each rising edge
        var taking = _bits < 8 || (_command & 1) == 0;
        if (!taking)
        {
            return;
        }

        if (!_masterDrives)
        {
            Faults.Add($"{Nanoseconds} ns: SCLK rose with nothing on I/O to take");
        }
        else if (Nanoseconds - _dataChanged < DataSetup)
        {
            Faults.Add($"{Nanoseconds} ns: I/O set {Nanoseconds - _dataChanged} ns before SCLK rose (tDC {DataSetup})");
        }

        var bit = _masterLevel ? 1 : 0;
        if (_bits < 8)
        {
            _command |= bit << _bits;
            if (++_bits == 8)
            {
                Commands.Add(_command);
            }

            return;
        }

        _shift |= bit << _shiftBits;
        if (++_shiftBits == 8)
        {
            _written.Add((byte)_shift);
            _shift = _shiftBits = 0;
        }
    }

    private void Falling()
    {
        if (!_ce)
        {
            return;
        }

        var high = Nanoseconds - _sclkRose;
        ShortestHigh = Math.Min(ShortestHigh, high);
        if (high < ClockHigh)
        {
            Faults.Add($"{Nanoseconds} ns: SCLK high {high} ns (tCH {ClockHigh})");
        }

        _sclkFell = Nanoseconds;
        if (_bits < 8 || (_command & 1) == 0)
        {
            return;
        }

        // a read: the next bit of the answer, from this falling edge to the next rising edge
        var value = Answer(_sent / 8);
        _drivenLevel = ((value >> (_sent % 8)) & 1) != 0;
        _sent++;
        _driving = true;
        if (_masterDrives)
        {
            Faults.Add($"{Nanoseconds} ns: both drive I/O");
        }
    }

    /// <summary>Byte <paramref name="index"/> of the answer to the read command taken.</summary>
    private byte Answer(int index)
    {
        var address = (_command >> 1) & 0x1F;
        if ((_command & 0x40) == 0)
        {
            return address == 31 ? _snapshot[index % 8] : address < 8 ? _snapshot[address] : address == 8 ? Trickle : (byte)0;
        }

        return address == 31 ? Ram[index % 31] : address < 31 ? Ram[address] : (byte)0;
    }

    /// <summary>The write of the command taken, when CE falls.</summary>
    private void Commit()
    {
        var address = (_command >> 1) & 0x1F;
        var protectedNow = (Registers[7] & 0x80) != 0;
        if ((_command & 0x40) == 0)
        {
            if (address == 31)
            {
                // a clock burst: all eight, or nothing; nothing at all while WP is set
                if (_written.Count >= 8 && !protectedNow)
                {
                    for (var i = 0; i < 8; i++)
                    {
                        Registers[i] = i == 7 ? (byte)(_written[i] & 0x80) : _written[i];
                    }
                }
            }
            else if (_written.Count >= 1)
            {
                if (address == 7)
                {
                    Registers[7] = (byte)(_written[0] & 0x80);
                }
                else if (!protectedNow && address < 7)
                {
                    Registers[address] = _written[0];
                }
                else if (!protectedNow && address == 8)
                {
                    Trickle = _written[0];
                }
            }

            return;
        }

        if (protectedNow)
        {
            return;
        }

        if (address == 31)
        {
            for (var i = 0; i < _written.Count && i < 31; i++)
            {
                Ram[i] = _written[i];
            }
        }
        else if (_written.Count >= 1)
        {
            Ram[address] = _written[0];
        }
    }
}
