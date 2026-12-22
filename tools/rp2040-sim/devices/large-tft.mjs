// A colour TFT of 320x480 pixels behind an ILI9488 or an ST7796S on an SPI bus, its chip select, D/C and maybe its reset on
// pins of the program's: --spi 0=ili9488@17,20,21=screen.png, --spi 0=st7796@17,20,21=screen.png (spi-parts.mjs), as the
// datasheets describe them ("ILI9488", ILI Technology Corp., V100; "ST7796S", Sitronix, V1.0, 2014/11):
//
//   - a byte with D/C low is a command, those with D/C high after it are its values
//   - CASET (0x2A) and RASET (0x2B) set a window, each end 16 bits, RAMWR (0x2C) fills it, to the right, then down; the
//     ILI9488 ignores pixels past its end (5.2.24), the ST7796S begins again (its table of the address counter)
//   - COLMOD (0x3A): the ILI9488 takes three bytes a pixel over SPI, the top 6 bits of each (4.7.2.2); two bytes (RGB565) are
//     not among the formats it draws for SPI, so they are said and lost. The ST7796S takes two or three (8.4.2.3)
//   - MADCTL (0x36): MV swaps the program's x and y, MX and MY turn the memory's columns and rows round, BGR says that the
//     panel's blue comes first
//   - INVON (0x21) shows each colour inverted
//   - SLPOUT and DISPON, without which nothing is shown
//   - times: 5 ms after a reset, SWRESET or SLPOUT nothing is taken, and SLPOUT not before 120 ms after a reset that may have
//     met the panel awake (ILI9488 5.2.2 and 13.4, ST7796S 9.2.2 and 9.2.13); what comes too early is said and lost
//   - the ST7796S's registers of command table 2 are open only between CSCON's (0xF0) C3, 96 and 3C, 69 (9.3.23)
//   - SPI mode 0 (or 3); a write's clock 50 ns (ILI9488 17.4.3) or 66 ns (ST7796S 7.4.3) at least
//
// How the glass is wired is the modules', by their makers' example programs, not the datasheets': blue first, and MADCTL 0x48
// for an upright picture; st7796-ips and ili9488-ips are the same with a panel that shows each colour the other way round;
// st7796-mirrored is one with the columns the other way round too (Waveshare's 3.5inch Capacitive Touch LCD). What gamma and
// voltages look like is not modelled. The picture goes to the file at the end, turned as the program turned it (by MV and MY:
// a wrong MX shows as a mirrored picture). Its lines:
//
//     SPI0 ST7796 set up: MADCTL 48, 16 bits a pixel, not inverted
//     SPI0 ST7796 on
//     SPI0 ST7796 153600 pixels in 1 windows                 (at the end)

import { writePng } from './picture.mjs';

const COLUMNS = 320;
const ROWS = 480;
const RAMWR = 0x2c;

// how many values each command takes, the least and the most ([n]: just that)
const COMMON = { 0x00: [0], 0x01: [0], 0x10: [0], 0x11: [0], 0x13: [0], 0x20: [0], 0x21: [0], 0x28: [0], 0x29: [0], 0x2a: [4], 0x2b: [4],
  0x36: [1], 0x38: [0], 0x39: [0], 0x3a: [1] };
const CHIPS = {
  ILI9488: { fastest: 50, bits: { 6: 3 }, wraps: false, locked: null,
    values: { ...COMMON, 0xb0: [1], 0xb1: [1, 2], 0xb4: [1], 0xb5: [4], 0xb6: [3], 0xb7: [1], 0xc0: [2], 0xc1: [1], 0xc2: [1], 0xc5: [3, 4],
      0xe0: [15], 0xe1: [15], 0xe9: [1], 0xf7: [4] } },
  ST7796: { fastest: 66, bits: { 5: 2, 6: 3 }, wraps: true, locked: [0xb0, 0xb1, 0xb4, 0xb5, 0xb6, 0xb7, 0xc0, 0xc1, 0xc2, 0xc5, 0xe0, 0xe1, 0xe8],
    values: { ...COMMON, 0xb0: [1], 0xb1: [2], 0xb4: [1], 0xb5: [4], 0xb6: [3], 0xb7: [1], 0xc0: [2], 0xc1: [1], 0xc2: [1], 0xc5: [1],
      0xe0: [14], 0xe1: [14], 0xe8: [8], 0xf0: [1] } },
};
const SETTLE_NS = 5e6;
const AWAKE_RESET_NS = 120e6;

