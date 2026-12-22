// An accelerometer, a power monitor and a fuel gauge, each as its datasheet describes its registers, with readings that
// stay still:
//
//   adxl345    Analog Devices' ADXL345 (Rev. G), at 0x53 (0x1D with ALT ADDRESS high): DEVID (0x00) 0xE5; BW_RATE
//              (0x2C), POWER_CTL (0x2D: Measure, bit 3), DATA_FORMAT (0x31: FULL_RES bit 3, Range bits 1:0); X, Y, Z at
//              0x32 to 0x37, least significant byte first. The board tilted: 0.5 g along X, -0.25 g along Y, 0.867 g
//              along Z, which full resolution gives as 128, -64 and 222 (256 a g) in every range, and 10-bit
//              resolution as that >> the range; zeros until the first sample, a period of the output rate and 1.1 ms
//              after Measure is set (table 1's note 7).
//   ina226     TI's INA226 (SBOS547C), at 0x40: 16-bit registers, most significant byte first (word-registers.mjs);
//              configuration (0x00, 0x4127 at reset, bit 15 a reset), shunt (0x01, 2.5 uV a count), bus (0x02, 1.25 mV),
//              power (0x03), current (0x04), calibration (0x05), Mask/Enable (0x06, OVF bit 2; CVRF bit 3, once a
//              measurement has ended, 0 again once read), the manufacturer's id (0xFE, 0x5449) and the die id (0xFF,
//              0x2260). The datasheet's example (section 6.5): 20 mV across the shunt (8000) at 11.98 V (9584), so 10 A
//              and 119.8 W with its 2 mOhm and 1 mA a step (calibration 2560), 200 mA through 100 mOhm. A measurement
//              takes the conversion times x the samples averaged from a write of the configuration on, and its current
//              (shunt x calibration / 2048) and power (current x bus / 20000) use the calibration there was when it
//              began: 0 until one is written. ina226@overflow: OVF set.
//   max17048   Maxim's MAX17048 (19-6171), at 0x36: 16-bit registers; VCELL (0x02) 3.85 V (49280, 78.125 uV a count),
//              SOC (0x04) 87.5 % (22400, 1/256 % a count), MODE (0x06: EnSleep, bit 13), VERSION (0x08) 0x0012, CONFIG
//              (0x0C) 0x971C (SLEEP, bit 7, which does nothing while EnSleep is 0),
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
  constructor(address, clock, log) {
    super('ADXL345');
    this.address = address;
    this.clock = clock;
    this.since = 0;       // when Measure was set
    this.log = log;
    this.registers[0x2c] = 0x0a;
    this.shown = null;
  }

  written(register, value) {
    if (register === 0x2d) {
      this.since = this.clock.nanos;
    }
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
      const period = 1e9 / Number(ADXL_RATES[this.registers[0x2c] & 0x0f] ?? 1);
      if ((this.registers[0x2d] & 0x08) === 0 || this.clock.nanos - this.since < period + 1.1e6) {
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

const INA_TIMES = [140, 204, 332, 588, 1100, 2116, 4156, 8244]; // microseconds
const INA_SAMPLES = [1, 4, 16, 64, 128, 256, 512, 1024];

export class Ina226 extends WordRegisterDevice {
  constructor(address, clock, log, at) {
    super('INA226');
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.overflow = at === 'overflow';
    this.reset();
  }

  reset() {
    this.words.fill(0);
    this.words[0x00] = 0x4127;
    this.begin();
  }

  // A write of the configuration begins the measurements again.
  begin() {
    this.since = this.clock.nanos;
    this.firstCalibration = this.words[0x05]; // what the first measurement works its current out with
    this.read6 = 0;                           // the measurements made when Mask/Enable was last read
  }

  // The measurements ended since then.
  made() {
    const configuration = this.words[0x00];
    const micros = (INA_TIMES[(configuration >> 6) & 7] + INA_TIMES[(configuration >> 3) & 7]) *
      INA_SAMPLES[(configuration >> 9) & 7];
    return Math.floor((this.clock.nanos - this.since) / (micros * 1000));
  }

  writable(register) {
    return register === 0x00 || register === 0x05 || register === 0x06 || register === 0x07;
  }

  written(register, word) {
    if (register === 0x00) {
      if ((word & 0x8000) !== 0) {
        this.reset();
      } else {
        this.begin();
      }
    } else if (register === 0x05) {
      this.words[0x05] = word & 0x7fff;
      this.log(`INA226 0x${this.address.toString(16)} calibration ${word & 0x7fff}`);
    }
  }

  value(register) {
    const made = this.made();
    const shunt = made > 0 ? 8000 : 0;
    const bus = made > 0 ? 9584 : 0;
    const calibration = made === 1 ? this.firstCalibration : this.words[0x05];
    const current = Math.trunc((shunt * calibration) / 2048);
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
      case 0x06: {
        const ready = made > this.read6;
        if (this.index % 2 === 1) {
          this.read6 = made; // read to its low byte: CVRF is cleared
        }

        return (this.words[0x06] & 0xfc00) | (ready ? 0x0008 : 0) | (this.overflow ? 0x0004 : 0); // CVRF, OVF
      }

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
    this.asleep = false;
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
      const asleep = (word & 0x80) !== 0 && (this.words[0x06] & 0x2000) !== 0;
      if (asleep !== this.asleep) {
        this.asleep = asleep;
        this.log(`MAX17048 0x${this.address.toString(16)} ${asleep ? 'asleep' : 'awake'}`);
      }
    }
  }
}
