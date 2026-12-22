// A character LCD wired straight to a chip's pins, with no I2C backpack: the HD44780 of lcd1602.mjs (Hitachi
// ADE-207-272) with RS, E and D4 to D7 on six pins, RW on GND, and maybe a pin that lights the backlight when high; for
// run.mjs's --lcd option, in tools/rp2040-sim, tools/rp2350-sim and tools/avr-sim alike:
//
//     --lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>     e.g. --lcd 12,11,5,4,3,2=lcd1602
//
// It prints what lcd1602.mjs prints ("LCD pins" for its name: its rows once it settles, the backlight, the display off, a
// write lost because it came while the display was busy), and holds each pulse of E to the datasheet's "Bus Timing
// Characteristics", write operation, at 2.7 to 4.5 V (the slower of its two tables), a line once for each kind it finds
// too short:
//
//     [    0.912 ms] LCD pins E high 125 ns: PWEH is at least 450 ns
//
//     RS set before E rises, tAS 60 ns; E high, PWEH 450 ns; from one rise of E to the next, tcycE 1000 ns; the data
//     set before E falls, tDSW 195 ns; RS held after E falls, tAH 20 ns; the data held after it, tH 10 ns
//
// With no backlight pin the backlight is on, wired to the supply. The simulator calls level(high) of each pin's part at
// each change of the pin's level, while the clock reads the time of the change.

import { Lcd } from './lcd1602.mjs';

const SIZES = { lcd1602: [16, 2], lcd2004: [20, 4] };
const ROLES = ['rs', 'e', 'd4', 'd5', 'd6', 'd7', 'light'];

// each role's output of the PCF8574 that lcd1602.mjs has in front of its HD44780: P0 RS, P2 E, P3 the backlight, P4 to
// P7 D4 to D7 (P1, RW, stays 0)
const BITS = { rs: 0x01, e: 0x04, light: 0x08, d4: 0x10, d5: 0x20, d6: 0x40, d7: 0x80 };

export const LCD_USAGE = `[--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<${Object.keys(SIZES).join('|')}>]`;

// What an --lcd value names, e.g. "12,11,5,4,3,2=lcd1602", for a chip whose pin pinOf(text) gives (null when it has
// none): { pins, device }, the pins in ROLES' order; { error } when it is not valid.
export function parseLcdOption(value, pinOf) {
  const match = /^([A-Za-z0-9,]+)=([a-z0-9]+)$/.exec(value ?? '');
  const pins = match === null ? [] : match[1].split(',').map(pinOf);
  if (match === null || !(match[2] in SIZES) || pins.length < 6 || pins.length > 7 || pins.includes(null) ||
      new Set(pins).size !== pins.length) {
    return { error: `--lcd takes the pins of RS, E, D4, D5, D6, D7 and maybe the backlight, all different, and a display ` +
      `(${Object.keys(SIZES).join(', ')}), e.g. 12,11,5,4,3,2=lcd1602, not '${value}'.` };
  }

  return { pins, device: match[2] };
}

export class LcdOnPins extends Lcd {
  constructor({ pins, device }, clock, log) {
    super(0, ...SIZES[device], clock, log);
    this.label = 'LCD pins';
    this.port = pins.length < 7 ? BITS.light : 0;
    this.changedAt = { rs: -Infinity, data: -Infinity };
    this.rose = -Infinity;
    this.fell = -Infinity;
    this.said = new Set();

    // each pin's part, for the simulator's map from a pin to what watches it
    this.parts = pins.map((pin, i) => ({ pin, level: (high) => this.pin(ROLES[i], high), finish: () => {} }));
    this.parts[0].finish = () => this.finish();
  }

  // A line for a time shorter than the datasheet's, once for each kind.
  hold(what, nanos, name, least) {
    if (nanos < least && !this.said.has(name)) {
      this.said.add(name);
      this.log(`${this.label} ${what} ${Math.round(nanos)} ns: ${name} is at least ${least} ns`);
    }
  }

  // A pin's level changed: the outputs it stands for on the backpack, after the times of E's edges.
  pin(role, high) {
    const now = this.clock.nanos;
    const port = high ? this.port | BITS[role] : this.port & ~BITS[role];
    if (port === this.port) {
      return;
    }

    if (role === 'e' && high) {
      this.hold('RS set', now - this.changedAt.rs, 'tAS', 60);
      this.hold('E up again after', now - this.rose, 'tcycE', 1000);
      this.rose = now;
    } else if (role === 'e') {
      this.hold('E high', now - this.rose, 'PWEH', 450);
      this.hold('the data set', now - this.changedAt.data, 'tDSW', 195);
      this.fell = now;
    } else if (role === 'rs') {
      this.hold('RS held', now - this.fell, 'tAH', 20);
      this.changedAt.rs = now;
    } else if (role !== 'light') {
      this.hold('the data held', now - this.fell, 'tH', 10);
      this.changedAt.data = now;
    }

    this.write(port);
  }
}
