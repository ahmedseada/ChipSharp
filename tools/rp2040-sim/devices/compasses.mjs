// Two three-axis magnetometers, each as its datasheet describes its registers, in a field that stays still: 400 mG along
// X, -300 mG along Y and 500 mG along Z (707 mG in all; its horizontal part at atan2(-300, 400) = -36.87 degrees from
// X: a heading of 323.13 degrees). Each gives the field in its own counts for the range the program set, and nothing
// (zeros) until its first measurement has ended.
//
//   qmc5883l   QST's QMC5883L (13-52-04, Rev. A), at 0x0D: X, Y, Z at 0x00 to 0x05, least significant byte first; the
//              status at 0x06 (DRDY bit 0, 0 again once an output is read, until the next measurement; OVL bit 1); control
//              register 1 at 0x09 (MODE bits 1:0, 01 continuous; RNG bits 5:4, 00 2 G with 12000 counts a gauss, 01 8 G
//              with 3000); control register 2 at 0x0A (SOFT_RST, bit 7: the registers back to 0); the SET/RESET period
//              at 0x0B; the chip id at 0x0D, 0xFF. qmc5883l@overflow: OVL set.
//   hmc5883l   Honeywell's HMC5883L (Form #900405 Rev E), at 0x1E: configuration A (0x00, 0x10 at power-on), B (0x01,
//              GN bits 7:5, 0x20), the mode (0x02, 0x01: single); in continuous mode a first measurement two periods
//              of the output rate after the mode or a configuration is written, then one a period, and the first of them
//              at the gain there was before (table 9's text, table 12); X, Z and Y at 0x03 to 0x08, most significant byte
//              first, in the gain's counts (1370, 1090, 820, 660, 440, 390, 330, 230 a gauss); the identification
//              "H43" at 0x0A to 0x0C. hmc5883l@overflow: X reads -4096, as an overflowed axis does.
//
// Each prints a line when the program sets its range or mode:
//
//     QMC5883L 0x0d continuous, 200 Hz, 8 G, 512 samples
//     HMC5883L 0x1e continuous, gain 1090 a gauss, 8 samples at 15 Hz

import { RegisterDevice, setBigEndian } from './registers.mjs';

export const FIELD = { x: 400, y: -300, z: 500 }; // milligauss

const QMC_RATES = [10, 50, 100, 200];
const QMC_SAMPLES = [512, 256, 128, 64];
const HMC_GAINS = [1370, 1090, 820, 660, 440, 390, 330, 230];
const HMC_AVERAGES = [1, 2, 4, 8];
const HMC_RATES = ['0.75', '1.5', '3', '7.5', '15', '30', '75', 'reserved'];

export function parseCompass(text) {
  return text === 'overflow' ? { overflow: true } : null;
}

export class Qmc5883l extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('QMC5883L');
    this.address = address;
    this.clock = clock;
    this.since = 0;       // when it began to measure
    this.seen = 0;        // the measurements made when an output was last read
    this.log = log;
    this.overflow = at === 'overflow';
  }

  written(register, value) {
    if (register === 0x0a && (value & 0x80) !== 0) {
      // SOFT_RST: the registers as at power-on
      this.registers.fill(0);
      return;
    }

    if (register === 0x09) {
      this.since = this.clock.nanos;
      this.seen = 0;
      const mode = (value & 3) === 1 ? 'continuous' : (value & 3) === 0 ? 'standby' : 'reserved mode';
      this.log(`QMC5883L 0x${this.address.toString(16).padStart(2, '0')} ${mode}, ${QMC_RATES[(value >> 2) & 3]} Hz, ` +
        `${((value >> 4) & 3) === 0 ? 2 : 8} G, ${QMC_SAMPLES[(value >> 6) & 3]} samples`);
    }
  }

  value(register) {
    const control = this.registers[0x09];
    const made = (control & 3) === 1
      ? Math.floor(((this.clock.nanos - this.since) * QMC_RATES[(control >> 2) & 3]) / 1e9) : 0;
    const measuring = made > 0;
    const perGauss = ((control >> 4) & 3) === 0 ? 12000 : 3000;
    const counts = [FIELD.x, FIELD.y, FIELD.z].map((mg) => Math.round((mg * perGauss) / 1000) & 0xffff);
    if (register <= 0x05) {
      if (!measuring) {
        return 0;
      }

      this.seen = made;
      const word = counts[register >> 1];
      return register & 1 ? word >> 8 : word & 0xff;
    }

    if (register === 0x06) {
      return (made > this.seen ? 0x01 : 0) | (measuring && this.overflow ? 0x02 : 0);
    }

    if (register === 0x0d) {
      return 0xff;
    }

    return this.registers[register];
  }
}

