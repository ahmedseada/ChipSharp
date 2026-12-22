// A clock, a DAC, a touch controller and an I/O expander, each as its datasheet describes it:
//
//   pcf8563    NXP's PCF8563 (Rev. 11.1), at 0x51: Control_status_1 (0x00, STOP bit 5) and _2 (0x01: AF bit 3, TF bit 2,
//              AIE bit 1; AF and TF only cleared by a 0), the time from 0x02 in BCD (VL_seconds with VL in bit 7,
//              minutes, hours, days, weekdays 0 to 6, Century_months with C in bit 7, years), the alarm (0x09 to 0x0C,
//              AE in bit 7: not compared) and CLKOUT_control (0x0D). It keeps time with the simulation's clock as the
//              DS1307 model does (ds1307.mjs): a start copies the time in, a write of the time sets the clock when the
//              transfer stops. pcf8563 (the PC's time), pcf8563@2026-12-22T18:00:00, or pcf8563@halted (a new chip: VL
//              set, from 1 January 2000). AF is set when the hour and minute the alarm compares come round.
//   mcp4725    Microchip's MCP4725 (DS22039D), at 0x60 to 0x67: the fast-mode write (two bytes, PD in bits 5:4), the
//              write of the DAC register (0x40 + PD x 2, then two data bytes) and of the DAC and the EEPROM (0x60
//              + PD x 2: RDY/BSY reads 0 for 50 ms, the longest its datasheet gives, and a write in that time is not
//              taken), and the read (five bytes: status, the DAC register, the EEPROM). The EEPROM holds 2048 from the
//              factory, half the supply (table 5-3), and the output starts there.
//   mpr121     NXP's MPR121 (Rev. 4), at 0x5A to 0x5D: 8-bit registers; the touch status (0x00, 0x01), the filtered
//              data (0x04 on) and the baselines (0x1E on) of the electrodes ECR (0x5E) runs, from the first reading on
//              (the samples of 0x5D's SFI x its ESI). With the auto-configuration on (0x7B's ACE) an untouched electrode
//              reads its target (0x7F x 4), without it 800; a touched one 30 less, and it counts as touched when that is
//              more than its touch threshold (0x41 on). A soft reset (0x63 to 0x80) puts CONFIG1 (0x5C) at 0x10 and
//              CONFIG2 (0x5D) at 0x24; registers 0x2B to 0x5D and 0x5F to 0x7F written while electrodes run are not
//              taken (printed). mpr121@<touched electrodes, as a number: 5 for 0 and 2> (none unless given), or
//              mpr121@overcurrent: OVCF (0x01 bit 7) set and stop mode once it has run, as with REXT's current too
//              high.
//   pcf8575    NXP's or TI's PCF8575, at 0x20 to 0x27: a write is P07..P00 then P17..P10, and so on in pairs; a read
//              gives the pins' levels in the same order: what was written, and 0 where pcf8575@<pins held low, as a
//              number: 32768 for P17> pulls a pin written 1 low.
//
// What each prints: "PCF8563 0x51 set to 2026-12-22 18:00:00 (Tuesday, weekday 2), running", "PCF8563 0x51 CLKOUT off",
// "PCF8563 0x51 alarm at 06:30", "MCP4725 0x60 output 2048 of 4096", "MCP4725 0x60 stored 0", "MCP4725 0x60 off, 500 kOhm
// to GND", "MPR121 0x5a running 12 electrodes", "MPR121 0x5a write 41 refused: electrodes running".

import { RegisterDevice } from './registers.mjs';
import { parseStart } from './ds1307.mjs';

const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

function toBcd(value) {
  return ((Math.floor(value / 10) % 10) << 4) | (value % 10);
}

function fromBcd(value) {
  return (value >> 4) * 10 + (value & 0x0f);
}