const hex = (value) => value.toString(16).padStart(2, '0');

export class LargeTft {
  constructor(name, glass, { dc, reset }, file, clock, report, sim) {
    this.name = name;
    this.chip = CHIPS[name];
    this.glass = glass; // { inverted, mirrored }
    this.dc = dc;
    this.file = file;
    this.clock = clock;
    this.line = report;
    this.report = (text) => report(`${name} ${text}`);
    this.pins = sim.pins;
    this.memory = Uint32Array.from({ length: COLUMNS * ROWS }, (_, i) => (i * 2654435) & 0xfcfcfc);
    this.said = new Set();
    this.pixels = 0;
    this.windows = 0;
    this.awake = false;
    this.deaf = 0; // takes nothing until then
    this.asleep = 0; // takes no SLPOUT until then
    this.registers();
    if (reset !== null) {
      sim.watchLatch(reset, () => {
        // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
        if (this.wasHigh) {
          this.report('reset');
          this.restart();
        }

        this.wasHigh = true;
      });
    }
  }

  registers() {
    Object.assign(this, { command: null, values: [], access: 0, format: 0x66, inverted: false, awake: false, on: false, flips: 0x02,
      unlocked: 0, window: [0, COLUMNS - 1, 0, ROWS - 1], x: 0, y: 0, full: false, bytes: [] });
  }

