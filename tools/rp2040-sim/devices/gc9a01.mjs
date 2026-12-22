// A round 240x240 colour TFT behind a GC9A01 on an SPI bus, its chip select, D/C and maybe its reset on pins of the
// program's: --spi 0=gc9a01@17,20,21=dial.png (spi-parts.mjs), as the datasheet ("GC9A01 DataSheet", Rev. 1.0 Preliminary)
// describes the commands it has:
//
//   - a byte with D/C low is a command, those with D/C high after it are its values
//   - CASET (0x2A) and RASET (0x2B) set a window, RAMWR (0x2C) fills it, to the right, then down, over again at its end;
//     COLMOD (0x3A) 0x55 is 16 bits a pixel, the high byte first, the only one modelled
//   - MADCTL (0x36): MV swaps the program's x and y, MX and MY turn the memory's columns and rows round, BGR says that the
//     panel's red and blue are the other way round, as they are on these modules (6.2.18); SS (0xB6) turns the chip's
//     outputs round, which on them makes the memory's first column the left one: with SS 0 the picture is mirrored (6.3.3)
//   - INVON (0x21) shows each colour inverted, which these panels undo: without it a picture is a negative
//   - SLPOUT and DISPON, without which nothing is shown; the registers that need the inter register enable (0xFE, then
//     0xEF: 6.4) and get values without it are said
//   - registers that are not in the datasheet are counted, their values not judged: this model cannot say whether they are
//     right
//   - SPI mode 0 (or 3), up to 100 MHz (7.3.4)
//
// How the panel is wired (BGR, inverted, SS) is from the maker's example code, not from the datasheet. The picture goes to
// the file at the end, the square's corners, which no glass shows, dark. Its lines:
//
//     SPI0 GC9A01 set up: MADCTL 08, 16 bits a pixel, inverted, SS 1; 27 registers not in the datasheet
//     SPI0 GC9A01 on
//     SPI0 GC9A01 57600 pixels in 1 windows                 (at the end)

import { writePng } from './picture.mjs';

const SIZE = 240;
const VALUES = { 0x01: 0, 0x10: 0, 0x11: 0, 0x13: 0, 0x20: 0, 0x21: 0, 0x28: 0, 0x29: 0, 0x2a: 4, 0x2b: 4, 0x35: 1, 0x36: 1, 0x3a: 1,
  0xb6: 2, 0xc1: 1, 0xc3: 1, 0xc4: 1, 0xc9: 1, 0xa7: 1, 0xe8: 1, 0xe9: 1, 0xf0: 6, 0xf1: 6, 0xf2: 6, 0xf3: 6, 0xfe: 0, 0xef: 0 };
const INTER = [0xb6, 0xc1, 0xc3, 0xc4, 0xc9, 0xa7, 0xe8, 0xe9, 0xf0, 0xf1, 0xf2, 0xf3];
const RAMWR = 0x2c;

export class Gc9a01 {
  constructor({ dc, reset }, file, report, sim) {
    this.dc = dc;
    this.file = file;
    this.report = report;
    this.pins = sim.pins;
    this.memory = Uint16Array.from({ length: SIZE * SIZE }, (_, i) => (i * 40503) & 0xffff);
    this.said = new Set();
    this.unknown = new Set();
    this.pixels = 0;
    this.windows = 0;
    this.registers();
    if (reset !== null) {
      sim.watchLatch(reset, () => {
        // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
        if (this.wasHigh) {
          this.report('GC9A01 reset');
          this.registers();
        }

        this.wasHigh = true;
      });
    }
  }