export class Pcf8563 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('PCF8563');
    this.address = address;
    this.clock = clock;
    this.log = log;
    const { ms, halted } = parseStart(at ?? undefined);
    this.baseMs = Math.floor(ms / 1000) * 1000;
    this.baseNanos = clock.nanos;
    this.century = false;
    this.lowVoltage = halted;
    this.wroteTime = false;
    this.alarmMinute = null;   // the minute (of the day) the alarm last fired in
    this.registers[0x0d] = 0x80; // CLKOUT 32768 Hz at power-on
    this.registers.fill(0x80, 0x09, 0x0d); // the alarm off
    this.copyTime();
  }

  now() {
    return this.baseMs + Math.floor((this.clock.nanos - this.baseNanos) / 1e9) * 1000;
  }

  copyTime() {
    const time = new Date(this.now());
    const r = this.registers;
    r[0x02] = toBcd(time.getUTCSeconds()) | (this.lowVoltage ? 0x80 : 0);
    r[0x03] = toBcd(time.getUTCMinutes());
    r[0x04] = toBcd(time.getUTCHours());
    r[0x05] = toBcd(time.getUTCDate());
    r[0x06] = time.getUTCDay();
    r[0x07] = toBcd(time.getUTCMonth() + 1) | (this.century ? 0x80 : 0);
    r[0x08] = toBcd(time.getUTCFullYear() % 100);

    // the alarm: the fields with AE clear must match
    const minute = time.getUTCHours() * 60 + time.getUTCMinutes();
    const compares = [[0x09, r[0x03]], [0x0a, r[0x04]], [0x0b, r[0x05]], [0x0c, r[0x06]]]
      .filter(([register]) => (r[register] & 0x80) === 0);
    if (compares.length > 0 && compares.every(([register, now]) => (r[register] & 0x7f) === now) &&
        this.alarmMinute !== minute) {
      r[0x01] |= 0x08;
      this.alarmMinute = minute;
    }
  }

  start(read) {
    if ((this.registers[0x00] & 0x20) === 0 && !this.wroteTime) {
      this.copyTime();
    }

    return super.start(read);
  }

  write(value) {
    if (this.chosen && this.pointer === 0x01) {
      // AF and TF are only cleared by a 0: a 1 leaves them as they are
      const old = this.registers[0x01];
      this.registers[0x01] = (value & 0x13) | (old & value & 0x0c);
      this.pointer = 0x02;
      return true;
    }

    return super.write(value);
  }

  written(register, value) {
    if (register >= 0x02 && register <= 0x08) {
      this.wroteTime = true;
    } else if (register === 0x0d) {
      const rates = ['32768 Hz', '1024 Hz', '32 Hz', '1 Hz'];
      this.log(`PCF8563 0x${this.address.toString(16)} CLKOUT ${(value & 0x80) !== 0 ? rates[value & 3] : 'off'}`);
    } else if (register === 0x0a && (value & 0x80) === 0) {
      const r = this.registers;
      this.log(`PCF8563 0x${this.address.toString(16)} alarm at ${String(fromBcd(value & 0x3f)).padStart(2, '0')}:` +
        `${String(fromBcd(r[0x09] & 0x7f)).padStart(2, '0')}`);
    }
  }

  stop() {
    if (!this.wroteTime) {
      return;
    }

    this.wroteTime = false;
    const r = this.registers;
    const year = 2000 + fromBcd(r[0x08]);
    const ms = Date.UTC(year, fromBcd(r[0x07] & 0x1f) - 1, fromBcd(r[0x05] & 0x3f), fromBcd(r[0x04] & 0x3f),
      fromBcd(r[0x03] & 0x7f), fromBcd(r[0x02] & 0x7f));
    this.baseMs = ms;
    this.baseNanos = this.clock.nanos;
    this.century = (r[0x07] & 0x80) !== 0;
    this.lowVoltage = (r[0x02] & 0x80) !== 0;
    const text = new Date(ms).toISOString().replace('T', ' ').slice(0, 19);
    this.log(`PCF8563 0x${this.address.toString(16)} set to ${text}${this.century ? ' (C set)' : ''} ` +
      `(${DAYS[r[0x06] & 7] ?? '?'}, weekday ${r[0x06] & 7}), ${(r[0x00] & 0x20) !== 0 ? 'stopped' : 'running'}` +
      `${this.lowVoltage ? ', VL set' : ''}`);
  }
}

export class Mcp4725 {
  constructor(address, clock, log) {
    this.name = 'MCP4725';
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.dac = 2048;
    this.powerDown = 0;
    this.eeprom = 2048;
    this.eepromPowerDown = 0;
    this.busyUntil = 0;
    this.bytes = [];
    this.index = 0;
  }

  start(read) {
    this.bytes = [];
    this.index = 0;
    return true;
  }

  write(value) {
    if (this.clock.nanos < this.busyUntil) {
      return true; // the EEPROM is being written: acknowledged, and not taken
    }

    this.bytes.push(value & 0xff);
    const first = this.bytes[0];
    const fast = (first & 0xc0) === 0;
    // fast mode: pairs of bytes, each a write; the others: three bytes
    if (fast && this.bytes.length === 2) {
      this.output(((first & 0x0f) << 8) | this.bytes[1], (first >> 4) & 3);
      this.bytes = [];
    } else if (!fast && this.bytes.length === 3) {
      const step = (this.bytes[1] << 4) | (this.bytes[2] >> 4);
      const pd = (first >> 1) & 3;
      this.output(step, pd);
      if ((first & 0xe0) === 0x60) {
        this.eeprom = step;
        this.eepromPowerDown = pd;
        this.busyUntil = this.clock.nanos + 50e6;
        this.log(`MCP4725 0x${this.address.toString(16)} stored ${step}`);
      }

      this.bytes = [];
    }

    return true;
  }

