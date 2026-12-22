// The ATmega328P's TWI and SPI controller as the device of a bus (I2C target, SPI peripheral), which avr8js does not have
// (its are the bus's controller only: "TODO: add slave states"), for tools/rp2040-sim/two-chips.mjs, which wires two
// simulated chips together. run.mjs does not use this.
//
// Written from the datasheet (DS40002061B): the TWI's states of tables 22-4 to 22-6, SCL held low while TWINT is set
// (22.9.2); the SPI controller's one buffer each way, WCOL, and its reset by the select pin (19.2, 19.3.1, 19.5.2). They
// are models by the reader who wrote the driver, not measured on a chip: a run says that the driver and this reading of
// the datasheet agree, no more. Both have the shape of ../rp2040-sim/device-mode.mjs's.

export * from 'avr8js';

const TWSR = 0xb9, TWAR = 0xba, TWDR = 0xbb, TWCR = 0xbc;
const TWINT = 0x80, TWEA = 0x40, TWSTA = 0x20, TWSTO = 0x10, TWEN = 0x04, TWIE = 0x01;
const IDLE = 0xf8, WRITE_BEGINS = 0x60, BYTE_ACK = 0x80, BYTE_NACK = 0x88, WRITE_ENDS = 0xa0, READ_BEGINS = 0xa8,
  SENT_ACK = 0xb8, SENT_NACK = 0xc0;

// The TWI: avr8js's own until the program makes it a target (TWEA with no start, from idle)
export function targetMode(cpu, twi, warn) {
  const own = cpu.writeHooks[TWCR];
  const interrupt = { address: 0x30, flagRegister: TWCR, flagMask: TWINT, enableRegister: TWCR, enableMask: TWIE,
    constant: true };
  const t = { on: false, flag: false, addressed: false, reading: false, wants: null, sending: undefined, epoch: 0 };
  const status = () => cpu.data[TWSR] & 0xf8;

  const raise = (state) => {
    cpu.data[TWSR] = (cpu.data[TWSR] & 0x03) | state;
    t.flag = true;
    cpu.data[TWCR] |= TWINT;
    if ((cpu.data[TWCR] & TWIE) !== 0) {
      cpu.queueInterrupt(interrupt);
    }
  };
  const off = () => Object.assign(t, { on: false, flag: false, addressed: false, wants: null, sending: undefined });

  cpu.writeHooks[TWCR] = (value, old, address, mask) => {
    if ((value & TWEN) === 0) {
      t.epoch++; // off: a transfer it had begun as the bus's controller is over too
      twi.busy = false;
      off();
      cpu.clearInterrupt(interrupt, false);
      cpu.data[TWSR] |= IDLE;
      cpu.data[TWCR] = value & ~TWINT;
      return true;
    }

    if (!t.on && !(status() === IDLE && (value & (TWEA | TWSTA)) === TWEA)) {
      return own(value, old, address, mask);
    }

    t.on = true;
    const go = (value & TWINT) !== 0 && t.flag;
    if (go) {
      t.flag = false;
      cpu.data[TWSR] |= IDLE;
    }

    cpu.data[TWCR] = (value & ~(TWINT | TWSTO)) | (t.flag ? TWINT : 0);
    cpu.clearInterrupt(interrupt, false);
    if (t.flag && (value & TWIE) !== 0) {
      cpu.queueInterrupt(interrupt);
    }

    if ((value & TWSTO) !== 0) {
      Object.assign(t, { addressed: false, wants: null, sending: undefined });
    }

    if (go) {
      const wants = t.wants;
      t.wants = null;
      wants?.();
    }

    return true;
  };
  const writeData = cpu.writeHooks[TWDR];
  cpu.writeHooks[TWDR] = (value, ...rest) => {
    if (t.on && !t.flag) {
      warn('I2C target: TWDR written while the TWI had the bus (TWWC)');
      return true;
    }

    return writeData?.(value, ...rest);
  };

  return {
    get epoch() {
      return t.epoch;
    },
    holds: () => t.on && t.flag,
    sdaLow: () => t.on && t.sending !== undefined && (t.sending & 0x80) === 0,
    start() {
      if (t.on && t.addressed && !t.reading) {
        raise(WRITE_ENDS);
      } else if (t.on && t.sending !== undefined) {
        warn('I2C target: a start in the middle of a byte: a bus error');
        raise(0x00);
      }

      t.addressed = false;
      t.sending = undefined;
    },
    address(address, reading) {
      if (!t.on || cpu.data[TWAR] >> 1 !== address || (cpu.data[TWCR] & TWEA) === 0) {
        return false;
      }

      Object.assign(t, { addressed: true, reading });
      raise(reading ? READ_BEGINS : WRITE_BEGINS);
      return true;
    },
    write(value, done) {
      if (!t.on || !t.addressed) {
        done(false);
        return;
      }

      const taken = (cpu.data[TWCR] & TWEA) !== 0;
      cpu.data[TWDR] = value;
      raise(taken ? BYTE_ACK : BYTE_NACK);
      t.addressed = taken;
      done(taken);
    },
    read(done) {
      const give = () => done(t.sending = t.on && t.addressed ? cpu.data[TWDR] : 0xff);
      if (t.on && t.flag) {
        t.wants = give;
      } else {
        give();
      }
    },
    acknowledged(more) {
      t.sending = undefined;
      if (t.on && t.addressed) {
        raise(more ? SENT_ACK : SENT_NACK);
        t.addressed = more;
      }
    },
    stop() {
      if (t.on && t.addressed && !t.reading) {
        raise(WRITE_ENDS);
      }

      t.addressed = false;
      t.sending = undefined;
    },
  };
}

