// Two motion sensors on an I2C bus, each as its maker's datasheet describes it, lying still. Each is as slow as its
// datasheet lets it be, and gives zeros until it has measured, as the chip does.
//
//   mpu9250    InvenSense's MPU-9250 (RM-MPU-9250A-00 rev. 1.4, PS-MPU-9250A-01 rev. 1.0), at 0x68 or 0x69, with the AK8963 (AKM,
//              MS1356-E-02) on its auxiliary bus. It answers 100 ms after power-up (the longest of table 4). WHO_AM_I
//              (0x75) 0x71; PWR_MGMT_1 (0x6B: bit 7 resets every register, in 1 ms here); a sample every 1 ms x (1 +
//              SMPLRT_DIV) with the low-pass on, INT_STATUS (0x3A) bit 0 set by each and cleared by reading it; the acceleration
//              from the first sample on (0.1 g, -0.2 g, 0.974 g), the rotation 46 ms after the clock starts (35 is typical;
//              10, -20, 5 degrees a second), the temperature 25.00 C (1335). The I2C master (USER_CTRL, 0x6A, bit 5) runs with
//              the samples: slave 4 (0x31 to 0x35) one byte, I2C_MST_STATUS (0x36) bit 6 done, bit 4 not answered, cleared by
//              reading; slave 0 (0x25 to 0x27) up to 15 bytes into EXT_SENS_DATA (0x49).
//              The AK8963 at 0x0C there: WIA 0x48; CNTL1 (0x0A) its mode, which it only takes from power-down, 100 us after
//              that at the soonest (6.3), or says so; the corrections ASAX to ASAZ (0x10 to 0x12: 176, 180, 165) only in the
//              fuse ROM mode, else 0; at 100 Hz a measurement every 10 ms, the first after 9 ms, which waits while one is
//              being read (HXL to ST2); DRDY in ST1; BITM in ST2. The field, in the accelerometer's axes: 178 mG, -240 mG, 300 mG.
//                mpu9250@6500       an MPU-6500: WHO_AM_I 0x70 and nothing on the auxiliary bus
//                mpu9250@overflow   HOFL in ST2: a magnet close by
//   bno055     Bosch's BNO055 (BST-BNO055-DS000-18, rev. 1.8), at 0x28 or 0x29: the registers of page 0. It answers 520 ms after
//              power-up (400 is typical: 30 % more). ST_RESULT (0x36) 0x0F. OPR_MODE (0x3D), 0 at power-up: 19 ms into the
//              configuration mode, 7 ms into another (table 3-6), and a write that comes sooner is lost, or says so. The data
//              are zeros in the configuration mode and until the fusion has run for 30 ms, when SYS_STATUS (0x39) says 5. A
//              heading of 123.4 degrees, flat but for a roll of 1.5 and a pitch of -2, still, 24 C; CALIB_STAT (0x35)
//              0x30 (the gyroscope), and 0xFF after 1 s. The calibration profile (0x55 to 0x6A) is there in the configuration
//              mode, and is taken in no other.
//                bno055@running     in the NDOF mode since before the program started, calibrated
//                bno055@failed      its magnetometer failed the test at power-up (ST_RESULT 0x0D)
//                bno055@reset       its power dips 1.5 s after the start: it is back in its configuration mode, with zeros
//
// They print what a program changes: "MPU9250 0x68 200 Hz, +-2 g, +-250 degrees/s", "AK8963 100 Hz, 16 bits", "BNO055 0x28 mode 12".

import { RegisterDevice, setBigEndian, setLittleEndian } from './registers.mjs';

const MS = 1e6;

class Ak8963 {
  constructor(clock, log, overflow) {
    this.clock = clock;
    this.log = log;
    this.overflow = overflow;
    this.registers = new Uint8Array(256);
    this.registers[0x00] = 0x48;
    this.offSince = 0;          // when it went to power-down
    this.since = null;          // when it began to measure continuously
    this.taken = 0;             // measurements put into the registers
    this.reading = false;
  }

  get mode() {
    return this.registers[0x0a] & 15;
  }

  update() {
    if (this.since === null || this.reading) {
      return;
    }

    const count = Math.floor((this.clock.nanos - this.since - 9 * MS) / (10 * MS)) + 1;
    if (count > this.taken) {
      this.taken = count;
      // (the field in the accelerometer's axes: 178, -240, 300 mG; its own X lies along Y, its Y along X, its Z against Z)
      [-135, 99, -175].forEach((value, i) => setLittleEndian(this.registers, 0x03 + 2 * i, value & 0xffff));
      this.registers[0x02] |= 0x01;
    }
  }

