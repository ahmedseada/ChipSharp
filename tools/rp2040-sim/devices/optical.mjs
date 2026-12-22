// Four optical sensors, each as its datasheet (or, for the VL53L0X, ST's API) describes its registers, with readings
// that stay still (but for the APDS-9960's gestures and the MAX30102's pulse):
//
//   tcs34725   ams's TCS34725 (TAOS135), at 0x29: each transfer's first byte is the command (bit 7 set; bits 6:5 01
//              for registers one after another, 00 for the same one again; bits 4:0 the register); ENABLE (0x00: PON
//              bit 0, AEN bit 1), ATIME (0x01), CONTROL (0x0F), the id (0x12, 0x44), STATUS (0x13: AVALID, bit 0, once
//              an integration of (256 - ATIME) x 2.4 ms has ended since AEN), and clear, red, green, blue at 0x14 to
//              0x1B, least significant byte first: 2400, 1200, 600, 300 (an orange light: (127, 63, 31)).
//   apds9960   Broadcom's APDS-9960 (AV02-4191EN), at 0x39: the id (0x92, 0xAB); ENABLE (0x80); STATUS (0x93: AVALID
//              and PVALID once PON and AEN, PEN are on and a cycle of (256 - ATIME) x 2.78 ms has ended); clear, red,
//              green, blue at 0x94 to 0x9B, least significant byte first: the same 2400, 1200, 600, 300; the proximity
//              (0x9C) 42. Reading the counts clears AVALID, reading the proximity PVALID, until the next cycle ends.
//              apds9960@up, @down, @left or @right: a hand that swipes over it that way once a second, 0.5 s after GEN
//              is on, for 0.3 s, as the datasheet's figure 11 draws it (the photodiode opposite to the motion sees more
//              of it as it enters, less as it leaves; 8 counts with nothing there). PDATA is then the four together / 2;
//              GMODE (0xAB bit 0) is set when it reaches GPENTH (0xA0), a dataset (U, D, L, R from 0xFC) goes into the
//              FIFO every 1.4 ms + GWTIME (0xA3), GFLVL (0xAE) counts them, 32 at most (the newest are lost), and GMODE
//              is clear again once all four are below GEXTH (0xA1) as often as GEXPERS (0xA2) says. No swipe unless one
//              is given: GFLVL reads 0.
//   max30102   Maxim's MAX30102 (19-7740), at 0x57: the part id (0xFF, 0x15); MODE (0x09: RESET bit 6, which clears
//              itself; MODE bits 2:0); the FIFO's pointers (0x04 to 0x06) and data (0x07, which does not move the
//              register pointer: six bytes a sample in SpO2 mode, the red LED's then the infrared's, 18 bits each); the
//              sample rate (0x0A's SPO2_SR) / the samples averaged (0x08's SMP_AVE) samples a second, 32 kept: a full
//              FIFO loses the new ones, which the overflow counter counts until a sample is read (without rollover), or
//              goes on round over the oldest (with it: the pointers of a full one are an empty one's); a finger with a
//              pulse: infrared 120000 - 1500 sin(2 pi f t), red 90000 - 1000 sin(...), f the pulse's rate
//              (max30102@<beats a minute>, 72 unless given); the die temperature (0x1F, 0x20) -3.75 C (-4 and 4
//              sixteenths), ready 29 ms after 0x21's TEMP_EN is written, which then reads 0 again.
//   vl53l0x    ST's VL53L0X, at 0x29: its pages (0xFF chooses one; each its own registers); the model id (0xC0) 0xEE;
//              the stop variable (0x91 on page 1) 0x3C; the SPAD information on page 7 (0x83 reads 0x10 once written
//              0, 0x92 reads 0x85: five aperture SPADs) and the SPAD map at 0xB0 (all set); SYSRANGE_START (0x00 on
//              page 0: bit 0 starts a measurement and reads 0 again at once); RESULT_INTERRUPT_STATUS (0x13: 0x04
//              once a measurement has ended, 1 ms for a calibration (SYSTEM_SEQUENCE_CONFIG 0x01 or 0x02), 33 ms for a
//              range; SYSTEM_INTERRUPT_CLEAR, 0x0B, clears it); the result (0x14: range status 11 << 3; 0x1E and 0x1F
//              the range, most significant byte first): vl53l0x@<mm> (291 unless given), or vl53l0x@none (8190 mm,
//              status 4).
//
// Each prints a line of what a program changes or starts: "TCS34725 0x29 on, 50.4 ms, gain 4x", "APDS-9960 0x39
// colour, proximity, wait", "MAX30102 0x57 SpO2, 100 samples a second, 7.0 mA", "VL53L0X 0x29 range: sequence e8, final
// range timeout 02 90" (what ST's API works out for 33 ms).