const SPCR = 0x4c, SPSR = 0x4d, SPDR = 0x4e;
const SPIF = 0x80, WCOL = 0x40, SPE = 0x40, MSTR = 0x10;

// The SPI controller: avr8js's own until the program enables it with MSTR 0
export function peripheralMode(cpu, spi, warn) {
  const own = { write: cpu.writeHooks[SPDR] };
  const p = { selected: false, shifting: false, joined: false, loaded: false, shift: 0xff, buffer: 0, seen: 0 };
  const enabled = () => (cpu.data[SPCR] & (SPE | MSTR)) === SPE;
  const flags = (clear) => {
    cpu.data[SPSR] &= ~clear;
    if ((clear & SPIF) !== 0) {
      cpu.clearInterrupt(spi.SPI);
    }

    p.seen = 0;
  };

  cpu.readHooks[SPSR] = () => {
    p.seen = cpu.data[SPSR] & (SPIF | WCOL);
    return cpu.data[SPSR];
  };
  cpu.readHooks[SPDR] = () => {
    if (!enabled()) {
      return cpu.data[SPDR];
    }

    flags(p.seen);
    return p.buffer;
  };
  cpu.writeHooks[SPDR] = (value, ...rest) => {
    if (!enabled()) {
      return own.write(value, ...rest);
    }

    flags(p.seen);
    if (p.shifting) {
      cpu.data[SPSR] |= WCOL;
      warn('SPI peripheral: SPDR written after the byte had begun (WCOL)');
    } else {
      p.shift = value;
      p.loaded = true;
    }

    return true;
  };

  return {
    select(low) {
      p.selected = low;
      p.shifting = false;
      p.joined = low && enabled();
    },
    // the first clock edge of a byte: what goes out is what the shift register has
    begin(mode) {
      if (!enabled() || !p.selected) {
        return 0xff;
      }

      const own = (cpu.data[SPCR] >> 2) & 3;
      if (mode !== own) {
        warn(`SPI peripheral: in mode ${own}, the controller in mode ${mode}`);
      }

      if (!p.loaded) {
        warn(`SPI peripheral: nothing to send in time: the controller gets its own last byte (${p.shift})`);
      }

      p.shifting = true;
      return p.shift;
    },
    // its last sampled bit
    end(value) {
      if (!enabled() || !p.selected || !p.shifting) {
        return;
      }

      if ((cpu.data[SPSR] & SPIF) !== 0) {
        warn(`SPI peripheral: a byte lost, not read in time (${p.buffer})`);
      }

      Object.assign(p, { shifting: false, loaded: false, shift: value, buffer: value });
      cpu.setInterruptFlag(spi.SPI);
    },
  };
}