  write(register, value) {
    if (register === 0x0b && (value & 1) !== 0) {
      this.registers.fill(0, 0x02, 0x10);
      this.since = null;
      this.offSince = this.clock.nanos;
      return;
    }

    if (register !== 0x0a) {
      this.registers[register] = value;
      return;
    }

    const wanted = value & 15;
    if (wanted !== 0 && (this.mode !== 0 || this.clock.nanos - this.offSince < 0.1 * MS)) {
      this.log(`AK8963 does not take mode ${wanted}: it was not in power-down for 100 us`);
      return;
    }

    this.registers[0x0a] = value;
    this.registers.fill(0, 0x02, 0x0a);
    this.taken = 0;
    this.since = wanted === 6 ? this.clock.nanos : null;
    if (wanted === 0) {
      this.offSince = this.clock.nanos;
    } else {
      this.log(`AK8963 ${wanted === 15 ? 'fuse ROM' : wanted === 6 ? '100 Hz' : `mode ${wanted}`}${wanted === 15 ? '' : `, ${(value & 0x10) !== 0 ? 16 : 14} bits`}`);
    }
  }

  read(register) {
    this.update();
    if (register >= 0x10 && register <= 0x12) {
      return this.mode === 15 ? [176, 180, 165][register - 0x10] : 0;
    }

    const value = register === 0x09 ? (this.registers[0x0a] & 0x10) | (this.overflow && this.taken > 0 ? 0x08 : 0) : this.registers[register];
    if (register >= 0x03 && register <= 0x08) {
      this.reading = true;
      this.registers[0x02] = 0;
    } else if (register === 0x09) {
      this.reading = false;
      this.registers[0x02] = 0;
    }

    return value;
  }
}

export class Mpu9250 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('MPU9250');
    this.clock = clock;
    this.log = (text) => log(`MPU9250 0x${address.toString(16)} ${text}`);
    this.who = at === '6500' ? 0x70 : 0x71;
    this.magnetometer = at === '6500' ? null : new Ak8963(clock, log, at === 'overflow');
    this.reset(0);
  }

  reset(at) {
    this.registers.fill(0);
    this.registers[0x6b] = 0x01;
    this.registers[0x75] = this.who;
    this.from = at;             // when its clock started
    this.sampled = at;          // up to when its samples are done
    this.shown = null;
  }

  start(read) {
    if (this.clock.nanos < 100 * MS || this.clock.nanos < this.from) {
      return false;
    }

    this.update();
    return super.start(read);
  }

  // Every sample whose time has come.
  update() {
    const period = this.registers[0x1a] % 8 >= 1 && this.registers[0x1a] % 8 <= 6 ? (1 + this.registers[0x19]) * MS : MS / 8;
    const due = Math.floor((this.clock.nanos - this.sampled) / period);
    if (due <= 0) {
      return;
    }

    this.sampled += due * period;
    this.registers[0x3a] |= 0x01;
    const range = (register) => (this.registers[register] >> 3) & 3;
    [1638, -3277, 15958].forEach((value, i) => setBigEndian(this.registers, 0x3b + 2 * i, (value >> range(0x1c)) & 0xffff));
    setBigEndian(this.registers, 0x41, 1335);
    if (this.sampled - this.from >= 46 * MS) {
      [1310, -2620, 655].forEach((value, i) => setBigEndian(this.registers, 0x43 + 2 * i, (value >> range(0x1b)) & 0xffff));
    }

    if ((this.registers[0x6a] & 0x20) !== 0) {
      this.master();
    }
  }

  // What the I2C master does with a sample.
  master() {
    const chip = (address) => ((address & 0x7f) === 0x0c ? this.magnetometer : null);
    if ((this.registers[0x34] & 0x80) !== 0) {
      const device = chip(this.registers[0x31]);
      if (device === null) {
        this.registers[0x36] |= 0x10;
      } else if ((this.registers[0x31] & 0x80) !== 0) {
        this.registers[0x35] = device.read(this.registers[0x32]);
      } else {
        device.write(this.registers[0x32], this.registers[0x33]);
      }

      this.registers[0x36] |= 0x40;
      this.registers[0x34] &= 0x7f;
    }

    if ((this.registers[0x27] & 0x80) !== 0) {
      const device = chip(this.registers[0x25]);
      if (device === null) {
        this.registers[0x36] |= 0x01;
        return;
      }

      for (let i = 0; i < (this.registers[0x27] & 15); i++) {
        this.registers[0x49 + i] = device.read(this.registers[0x26] + i);
      }
    }
  }

  written(register, value) {
    if (register === 0x6b && (value & 0x80) !== 0) {
      this.reset(this.clock.nanos + MS);
      this.log('reset');
    }
  }

  stop() {
    const register = (at) => this.registers[at];
    const shown = `${1000 / (1 + register(0x19))} Hz, +-${2 << ((register(0x1c) >> 3) & 3)} g, +-${250 << ((register(0x1b) >> 3) & 3)} degrees/s`;
    if (register(0x1a) !== 0 && shown !== this.shown) {
      this.log(shown);
      this.shown = shown;
    }
  }

  value(register) {
    const value = this.registers[register];
    if (register === 0x3a || register === 0x36) {
      this.registers[register] = 0;
    }

    return value;
  }
}

