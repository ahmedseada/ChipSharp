// The ATmega328P's TWI and SPI controller as the device of a bus (I2C target, SPI peripheral), which avr8js does not have
// (its are the bus's controller only: "TODO: add slave states"): tools/avr-sim/device-mode.mjs (ChipSharp's own) in C#,
// built on AvrTwi and AvrSpi as device-mode.mjs is built on avr8js's AVRTWI and AVRSPI, for a run that wires two chips
// together as tools/rp2040-sim/two-chips.mjs does. The chip's own runs (run.mjs's) do not use this.
//
// Written from the datasheet (DS40002061B): the TWI's states of tables 22-4 to 22-6, SCL held low while TWINT is set
// (22.9.2); the SPI controller's one buffer each way, WCOL, and its reset by the select pin (19.2, 19.3.1, 19.5.2). They
// are models by the reader who wrote the driver, not measured on a chip: a run says that the driver and this reading of
// the datasheet agree, no more. Both have the shape of tools/rp2040-sim/device-mode.mjs's.

using System.Globalization;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATmega328P's TWI as an I2C target (<see cref="TargetMode"/>) and its SPI controller as an SPI peripheral
/// (<see cref="PeripheralMode"/>), each taking over from avr8js's model once the program makes it the device
/// (tools/avr-sim/device-mode.mjs). The bus's side calls the returned object's methods, as tools/rp2040-sim/
/// device-mode.mjs's wireI2c and wireSpi call them; what the model says is wrong goes to the warn callback.
/// </summary>
public static class AvrDeviceMode
{
    private const int TWSR = 0xb9, TWAR = 0xba, TWDR = 0xbb, TWCR = 0xbc;
    private const int TWINT = 0x80, TWEA = 0x40, TWSTA = 0x20, TWSTO = 0x10, TWEN = 0x04, TWIE = 0x01;
    private const int IDLE = 0xf8, WRITE_BEGINS = 0x60, BYTE_ACK = 0x80, BYTE_NACK = 0x88, WRITE_ENDS = 0xa0,
        READ_BEGINS = 0xa8, SENT_ACK = 0xb8, SENT_NACK = 0xc0;

    private const int SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;
    private const int SPIF = 0x80, WCOL = 0x40, SPE = 0x40, MSTR = 0x10;

    /// <summary>The TWI: avr8js's own until the program makes it a target (TWEA with no start, from idle).</summary>
    public static I2cTarget TargetMode(AvrCpu cpu, AvrTwi twi, Action<string> warn) => new(cpu, twi, warn);

    /// <summary>The SPI controller: avr8js's own until the program enables it with MSTR 0.</summary>
    public static SpiPeripheral PeripheralMode(AvrCpu cpu, AvrSpi spi, Action<string> warn) => new(cpu, spi, warn);

    /// <summary>The TWI as an I2C target: what the bus's side calls for each step of a transfer (targetMode's object).</summary>
    public sealed class I2cTarget
    {
        private readonly AvrCpu _cpu;
        private readonly Action<string> _warn;
        private readonly AvrInterruptConfig _interrupt;
        private readonly TargetState _t = new();

        internal I2cTarget(AvrCpu cpu, AvrTwi twi, Action<string> warn)
        {
            ArgumentNullException.ThrowIfNull(cpu);
            ArgumentNullException.ThrowIfNull(twi);
            ArgumentNullException.ThrowIfNull(warn);
            _cpu = cpu;
            _warn = warn;
            var own = cpu.WriteHooks[TWCR];
            _interrupt = new AvrInterruptConfig(Address: 0x30, FlagRegister: TWCR, FlagMask: TWINT, EnableRegister: TWCR,
                EnableMask: TWIE, Constant: true);
            var t = _t;

            cpu.WriteHooks[TWCR] = (value, old, address, mask) =>
            {
                if ((value & TWEN) == 0)
                {
                    t.Epoch++; // off: a transfer it had begun as the bus's controller is over too
                    twi.Busy = false;
                    Off();
                    cpu.ClearInterrupt(_interrupt, clearFlag: false);
                    cpu.Data[TWSR] |= IDLE;
                    cpu.Data[TWCR] = (byte)(value & ~TWINT);
                    return true;
                }

                if (!t.On && !(Status == IDLE && (value & (TWEA | TWSTA)) == TWEA))
                {
                    return own!(value, old, address, mask);
                }

                t.On = true;
                var go = (value & TWINT) != 0 && t.Flag;
                if (go)
                {
                    t.Flag = false;
                    cpu.Data[TWSR] |= IDLE;
                }

                cpu.Data[TWCR] = (byte)((value & ~(TWINT | TWSTO)) | (t.Flag ? TWINT : 0));
                cpu.ClearInterrupt(_interrupt, clearFlag: false);
                if (t.Flag && (value & TWIE) != 0)
                {
                    cpu.QueueInterrupt(_interrupt);
                }

                if ((value & TWSTO) != 0)
                {
                    t.Addressed = false;
                    t.Wants = null;
                    t.Sending = null;
                }

                if (go)
                {
                    var wants = t.Wants;
                    t.Wants = null;
                    wants?.Invoke();
                }

                return true;
            };
            var writeData = cpu.WriteHooks[TWDR];
            cpu.WriteHooks[TWDR] = (value, old, address, mask) =>
            {
                if (t.On && !t.Flag)
                {
                    warn("I2C target: TWDR written while the TWI had the bus (TWWC)");
                    return true;
                }

                return writeData?.Invoke(value, old, address, mask) ?? false;
            };
        }