import { RegisterDevice } from './registers.mjs';

const TCS_GAINS = [1, 4, 16, 60];

export class Tcs34725 {
  constructor(address, clock, log) {
    this.name = 'TCS34725';
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.registers = new Uint8Array(32);
    this.registers[0x12] = 0x44;
    this.registers[0x01] = 0xff;
    this.pointer = 0;
    this.increment = true;
    this.chosen = false;
    this.convertingSince = null;
    this.shown = null;
  }

  start(read) {
    if (!read) {
      this.chosen = false;
    }

    return true;
  }

  write(value) {
    if (!this.chosen) {
      if ((value & 0x80) === 0) {
        return false; // not a command
      }

      this.pointer = value & 0x1f;
      this.increment = ((value >> 5) & 3) === 1;
      this.chosen = true;
      return true;
    }

    this.registers[this.pointer] = value;
    if (this.pointer === 0x00) {
      const on = (value & 0x03) === 0x03;
      this.convertingSince = on ? (this.convertingSince ?? this.clock.nanos) : null;
    }

    this.advance();
    return true;
  }

  read() {
    const value = this.value(this.pointer);
    this.advance();
    return value;
  }

  advance() {
    if (this.increment) {
      this.pointer = (this.pointer + 1) & 0x1f;
    }
  }

  integrationNanos() {
    return (256 - this.registers[0x01]) * 2.4e6;
  }

  value(register) {
    if (register === 0x13) {
      const valid = this.convertingSince !== null && this.clock.nanos - this.convertingSince >= this.integrationNanos();
      return valid ? 0x01 : 0x00;
    }

    if (register >= 0x14 && register <= 0x1b) {
      const word = [2400, 1200, 600, 300][(register - 0x14) >> 1];
      return register & 1 ? word >> 8 : word & 0xff;
    }

    return this.registers[register];
  }

  stop() {
    const enable = this.registers[0x00];
    const shown = (enable & 0x03) === 0x03
      ? `on, ${((256 - this.registers[0x01]) * 2.4).toFixed(1)} ms, gain ${TCS_GAINS[this.registers[0x0f] & 3]}x`
      : (enable & 0x01) !== 0 ? 'powered, converters off' : 'asleep';
    if (shown !== this.shown && (this.shown !== null || enable !== 0)) {
      this.log(`TCS34725 0x${this.address.toString(16)} ${shown}`);
    }

    this.shown = shown;
  }
}

const APDS_WAITS = [0, 2.8, 5.6, 8.4, 14, 22.4, 30.8, 39.2]; // GWTIME, milliseconds
const APDS_EXITS = [1, 2, 4, 7];                               // GEXPERS

// Which way a hand swipes, for apds9960@<way>.
export function parseSwipe(text) {
  return ['up', 'down', 'left', 'right'].includes(text) ? text : null;
}