export class Bno055 extends RegisterDevice {
  constructor(address, clock, log, at) {
    super('BNO055');
    this.clock = clock;
    this.log = (text) => log(`BNO055 0x${address.toString(16)} ${text}`);
    this.option = at;
    this.answersAt = at === 'running' ? 0 : 520 * MS;
    this.profile = new Uint8Array(22);
    this.powerUp();
    if (at === 'running') {
      this.registers[0x3d] = 0x0c;
      this.fusionSince = -10e9;
    }
  }

  powerUp() {
    this.registers.fill(0);
    this.registers.set([0xa0, 0xfb, 0x32, 0x0f, 0x11, 0x03, 0x15, 0x00], 0x00);
    this.registers[0x36] = this.option === 'failed' ? 0x0d : 0x0f;
    this.registers[0x3b] = 0x80;
    this.registers[0x55 + 20] = 0xe0; // MAG_RADIUS 480 at power-up (section 4.2.1)
    this.registers[0x55 + 21] = 0x01;
    this.profile.set(this.registers.subarray(0x55, 0x6b));
    this.switchingUntil = 0;
    this.fusionSince = null;
  }

  start(read) {
    if (this.option === 'reset' && this.clock.nanos >= 1500 * MS) {
      this.option = null;
      this.answersAt = 2020 * MS;
      this.powerUp();
      this.log('lost its power for a moment');
    }

    return this.clock.nanos >= this.answersAt && super.start(read);
  }

  write(value) {
    if (this.chosen && this.clock.nanos < this.switchingUntil) {
      this.log(`loses a write to 0x${this.pointer.toString(16)}: it is changing its mode`);
      this.pointer++;
      return true;
    }

    const configuring = (this.registers[0x3d] & 15) === 0;
    if (this.chosen && !configuring && this.pointer !== 0x3d && this.pointer !== 0x07) {
      this.log(`does not take a write to 0x${this.pointer.toString(16)} in mode ${this.registers[0x3d] & 15}`);
      this.pointer++;
      return true;
    }

    return super.write(value);
  }

  written(register, value) {
    if (register === 0x3d) {
      const mode = value & 15;
      this.switchingUntil = this.clock.nanos + (mode === 0 ? 19 : 7) * MS;
      this.fusionSince = mode >= 8 ? this.switchingUntil : null;
      this.log(`mode ${mode}`);
    } else if (register === 0x6a) {
      this.profile.set(this.registers.subarray(0x55, 0x6b));
      this.log(`calibration ${[...this.profile].map((byte) => byte.toString(16).padStart(2, '0')).join('')}`);
    }
  }

  value(register) {
    const fusion = this.fusionSince !== null && this.clock.nanos - this.fusionSince >= 30 * MS;
    if (register === 0x39) {
      return fusion ? 5 : 0;
    }

    if (register === 0x35) {
      return !fusion ? 0 : this.clock.nanos - this.fusionSince < 1000 * MS ? 0x30 : 0xff;
    }

    if (register >= 0x14 && register <= 0x34) {
      if (!fusion) {
        return 0;
      }

      // rotation; heading, roll, pitch in sixteenths of a degree; the quaternion (a turn of 123.4 degrees about Z); the linear
      // acceleration; gravity (mg, or hundredths of m/s2 with UNIT_SEL's bit 0 clear); the temperature
      const g = (milli) => ((this.registers[0x3b] & 1) !== 0 ? milli : Math.round(milli * 0.980665));
      const words = [2, -1, 0, 1974, 24, -32, 7767, 0, 0, 14426, g(3), g(-2), g(1), g(35), g(26), g(999)];
      const word = register === 0x34 ? 24 : words[(register - 0x14) >> 1];
      return register === 0x34 || register % 2 === 0 ? word & 0xff : (word >> 8) & 0xff;
    }

    return this.registers[register];
  }
}

// What may follow '@' for each: true when the text is one of them.
export const FUSION_OPTIONS = { mpu9250: ['6500', 'overflow'], bno055: ['running', 'failed', 'reset'] };
