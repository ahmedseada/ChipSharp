// An infrared thermometer and two light sensors on an I2C bus, each as its maker's datasheet describes it, at what it
// sees, which stays still. Each is as slow as its datasheet lets it be, so that a program that reads too early gets what the
// chip has then: nothing, or its last measurement.
//
//   mlx90614   Melexis's MLX90614 (3901090614, Rev 021), at 0x5A: SMBus words of the RAM (0x06 T_A, 0x07 T_OBJ1), the low byte
//              first, then the PEC of the whole transfer, its address bytes included. The datasheet's example, 0x3AF7 (28.75
//              C), and 0x3A1C (24.37 C) of its own; 0 until 325 ms after power-up (T_valid is 250 ms typical; 30 % more).
//                mlx90614@badpec   every second word has a wrong PEC
//                mlx90614@flag     the object's error flag (bit 15) is set
//   veml7700   Vishay's VEML7700 (84286, Rev. 1.8, and its application note 84323), at 0x10: 16-bit registers, the low byte
//              first; ALS_CONF_0 (0x00) 0x0001 at power-up; ALS (0x04) and WHITE (0x05) are renewed 2.5 ms and an
//              integration time, 30 % longer than its name, after ALS_SD goes 0, and keep the last before that (0 at first);
//              the ID (0x07) 0xC481. The light is 1658 lx unless given (veml7700@<lux>, up to 140000): the counts are what the
//              application note's correction makes that of, so 5581 at a gain of 1/4 and 100 ms, its example; 65535 at most;
//              WHITE is 1.5 times ALS.
//   ltr390     Lite-On's LTR-390UV (DS86-2015-0004, V1.1), at 0x53: MAIN_CTRL (0x00), the rate and resolution (0x04), the
//              gain (0x05), PART_ID (0x06) 0xB2, MAIN_STATUS (0x07: bit 5 after power-up, bit 3 with new data; reading it clears
//              both), the light at 0x0D and the UV at 0x10, 20 bits, the low byte first. A measurement begins 10 ms after
//              MAIN_CTRL turns the sensor on (section 4.3's longest) and takes its conversion time, a fifth longer; the next
//              begins a period after it did. Turned off, it ends the one that runs and has its data then (section 8.1). A light of
//              200 lx (1000 counts at a gain of 3 and 18 bits) and a UV index of 5.5 (12650 at 18 and 20 bits), or
//              ltr390@<lux>:<UV index in hundredths>.
//
// They print what a program changes: "VEML7700 gain 1/8, 100 ms", "LTR390 0x53 UV, 20 bits, gain 18".

import { RegisterDevice } from './registers.mjs';
import { WordRegisterDevice } from './word-registers.mjs';

const MS = 1e6;

// The SMBus PEC: the CRC-8 of x^8 + x^2 + x + 1.
function pec(bytes) {
  let crc = 0;
  for (const byte of bytes) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit++) {
      crc = crc & 0x80 ? ((crc << 1) ^ 0x07) & 0xff : crc << 1;
    }
  }

  return crc;
}

export class Mlx90614 {
  constructor(address, clock, at) {
    this.name = 'MLX90614';
    this.address = address;
    this.clock = clock;
    this.option = at;
    this.command = 0;
    this.reply = [];
    this.words = 0;
  }

  start(read) {
    if (read) {
      const ready = this.clock.nanos >= 325 * MS;
      const word = !ready ? 0 : this.command === 0x07 ? 0x3af7 | (this.option === 'flag' ? 0x8000 : 0)
        : this.command === 0x06 ? 0x3a1c : 0;
      const bytes = [this.address << 1, this.command, (this.address << 1) | 1, word & 0xff, word >> 8];
      this.reply = [bytes[3], bytes[4], pec(bytes) ^ (this.option === 'badpec' && this.words++ % 2 === 1 ? 0x10 : 0)];
    }

    this.chosen = false;
    return true;
  }

  write(value) {
    if (this.chosen) {
      return true; // it takes no write here: the driver sends none
    }

    this.command = value;
    this.chosen = true;
    return true;
  }

  read() {
    return this.reply.shift() ?? 0xff;
  }

  stop() {}
}

const GAINS = [1, 2, 1 / 8, 1 / 4]; // ALS_GAIN
const TIMES = { 12: 25, 8: 50, 0: 100, 1: 200, 2: 400, 3: 800 }; // ALS_IT, in milliseconds

// The application note's correction of a light beyond 1000 lx (Fig. 9), and the sensor's own value for a true one.
const corrected = (x) => 6.0135e-13 * x ** 4 - 9.3924e-9 * x ** 3 + 8.1488e-5 * x ** 2 + 1.0023 * x;
function uncorrected(lux) {
  let low = 0;
  let high = 24_100;
  for (let i = 0; i < 60; i++) {
    const middle = (low + high) / 2;
    [low, high] = corrected(middle) < lux ? [middle, high] : [low, middle];
  }

  return low;
}

export function parseLux(text) {
  return /^\d{1,6}$/.test(text) && Number(text) <= 140_000 ? Number(text) : null;
}