  registers() {
    Object.assign(this, { command: null, values: [], access: 0, format: 0x66, inverted: false, awake: false, on: false, ss: 0,
      enabled: 0, window: [0, SIZE - 1, 0, SIZE - 1], x: 0, y: 0, high: null });
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`GC9A01 ${text}`);
    }
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 100e6) {
      this.once(`clock ${hertz} Hz, above its 100 MHz`);
    }

    if (!this.pins.level(this.dc)) {
      this.end();
      this.command = value;
      this.values = [];
      if (value === RAMWR) {
        [this.x, , this.y] = this.window;
        this.high = null;
        this.windows++;
      } else if (VALUES[value] === 0) {
        this.run();
      }
    } else if (this.command === RAMWR) {
      this.write(value);
    } else {
      this.values.push(value);
      if (this.values.length === VALUES[this.command]) {
        this.run();
      }
    }

    return null;
  }

  // The end of a command: too few values for one that is known, and one that is not.
  end() {
    if (this.command === null || this.command === RAMWR) {
      return;
    }

    const needed = VALUES[this.command];
    if (needed === undefined) {
      this.unknown.add(this.command);
    } else if (this.values.length !== needed && this.command !== 0x35) {
      this.once(`command ${this.command.toString(16)} with ${this.values.length} values, not ${needed}`);
    }
  }

  run() {
    const v = this.values;
    if (INTER.includes(this.command) && this.enabled !== 2) {
      this.once(`register ${this.command.toString(16)} without the inter register enable (fe, ef): lost`);
      return;
    }

    switch (this.command) {
      case 0x01:
        this.registers();
        break;
      case 0x10:
      case 0x11:
        this.awake = this.command === 0x11;
        break;
      case 0x20:
      case 0x21:
        this.inverted = this.command === 0x21;
        break;
      case 0x28:
      case 0x29:
        this.on = this.command === 0x29;
        if (this.on) {
          this.report(`GC9A01 set up: MADCTL ${this.access.toString(16).padStart(2, '0')}, ` +
            `${this.format === 0x55 ? '16 bits a pixel' : `COLMOD ${this.format.toString(16)}`}, ` +
            `${this.inverted ? 'inverted' : 'not inverted'}, SS ${this.ss}; ${this.unknown.size} registers not in the datasheet`);
        }

        this.report(`GC9A01 ${this.on ? 'on' : 'off'}${this.on && !this.awake ? ', but asleep' : ''}`);
        break;
      case 0x2a:
        this.window.splice(0, 2, (v[0] << 8) | v[1], (v[2] << 8) | v[3]);
        break;
      case 0x2b:
        this.window.splice(2, 2, (v[0] << 8) | v[1], (v[2] << 8) | v[3]);
        break;
      case 0x36:
        this.access = v[0];
        break;
      case 0x3a:
        this.format = v[0];
        break;
      case 0xb6:
        this.ss = (v[1] >> 5) & 1;
        break;
      case 0xfe:
        this.enabled = this.enabled === 2 ? 2 : 1;
        break;
      case 0xef:
        this.enabled = this.enabled === 0 ? 0 : 2;
        break;
    }
  }

  write(value) {
    if (this.format !== 0x55) {
      this.once(`pixels with COLMOD ${this.format.toString(16)}: only 55 is modelled`);
      return;
    }

    if (this.high === null) {
      this.high = value;
      return;
    }

    const color = (this.high << 8) | value;
    this.high = null;
    const [x0, x1, y0, y1] = this.window;
    if (this.x < SIZE && this.y < SIZE) {
      let [column, row] = this.access & 0x20 ? [this.y, this.x] : [this.x, this.y];
      column = this.access & 0x40 ? SIZE - 1 - column : column;
      row = this.access & 0x80 ? SIZE - 1 - row : row;
      this.memory[row * SIZE + column] = color;
      this.pixels++;
    } else {
      this.once(`a window to ${x1}, ${y1}, past its memory`);
    }

    if (this.x === x1) {
      this.x = x0;
      this.y = this.y === y1 ? y0 : this.y + 1;
    } else {
      this.x++;
    }
  }

  deselect() {
  }

  // What the glass shows at x, y from the viewer's top left, 0xRRGGBB.
  shows(x, y) {
    if ((x - 119.5) ** 2 + (y - 119.5) ** 2 > 120 ** 2) {
      return 0x303030;
    }

    if (!this.on || !this.awake) {
      return 0;
    }

    let color = this.memory[y * SIZE + (this.ss ? x : SIZE - 1 - x)];
    color = this.inverted ? color : color ^ 0xffff;
    const wide = (bits, n) => Math.round((bits * 255) / ((1 << n) - 1));
    const [first, green, last] = [wide(color >> 11, 5), wide((color >> 5) & 63, 6), wide(color & 31, 5)];
    return this.access & 0x08 ? (first << 16) | (green << 8) | last : (last << 16) | (green << 8) | first;
  }

  finish() {
    this.report(`GC9A01 ${this.pixels} pixels in ${this.windows} windows`);
    if (this.file !== null) {
      writePng(this.file, SIZE, SIZE, (x, y) => this.shows(x, y), 2);
      this.report(`GC9A01's picture in ${this.file}`);
    }
  }
}
