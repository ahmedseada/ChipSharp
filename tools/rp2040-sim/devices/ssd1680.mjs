// A black and white e-paper panel behind an SSD1680 on an SPI bus, its chip select, D/C, RES and BUSY on pins of the
// program's: --spi 0=ssd1680-213@17,20,21,22=paper.png the 2.13-inch one (122 columns of 250 rows), ssd1680-290 the
// 2.9-inch one (128 by 296), as Solomon Systech's datasheet (SSD1680, Rev 0.14, Jun 2019) describes the chip:
//
//   - a byte with D/C low is a command, those with D/C high after it are its values (6.1.1, table 7-1); a command it does
//     not model is said once, with its number of values
//   - the memory is 176 columns by 296 rows, a bit each, 1 white, written a byte of 8 columns at a time (0x24; 0x26 the red
//     one), at the address counters (0x4E, 0x4F), which go on through the window (0x44, 0x45) as 0x11 says. It has noise in
//     it after power-up. Bit 7 is the lowest column: not in the datasheet, the panel makers' examples have it so
//   - BUSY is high for 1 ms after a reset (0x12 too; the sheet gives no time), during a refresh, 2 s here, and in deep
//     sleep (0x10), which only a pulse on RES ends. What is sent while it is high is lost, and said
//   - a refresh (0x22 with 0xF7, 0x20) shows the memory: a set bit white, else black; these two panels have no red, so the
//     red memory (0x26) does not matter (table 6-5) and is not kept. With 0x21's second byte 0x80 the panel's first column
//     is the memory's first, as the makers' examples have it; without it, the eighth (sources S8 on)
//   - SPI mode 0 (or 3), up to 20 MHz for writes (section 12)
//
// Its lines, and at each refresh the panel in the file, upright, 2 pixels a side:
//
//     SPI0 SSD1680 set up: 250 rows, address +x +y, sources S8-S167, border 05
//     SPI0 SSD1680 wrote 4000 bytes: columns 0-127, rows 0-249
//     SPI0 SSD1680 refresh, 2000 ms
//     SPI0 SSD1680 deep sleep

import { writePng } from './picture.mjs';

const COLUMNS = 22; // bytes of 8 columns
const ROWS = 296;
const RESET_NS = 1e6;
const REFRESH_NS = 2e9;
const VALUES = { 0x01: 3, 0x10: 1, 0x11: 1, 0x12: 0, 0x18: 1, 0x20: 0, 0x21: 2, 0x22: 1, 0x3c: 1, 0x44: 2, 0x45: 4, 0x4e: 1, 0x4f: 2 };

export class Ssd1680 {
  constructor([columns, rows], { dc, reset, busy }, file, clock, report, sim) {
    this.columns = columns;
    this.rows = rows;
    this.dc = dc;
    this.busy = busy;
    this.file = file;
    this.clock = clock;
    this.report = report;
    this.pins = sim.pins;
    this.black = Uint8Array.from({ length: COLUMNS * ROWS }, (_, i) => (i * 89 + 7) & 0xff);
    this.said = new Set();
    this.sleeping = false;
    this.wasReset = false;
    this.until = 0; // busy until then
    this.written = 0;
    this.alarm = clock.createAlarm(() => this.drive());
    this.registers();
    this.drive();
    sim.watchLatch(reset, () => {
      // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
      if (this.wasHigh) {
        this.report('SSD1680 reset');
        this.sleeping = false;
        this.wasReset = true;
        this.registers();
        this.work(RESET_NS);
      }

      this.wasHigh = true;
    });
  }