  // A reset of either kind: whether the panel was awake is not looked at, as a program without its history cannot know.
  restart() {
    this.registers();
    this.deaf = this.clock.nanos + SETTLE_NS;
    this.asleep = this.clock.nanos + AWAKE_RESET_NS;
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(text);
    }
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 1e9 / this.chip.fastest) {
      this.once(`clock ${hertz} Hz, above the ${(1000 / this.chip.fastest).toFixed(1)} MHz of its datasheet`);
    }

    const command = !this.pins.level(this.dc);
    if (this.clock.nanos < this.deaf) {
      this.once(`sent ${hex(value)} within 5 ms of a reset or SLPOUT: lost`);
      this.command = null;
      return null;
    }

    if (command) {
      this.end();
      this.command = value;
      this.values = [];
      if (value === RAMWR) {
        [this.x, , this.y] = this.window;
        this.full = false;
        this.bytes = [];
        this.windows++;
      } else if (this.chip.values[value]?.at(-1) === 0) {
        this.run();
      }
    } else if (this.command === RAMWR) {
      this.write(value);
    } else if (this.command !== null) {
      this.values.push(value);
      if (this.values.length === this.chip.values[this.command]?.[0]) {
        this.run();
      }
    }

    return null;
  }

  // The end of a command: one that is not in the datasheet, or with too few or too many values.
  end() {
    if (this.command === null || this.command === RAMWR) {
      return;
    }

    const takes = this.chip.values[this.command];
    if (takes === undefined) {
      this.once(`command ${hex(this.command)}, which this model does not know`);
    } else if (this.values.length < takes[0] || this.values.length > takes.at(-1)) {
      this.once(`command ${hex(this.command)} with ${this.values.length} values, not ${takes.join(' to ')}`);
    }
  }

  run() {
    const v = this.values;
    if (this.chip.locked?.includes(this.command) && this.unlocked !== 2) {
      this.once(`register ${hex(this.command)} without command table 2 open (f0: c3, 96): lost`);
      return;
    }

    switch (this.command) {
      case 0x01:
        this.restart();
        break;
      case 0x10:
        this.awake = false;
        break;
      case 0x11:
        if (this.clock.nanos < this.asleep) {
          this.once('SLPOUT within 120 ms of a reset: lost');
          break;
        }

        this.awake = true;
        this.deaf = this.clock.nanos + SETTLE_NS;
        break;
      case 0x20:
      case 0x21:
        this.inverted = this.command === 0x21;
        break;
      case 0x28:
      case 0x29:
        this.on = this.command === 0x29;
        if (this.on) {
          this.report(`set up: MADCTL ${hex(this.access)}, ${{ 1: '3', 5: '16', 6: '18', 7: '24' }[this.format & 7] ?? '?'} bits a pixel, ` +
            `${this.inverted ? 'inverted' : 'not inverted'}`);
        }

        this.report(`${this.on ? 'on' : 'off'}${this.on && !this.awake ? ', but asleep' : ''}`);
        break;
      case 0x2a:
      case 0x2b: {
        const [from, to] = [(v[0] << 8) | v[1], (v[2] << 8) | v[3]];
        const most = (this.command === 0x2a) === ((this.access & 0x20) === 0) ? COLUMNS - 1 : ROWS - 1;
        if (from > to || to > most) {
          this.once(`${this.command === 0x2a ? 'columns' : 'rows'} ${from} to ${to}, where the last one is ${most}`);
        }

        this.window.splice(this.command === 0x2a ? 0 : 2, 2, from, to);
        break;
      }
      case 0x36:
        this.access = v[0];
        break;
      case 0x3a:
        this.format = v[0];
        break;
      case 0xb6:
        this.flips = v[1];
        break;
      case 0xf0:
        this.unlocked = v[0] === 0xc3 ? 1 : v[0] === 0x96 && this.unlocked === 1 ? 2 : 0;
        break;
    }
  }

  write(value) {
    const size = this.chip.bits[this.format & 7];
    if (size === undefined) {
      this.once(`pixels with COLMOD ${hex(this.format)}, which it does not take over SPI: lost`);
      return;
    }

    this.bytes.push(value);
    if (this.bytes.length < size) {
      return;
    }

    // to 6 bits a colour: 5 bits get their top one again (the entry mode's other ways differ in that bit alone)
    const [a, b, c] = this.bytes;
    this.bytes = [];
    const color = size === 3 ? [a >> 2, b >> 2, c >> 2]
      : [((a >> 3) << 1) | (a >> 7), ((a & 7) << 3) | (b >> 5), ((b & 31) << 1) | ((b >> 4) & 1)];
    const [x0, x1, y0, y1] = this.window;
    if (this.full) {
      this.once('pixels past the end of their window');
      return;
    }

    const swapped = (this.access & 0x20) !== 0;
    let [column, row] = swapped ? [this.y, this.x] : [this.x, this.y];
    if (column < COLUMNS && row < ROWS) {
      column = this.access & 0x40 ? COLUMNS - 1 - column : column;
      row = this.access & 0x80 ? ROWS - 1 - row : row;
      this.memory[row * COLUMNS + column] = (color[0] << 18) | (color[1] << 10) | (color[2] << 2);
      this.pixels++;
    }

    if (this.x === x1) {
      this.x = x0;
      if (this.y === y1) {
        this.y = y0;
        this.full = !this.chip.wraps;
      } else {
        this.y++;
      }
    } else {
      this.x++;
    }
  }

  deselect() {
  }

  // What the glass shows at x, y from its top left when it stands upright (0xRRGGBB): the chip's sources and gates run as SS
  // and GS (B6) say, the glass's columns from the right unless it is mirrored.
  shows(x, y) {
    if (!this.on || !this.awake) {
      return 0;
    }

    const column = ((this.flips & 0x20) !== 0) === this.glass.mirrored ? COLUMNS - 1 - x : x;
    const row = this.flips & 0x40 ? ROWS - 1 - y : y;
    let color = this.memory[row * COLUMNS + column];
    color = this.inverted === this.glass.inverted ? color : color ^ 0xfcfcfc;
    const wide = (bits) => (bits & 0xfc) | ((bits & 0xfc) >> 6);
    const [red, green, blue] = [wide(color >> 16), wide(color >> 8), wide(color)];
    return this.access & 0x08 ? (red << 16) | (green << 8) | blue : (blue << 16) | (green << 8) | red;
  }

  finish() {
    this.report(`${this.pixels} pixels in ${this.windows} windows`);
    if (this.file !== null) {
      const swapped = (this.access & 0x20) !== 0;
      const turned = ((this.access & 0x80) !== 0) !== ((this.flips & 0x40) !== 0);
      const [width, height] = swapped ? [ROWS, COLUMNS] : [COLUMNS, ROWS];
      writePng(this.file, width, height, (x, y) => {
        const [across, down] = turned ? [width - 1 - x, height - 1 - y] : [x, y];
        return swapped ? this.shows(COLUMNS - 1 - down, across) : this.shows(across, down);
      }, 1);
      this.line(`${this.name}'s picture in ${this.file}`);
    }
  }
}
