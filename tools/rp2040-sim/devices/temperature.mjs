// Four temperature sensors (one with humidity, one with pressure), each as its datasheet describes it, at a temperature
// that stays still:
//
//   mcp9808    Microchip's MCP9808 (DS20005095B), at 0x18 to 0x1F: 16-bit registers, most significant byte first
//              (word-registers.mjs); CONFIG (0x01, SHDN bit 8), T_A (0x05: the datasheet's figure 5-5, 0xC194: 25.25 C,
//              404 sixteenths, under two alert flags; its low bits cleared below the resolution set; 0 until a conversion
//              has ended, 30, 65, 130 or 250 ms after the resolution was set), the manufacturer's id (0x06, 0x0054), the
//              device id (0x07, 0x0400) and the resolution (0x08, 8 bits, 3 at power-on).
//   lm75       NXP's LM75B (Rev. 6.1), at 0x48 to 0x4F: the temperature (0x00, 23.125 C: 0x1720, 11 bits; the first
//              read after power-on gives a wrong one, 0x5000, as section 7.4.1 warns), the configuration (0x01, 8
//              bits), T_hyst (0x02, 75 C) and T_os (0x03, 80 C). lm75@half: a 9-bit chip as TI's LM75A (SNOS808P), at
//              23.0 C with its seven undefined bits 1 (0x177F).
//   sht4x      Sensirion's SHT4x (Version 6.4), at 0x44 (0x45, 0x46): one-byte commands; 0xFD, 0xF6 and 0xE0 measure
//              (8.3, 4.5 and 1.6 ms, the datasheet's longest durations), the heater's six commands (0x39, 0x32, 0x2F,
//              0x24, 0x1E, 0x15) heat for 1 s or 0.1 s (at the longest 1.1 s or 0.11 s) and then measure; 0x89 reads
//              the serial number (0x1234, 0x5678); 0x94 resets. Each answer is pairs of bytes with their CRC; a read
//              before the answer is ready gets no answer (NACK), as on the chip. 25.00 C (26214) and 45.00 % (26739).
//   bmp180     Bosch's BMP180 (BST-BMP180-DS000-09), at 0x77: the chip id (0xD0) 0x55; the data sheet's example
//              calibration (section 3.5: AC1 408 ... MD 2868) from 0xAA, most significant byte first; the control
//              register (0xF4: 0x2E a temperature, 0x34 + oss x 64 a pressure; SCO, bit 5, reads 1 until it is done)
//              and the result (0xF6 to 0xF8). The example's readings: UT 27898 and UP 23843 << oss (15.0 C and 69964 Pa
//              at oss 0), ready after 4.5, 7.5, 13.5 or 25.5 ms.
//
// Each prints a line of what a program changes: "MCP9808 0x18 resolution 0.0625 C", "LM75 0x48 shut down",
// "SHT4x 0x44 heater 200 mW for 1 s", "BMP180 0x77 pressure, oss 1".

import { RegisterDevice, setBigEndian } from './registers.mjs';
import { WordRegisterDevice, sensirionCrc } from './word-registers.mjs';

const MCP9808_TIMES = [30, 65, 130, 250]; // milliseconds

export class Mcp9808 extends WordRegisterDevice {
  constructor(address, clock, log) {
    super('MCP9808', { 0x08: 1 });
    this.address = address;
    this.clock = clock;
    this.since = 0;       // when it began to convert
    this.log = log;
    this.words[0x08] = 3;
  }

  writable(register) {
    return register >= 0x01 && register <= 0x04 || register === 0x08;
  }

  written(register, word) {
    const name = `MCP9808 0x${this.address.toString(16)}`;
    if (register === 0x08) {
      this.since = this.clock.nanos;
      this.log(`${name} resolution ${[0.5, 0.25, 0.125, 0.0625][word & 3]} C`);
    } else if (register === 0x01) {
      this.log(`${name} ${(word & 0x0100) !== 0 ? 'shut down' : 'converting'}`);
    }
  }

  value(register) {
    switch (register) {
      case 0x05:
        return this.clock.nanos - this.since < MCP9808_TIMES[this.words[0x08] & 3] * 1e6
          ? 0 : 0xc194 & ~((1 << (3 - (this.words[0x08] & 3))) - 1);
      case 0x06:
        return 0x0054;
      case 0x07:
        return 0x0400;
      default:
        return this.words[register];
    }
  }
}

export class Lm75 extends WordRegisterDevice {
  constructor(address, log, at) {
    super('LM75', { 0x01: 1 });
    this.address = address;
    this.temperature = at === 'half' ? 0x177f : 0x1720;
    this.reads = 0;       // the reads of the temperature so far
    this.log = log;
    this.words[0x02] = 0x4b00;
    this.words[0x03] = 0x5000;
  }