  registers() {
    this.command = null;
    this.values = [];
    Object.assign(this, { gates: 296, entry: 3, sources: 0, border: 0xc0, sequence: 0xff, x: 0, y: 0, window: [0, COLUMNS - 1, 0, ROWS - 1] });
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`SSD1680 ${text}`);
    }
  }

  isBusy() {
    return this.sleeping || this.clock.nanos < this.until;
  }

  drive() {
    this.pins.drive(this.busy, this.isBusy());
  }

  work(nanos) {
    this.until = this.clock.nanos + nanos;
    this.drive();
    this.alarm.schedule(nanos);
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 20e6) {
      this.once(`clock ${hertz} Hz, above its 20 MHz`);
    }

    if (this.isBusy()) {
      this.once(`sent ${value.toString(16).padStart(2, '0')} while ${this.sleeping ? 'asleep' : 'busy'}: lost`);
      return null;
    }

    if (!this.wasReset) {
      this.once('used before a reset');
    }

    if (!this.pins.level(this.dc)) {
      this.end();
      this.command = value;
      this.values = [];
      if (VALUES[value] === 0) {
        this.run();
      }
    } else if (this.command === 0x24 || this.command === 0x26) {
      this.write(value);
    } else {
      this.values.push(value);
      if (this.values.length === VALUES[this.command]) {
        this.run();
      }
    }

    return null;
  }

  // The end of what a command was given: the picture's bytes counted, the values of an unknown one.
  end() {
    if (this.written > 0) {
      const [x0, x1, y0, y1] = this.window;
      const whole = (x1 - x0 + 1) * (Math.abs(y1 - y0) + 1);
      this.report(`SSD1680 wrote ${this.written} bytes${this.written === whole ? '' : ` of the window's ${whole}`}: columns ` +
        `${8 * x0}-${8 * x1 + 7}, rows ${y0}-${y1}`);
      this.written = 0;
    } else if (this.command !== null && !(this.command in VALUES) && this.command !== 0x24 && this.command !== 0x26) {
      this.once(`command ${this.command.toString(16).padStart(2, '0')}, ${this.values.length} values: not modelled`);
    } else if (this.values.length < (VALUES[this.command] ?? 0)) {
      this.once(`command ${this.command.toString(16).padStart(2, '0')} with ${this.values.length} values, not ${VALUES[this.command]}`);
    }

    this.command = null;
    this.values = [];
  }

  write(value) {
    if (this.command === 0x24 && this.y < ROWS && this.x < COLUMNS) {
      this.black[this.y * COLUMNS + this.x] = value;
    }

    this.written++;
    const [x0, x1, y0, y1] = this.window;
    // only what 0x11's reset value and the driver use: the counter goes along x first, each way up
    if ((this.entry & 4) !== 0 || (this.entry & 3) !== 3) {
      this.once(`data entry ${this.entry}: only 3 is modelled`);
    }

    if (this.x === x1) {
      this.x = x0;
      this.y = this.y === y1 ? y0 : this.y + 1;
    } else {
      this.x++;
    }
  }

  run() {
    const v = this.values;
    switch (this.command) {
      case 0x01:
        this.gates = (v[0] | ((v[1] & 1) << 8)) + 1;
        if (this.gates !== this.rows) {
          this.report(`SSD1680 driver output for ${this.gates} rows, and the panel has ${this.rows}`);
        }

        break;
      case 0x10:
        this.sleeping = (v[0] & 3) !== 0;
        this.report('SSD1680 deep sleep');
        this.drive();
        break;
      case 0x11:
        this.entry = v[0] & 7;
        break;
      case 0x12:
        this.report('SSD1680 software reset');
        this.registers();
        this.work(RESET_NS);
        break;
      case 0x18:
        this.sensor = v[0];
        break;
      case 0x20:
        this.refresh();
        break;
      case 0x21:
        this.sources = v[1] >> 7;
        break;
      case 0x22:
        this.sequence = v[0];
        break;
      case 0x3c:
        this.border = v[0];
        break;
      case 0x44:
        this.window.splice(0, 2, v[0] & 0x1f, v[1] & 0x1f);
        break;
      case 0x45:
        this.window.splice(2, 2, v[0] | ((v[1] & 1) << 8), v[2] | ((v[3] & 1) << 8));
        break;
      case 0x4e:
        this.x = v[0] & 0x1f;
        break;
      case 0x4f:
        this.y = v[0] | ((v[1] & 1) << 8);
        break;
    }
  }

  refresh() {
    const setUp = `set up: ${this.gates} rows, address ${this.entry & 1 ? '+' : '-'}x ${this.entry & 2 ? '+' : '-'}y, ` +
      `sources ${this.sources ? 'S8-S167' : 'S0-S175'}, border ${this.border.toString(16).padStart(2, '0')}, ` +
      `sensor ${this.sensor === 0x80 ? 'inside' : 'outside'}`;
    this.once(setUp);
    if (this.sequence !== 0xf7) {
      this.report(`SSD1680 update sequence ${this.sequence.toString(16)}: only f7, a whole refresh, is modelled`);
      return;
    }

    this.report(`SSD1680 refresh, ${REFRESH_NS / 1e6} ms`);
    this.work(REFRESH_NS);
    if (this.file !== null) {
      const first = this.sources ? 0 : 8;
      writePng(this.file, this.columns, this.rows, (x, y) => {
        const at = x + first;
        return (this.black[y * COLUMNS + (at >> 3)] & (0x80 >> (at & 7))) !== 0 ? 0xe6e4da : 0x202020;
      }, 2);
    }
  }

  // Chip select high ends the picture's bytes: they are counted once the next command comes, or at the end of the run.
  deselect() {
  }

  finish() {
    this.end();
  }
}
