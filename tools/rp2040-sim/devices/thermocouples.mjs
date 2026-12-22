// Maxim's thermocouple converters on an SPI bus, each with its chip select on a pin of the program's:
// --spi 0=max6675@17=25.75 and --spi 0=max31855@17=-0.25/25.0625 (spi-parts.mjs has the options), as their datasheets
// describe them.
//
// MAX6675 (19-2235, Rev 1, 3/02):
//   - a measurement starts when chip select goes high (and at power-up) and takes at most 0.22 s, which is what it takes
//     here; chip select going low before its end stops it, and what is read is the measurement before
//   - 16 bits, most significant first, in SPI mode 0, up to 4.3 MHz: bit 15 always 0, bits 14-3 the temperature in
//     quarters of a degree from 0 to 1023.75 C, bit 2 1 for an open thermocouple, bit 1 always 0, bit 0 three-state
//     (read as 1 here, so that a driver that used it would show). The sheet does not say what bits 14-3 are with the
//     thermocouple open: all 1 here
//
// MAX31855 (19-5793, Rev 2, 2/12):
//   - it measures all the time, 70 ms each, and takes a result over only while chip select is high; the first good one is
//     200 ms after power-up
//   - 32 bits, most significant first, in SPI mode 0, up to 5 MHz (tables 2 and 3): bits 31-18 the thermocouple in
//     quarters of a degree, signed, bit 17 always 0, bit 16 any fault, bits 15-4 the chip in sixteenths of a degree,
//     signed, bit 3 always 0, bits 2, 1 and 0 the thermocouple shorted to VCC, to GND, open. An open one reads 0 and
//     thirteen 1s in bits 31-18 (Serial Interface)
//
// Each read is a line; what a program does wrong is said, the mode and the clock once:
//
//     SPI0 MAX6675 read 0339: 25.75 C
//     SPI0 MAX6675 read 0001: 0 C, 12.3 ms into a measurement, which starts over
//     SPI0 MAX31855 read fffc1900: -0.25 C, the chip 25 C
//     SPI0 MAX31855 read 7ffd1901: open, the chip 25 C

import { parseNumber, valueAt } from './timeline.mjs';

const MAX6675_NS = 220e6;
const MAX31855_NS = 70e6;
const MAX31855_FIRST_NS = 200e6;

// "25.75" or "open": quarters of a degree and whether it is open; null when it is neither.
export function parseMax6675(text) {
  if (text === 'open') {
    return { quarters: 4095, open: true };
  }

  const quarters = Math.round(parseNumber(text) * 4);
  return quarters >= 0 && quarters <= 4095 ? { quarters, open: false } : null;
}

// "100.75/25.0625", "-0.25" or "open/20": the thermocouple's quarters and fault bits, and the chip's sixteenths.
export function parseMax31855(text) {
  const [couple, chip = '25', more] = text.split('/');
  const sixteenths = Math.round(parseNumber(chip) * 16);
  const fault = { open: 1, gnd: 2, vcc: 4 }[couple] ?? 0;
  // the sheet gives bits 31-18 for an open thermocouple only; the same here for the two shorts
  const quarters = fault === 0 ? Math.round(parseNumber(couple) * 4) : 0x1fff;
  return more === undefined && quarters >= -8192 && quarters <= 8191 && sixteenths >= -2048 && sixteenths <= 2047
    ? { quarters, sixteenths, fault, couple } : null;
}

// What both share: the bytes sent while chip select is low, the mode and the clock they take.
class Converter {
  constructor(name, bytes, fastest, clock, report) {
    this.name = name;
    this.length = bytes;
    this.fastest = fastest;
    this.clock = clock;
    this.report = report;
    this.answer = null; // the bytes of this select, once its first is asked for
    this.sent = 0;
    this.said = new Set();
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`${this.name} ${text}`);
    }
  }

  transfer(value, mode, hertz) {
    if (mode !== 0) {
      this.once(`SPI mode ${mode}: its first bit is out when chip select falls, and it is read in mode 0`);
    }

    if (hertz > this.fastest) {
      this.once(`clock ${hertz} Hz, above its ${this.fastest / 1e6} MHz`);
    }

    if (this.answer === null) {
      this.answer = this.select();
      this.sent = 0;
    }

    return this.answer[this.sent++] ?? 0;
  }

  deselect() {
    if (this.answer !== null && this.sent !== this.length) {
      this.report(`${this.name} a select of ${this.sent} bytes, not ${this.length}`);
    }

    this.answer = null;
  }
}

export class Max6675 extends Converter {
  constructor(changes, clock, report) {
    super('MAX6675', 2, 4.3e6, clock, report);
    this.changes = changes;
    this.started = 0; // when the measurement under way started
    this.result = { quarters: 0, open: false };
  }

  select() {
    const now = this.clock.nanos;
    const gone = now - this.started;
    if (gone >= MAX6675_NS) {
      this.result = valueAt(this.changes, this.started + MAX6675_NS);
    }

    const { quarters, open } = this.result;
    const word = (quarters << 3) | (open ? 4 : 0) | 1;
    this.report(`MAX6675 read ${word.toString(16).padStart(4, '0')}: ${open ? 'open' : `${quarters / 4} C`}` +
      (gone < MAX6675_NS ? `, ${(gone / 1e6).toFixed(1)} ms into a measurement, which starts over` : ''));
    return [word >> 8, word & 0xff];
  }

  deselect() {
    super.deselect();
    this.started = this.clock.nanos;
  }
}

export class Max31855 extends Converter {
  constructor(changes, clock, report) {
    super('MAX31855', 4, 5e6, clock, report);
    this.changes = changes;
  }

  select() {
    const now = this.clock.nanos;
    if (now < MAX31855_FIRST_NS) {
      this.once('read before its first good measurement, 200 ms after power-up');
    }

    // the last measurement that ended before chip select went low
    const ended = Math.floor(now / MAX31855_NS) * MAX31855_NS;
    const { quarters, sixteenths, fault, couple } = valueAt(this.changes, ended);
    const word = (((quarters & 0x3fff) << 18) | (fault === 0 ? 0 : 0x10000) | ((sixteenths & 0xfff) << 4) | fault) >>> 0;
    this.report(`MAX31855 read ${word.toString(16).padStart(8, '0')}: ` +
      `${fault === 0 ? `${quarters / 4} C` : couple}, the chip ${sixteenths / 16} C`);
    return [word >>> 24, (word >>> 16) & 0xff, (word >>> 8) & 0xff, word & 0xff];
  }
}