  output(step, pd) {
    this.dac = step;
    this.powerDown = pd;
    const name = `MCP4725 0x${this.address.toString(16)}`;
    this.log(pd === 0 ? `${name} output ${step} of 4096` : `${name} off, ${['', '1', '100', '500'][pd]} kOhm to GND`);
  }

  read() {
    const ready = this.clock.nanos >= this.busyUntil;
    const state = [(ready ? 0x80 : 0) | (this.powerDown << 1), this.dac >> 4, (this.dac & 0x0f) << 4,
      (this.eepromPowerDown << 5) | (this.eeprom >> 8), this.eeprom & 0xff];
    const value = this.index < 5 ? state[this.index] : 0xff;
    this.index++;
    return value;
  }

  stop() {}
}

export function parseTouched(text) {
  if (text === 'overcurrent') {
    return text;
  }

  return /^\d+$/.test(text) && Number(text) <= 4095 ? Number(text) : null;
}

const MPR_SAMPLES = [4, 6, 10, 18]; // SFI

export class Mpr121 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('MPR121');
    this.address = address;
    this.clock = clock;
    this.log = log;
    const touched = at === null || at === undefined ? 0 : parseTouched(at);
    this.overCurrent = touched === 'overcurrent';
    this.touched = this.overCurrent ? 0 : touched;
    this.since = 0;       // when it began to run
    this.reset();
  }

  reset() {
    this.registers.fill(0);
    this.stopped = false; // by an over-current
    this.registers[0x5c] = 0x10;
    this.registers[0x5d] = 0x24;
  }

  running() {
    return Math.min(this.registers[0x5e] & 0x0f, 12);
  }

  write(value) {
    if (this.chosen) {
      const register = this.pointer;
      const locked = this.running() > 0 && ((register >= 0x2b && register <= 0x5d) || (register >= 0x5f && register <= 0x7f));
      if (locked) {
        this.log(`MPR121 0x${this.address.toString(16)} write ${register.toString(16).padStart(2, '0')} refused: ` +
          'electrodes running');
        this.pointer = (this.pointer + 1) & 0xff;
        return true;
      }
    }

    return super.write(value);
  }

  written(register, value) {
    if (register === 0x80 && value === 0x63) {
      this.reset();
    } else if (register === 0x5e) {
      const count = this.running();
      this.since = this.clock.nanos;
      this.log(`MPR121 0x${this.address.toString(16)} ${count > 0 ? `running ${count} electrodes` : 'stopped'}`);
    }
  }

  value(register) {
    const interval = MPR_SAMPLES[(this.registers[0x5d] >> 3) & 3] * 2 ** (this.registers[0x5d] & 7) * 1e6;
    const ready = this.running() > 0 && this.clock.nanos - this.since >= interval;
    if (this.overCurrent && ready) {
      this.registers[0x5e] &= 0xc0; // stop mode
      this.stopped = true;
    }

    const count = ready && !this.overCurrent ? this.running() : 0;
    const target = (this.registers[0x7b] & 1) !== 0 ? this.registers[0x7f] * 4 : 800;
    let mask = 0;
    for (let electrode = 0; electrode < count; electrode++) {
      if (((this.touched >> electrode) & 1) !== 0 && this.registers[0x41 + 2 * electrode] < 30) {
        mask |= 1 << electrode;
      }
    }

    if (register === 0x00) {
      return mask & 0xff;
    }

    if (register === 0x01) {
      return (mask >> 8) | (this.stopped ? 0x80 : 0);
    }

    if (register >= 0x04 && register <= 0x1b) {
      const electrode = (register - 0x04) >> 1;
      const data = electrode < count ? target - (((this.touched >> electrode) & 1) * 30) : 0;
      return register & 1 ? data >> 8 : data & 0xff;
    }

    if (register >= 0x1e && register <= 0x2a) {
      return register - 0x1e < count ? target >> 2 : 0;
    }

    return this.registers[register];
  }
}

export function parsePins(text) {
  return /^\d+$/.test(text) && Number(text) <= 65535 ? Number(text) : null;
}

export class Pcf8575 {
  constructor(address, log, at) {
    this.name = 'PCF8575';
    this.address = address;
    this.log = log;
    this.low = at === null || at === undefined ? 0 : parsePins(at);
    this.outputs = 0xffff;
    this.index = 0;
    this.pending = 0;
  }

  start(read) {
    this.index = 0;
    return true;
  }

  write(value) {
    if (this.index % 2 === 0) {
      this.pending = value & 0xff;
    } else {
      this.outputs = this.pending | ((value & 0xff) << 8);
    }

    this.index++;
    return true;
  }

  read() {
    const levels = this.outputs & ~this.low;
    const value = this.index % 2 === 0 ? levels & 0xff : levels >> 8;
    this.index++;
    return value;
  }

  stop() {}
}
