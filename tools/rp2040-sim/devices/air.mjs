// Three air sensors on an I2C bus, each as its maker's datasheet describes it, with readings that stay still. Each keeps the
// datasheet's longest times: a read or a command that comes sooner gets no answer, as on the chip, or gives what the chip
// has before its first measurement.
//
//   scd4x      Sensirion's SCD4x (Version 1.7, April 2025), at 0x62: 16-bit commands, each 16-bit word with its CRC. It answers
//              30 ms after power-up (table 7) and 500 ms after stop_periodic_measurement; an answer is there 1 ms after its
//              command (table 9). Measuring (0x21b1 every 5 s, 0x21ac every 30 s) it takes only the commands table 9 allows
//              then. get_data_ready_status (0xe4b8) reads 0x8000 with nothing new and 0x8006 with a measurement (the low 11
//              bits count); read_measurement (0xec05) empties the buffer, and gets no answer from an empty one (3.6.2). The
//              datasheet's example: 500 ppm, 25 C (0x6667), 37 % (0x5eb9). perform_forced_recalibration (0x362f) gives, 400
//              ms later, target - 500 + 0x8000, and measures the target from then on, or 0xffff when it has not measured
//              for 3 minutes (3.8.1). A word whose CRC is wrong is not taken, and said so.
//                scd4x@fast    its 5 s are 0.1 s, its 30 s 0.6 s and its 3 minutes 3.6 s, for a run that need not wait
//                scd4x@badcrc  every second measurement has a CRC that is wrong
//   sgp30      Sensirion's SGP30 (Version 1.0, May 2020, D1), at 0x58: 16-bit commands and words with their CRC. Busy after
//              each command for table 10's longest time (12 ms for sgp30_measure_iaq, 10 ms for most), no answer meanwhile. 400 ppm
//              and 0 ppb for 15 s after sgp30_iaq_init (6.3), then 462 ppm and 125 ppb. The baseline 0x8a12 (CO2eq) and
//              0x8f34 (TVOC), or what a program put there, read in that order, written in the other. Feature set 0x0022.
//                sgp30@badcrc  every second measurement has a CRC that is wrong
//   ens160     ScioSense's ENS160 (Version 1.3, SC-001224-DS-9), at 0x52 or 0x53: PART_ID (0x00) 0x0160, OPMODE (0x10), TEMP_IN
//              and RH_IN (0x13, 0x15), DEVICE_STATUS (0x20: STATAS bit 7, the validity bits 3:2, NEWDAT bit 1), DATA_AQI
//              (0x21), DATA_TVOC (0x22), DATA_ECO2 (0x24), DATA_T and DATA_RH (0x30, 0x32), DATA_MISR (0x38: each byte read from
//              0x20 to 0x37 goes into it, 16.2.14). It answers 20 ms after power-up (a choice: the datasheet gives no time). In
//              OPMODE 2 it has new data every second: AQI 2, 120 ppb, 650 ppm; reading any of them clears NEWDAT. Its
//              validity is 1 for 3 minutes from OPMODE 2 on, with AQI 1, 0 ppb and 400 ppm meanwhile (a choice).
//                ens160@warm      running since long before the program started: validity 0
//                ens160@new       a new one, in its first hour: validity 2
//                ens160@invalid   validity 3
//                ens160@nomisr    warm, and a DATA_MISR that stays 0 (a chip that does not do what the datasheet says)
//                ens160@noise     warm, and a bit of every second reading changes on its way
//
// They print what a program changes: "SCD4x measuring every 5 s", "SCD4x altitude 1950 m", "SGP30 humidity 2940 / 256 g/m3",
// "ENS160 0x53 measuring".

import { sensirionCrc } from './word-registers.mjs';

const MS = 1e6;

// A device of Sensirion's 16-bit commands: it hands each whole command, with its words, to command(code, words), and gives
// the answer's words, each with its CRC, once it is no longer busy.
class SensirionDevice {
  constructor(name, clock, log) {
    this.name = name;
    this.clock = clock;
    this.log = (text) => log(`${name} ${text}`);
    this.bytes = [];
    this.reply = [];
    this.index = 0;
    this.busyUntil = 0;
    this.spoil = false; // the reply's last CRC is sent wrong
  }

  start(read) {
    if (this.clock.nanos < this.busyUntil || (read && this.reply.length === 0)) {
      return false;
    }

    this.reading = read;
    if (read) {
      this.index = 0;
    } else {
      this.bytes = [];
    }

    return true;
  }

  write(value) {
    this.bytes.push(value);
    if (this.bytes.length === 2 && !this.accepts((this.bytes[0] << 8) | this.bytes[1])) {
      this.bytes = [];
      return false;
    }

    return true;
  }

  read() {
    return this.reply[this.index++] ?? 0xff;
  }