        /// <summary>How many times the program has turned the TWI off (TWEN 0); a step the bus began before is void.</summary>
        public int Epoch => _t.Epoch;

        private int Status => _cpu.Data[TWSR] & 0xf8;

        /// <summary>Whether the target holds SCL low: it is the target, and TWINT is set.</summary>
        public bool Holds() => _t.On && _t.Flag;

        /// <summary>Whether the target pulls SDA low: it is sending a byte whose bit on the line is 0.</summary>
        public bool SdaLow() => _t.On && _t.Sending is { } sending && (sending & 0x80) == 0;

        /// <summary>
        /// A START (or a repeated one): a write to it ends; a start in the middle of a byte it sends is a bus error.
        /// <paramref name="restart"/> is not used (device-mode.mjs's start takes nothing); the bus passes it to every target.
        /// </summary>
        public void Start(bool restart = false)
        {
            var t = _t;
            if (t.On && t.Addressed && !t.Reading)
            {
                Raise(WRITE_ENDS);
            }
            else if (t.On && t.Sending is not null)
            {
                _warn("I2C target: a start in the middle of a byte: a bus error");
                Raise(0x00);
            }

            t.Addressed = false;
            t.Sending = null;
        }

        /// <summary>The address sent, to read or write: true when it is the target's (TWAR) and TWEA answers it.</summary>
        public bool Address(int address, bool reading)
        {
            var t = _t;
            if (!t.On || _cpu.Data[TWAR] >> 1 != address || (_cpu.Data[TWCR] & TWEA) == 0)
            {
                return false;
            }

            t.Addressed = true;
            t.Reading = reading;
            Raise(reading ? READ_BEGINS : WRITE_BEGINS);
            return true;
        }

        /// <summary>A byte the controller writes: into TWDR, taken (ACK) when TWEA is set; <paramref name="done"/> says which.</summary>
        public void Write(int value, Action<bool> done)
        {
            ArgumentNullException.ThrowIfNull(done);
            var t = _t;
            if (!t.On || !t.Addressed)
            {
                done(false);
                return;
            }

            var taken = (_cpu.Data[TWCR] & TWEA) != 0;
            _cpu.Data[TWDR] = (byte)value;
            Raise(taken ? BYTE_ACK : BYTE_NACK);
            t.Addressed = taken;
            done(taken);
        }

        /// <summary>A byte the controller reads: TWDR, given to <paramref name="done"/> once the program has let TWINT go.</summary>
        public void Read(Action<int> done)
        {
            ArgumentNullException.ThrowIfNull(done);
            var t = _t;
            void Give() => done((t.Sending = t.On && t.Addressed ? _cpu.Data[TWDR] : 0xff).Value);
            if (t.On && t.Flag)
            {
                t.Wants = Give;
            }
            else
            {
                Give();
            }
        }

        /// <summary>The controller's answer to the byte read: <paramref name="more"/> (ACK) or not (NACK).</summary>
        public void Acknowledged(bool more)
        {
            var t = _t;
            t.Sending = null;
            if (t.On && t.Addressed)
            {
                Raise(more ? SENT_ACK : SENT_NACK);
                t.Addressed = more;
            }
        }

        /// <summary>A STOP: a write to the target ends.</summary>
        public void Stop()
        {
            var t = _t;
            if (t.On && t.Addressed && !t.Reading)
            {
                Raise(WRITE_ENDS);
            }

            t.Addressed = false;
            t.Sending = null;
        }

        private void Raise(int state)
        {
            _cpu.Data[TWSR] = (byte)((_cpu.Data[TWSR] & 0x03) | state);
            _t.Flag = true;
            _cpu.Data[TWCR] |= TWINT;
            if ((_cpu.Data[TWCR] & TWIE) != 0)
            {
                _cpu.QueueInterrupt(_interrupt);
            }
        }