export class Apds9960 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('APDS-9960');
    this.swipe = at === null || at === undefined ? null : parseSwipe(at);
    this.fifo = [];           // datasets of four bytes
    this.gestureMode = false;
    this.below = 0;           // the datasets below GEXTH running
    this.lookedAt = 0;        // the time up to which the gesture engine has run
    this.colourRead = 0;      // the cycles ended when the counts, or the proximity, were last read
    this.proximityRead = 0;
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.registers[0x81] = 0xff;
    this.registers[0x90] = 0x01;
    this.since = null;
  }

  // The four photodiodes' counts at a time, with a hand coming by or nothing there.
  photodiodes(nanos) {
    const seconds = this.since === null ? 0 : (nanos - this.since) / 1e9 - 0.5;
    const place = seconds < 0 ? -9 : ((seconds % 1) / 0.3) * 4 - 2; // the hand's place along its way: -2 to 2 over the sensor
    const sees = (centre) => Math.round(8 + 90 * Math.exp(-(((place - centre) / 0.8) ** 2)));
    const [first, last, side] = [sees(-0.25), sees(0.25), sees(0)];
    switch (this.swipe) {
      case 'down': return [first, last, side, side];
      case 'up': return [last, first, side, side];
      case 'right': return [side, side, first, last];
      case 'left': return [side, side, last, first];
      default: return [8, 8, 8, 8];
    }
  }

  proximityAt(nanos) {
    return this.swipe === null ? 42 : Math.min(this.photodiodes(nanos).reduce((sum, count) => sum + count, 0) >> 1, 255);
  }

  // Runs the gesture engine up to now, a dataset at a time.
  runGestures() {
    if (this.swipe === null || this.since === null || (this.registers[0x80] & 0x44) !== 0x44) {
      this.lookedAt = this.clock.nanos;
      return;
    }

    const step = (1.4 + APDS_WAITS[this.registers[0xa3] & 7]) * 1e6;
    for (; this.lookedAt + step <= this.clock.nanos; this.lookedAt += step) {
      const counts = this.photodiodes(this.lookedAt + step);
      if (!this.gestureMode) {
        this.gestureMode = this.proximityAt(this.lookedAt + step) >= this.registers[0xa0];
        this.below = 0;
        continue;
      }

      if (this.fifo.length < 32) {
        this.fifo.push(counts);
      }

      this.below = counts.every((count) => count < this.registers[0xa1]) ? this.below + 1 : 0;
      this.gestureMode = this.below < APDS_EXITS[this.registers[0xa2] & 3];
    }
  }

  // The colour and proximity cycles ended since the chip was turned on.
  cycles() {
    return this.since === null ? 0
      : Math.floor((this.clock.nanos - this.since - 7e6) / ((256 - this.registers[0x81]) * 2.78e6 + 3.5e6));
  }

  read() {
    this.runGestures();
    if (this.pointer < 0xfc) {
      return super.read();
    }

    // the FIFO's oldest dataset, gone once its last byte is read; then its first byte again
    const value = this.fifo.length > 0 ? this.fifo[0][this.pointer - 0xfc] : 0;
    if (this.pointer === 0xff) {
      this.fifo.shift();
    }

    this.pointer = this.pointer === 0xff ? 0xfc : this.pointer + 1;
    return value;
  }

  written(register, value) {
    if (register === 0xab) {
      if ((value & 0x04) !== 0) {
        this.fifo = [];
        this.registers[0xab] &= ~0x04;
      }

      this.gestureMode = (value & 0x01) !== 0;
    }

    if (register !== 0x80) {
      return;
    }

    this.colourRead = 0;
    this.proximityRead = 0;
    this.lookedAt = this.clock.nanos;

    const names = [[0x02, 'colour'], [0x04, 'proximity'], [0x08, 'wait'], [0x40, 'gestures']]
      .filter(([bit]) => (value & 0x01) !== 0 && (value & bit) !== 0).map(([, name]) => name);
    this.since = (value & 0x01) !== 0 ? this.clock.nanos : null;
    this.log(`APDS-9960 0x${this.address.toString(16)} ${names.length > 0 ? names.join(', ') : 'off'}`);
  }

  value(register) {
    const enable = this.registers[0x80];
    const cycles = this.cycles();
    const cycled = cycles > 0;
    switch (register) {
      case 0x92:
        return 0xab;
      case 0x93:
        return ((enable & 0x02) !== 0 && cycles > this.colourRead ? 0x01 : 0) |
          ((enable & 0x04) !== 0 && cycles > this.proximityRead ? 0x02 : 0);
      case 0x9c:
        this.proximityRead = cycles;
        return cycled && (enable & 0x04) !== 0 ? this.proximityAt(this.clock.nanos) : 0;
      case 0xab:
        return (this.registers[0xab] & 0xfe) | (this.gestureMode ? 1 : 0);
      case 0xae:
        return this.fifo.length;
      case 0xaf:
        return this.fifo.length > 0 ? 1 : 0;
      default:
        if (register >= 0x94 && register <= 0x9b) {
          this.colourRead = cycles;
          if (!cycled || (enable & 0x02) === 0) {
            return 0;
          }

          const word = [2400, 1200, 600, 300][(register - 0x94) >> 1];
          return register & 1 ? word >> 8 : word & 0xff;
        }

        return this.registers[register];
    }
  }
}

