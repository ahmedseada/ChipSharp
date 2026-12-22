using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATtiny85's USI as tools/avr-sim/attiny85.mjs models it (its usi object, ChipSharp's own code, from the ATtiny25/45/85
/// datasheet, Atmel-2586Q, section 15; avr8js's makes the two-wire mode alone): the two-wire mode with SDA on PB0 and SCL
/// on PB2, open drain with the bus's pull-ups, a device holding SDA (or SCL) low, the start and stop detectors; the
/// three-wire mode with USCK on PB2, DO on PB1 and DI on PB0; the 4-bit counter, counted by USITC or USICLK strobes or by
/// USCK's edges, with USIOIF and USIBR at its overflow; and the devices of chipsim's catalog on its I2C bus and SPI bus.
/// </summary>
internal sealed class Attiny85Usi
{
    // the registers, as data addresses (the I/O address + 0x20)
    private const int Pinb = 0x36;
    private const int Ddrb = 0x37;
    private const int Portb = 0x38;
    private const int Usicr = 0x2d;
    private const int Usisr = 0x2e;
    private const int Usidr = 0x2f;
    private const int Usibr = 0x30;

    private readonly AvrCpu _cpu;
    private readonly AvrIoPort _port;
    private readonly I2cBus _i2c;
    private readonly SpiBus _spi;
    private readonly Action<string> _print;
    private readonly double _clockHz;
    private readonly bool[] _deviceLow = new bool[3]; // the levels a device on the I2C bus pulls low (SDA PB0, SCL PB2)
    private readonly bool[] _levels = new bool[3]; // whether SDA and SCL were low, as busChanged last saw them
    private readonly AvrInterruptConfig _start;
    private readonly AvrInterruptConfig _ovf;
    private int _sdaLatch = 1; // two-wire: USIDR's bit 7 as SDA's output latch holds it
    private List<long> _edges = []; // the times of this SPI byte's USCK edges, for its clock
    private bool _inByte; // an SPI byte is going: its first strobe has come, its counter's overflow not yet
    private string? _spiSettings;
    private int _answer; // the SPI byte the devices send back, bit by bit on DI

    // the I2C devices' side: where in a byte the bus is, and what the device answers
    private Phase _phase = Phase.Idle;
    private int _bits;
    private int _byte;
    private bool _read;
    private bool? _ack;
    private bool _masterAck;
    private int _out;
    private List<long> _rises = [];