export class Hmc5883l extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('HMC5883L');
    this.address = address;
    this.clock = clock;
    this.since = 0;          // when the mode or a configuration was last written
    this.gainBefore = 1;     // the gain of the last measurement before that
    this.wrote = false;
    this.log = log;
    this.overflow = at === 'overflow';
    this.registers[0x00] = 0x10;
    this.registers[0x01] = 0x20;
    this.registers[0x02] = 0x01;
    this.registers[0x0a] = 'H'.charCodeAt(0);
    this.registers[0x0b] = '4'.charCodeAt(0);
    this.registers[0x0c] = '3'.charCodeAt(0);
    this.shown = this.describe();
  }

  describe() {
    const a = this.registers[0x00];
    const mode = this.registers[0x02] & 3;
    return `${mode === 0 ? 'continuous' : mode === 1 ? 'single' : 'idle'}, gain ` +
      `${HMC_GAINS[this.registers[0x01] >> 5]} a gauss, ${HMC_AVERAGES[(a >> 5) & 3]} samples at ` +
      `${HMC_RATES[(a >> 2) & 7]} Hz`;
  }

  write(value) {
    // the identification and the outputs are read-only
    if (this.chosen && this.pointer >= 0x03) {
      this.pointer = (this.pointer + 1) % 13;
      return true;
    }

    if (this.chosen) {
      if (!this.wrote) {
        this.gainBefore = this.gain();
      }

      this.wrote = true;
    }

    return super.write(value);
  }

  // The measurements made since the mode or a configuration was written.
  made() {
    const hertz = Number(HMC_RATES[(this.registers[0x00] >> 2) & 7]);
    const periods = Math.floor(((this.clock.nanos - this.since) * hertz) / 1e9);
    return (this.registers[0x02] & 3) === 0 ? Math.max(periods - 1, 0) : 0;
  }

  // The gain (GN) the outputs have: the first measurement after a change still has the one before.
  gain() {
    return this.made() >= 2 ? this.registers[0x01] >> 5 : this.gainBefore;
  }

  stop() {
    if (this.wrote) {
      this.since = this.clock.nanos;
      this.wrote = false;
    }

    const shown = this.describe();
    if (shown !== this.shown) {
      this.log(`HMC5883L 0x${this.address.toString(16)} ${shown}`);
      this.shown = shown;
    }
  }

  value(register) {
    if (register >= 0x03 && register <= 0x08) {
      if (this.made() === 0) {
        return 0;
      }

      const perGauss = HMC_GAINS[this.gain()];
      const counts = { x: 0, y: 0, z: 0 };
      for (const axis of ['x', 'y', 'z']) {
        counts[axis] = Math.max(-2048, Math.min(2047, Math.round((FIELD[axis] * perGauss) / 1000)));
      }

      if (this.overflow) {
        counts.x = -4096;
      }

      const words = new Uint8Array(6);
      setBigEndian(words, 0, counts.x & 0xffff);
      setBigEndian(words, 2, counts.z & 0xffff);
      setBigEndian(words, 4, counts.y & 0xffff);
      return words[register - 0x03];
    }

    if (register === 0x09) {
      return this.made() > 0 ? 0x01 : 0; // RDY
    }

    return this.registers[register];
  }

  read() {
    const value = this.value(this.pointer);
    this.pointer = (this.pointer + 1) % 13;
    return value;
  }
}
