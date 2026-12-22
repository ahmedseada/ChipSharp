// An accelerometer, a power monitor and a fuel gauge, each as its datasheet describes its registers, with readings that
// stay still:
//
//   adxl345    Analog Devices' ADXL345 (Rev. E), at 0x53 (0x1D with ALT ADDRESS high): DEVID (0x00) 0xE5; BW_RATE
//              (0x2C), POWER_CTL (0x2D: Measure, bit 3), DATA_FORMAT (0x31: FULL_RES bit 3, Range bits 1:0); X, Y, Z at
//              0x32 to 0x37, least significant byte first. The board tilted: 0.5 g along X, -0.25 g along Y, 0.867 g
//              along Z, which full resolution gives as 128, -64 and 222 (256 a g) in every range, and 10-bit
//              resolution as that >> the range; zeros until Measure is set.
//   ina226     TI's INA226 (SBOS547A), at 0x40: 16-bit registers, most significant byte first (word-registers.mjs);
//              configuration (0x00, 0x4127 at reset, bit 15 a reset), shunt (0x01, 2.5 uV a count), bus (0x02, 1.25 mV),
//              power (0x03), current (0x04), calibration (0x05), Mask/Enable (0x06, OVF bit 2), the manufacturer's id
//              (0xFE, 0x5449) and the die id (0xFF, 0x2260). A load of 250 mA through 100 mOhm (25 mV: 10000) at 12 V
//              (9600); the current is shunt x calibration / 2048 and the power current x bus / 20000, as section 7.5
//              has them, so both read 0 until the calibration is written. ina226@overflow: OVF set.
//   max17048   Maxim's MAX17048 (19-6171), at 0x36: 16-bit registers; VCELL (0x02) 3.85 V (49280, 78.125 uV a count),
//              SOC (0x04) 87.5 % (22400, 1/256 % a count), MODE (0x06), VERSION (0x08) 0x0012, CONFIG (0x0C) 0x971C,
//              CRATE (0x16) -10 (-2.08 % an hour), STATUS (0x1A) with RI (bit 8) set, as after power-on, until written.
//
// Each prints a line when the program changes how it measures:
//
//     ADXL345 0x53 measuring, +-2 g, full resolution, 100 Hz
//     INA226 0x40 calibration 1024
//     MAX17048 0x36 status 0000

import { RegisterDevice } from './registers.mjs';
import { WordRegisterDevice } from './word-registers.mjs';

const ADXL_RATES = { 0x06: '6.25', 0x07: '12.5', 0x08: '25', 0x09: '50', 0x0a: '100', 0x0b: '200', 0x0c: '400', 0x0d: '800',
  0x0e: '1600', 0x0f: '3200' };

export class Adxl345 extends RegisterDevice {
  constructor(address, log) {
    super('ADXL345');
    this.address = address;
    this.log = log;
    this.registers[0x2c] = 0x0a;
    this.shown = null;
  }

  stop() {
    const power = this.registers[0x2d];
    const format = this.registers[0x31];
    const shown = `${(power & 0x08) !== 0 ? 'measuring' : 'standing by'}, +-${2 << (format & 3)} g, ` +
      `${(format & 0x08) !== 0 ? 'full resolution' : '10 bits'}, ${ADXL_RATES[this.registers[0x2c] & 0x0f] ?? 'slow'} Hz`;
    if (shown !== this.shown && (power & 0x08) !== 0) {
      this.log(`ADXL345 0x${this.address.toString(16)} ${shown}`);
      this.shown = shown;
    }
  }

  value(register) {
    if (register === 0x00) {
      return 0xe5;
    }

    if (register >= 0x32 && register <= 0x37) {
      if ((this.registers[0x2d] & 0x08) === 0) {
        return 0;
      }

      const format = this.registers[0x31];
      const full = [128, -64, 222][(register - 0x32) >> 1];
      const counts = (format & 0x08) !== 0 ? full : full >> (format & 3);
      return register & 1 ? (counts >> 8) & 0xff : counts & 0xff;
    }

    if (register === 0x30) {
      return 0x83; // INT_SOURCE: DATA_READY, Watermark, Overrun as the chip shows them with no interrupts set
    }

    return this.registers[register];
  }
}

export class Ina226 extends WordRegisterDevice {
  constructor(address, log, at) {
    super('INA226');
    this.address = address;
    this.log = log;
    this.overflow = at === 'overflow';
    this.reset();
  }

  reset() {
    this.words.fill(0);
    this.words[0x00] = 0x4127;
  }

  writable(register) {
    return register === 0x00 || register === 0x05 || register === 0x06 || register === 0x07;
  }

  written(register, word) {
    if (register === 0x00 && (word & 0x8000) !== 0) {
      this.reset();
    } else if (register === 0x05) {
      this.words[0x05] = word & 0x7fff;
      this.log(`INA226 0x${this.address.toString(16)} calibration ${word & 0x7fff}`);
    }
  }

  value(register) {
    const shunt = 10000;
    const bus = 9600;
    const current = Math.trunc((shunt * this.words[0x05]) / 2048);
    switch (register) {
      case 0x00:
        return (this.words[0x00] & 0x0fff) | 0x4000;
      case 0x01:
        return shunt;
      case 0x02:
        return bus;
      case 0x03:
        return Math.trunc((current * bus) / 20000);
      case 0x04:
        return current & 0xffff;
      case 0x06:
        return (this.words[0x06] & 0xfc00) | 0x0008 | (this.overflow ? 0x0004 : 0); // CVRF, OVF
      case 0xfe:
        return 0x5449;
      case 0xff:
        return 0x2260;
      default:
        return this.words[register];
    }
  }
}

export class Max17048 extends WordRegisterDevice {
  constructor(address, log) {
    super('MAX17048');
    this.address = address;
    this.log = log;
    this.words[0x02] = 49280;
    this.words[0x04] = 22400;
    this.words[0x08] = 0x0012;
    this.words[0x0c] = 0x971c;
    this.words[0x16] = -10 & 0xffff;
    this.words[0x1a] = 0x0100;
  }

  writable(register) {
    return register === 0x06 || register === 0x0c || register === 0x14 || register === 0x18 || register === 0x1a ||
      register === 0xfe;
  }

  written(register, word) {
    if (register === 0x1a) {
      this.log(`MAX17048 0x${this.address.toString(16)} status ${word.toString(16).padStart(4, '0')}`);
    } else if (register === 0x06 && (word & 0x4000) !== 0) {
      this.log(`MAX17048 0x${this.address.toString(16)} quick-start`);
      this.words[0x06] = 0;
    } else if (register === 0x0c) {
      this.log(`MAX17048 0x${this.address.toString(16)} ${(word & 0x80) !== 0 ? 'asleep' : 'awake'}`);
    }
  }
}