    /// <summary>The USI on <paramref name="cpu"/>, its pins on <paramref name="port"/>, its devices on the buses given.</summary>
    public Attiny85Usi(AvrCpu cpu, AvrIoPort port, I2cBus i2c, SpiBus spi, Action<string> print, double clockHz)
    {
        _cpu = cpu;
        _port = port;
        _i2c = i2c;
        _spi = spi;
        _print = print;
        _clockHz = clockHz;
        _start = new AvrInterruptConfig(Address: 13, EnableRegister: Usicr, EnableMask: 0x80, FlagRegister: Usisr, FlagMask: 0x80);
        _ovf = new AvrInterruptConfig(Address: 14, EnableRegister: Usicr, EnableMask: 0x40, FlagRegister: Usisr, FlagMask: 0x40);

        cpu.WriteHooks[Usidr] = (value, _, _, _) =>
        {
            cpu.Data[Usidr] = value;
            if (Mode == 1)
            {
                var usck = (cpu.Data[Pinb] & 0x04) != 0;
                if (usck == ((cpu.Data[Usicr] & 0x04) != 0))
                {
                    SetDo((value & 0x80) != 0 ? 1 : 0);
                }
            }
            else if (TwoWire && BusLow(2))
            {
                SetSda((value & 0x80) != 0 ? 1 : 0);
            }

            return true;
        };
        cpu.WriteHooks[Usisr] = (value, _, _, _) =>
        {
            // USISIF, USIOIF and USIPF: a one written clears; the counter is written as it is; USIDC is read only
            cpu.Data[Usisr] = (byte)((cpu.Data[Usisr] & 0xf0 & ~(value & 0xe0)) | (value & 0x0f));
            cpu.ClearInterruptByFlag(_start, value);
            cpu.ClearInterruptByFlag(_ovf, value);
            return true;
        };
        cpu.WriteHooks[Usicr] = (value, _, _, _) =>
        {
            var before = cpu.Data[Usicr];
            var source = (value >> 2) & 0x03;
            // USITC is a strobe, it reads 0; USICLK too with no external clock, else it selects USITC as the counter's clock
            cpu.Data[Usicr] = (byte)(value & ~(source >= 2 ? 0x01 : 0x03));
            cpu.UpdateInterruptEnable(_start, value);
            cpu.UpdateInterruptEnable(_ovf, value);
            var mode = (value >> 4) & 0x03;
            if (((before >> 4) & 0x03) != mode)
            {
                // DO drives PB1 in three-wire mode
                port.TimerOverridePin(1, mode == 1 ? AvrPinOverrideMode.Enable : AvrPinOverrideMode.None);
                if (mode == 1)
                {
                    SetDo((cpu.Data[Usidr] & 0x80) != 0 ? 1 : 0);
                }
            }

            if ((value & 0x02) != 0 && source == 0)
            {
                Shift(); // USICLK with no external clock: a strobe of the data register and the counter
                Count();
            }

            if ((value & 0x01) != 0)
            {
                // USITC: USCK (SCL) toggles, as a one written to PINB2 does; with USICLK the counter counts the strobe
                if (mode == 1 && (cpu.Data[Usisr] & 0x0f) == 0 && !_inByte)
                {
                    SpiByteStart();
                }

                cpu.WriteHooks[Pinb]!(0x04, cpu.Data[Pinb], Pinb, 0xff);
                if ((value & 0x02) != 0 && source >= 2)
                {
                    Count();
                }
            }

            return true;
        };
    }

    private enum Phase
    {
        Idle,
        Address,
        Write,
        Read,
        Done,
        Held,
    }

    /// <summary>The wire mode: USIWM1:0 (0 off, 1 three-wire, 2 and 3 two-wire).</summary>
    public int Mode => (_cpu.Data[Usicr] >> 4) & 0x03;

    /// <summary>Whether the two-wire mode is on (USIWM1 set).</summary>
    public bool TwoWire => (_cpu.Data[Usicr] & 0x30) >> 4 >= 2;

    private int ClockSource => (_cpu.Data[Usicr] >> 2) & 0x03;

    /// <summary>Whether SDA (bit 0) or SCL (bit 2) is low on the bus: the chip or a device pulls it low.</summary>
    public bool BusLow(int bit) => Pulls(bit) || _deviceLow[bit];

    // Whether the chip pulls bit (0 SDA, 2 SCL) low in two-wire mode: DDRB set and PORTB clear (or, for SDA, the latch).
    private bool Pulls(int bit)
    {
        var mask = 1 << bit;
        return (_cpu.Data[Ddrb] & mask) != 0 && ((_cpu.Data[Portb] & mask) == 0 || (bit == 0 && _sdaLatch == 0));
    }

    // USIDR shifts: in two-wire mode SDA's level, in three-wire DI's (PB0).
    private void Shift()
    {
        var input = TwoWire ? (BusLow(0) ? 0 : 1) : (_cpu.Data[Pinb] & 0x01);
        _cpu.Data[Usidr] = (byte)((_cpu.Data[Usidr] << 1) | input);
    }

    // The 4-bit counter counts; at 16 (its overflow) USIOIF, and USIBR takes USIDR.
    private void Count()
    {
        var counter = (_cpu.Data[Usisr] + 1) & 0x0f;
        _cpu.Data[Usisr] = (byte)((_cpu.Data[Usisr] & 0xf0) | counter);
        if (counter == 0)
        {
            _cpu.Data[Usibr] = _cpu.Data[Usidr];
            _cpu.SetInterruptFlag(_ovf);
            if (Mode == 1)
            {
                SpiByteDone();
            }
        }
    }