  stop() {
    if (this.reading) {
      this.reply = []; // an answer is read once
      this.reading = false;
      return;
    }

    if (this.bytes.length >= 2) {
      const words = [];
      for (let i = 2; i + 2 < this.bytes.length; i += 3) {
        if (sensirionCrc(this.bytes.slice(i, i + 2)) !== this.bytes[i + 2]) {
          this.log(`does not take a word with a wrong CRC: ${this.bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ')}`);
          this.bytes = [];
          return;
        }

        words.push((this.bytes[i] << 8) | this.bytes[i + 1]);
      }

      const code = (this.bytes[0] << 8) | this.bytes[1];
      this.bytes = [];
      this.reply = [];
      this.command(code, words);
    }
  }

  accepts() {
    return true;
  }

  // Answers with the words after so many milliseconds, busy meanwhile.
  answer(milliseconds, ...words) {
    this.busyUntil = this.clock.nanos + milliseconds * MS;
    this.reply = words.flatMap((word) => [word >> 8, word & 0xff, sensirionCrc([word >> 8, word & 0xff])]);
    if (this.spoil && this.reply.length > 0) {
      this.reply[this.reply.length - 1] ^= 0x01;
    }
  }
}

const SCD4X_WHILE_MEASURING = [0xec05, 0x3f86, 0xe000, 0xe4b8];

export class Scd4x extends SensirionDevice {
  constructor(address, clock, log, at) {
    super('SCD4x', clock, log);
    this.option = at;
    this.scale = at === 'fast' ? 50 : 1;
    this.busyUntil = 30 * MS;
    this.period = 0;           // measuring this often, in nanoseconds; 0: idle
    this.since = 0;
    this.taken = 0;            // the measurements read, as their number since the start
    this.ranFor = 0;           // how long the last run was
    this.ppm = 500;
    this.reads = 0;
  }

  accepts(code) {
    if (this.period !== 0 && !SCD4X_WHILE_MEASURING.includes(code)) {
      this.log(`does not take ${code.toString(16)} while it measures`);
      return false;
    }

    return code !== 0xec05 || this.waiting();
  }

  // The number of the newest measurement since the start, if it has not been read.
  waiting() {
    const newest = this.period === 0 ? 0 : Math.floor((this.clock.nanos - this.since) / this.period);
    return newest > this.taken;
  }

  command(code, words) {
    const run = (seconds) => {
      this.period = (seconds * 1e9) / this.scale;
      this.since = this.clock.nanos;
      this.taken = 0;
      this.log(`measuring every ${seconds} s`);
    };
    switch (code) {
      case 0x21b1:
        run(5);
        break;
      case 0x21ac:
        run(30);
        break;
      case 0x3f86:
        if (this.period !== 0) {
          this.ranFor = this.clock.nanos - this.since;
          this.log('stopped');
        }

        this.period = 0;
        this.busyUntil = this.clock.nanos + 500 * MS;
        break;
      case 0xe4b8:
        this.answer(1, this.waiting() ? 0x8006 : 0x8000);
        break;
      case 0xec05:
        this.taken = Math.floor((this.clock.nanos - this.since) / this.period);
        this.spoil = this.option === 'badcrc' && this.reads++ % 2 === 1;
        this.answer(1, this.ppm, 0x6667, 0x5eb9);
        this.spoil = false;
        break;
      case 0x3682:
        this.answer(1, 0xf896, 0x9f07, 0x3bbe);
        break;
      case 0x241d:
        this.setting(words, (word) => `temperature offset ${((word * 175) / 65535).toFixed(2)} C`);
        break;
      case 0x2427:
        this.setting(words, (word) => `altitude ${word} m`);
        break;
      case 0xe000:
        this.setting(words, (word) => `pressure ${word * 100} Pa`);
        break;
      case 0x2416:
        this.setting(words, (word) => `self-calibration ${word === 1 ? 'on' : 'off'}`);
        break;
      case 0x362f:
        if (this.ranFor < (180 * 1e9) / this.scale) {
          this.log(`a recalibration to ${words[0]} ppm fails: it has not measured for 3 minutes`);
          this.answer(400, 0xffff);
        } else {
          this.log(`recalibrated to ${words[0]} ppm`);
          this.answer(400, (words[0] - this.ppm + 0x8000) & 0xffff);
          this.ppm = words[0];
        }

        break;
      default:
        this.log(`command ${code.toString(16)} is not modelled`);
        break;
    }
  }

  setting(words, text) {
    if (words.length === 1) {
      this.busyUntil = this.clock.nanos + 1 * MS;
      this.log(text(words[0]));
    }
  }
}

export class Sgp30 extends SensirionDevice {
  constructor(address, clock, log, at) {
    super('SGP30', clock, log);
    this.option = at;
    this.busyUntil = 0.6 * MS;
    this.since = null;         // when sgp30_iaq_init was sent
    this.baseline = [0x8a12, 0x8f34]; // CO2eq, TVOC
    this.reads = 0;
  }