        private void Off()
        {
            var t = _t;
            t.On = false;
            t.Flag = false;
            t.Addressed = false;
            t.Wants = null;
            t.Sending = null;
        }

        // device-mode.mjs's t
        private sealed class TargetState
        {
            public bool On;
            public bool Flag;
            public bool Addressed;
            public bool Reading;
            public Action? Wants;
            public int? Sending; // undefined in device-mode.mjs: null
            public int Epoch;
        }
    }

    /// <summary>The SPI controller as an SPI peripheral: what the bus's side calls for each byte (peripheralMode's object).</summary>
    public sealed class SpiPeripheral
    {
        private readonly AvrCpu _cpu;
        private readonly AvrSpi _spi;
        private readonly Action<string> _warn;
        private readonly PeripheralState _p = new();

        internal SpiPeripheral(AvrCpu cpu, AvrSpi spi, Action<string> warn)
        {
            ArgumentNullException.ThrowIfNull(cpu);
            ArgumentNullException.ThrowIfNull(spi);
            ArgumentNullException.ThrowIfNull(warn);
            _cpu = cpu;
            _spi = spi;
            _warn = warn;
            var ownWrite = cpu.WriteHooks[SPDR];
            var p = _p;

            cpu.ReadHooks[SPSR] = _ =>
            {
                p.Seen = cpu.Data[SPSR] & (SPIF | WCOL);
                return cpu.Data[SPSR];
            };
            cpu.ReadHooks[SPDR] = _ =>
            {
                if (!Enabled())
                {
                    return cpu.Data[SPDR];
                }

                Flags(p.Seen);
                return (byte)p.Buffer;
            };
            cpu.WriteHooks[SPDR] = (value, old, address, mask) =>
            {
                if (!Enabled())
                {
                    return ownWrite!(value, old, address, mask);
                }

                Flags(p.Seen);
                if (p.Shifting)
                {
                    cpu.Data[SPSR] |= WCOL;
                    warn("SPI peripheral: SPDR written after the byte had begun (WCOL)");
                }
                else
                {
                    p.Shift = value;
                    p.Loaded = true;
                }

                return true;
            };
        }

        /// <summary>The select pin: low (selected) or high; either way a byte in the middle is dropped.</summary>
        public void Select(bool low)
        {
            var p = _p;
            p.Selected = low;
            p.Shifting = false;
            p.Joined = low && Enabled();
        }

        /// <summary>The first clock edge of a byte: what goes out is what the shift register has (0xFF when not selected or off).</summary>
        public int Begin(int mode)
        {
            var p = _p;
            if (!Enabled() || !p.Selected)
            {
                return 0xff;
            }

            var own = (_cpu.Data[SPCR] >> 2) & 3;
            if (mode != own)
            {
                _warn(string.Create(CultureInfo.InvariantCulture, $"SPI peripheral: in mode {own}, the controller in mode {mode}"));
            }

            if (!p.Loaded)
            {
                _warn(string.Create(CultureInfo.InvariantCulture,
                    $"SPI peripheral: nothing to send in time: the controller gets its own last byte ({p.Shift})"));
            }

            p.Shifting = true;
            return p.Shift;
        }

        /// <summary>Its last sampled bit: <paramref name="value"/> is the byte received, in the buffer, with SPIF set.</summary>
        public void End(int value)
        {
            var p = _p;
            if (!Enabled() || !p.Selected || !p.Shifting)
            {
                return;
            }

            if ((_cpu.Data[SPSR] & SPIF) != 0)
            {
                _warn(string.Create(CultureInfo.InvariantCulture, $"SPI peripheral: a byte lost, not read in time ({p.Buffer})"));
            }

            p.Shifting = false;
            p.Loaded = false;
            p.Shift = value;
            p.Buffer = value;
            _cpu.SetInterruptFlag(_spi.SPI);
        }

        private bool Enabled() => (_cpu.Data[SPCR] & (SPE | MSTR)) == SPE;

        private void Flags(int clear)
        {
            _cpu.Data[SPSR] &= (byte)~clear;
            if ((clear & SPIF) != 0)
            {
                _cpu.ClearInterrupt(_spi.SPI);
            }

            _p.Seen = 0;
        }

        // device-mode.mjs's p
        private sealed class PeripheralState
        {
            public bool Selected;
            public bool Shifting;
            public bool Joined;
            public bool Loaded;
            public int Shift = 0xff;
            public int Buffer;
            public int Seen;
        }
    }
}
