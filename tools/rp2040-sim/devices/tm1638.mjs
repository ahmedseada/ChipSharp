// A TM1638 LED and key board on three pins of the chip, STB, CLK and DIO, for run.mjs's --tm1638 option, as Titan Micro's
// TM1638 datasheet ("LED Driver Controller TM1638", www.titanmec.com) describes the chip, on the LED&KEY board's wiring
// (Handson Technology's user guide, MDU1093):
//
//     --tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]    e.g. --tm1638 10,11,12=0,1@500ms,0@600ms
//
//   - STB low starts a command; its first byte is the instruction; each byte goes least significant bit first, a bit
//     read from DIO as CLK rises; STB high ends it (sections 7 and 8.1). CLK is ignored while STB is high
//   - the data instruction 0x40 (write, the address going up), 0x44 (write, the address fixed) or 0x42 (read the keys);
//     the address instruction 0xC0 + 0 to 15, the bytes after it in the same command filling the display memory (an
//     address of 16 or more is ignored, with its data, 7.2); the display control 0x88 + 0 to 7, 0x80 off (7.3)
//   - the keys: after 0x42 the chip drives DIO (open drain: low, or let go) from each fall of CLK, 4 bytes, least
//     significant bit first, read as CLK rises, at least 1 us (Twait) after the instruction's last rise (8.2). Byte n
//     has KS(2n + 1) in bits 0 to 2 and KS(2n + 2) in bits 4 to 6 (chart 4); the LED&KEY board's buttons S1 to S8 come
//     out as its user guide reads them back: bit 0 of byte n is button n + 1, bit 4 button n + 5
//   - the LED&KEY board: the even addresses the 8 digits from the left (segments bit 0 A to bit 6 G, bit 7 the point),
//     bit 0 of the odd ones the 8 LEDs
//
// The buttons: a number, bit 0 for S1 to bit 7 for S8, 1 while pressed; a list of them changes with the simulated time.
// DIO is open drain both ways: the program pulls it low or lets it go (its pull-up, and the board's, holding it high),
// and the chip pulls it low to answer. What it prints, a line when the board changes, at the end of a command:
//
//     TM1638 |   -1250| LEDs *....... brightness 4      the digits as a 7-segment display draws them ('?' for a shape
//                                                         that is no char, '.' after a digit for its point), the LEDs
//                                                         ('*' lit) and the brightness (0 to 7; "off" when off)
//     TM1638 keys 01 00 00 00                            each key read, with what it sent (when not all 0)
//
// and once each: "CLK high 250 ns: the chip wants 400 ns" (PWCLK), "read 0.4 us after the read instruction: Twait is at
// least 1 us", "DIO driven high while the chip answered" (the program drove it, not let it go).

import { digitsText } from './ht16k33.mjs';
import { parseTimeline, valueAt } from './timeline.mjs';

export const TM1638_USAGE = '[--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]';

// What a --tm1638 value names, e.g. "10,11,12=0,1@500ms", for a chip whose pin pinOf(text) gives (null when it has none):
// { pins, changes }; { error } when it is not valid.
export function parseTm1638Option(value, pinOf) {
  const match = /^([A-Za-z0-9]+),([A-Za-z0-9]+),([A-Za-z0-9]+)(?:=(.+))?$/.exec(value ?? '');
  const pins = match === null ? [] : [match[1], match[2], match[3]].map(pinOf);
  const changes = match === null ? null : parseTimeline(match[4] ?? '0',
    (text) => (/^\d+$/.test(text) && Number(text) <= 255 ? Number(text) : null));
  if (match === null || pins.includes(null) || new Set(pins).size !== 3 || changes === null) {
    return { error: `--tm1638 takes the pins of STB, CLK and DIO, all different, and maybe the buttons pressed as a ` +
      `number (bit 0 for S1), each from a time on, e.g. 10,11,12=0,1@500ms,0@600ms, not '${value}'.` };
  }

  return { pins, changes };
}

