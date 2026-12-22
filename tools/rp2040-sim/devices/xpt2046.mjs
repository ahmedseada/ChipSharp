// An XPT2046 resistive touch controller on an SPI bus, its chip select and maybe its PENIRQ on pins of the program's:
// --spi 0=xpt2046@17,22=up,1200/3000/400@100ms,up@300ms (spi-parts.mjs), as its datasheet ("XPT2046 Data Sheet",
// 2007.5) describes it, with a panel of two resistor plates pressed at a place (0 to 4095 along each) through a contact
// of some ohms:
//
//   - a byte with bit 7 set, when no conversion's bits are left to send, is a control byte (tables 6 and 7): bits 6-4
//     what is measured, bit 3 8 bits, bit 2 single-ended, bits 1 and 0 the power-down bits. The next 16 clocks bring a
//     0, the 12 bits, most significant first, and three 0s (figure 12)
//   - X is the place along X, Y along Y (table 5). For Z1 and Z2 the supply is across Y+ and X-, so the current goes
//     through the Y plate from Y+ to the contact, the contact, and the X plate from there to X-: Z1 is what X+ sees,
//     the X plate's side of the contact, Z2 what Y- sees, the Y plate's (figure 11). With nothing pressed Z1 is 0 and
//     Z2 4095, and X and Y read whatever is on the floating plate (123 and 3210 here)
//   - the first conversion after the plates that are driven change reads a sixteenth low, as on a panel with filter
//     capacitors (Touch Screen Settling); a conversion with PD0 0 turns the panel off after it
//   - PENIRQ is low while the panel is pressed and the chip asleep (after a conversion with PD0 0), low during X, Y and
//     Z measurements, and off, pulled up, after one with PD0 1 (PENIRQ Output, table 8). Before the first control byte
//     it is taken as off: the sheet does not say
//   - SPI mode 0 (or 3), up to 2 MHz at 2.7 V
//
// The plates' resistances are this model's, 300 ohms for X and 500 for Y. Each select is a line, its measurements in
// order (+ after one that leaves the panel on):
//
//     SPI0 XPT2046 Z1 802+ 856+, Z2 2112, X 1125+ 1200+ 1200+ 1200+, Y ...

import { parseNumber, valueAt } from './timeline.mjs';

const X_PLATE = 300;
const Y_PLATE = 500;
const NAMES = { 1: 'Y', 3: 'Z1', 4: 'Z2', 5: 'X' };

// "1200/3000/400", the place and the contact's ohms, or "up"; null when it is neither.
export function parseTouch(text) {
  if (text === 'up') {
    return { up: true };
  }

  const [x, y, ohms, more] = text.split('/').map(parseNumber);
  return more === undefined && x >= 0 && x <= 4095 && y >= 0 && y <= 4095 && ohms >= 0 ? { up: false, x, y, ohms } : null;
}

export class Xpt2046 {
  constructor(changes, irq, clock, report, pins) {
    this.changes = changes;
    this.irq = irq;
    this.clock = clock;
    this.report = report;
    this.pins = pins;
    this.queue = []; // the bytes still to send of the conversion under way
    this.on = null; // the plates driven since the last conversion that left them on
    this.asleep = false; // PENIRQ is on
    this.done = []; // this select's measurements, [name, value, stayed on]
    this.said = new Set();
    if (irq !== null) {
      this.drive();
      for (const { at } of changes.filter((change) => change.at > 0)) {
        clock.createAlarm(() => this.drive()).schedule(at - clock.nanos);
      }
    }
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`XPT2046 ${text}`);
    }
  }

  drive(low = this.asleep && !valueAt(this.changes, this.clock.nanos).up) {
    if (this.irq !== null) {
      this.pins.drive(this.irq, !low);
    }
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 2e6) {
      this.once(`clock ${hertz} Hz, above its 2 MHz at 2.7 V`);
    }

    const answer = this.queue.shift() ?? 0;
    // 15 or 16 clocks a conversion: a control byte may come while the last bits go
    if ((value & 0x80) !== 0 && this.queue.length === 0) {
      this.convert(value);
    }

    return answer;
  }

  convert(control) {
    const name = NAMES[(control >> 4) & 7];
    if (name === undefined || (control & 0x0c) !== 0) {
      this.once(`control byte ${control.toString(16)}: not modelled (12 bits, differential, X, Y, Z1 or Z2 are)`);
      this.queue = [0, 0];
      return;
    }

    const { up, x, y, ohms } = valueAt(this.changes, this.clock.nanos);
    let value = { X: 123, Y: 3210, Z1: 0, Z2: 4095 }[name];
    if (!up) {
      const below = (X_PLATE * x) / 4096; // the X plate from the contact to X-
      const above = Y_PLATE * (1 - y / 4096); // the Y plate from Y+ to the contact
      const whole = below + ohms + above;
      value = { X: x, Y: y, Z1: (4096 * below) / whole, Z2: (4096 * (below + ohms)) / whole }[name];
    }

    const plates = name === 'Z2' ? 'Z1' : name;
    if (this.on !== plates) {
      value -= value / 16;
    }

    value = Math.min(4095, Math.floor(value));
    const stay = (control & 1) !== 0;
    this.on = stay ? plates : null;
    this.asleep = !stay;
    this.queue = [value >> 5, (value << 3) & 0xff];
    this.done.push([name, value, stay]);
    this.drive(true);
  }

  deselect() {
    this.queue = [];
    const groups = [];
    for (const [name, value, stay] of this.done) {
      if (groups.at(-1)?.name !== name) {
        groups.push({ name, values: [] });
      }

      groups.at(-1).values.push(`${value}${stay ? '+' : ''}`);
    }

    if (groups.length > 0) {
      this.report(`XPT2046 ${groups.map(({ name, values }) => `${name} ${values.join(' ')}`).join(', ')}` +
        (this.asleep ? '' : ': left on, PENIRQ off'));
    }

    this.done = [];
    this.drive();
  }
}