export class Veml7700 extends WordRegisterDevice {
  constructor(address, clock, log, at) {
    super('VEML7700');
    this.clock = clock;
    this.log = log;
    this.lux = at === null ? 1658.35 : parseLux(at);
    this.words[0x00] = 0x0001;
    this.words[0x07] = 0xc481;
    this.since = null;         // when it began to measure with the settings it has
    this.last = [0, 0];        // ALS, WHITE as they were before
  }

  // Its bytes go the other way round than the other word devices': the low one first.
  read() {
    const word = this.value(this.pointer);
    return this.index++ % 2 === 0 ? word & 0xff : word >> 8;
  }

  written(register, word) {
    const swapped = ((word & 0xff) << 8) | (word >> 8);
    this.words[register] = this.before ?? 0; // the settings the data were measured with, for value below
    if (register === 0x00) {
      this.last = [this.value(0x04), this.value(0x05)];
      this.since = (swapped & 1) === 0 ? this.clock.nanos : null;
      this.words[0x00] = swapped;
      this.log(`VEML7700 ${(swapped & 1) !== 0 ? 'shut down' : `gain ${['1', '2', '1/8', '1/4'][(swapped >> 11) & 3]}, ${this.time} ms`}`);
    } else {
      this.words[register] = swapped;
    }
  }

  writable(register) {
    this.before = this.words[register];
    return register <= 0x03;
  }

  get time() {
    return TIMES[(this.words[0x00] >> 6) & 15] ?? 100;
  }

  value(register) {
    if (register !== 0x04 && register !== 0x05) {
      return this.words[register];
    }

    if (this.since === null || this.clock.nanos - this.since < (2.5 + this.time * 1.3) * MS) {
      return this.last[register - 0x04];
    }

    const gain = GAINS[(this.words[0x00] >> 11) & 3];
    const step = (0.0042 * 2 * 800) / gain / this.time;
    const seen = gain < 1 ? uncorrected(this.lux) : this.lux;
    return Math.min(65_535, Math.round((seen / step) * (register === 0x05 ? 1.5 : 1)));
  }
}

const LTR_GAINS = [1, 3, 6, 9, 18];
const LTR_BITS = [20, 19, 18, 17, 16, 13];
const LTR_CONVERSIONS = [400, 200, 100, 50, 25, 12.5]; // milliseconds
const LTR_PERIODS = [25, 50, 100, 200, 500, 1000, 2000, 2000];

export function parseSun(text) {
  const match = /^(\d{1,6}):(\d{1,4})$/.exec(text);
  return match === null ? null : { lux: Number(match[1]), uvi: Number(match[2]) / 100 };
}

export class Ltr390 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('LTR390');
    this.clock = clock;
    this.log = (text) => log(`LTR390 0x${address.toString(16)} ${text}`);
    this.sun = at === null ? { lux: 200, uvi: 5.5 } : parseSun(at);
    this.registers[0x04] = 0x22;
    this.registers[0x05] = 0x01;
    this.registers[0x06] = 0xb2;
    this.status = 0x20;
    this.running = null;       // the measurement that runs: { uv, begins, ends, next, counts }
  }

  begin(at) {
    const uv = (this.registers[0x00] & 0x08) !== 0;
    const resolution = Math.min(5, (this.registers[0x04] >> 4) & 7);
    const gain = LTR_GAINS[Math.min(4, this.registers[0x05] & 7)];
    const factor = 2 ** (LTR_BITS[resolution] - 18); // the counts double with each bit, as the integration time does
    const counts = uv ? (this.sun.uvi * 2300 * gain * factor) / 18 / 4 : (this.sun.lux * gain * factor) / 0.6;
    const conversion = LTR_CONVERSIONS[resolution] * 1.2;
    const period = Math.max(LTR_PERIODS[this.registers[0x04] & 7], conversion);
    this.running = { uv, begins: at, ends: at + conversion * MS, next: at + period * MS,
      counts: Math.min(2 ** LTR_BITS[resolution] - 1, Math.round(counts)) };
  }

  // Ends every measurement whose time has come.
  update() {
    while (this.running !== null && this.clock.nanos >= this.running.ends) {
      const { uv, counts, next } = this.running;
      this.registers.set([counts & 0xff, (counts >> 8) & 0xff, counts >> 16], uv ? 0x10 : 0x0d);
      this.status |= 0x08;
      this.running = null;
      if ((this.registers[0x00] & 0x02) !== 0) {
        this.begin(next);
      }
    }
  }

  start(read) {
    this.update();
    return super.start(read);
  }

  written(register, value) {
    if (register === 0x00) {
      if ((value & 0x02) !== 0) {
        this.begin(this.clock.nanos + 10 * MS);
        this.log(`${(value & 0x08) !== 0 ? 'UV' : 'light'}, ${LTR_BITS[Math.min(5, (this.registers[0x04] >> 4) & 7)]} bits, gain ` +
          `${LTR_GAINS[Math.min(4, this.registers[0x05] & 7)]}`);
      } else if (this.running !== null && this.running.begins > this.clock.nanos) {
        this.running = null; // it had not begun yet
      }
    }
  }

  value(register) {
    if (register === 0x07) {
      const status = this.status;
      this.status = 0;
      return status;
    }

    return this.registers[register];
  }
}