  writable(register) {
    return register >= 0x01 && register <= 0x03;
  }

  written(register, word) {
    if (register === 0x01) {
      this.log(`LM75 0x${this.address.toString(16)} ${(word & 0x01) !== 0 ? 'shut down' : 'converting'}`);
    }
  }

  value(register) {
    return register === 0x00 ? (this.reads === 0 ? 0x5000 : this.temperature) : this.words[register & 3];
  }

  stop() {
    if (this.pointer === 0 && this.index > 0) {
      this.reads++;
      this.index = 0;
    }
  }
}

const SHT4X_MEASURE = { 0xfd: 8.3, 0xf6: 4.5, 0xe0: 1.6 }; // milliseconds
const SHT4X_HEATER = { 0x39: [200, 1], 0x32: [200, 0.1], 0x2f: [110, 1], 0x24: [110, 0.1], 0x1e: [20, 1], 0x15: [20, 0.1] };

export class Sht4x {
  constructor(address, clock, log) {
    this.name = 'SHT4x';
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.answer = [];      // the bytes a read gives
    this.readyAt = 0;      // when they are ready, in simulated nanoseconds
    this.index = 0;
    this.command = null;
  }

  start(read) {
    if (!read) {
      this.command = null;
      return true;
    }

    // no answer while measuring
    if (this.clock.nanos < this.readyAt) {
      return false;
    }

    this.index = 0;
    return true;
  }

  write(value) {
    if (this.command !== null) {
      return false; // one byte a command
    }

    this.command = value;
    const words = (a, b) => [a >> 8, a & 0xff, sensirionCrc([a >> 8, a & 0xff]), b >> 8, b & 0xff, sensirionCrc([b >> 8, b & 0xff])];
    if (value in SHT4X_MEASURE) {
      this.answer = words(26214, 26739);
      this.readyAt = this.clock.nanos + SHT4X_MEASURE[value] * 1e6;
    } else if (value in SHT4X_HEATER) {
      const [milliwatts, seconds] = SHT4X_HEATER[value];
      this.log(`SHT4x 0x${this.address.toString(16)} heater ${milliwatts} mW for ${seconds} s`);
      this.answer = words(26214, 26739);
      this.readyAt = this.clock.nanos + (seconds * 1100 + 8.3) * 1e6;
    } else if (value === 0x89) {
      this.answer = words(0x1234, 0x5678);
      this.readyAt = this.clock.nanos;
    } else if (value === 0x94) {
      this.answer = [];
      this.readyAt = this.clock.nanos + 1e6;
    } else {
      return false; // not a command it has
    }

    return true;
  }

  read() {
    const value = this.index < this.answer.length ? this.answer[this.index] : 0xff;
    this.index++;
    return value;
  }

  stop() {
    // an answer is read once
    if (this.index > 0) {
      this.answer = [];
      this.index = 0;
    }
  }
}

// the data sheet's example (section 3.5): AC1, AC2, AC3, AC4, AC5, AC6, B1, B2, MB, MC, MD
export const BMP180_CALIBRATION = [408, -72, -14383, 32741, 32757, 23153, 6190, 4, -32768, -8711, 2868];
const BMP180_WAITS = [4.5, 7.5, 13.5, 25.5];

export class Bmp180 extends RegisterDevice {
  constructor(address, clock, log) {
    super('BMP180');
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.reset();
  }

  reset() {
    this.registers.fill(0);
    this.registers[0xd0] = 0x55;
    BMP180_CALIBRATION.forEach((word, index) => setBigEndian(this.registers, 0xaa + 2 * index, word & 0xffff));
    this.readyAt = 0;
    this.pending = null;
  }

  written(register, value) {
    if (register === 0xe0 && value === 0xb6) {
      this.reset();
    } else if (register === 0xf4) {
      if (value === 0x2e) {
        this.pending = { result: 27898 << 8, readyAt: this.clock.nanos + 4.5e6 };
      } else if ((value & 0x3f) === 0x34) {
        const oss = value >> 6;
        this.log(`BMP180 0x${this.address.toString(16)} pressure, oss ${oss}`);
        this.pending = { result: (23843 << oss) << (8 - oss), readyAt: this.clock.nanos + BMP180_WAITS[oss] * 1e6 };
      }
    }
  }

  value(register) {
    const done = this.pending !== null && this.clock.nanos >= this.pending.readyAt;
    if (register === 0xf4) {
      return (this.registers[0xf4] & ~0x20) | (this.pending !== null && !done ? 0x20 : 0);
    }

    if (register >= 0xf6 && register <= 0xf8) {
      const result = done ? this.pending.result : 0x800000;
      return (result >> (8 * (0xf8 - register))) & 0xff;
    }

    return this.registers[register];
  }
}