const MAX_RATES = [50, 100, 200, 400, 800, 1000, 1600, 3200];
const MAX_AVERAGES = [1, 2, 4, 8, 16, 32, 32, 32];

export function parseRate(text) {
  return /^\d+$/.test(text) && Number(text) >= 30 && Number(text) <= 240 ? Number(text) : null;
}

export class Max30102 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('MAX30102');
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.bpm = at === null || at === undefined ? 72 : parseRate(at);
    this.reset();
  }

  reset() {
    this.registers.fill(0);
    this.registers[0xfe] = 0x03;
    this.registers[0xff] = 0x15;
    this.produced = 0;        // the samples made since baseNanos
    this.baseNanos = this.clock.nanos;
    this.putIn = 0;           // the samples put in the FIFO so far
    this.takenOut = 0;        // the samples taken out
    this.overflow = 0;
    this.byteOfSample = 0;
    this.sampleBytes = null;
    this.temperatureAt = null; // when the die's temperature will be ready
  }

  // The samples a second the FIFO gets, 0 unless in SpO2 or heart-rate mode.
  rate() {
    const mode = this.registers[0x09] & 0x07;
    if ((this.registers[0x09] & 0x80) !== 0 || (mode !== 2 && mode !== 3)) {
      return 0;
    }

    return MAX_RATES[(this.registers[0x0a] >> 2) & 7] / MAX_AVERAGES[this.registers[0x08] >> 5];
  }

  // Puts in the FIFO the samples made since the last look.
  catchUp() {
    const rate = this.rate();
    if (rate === 0) {
      this.baseNanos = this.clock.nanos;
      this.produced = 0;
      return;
    }

    const due = Math.floor(((this.clock.nanos - this.baseNanos) * rate) / 1e9);
    for (; this.produced < due; this.produced++) {
      if (this.putIn - this.takenOut >= 32) {
        if ((this.registers[0x08] & 0x10) !== 0) {
          this.takenOut++; // rollover: the oldest goes
        } else {
          this.overflow = Math.min(this.overflow + 1, 31);
          continue;
        }
      }

      this.putIn++;
    }
  }

  // The red and infrared of sample n, from the start of sampling.
  sample(n) {
    const rate = this.rate() || 100;
    const phase = 2 * Math.PI * (this.bpm / 60) * (n / rate);
    return [Math.round(90000 - 1000 * Math.sin(phase)), Math.round(120000 - 1500 * Math.sin(phase))];
  }

  write(value) {
    if (this.chosen) {
      this.catchUp();
    }

    return super.write(value);
  }

  written(register, value) {
    if (register === 0x09) {
      if ((value & 0x40) !== 0) {
        this.reset();
        return;
      }

      this.baseNanos = this.clock.nanos;
      this.produced = 0;
    } else if (register >= 0x04 && register <= 0x06) {
      // the pointers written (0 by a program): the FIFO empty from now on
      this.putIn = this.registers[0x04];
      this.takenOut = this.registers[0x06];
      this.overflow = this.registers[0x05];
      this.baseNanos = this.clock.nanos;
      this.produced = 0;
      this.byteOfSample = 0;
    } else if (register === 0x21 && (value & 0x01) !== 0) {
      this.temperatureAt = this.clock.nanos + 29e6;
    } else if (register === 0x0d) {
      const rate = this.rate();
      this.log(`MAX30102 0x${this.address.toString(16)} ${(this.registers[0x09] & 7) === 3 ? 'SpO2' : 'heart rate'}, ` +
        `${rate} samples a second, ${(this.registers[0x0c] * 0.2).toFixed(1)} mA`);
    }
  }

  read() {
    this.catchUp();
    if (this.temperatureAt !== null && this.clock.nanos >= this.temperatureAt) {
      this.temperatureAt = null;
      this.registers[0x1f] = 0xfc;
      this.registers[0x20] = 4;
      this.registers[0x21] = 0;
      this.registers[0x01] |= 0x02;
    }

    if (this.pointer !== 0x07) {
      const value = this.value(this.pointer);
      if (this.pointer === 0x01) {
        this.registers[0x01] = 0; // read clears the interrupt status
      }

      this.pointer = (this.pointer + 1) & 0xff;
      return value;
    }

    // FIFO_DATA: the pointer stays; six bytes a sample
    if (this.byteOfSample === 0) {
      if (this.putIn === this.takenOut) {
        return 0;
      }

      const [red, infrared] = this.sample(this.takenOut);
      this.sampleBytes = [red >> 16, (red >> 8) & 0xff, red & 0xff, infrared >> 16, (infrared >> 8) & 0xff, infrared & 0xff];
    }

    const value = this.sampleBytes[this.byteOfSample];
    this.byteOfSample++;
    if (this.byteOfSample === 6) {
      this.byteOfSample = 0;
      this.takenOut++;
      this.overflow = 0; // a sample read out resets it
    }

    return value;
  }

  value(register) {
    switch (register) {
      case 0x04:
        return this.putIn & 31;
      case 0x05:
        return this.overflow;
      case 0x06:
        return this.takenOut & 31;
      case 0x09:
        return this.registers[0x09] & ~0x40;
      default:
        return this.registers[register];
    }
  }
}