  command(code, words) {
    switch (code) {
      case 0x3682:
        this.answer(0.5, 0x0000, 0x0123, 0x4567);
        break;
      case 0x202f:
        this.answer(10, 0x0022);
        break;
      case 0x2003:
        this.since = this.clock.nanos;
        this.busyUntil = this.clock.nanos + 10 * MS;
        this.log('air quality started');
        break;
      case 0x2008: {
        const settled = this.since !== null && this.clock.nanos - this.since >= 15e9;
        this.spoil = this.option === 'badcrc' && settled && this.reads++ % 2 === 1;
        this.answer(12, ...(settled ? [462, 125] : [400, 0]));
        this.spoil = false;
        break;
      }
      case 0x2015:
        this.answer(10, ...this.baseline);
        break;
      case 0x201e:
        if (words.length === 2) {
          this.baseline = [words[1], words[0]];
          this.busyUntil = this.clock.nanos + 10 * MS;
          this.log(`baseline CO2eq ${words[1]}, TVOC ${words[0]}`);
        }

        break;
      case 0x2061:
        this.busyUntil = this.clock.nanos + 10 * MS;
        this.log(`humidity ${words[0]} / 256 g/m3`);
        break;
      default:
        this.log(`command ${code.toString(16)} is not modelled`);
        break;
    }
  }
}

export class Ens160 {
  constructor(address, clock, log, at) {
    this.name = 'ENS160';
    this.clock = clock;
    this.log = (text) => log(`ENS160 0x${address.toString(16)} ${text}`);
    this.option = at;
    this.warm = ['warm', 'nomisr', 'noise'].includes(at);
    this.registers = new Uint8Array(256);
    this.registers[0x00] = 0x60;
    this.registers[0x01] = 0x01;
    this.registers[0x10] = this.warm ? 0x02 : 0x01;
    this.registers.set([0x8a, 0x4a, 0x00, 0x64], 0x30); // DATA_T 25 C, DATA_RH 50 %
    this.since = this.warm ? -200e9 : null; // when it began to measure
    this.read1 = 0;            // the last second whose data were read
    this.misr = 0;
    this.pointer = 0;
    this.chosen = false;
    this.reads = 0;
  }

  start(read) {
    if (this.clock.nanos < 20 * MS) {
      return false;
    }

    if (!read) {
      this.chosen = false;
    } else if (this.pointer === 0x20 && this.second > this.read1) {
      this.reads++;            // a new reading is fetched
    }

    return true;
  }

  write(value) {
    if (!this.chosen) {
      this.pointer = value;
      this.chosen = true;
      return true;
    }

    this.registers[this.pointer] = value;
    if (this.pointer === 0x10) {
      this.since = value === 0x02 ? this.clock.nanos : null;
      this.log(value === 0x02 ? 'measuring' : `operating mode ${value}`);
    } else if (this.pointer === 0x14) {
      const kelvin = ((value << 8) | this.registers[0x13]) / 64;
      this.registers.set([this.registers[0x13], value], 0x30);
      this.log(`temperature ${(kelvin - 273.15).toFixed(2)} C`);
    } else if (this.pointer === 0x16) {
      this.registers.set([this.registers[0x15], value], 0x32);
      this.log(`humidity ${(((value << 8) | this.registers[0x15]) / 512).toFixed(2)} %`);
    }

    this.pointer = (this.pointer + 1) & 0xff;
    return true;
  }

  // The seconds it has measured for, whole ones: a new reading each.
  get second() {
    return this.since === null ? 0 : Math.floor((this.clock.nanos - this.since) / 1e9);
  }

  get validity() {
    return this.option === 'invalid' ? 3 : this.option === 'new' ? 2 : this.second < 180 ? 1 : 0;
  }

  read() {
    const register = this.pointer;
    this.pointer = (this.pointer + 1) & 0xff;
    const good = this.validity === 0;
    const data = [good ? 2 : 1, good ? 120 : 0, 0, (good ? 650 : 400) & 0xff, (good ? 650 : 400) >> 8];
    let value = this.registers[register];
    if (register === 0x20) {
      value = (this.since !== null ? 0x80 : 0) | (this.validity << 2) | (this.second > this.read1 ? 0x02 : 0);
    } else if (register >= 0x21 && register <= 0x25) {
      value = data[register - 0x21];
      this.newest = this.second;
    } else if (register === 0x38) {
      value = this.option === 'nomisr' ? 0 : this.misr;
    }

    if (register >= 0x20 && register <= 0x37) {
      this.misr = ((this.misr << 1) ^ value ^ ((this.misr & 0x80) !== 0 ? 0x1d : 0)) & 0xff;
      if (this.option === 'noise' && register === 0x22 && this.reads % 2 === 0) {
        return value ^ 0x40; // changed on the way
      }
    }

    return value;
  }

  stop() {
    if (this.newest !== undefined) {
      this.read1 = this.newest;
      this.newest = undefined;
    }
  }
}

// What may follow '@' for each: true when the text is one of them.
export const AIR_OPTIONS = {
  scd4x: ['fast', 'badcrc'],
  sgp30: ['badcrc'],
  ens160: ['warm', 'new', 'invalid', 'nomisr', 'noise'],
};