    // SDA's output latch (two-wire): USIDR's bit 7, taken while SCL is low; DO's (three-wire), taken in the first half of
    // USCK's period (while it is low for USICS0 0, high for 1).
    private void SetSda(int value)
    {
        if (value != _sdaLatch)
        {
            _sdaLatch = value;
            BusChanged(0);
        }
    }

    private void SetDo(int value)
    {
        if (Mode == 1)
        {
            _port.TimerOverridePin(1, value != 0 ? AvrPinOverrideMode.Set : AvrPinOverrideMode.Clear);
        }
    }

    /// <summary>A pin's level changed (PINB, as avr8js has it: the chip's own outputs and inputs), once the instruction is done.</summary>
    public void PinChanged(int bit, bool high)
    {
        if (Mode == 1 && bit == 2)
        {
            UsckEdge(high);
        }
        else if (TwoWire && (bit == 0 || bit == 2))
        {
            BusChanged(bit);
        }
    }

    // Three-wire: USCK's edge, from a USITC strobe or PORTB. DI is read on the rising edge (USICS1:0 10) or the falling
    // one (11); the counter counts both edges when no strobe does (USICLK clear).
    private void UsckEdge(bool high)
    {
        if (ClockSource < 2)
        {
            return;
        }

        _edges.Add(_cpu.Cycles);
        var sample = (ClockSource == 2) == high;
        if (sample)
        {
            Shift();
            _answer = (_answer << 1) & 0xff;
            _port.SetPin(0, (_answer & 0x80) != 0);
        }
        else
        {
            SetDo((_cpu.Data[Usidr] & 0x80) != 0 ? 1 : 0);
        }

        if ((_cpu.Data[Usicr] & 0x02) == 0)
        {
            Count();
        }
    }

    // A three-wire byte's first strobe: the devices take the byte and give theirs back, bit 7 first on DI. A device is
    // handed no clock (attiny85.mjs's transfer(value, mode)): 0, which no device's speed check takes for too fast.
    private void SpiByteStart()
    {
        var value = _cpu.Data[Usidr];
        var mode = (_cpu.Data[Usicr] & 0x04) != 0 ? 1 : 0;
        var answer = 0;
        foreach (var (device, select) in _spi.Devices)
        {
            if (select is not { } pin || _port.PinState(pin.Bit) == AvrPinState.Low)
            {
                answer = device.Transfer(value, mode, 0) ?? answer;
            }
        }

        _answer = answer;
        _edges = [];
        _inByte = true;
        _port.SetPin(0, (answer & 0x80) != 0);
    }

    private void SpiByteDone()
    {
        _inByte = false;
        var mode = (_cpu.Data[Usicr] & 0x04) != 0 ? 1 : 0;
        if (_edges.Count >= 2)
        {
            var half = (double)(_edges[^1] - _edges[0]) / (_edges.Count - 1);
            var now = $"mode {mode}, {JsText.Number(JsText.Round(_clockHz / (2 * half)))} Hz";
            if (now != _spiSettings)
            {
                _print($"SPI0 {now}");
                _spiSettings = now;
            }
        }
    }