export function parseRange(text) {
  if (text === 'none') {
    return { millimeters: 8190, status: 4 };
  }

  return /^\d+$/.test(text) && Number(text) <= 2000 ? { millimeters: Number(text), status: 11 } : null;
}

export class Vl53l0x {
  constructor(address, clock, log, at) {
    this.name = 'VL53L0X';
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.range = at === null || at === undefined ? { millimeters: 291, status: 11 } : parseRange(at);
    this.pages = new Map();
    this.page = 0;
    this.pointer = 0;
    this.chosen = false;
    this.doneAt = null;
    this.interrupt = 0;
    this.strobed = false;
    this.registersOf(0)[0xb0] = 0xff;
    this.registersOf(0).fill(0xff, 0xb0, 0xb6);
    this.registersOf(0)[0xc0] = 0xee;
    this.registersOf(1)[0x91] = 0x3c;
  }

  registersOf(page) {
    if (!this.pages.has(page)) {
      this.pages.set(page, new Uint8Array(256));
    }

    return this.pages.get(page);
  }

  start(read) {
    if (!read) {
      this.chosen = false;
    }

    return true;
  }

  write(value) {
    if (!this.chosen) {
      this.pointer = value;
      this.chosen = true;
      return true;
    }

    const register = this.pointer;
    this.pointer = (this.pointer + 1) & 0xff;
    if (register === 0xff) {
      this.page = value;
      return true;
    }

    const registers = this.registersOf(this.page);
    registers[register] = value;
    if (this.page === 7 && register === 0x83) {
      this.strobed = value === 0;
    } else if (this.page === 0 && register === 0x00 && (value & 0x01) !== 0) {
      const sequence = this.registersOf(0)[0x01];
      const calibration = sequence === 0x01 || sequence === 0x02;
      if (!calibration) {
        const page0 = this.registersOf(0);
        this.log(`VL53L0X 0x${this.address.toString(16)} range: sequence ${hex(sequence)}, final range timeout ` +
          `${hex(page0[0x71])} ${hex(page0[0x72])}`);
      }

      this.doneAt = this.clock.nanos + (calibration ? 1e6 : 33e6);
    } else if (this.page === 0 && register === 0x0b && (value & 0x01) !== 0) {
      this.interrupt = 0;
      this.doneAt = null;
    }

    return true;
  }

  read() {
    const register = this.pointer;
    this.pointer = (this.pointer + 1) & 0xff;
    if (register === 0xff) {
      return this.page;
    }

    if (this.page === 7 && register === 0x83) {
      return this.strobed ? 0x10 : this.registersOf(7)[0x83];
    }

    if (this.page === 7 && register === 0x92) {
      return 0x85;
    }

    if (this.page !== 0) {
      return this.registersOf(this.page)[register];
    }

    const registers = this.registersOf(0);
    if (this.doneAt !== null && this.clock.nanos >= this.doneAt) {
      this.interrupt = 0x04;
    }

    switch (register) {
      case 0x00:
        return registers[0x00] & ~0x01;
      case 0x13:
        return this.interrupt;
      case 0x14:
        return this.range.status << 3;
      case 0x1e:
        return this.range.millimeters >> 8;
      case 0x1f:
        return this.range.millimeters & 0xff;
      default:
        return registers[register];
    }
  }

  stop() {}
}

function hex(value) {
  return value.toString(16).padStart(2, '0');
}