export class Tm1638OnPins {
  // drive(high) sets the level the chip's DIO pin reads from outside: low when the chip answers 0, else what the pull-up
  // gives.
  constructor({ pins, changes }, clock, log, drive) {
    const [stb, clk, dio] = pins;
    this.pins = { stb, clk, dio };
    this.changes = changes;
    this.clock = clock;
    this.log = log;
    this.drive = drive;
    this.stb = true;
    this.clk = true;
    this.dio = { driven: null };     // the program's: true high, false low, null let go
    this.chipLow = false;            // the chip pulls DIO low
    this.memory = new Uint8Array(16);
    this.on = false;
    this.brightness = 0;
    this.auto = true;
    this.reading = false;
    this.said = new Set();
    this.printed = null;
    this.clkChanged = 0;
    this.lastRise = 0;
    this.drive(true);
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.log(`TM1638 ${text}`);
    }
  }

  // A pin's state changed: driven high or low, or let go (an input, maybe with its pull-up).
  pin(index, state) {
    const now = this.clock.nanos;
    if (index === this.pins.dio) {
      this.dio.driven = state === 'high' ? true : state === 'low' ? false : null;
      if (this.dio.driven === true && this.chipLow) {
        this.once('DIO driven high while the chip answered: let it go (open drain)');
      }

      this.level();
      return;
    }

    // STB and CLK: low only when driven low; let go, the board's pull-ups hold them high (the datasheet's application
    // circuits pull STB, CLK and DIO up with 10 kOhm)
    const high = state !== 'low';
    if (index === this.pins.stb) {
      if (high === this.stb) {
        return;
      }

      this.stb = high;
      if (!high) {
        this.command = { bytes: [], bits: 0, value: 0 };
        this.address = undefined;  // each command sets its own address
      } else {
        this.endCommand();
      }

      return;
    }

    if (index === this.pins.clk) {
      if (high === this.clk) {
        return;
      }

      const width = now - this.clkChanged;
      if (!this.stb && width < 400) {
        this.once(`CLK ${this.clk ? 'high' : 'low'} ${Math.round(width)} ns: the chip wants 400 ns (PWCLK)`);
      }

      this.clkChanged = now;
      this.clk = high;
      if (this.stb) {
        return;           // CLK is ignored while STB is high
      }

      if (high) {
        this.rise(now);
      } else {
        this.fall(now);
      }
    }
  }

  // What DIO reads: low when the program or the chip pulls it low, else high (the pull-ups).
  get high() {
    return this.dio.driven !== false && !this.chipLow;
  }

  level() {
    this.drive(this.high);
  }

  rise(now) {
    if (this.reading) {
      return;             // the program reads the chip's bit now
    }

    const c = this.command;
    c.value |= (this.high ? 1 : 0) << c.bits;
    if (++c.bits === 8) {
      c.bytes.push(c.value);
      this.byte(c.value, c.bytes.length === 1);
      c.bits = 0;
      c.value = 0;
      this.lastRise = now;
    }
  }

  fall(now) {
    if (!this.reading) {
      return;
    }

    // the chip's next bit of the keys, from this fall on
    if (this.keyBit === 0 && now - this.lastRise < 1000) {
      this.once(`read ${((now - this.lastRise) / 1000).toFixed(1)} us after the read instruction: Twait is at least 1 us`);
    }

    if (this.keyBit < 32) {
      const byte = this.keyBytes[this.keyBit >> 3];
      this.chipLow = ((byte >> (this.keyBit & 7)) & 1) === 0;
      this.keyBit++;
    } else {
      this.chipLow = false;
    }

    this.level();
  }

  // A byte of the command: its first the instruction.
  byte(value, first) {
    if (first) {
      if ((value & 0xc0) === 0x40) {
        this.auto = (value & 0x04) === 0;
        if ((value & 0x03) === 0x02) {
          this.startRead();
        } else if ((value & 0x03) !== 0) {
          this.once(`data instruction ${value.toString(16)}: B1 B0 cannot be 01 or 11 (7.1)`);
        }
      } else if ((value & 0xc0) === 0x80) {
        this.on = (value & 0x08) !== 0;
        this.brightness = value & 0x07;
      } else if ((value & 0xc0) === 0xc0) {
        this.address = value & 0x3f;
      } else {
        this.once(`instruction ${value.toString(16)} is none of the datasheet's`);
      }

      return;
    }

    if (this.address === undefined || this.address >= 16) {
      return;             // data with no address, or past the memory: ignored
    }

    this.memory[this.address] = value;
    if (this.auto) {
      this.address++;
    }

    this.wrote = true;
  }

  // The keys at this time, as the chip sends them: the LED&KEY board's buttons, bit 0 of byte n S(n + 1), bit 4 S(n + 5).
  startRead() {
    const buttons = valueAt(this.changes, this.clock.nanos);
    this.keyBytes = [0, 1, 2, 3].map((n) => ((buttons >> n) & 1) | (((buttons >> (n + 4)) & 1) << 4));
    this.keyBit = 0;
    this.reading = true;
  }

  endCommand() {
    const command = this.command;
    this.command = null;
    if (this.reading) {
      this.reading = false;
      this.chipLow = false;
      this.level();
      if (this.keyBytes.some((byte) => byte !== 0)) {
        this.log(`TM1638 keys ${this.keyBytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ')}`);
      }

      return;
    }

    if (command !== null && command.bits !== 0) {
      this.once(`STB high after ${command.bits} bits of a byte`);
    }

    const digits = [0, 2, 4, 6, 8, 10, 12, 14].map((at) => this.memory[at]);
    const leds = [1, 3, 5, 7, 9, 11, 13, 15].map((at) => ((this.memory[at] & 1) !== 0 ? '*' : '.')).join('');
    const shown = `|${digitsText(digits)}| LEDs ${leds} ${this.on ? `brightness ${this.brightness}` : 'off'}`;
    if (shown !== this.printed) {
      this.log(`TM1638 ${shown}`);
      this.printed = shown;
    }
  }

  finish() {}
}