    // Two-wire: SDA (bit 0) or SCL (bit 2) on the bus may have changed (the chip's side or a device's), against the level
    // it had.
    private void BusChanged(int bit)
    {
        var low = BusLow(bit);
        if (low == _levels[bit])
        {
            return;
        }

        _levels[bit] = low;
        var scl = !BusLow(2);
        if (bit == 0 && scl)
        {
            if (low)
            {
                _cpu.Data[Usisr] |= 0x80; // USISIF: a start condition
                if ((_cpu.Data[Usicr] & 0x80) != 0)
                {
                    _cpu.SetInterruptFlag(_start);
                }

                DeviceStart();
            }
            else
            {
                _cpu.Data[Usisr] |= 0x20; // USIPF: a stop condition
                DeviceStop();
            }

            return;
        }

        if (bit == 2)
        {
            if (!low)
            {
                // SCL rising: USIDR shifts (USICS1:0 10, the runtime's), the device reads the bit
                if (ClockSource == 2)
                {
                    Shift();
                }

                DeviceRise();
            }
            else
            {
                if (ClockSource == 3)
                {
                    Shift();
                }

                SetSda((_cpu.Data[Usidr] & 0x80) != 0 ? 1 : 0); // SCL low: the latch open
                DeviceFall();
            }

            if (ClockSource >= 2 && (_cpu.Data[Usicr] & 0x02) == 0)
            {
                Count();
            }
        }
    }

    // The device's side of the I2C bus: the start, the address, the bytes and their acknowledges, the stop.
    private void DeviceSet(bool sda)
    {
        _deviceLow[0] = sda;
        BusChanged(0);
    }

    private void DeviceStart()
    {
        _i2c.Start();
        (_phase, _bits, _byte, _ack, _rises) = (Phase.Address, 0, 0, null, []);
        if (_deviceLow[0])
        {
            _deviceLow[0] = false;
        }
    }

    private void DeviceStop()
    {
        if (_phase != Phase.Idle)
        {
            _i2c.Stop();
        }

        _phase = Phase.Idle;
        _deviceLow[0] = false;
    }

    private void DeviceRise()
    {
        if (_phase is Phase.Idle or Phase.Held)
        {
            return;
        }

        _rises.Add(_cpu.Cycles);
        if (_bits < 8)
        {
            if (_phase != Phase.Read)
            {
                _byte = ((_byte << 1) | (BusLow(0) ? 0 : 1)) & 0xff;
            }

            _bits++;
        }
        else
        {
            _masterAck = BusLow(0); // the 9th bit: the controller's acknowledge (a read), the device's (a write)
            _bits++;
        }
    }

    private void DeviceFall()
    {
        if (_phase is Phase.Idle or Phase.Held)
        {
            return;
        }

        if (_bits == 8 && _ack is null && _phase != Phase.Read)
        {
            // the 8th bit is in: the device acknowledges (SDA low) or not
            bool ack;
            if (_phase == Phase.Address)
            {
                var hertz = _rises.Count >= 2
                    ? (int)JsText.Round(_clockHz / ((double)(_rises[^1] - _rises[0]) / (_rises.Count - 1))) : 0;
                if (_i2c.Connect(_byte >> 1, (_byte & 1) != 0, hertz) is not { } answered)
                {
                    _phase = Phase.Held; // the device holds SCL low
                    _deviceLow[2] = true;
                    BusChanged(2);
                    return;
                }

                ack = answered;
                _read = (_byte & 1) != 0;
            }
            else
            {
                ack = _i2c.Write((byte)_byte);
            }

            _ack = ack;
            DeviceSet(ack);
            return;
        }

        if (_bits == 8 && _phase == Phase.Read)
        {
            DeviceSet(false); // the 8th bit out: SDA let go for the controller's acknowledge
            return;
        }

        if (_bits == 9)
        {
            // the 9th clock is over
            DeviceSet(false);
            var next = _phase == Phase.Address ? (_ack == true ? (_read ? Phase.Read : Phase.Write) : Phase.Done)
                : _phase == Phase.Write ? (_ack == true ? Phase.Write : Phase.Done)
                : _masterAck ? Phase.Read : Phase.Done;
            (_phase, _bits, _byte, _ack, _rises) = (next, 0, 0, null, []);
            if (next == Phase.Read)
            {
                _out = _i2c.Read();
                DeviceSet((_out & 0x80) == 0);
            }

            return;
        }

        if (_phase == Phase.Read && _bits < 8)
        {
            DeviceSet(((_out << _bits) & 0x80) == 0); // the next bit, while SCL is low
        }
    }
}
