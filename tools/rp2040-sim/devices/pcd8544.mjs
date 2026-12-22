// The Nokia 5110's LCD, a PCD8544 of 84x48, on an SPI bus, its chip select, D/C and RES on pins of the program's:
// --spi 0=pcd8544@17,20,21=screen.png (spi-parts.mjs), as Philips' datasheet (PCD8544, Product specification,
// 1999 Apr 12) describes it:
//
//   - a byte with D/C low is a command (table 1), with D/C high a byte of the memory, at the address, which goes on to the
//     right and then to the next bank, or down first with V 1 (figures 5 and 6), and starts over at the end. D/C is read
//     with the byte's last bit
//   - after a reset pulse: power-down, blank, basic commands, address 0, VOP 0 (8.2); the memory keeps what it had, and
//     has noise in it from power-up on. A command before the first reset is said once: the chip needs one (8.1)
//   - H 1: temperature coefficient, bias and VOP, VLCD = 3.06 V + 0.06 V x VOP (8.9); H 0: display control and address
//   - SPI mode 0 (or 3), up to 4 MHz (section 12)
//
// A change of what the display does is a line; the picture goes to the file, 4 pixels a side, at the end, black where the
// glass would be dark (the contrast is not drawn):
//
//     SPI0 PCD8544 reset
//     SPI0 PCD8544 normal, VLCD 6.42 V, bias 1/8, TC 0
//     SPI0 PCD8544 504 bytes of the picture from x 0, bank 0

import { writePng } from './picture.mjs';

const WIDTH = 84;
const BANKS = 6;

export class Pcd8544 {
  constructor({ dc, reset }, file, report, sim) {
    this.dc = dc;
    this.file = file;
    this.report = report;
    this.pins = sim.pins;
    this.memory = Uint8Array.from({ length: WIDTH * BANKS }, (_, i) => (i * 73) & 0xff);
    this.wasReset = reset === null; // with no pin, RES is taken as the board's own reset
    this.said = new Set();
    this.showing = '';
    this.data = null; // the picture's bytes of this select: where from, and how many
    this.reset();
    if (reset !== null) {
      sim.watchLatch(reset, () => {
        // the pin's first high is taken as the program making it an output, high; each one after it ends a pulse
        if (this.wasHigh) {
          this.report('PCD8544 reset');
          this.wasReset = true;
          this.reset();
        }

        this.wasHigh = true;
      });
    }
  }

  reset() {
    Object.assign(this, { powerDown: true, vertical: false, extended: false, mode: 0, x: 0, y: 0, vop: 0, bias: 0, tc: 0 });
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`PCD8544 ${text}`);
    }
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 4e6) {
      this.once(`clock ${hertz} Hz, above its 4 MHz`);
    }

    if (!this.wasReset) {
      this.once('written to before a reset pulse: its registers are undefined');
    }

    if (this.pins.level(this.dc)) {
      this.data ??= { x: this.x, y: this.y, count: 0 };
      this.data.count++;
      this.memory[this.y * WIDTH + this.x] = value;
      this.advance();
    } else {
      this.command(value);
    }

    return null;
  }

  advance() {
    if (this.vertical) {
      this.y = (this.y + 1) % BANKS;
      this.x = this.y === 0 ? (this.x + 1) % WIDTH : this.x;
    } else {
      this.x = (this.x + 1) % WIDTH;
      this.y = this.x === 0 ? (this.y + 1) % BANKS : this.y;
    }
  }

  command(value) {
    if ((value & 0xf8) === 0x20) {
      this.powerDown = (value & 4) !== 0;
      this.vertical = (value & 2) !== 0;
      this.extended = (value & 1) !== 0;
    } else if (value === 0) {
      // NOP
    } else if (this.extended && (value & 0x80) !== 0) {
      this.vop = value & 0x7f;
    } else if (this.extended && (value & 0xf8) === 0x10) {
      this.bias = value & 7;
    } else if (this.extended && (value & 0xfc) === 0x04) {
      this.tc = value & 3;
    } else if (!this.extended && (value & 0x80) !== 0 && (value & 0x7f) < WIDTH) {
      this.x = value & 0x7f;
    } else if (!this.extended && (value & 0xf8) === 0x40 && (value & 7) < BANKS) {
      this.y = value & 7;
    } else if (!this.extended && (value & 0xfa) === 0x08) {
      this.mode = ((value >> 1) & 2) | (value & 1);
    } else {
      this.once(`command ${value.toString(16).padStart(2, '0')} (H ${this.extended ? 1 : 0}) is not in table 1`);
    }
  }

  deselect() {
    if (this.data !== null) {
      const { x, y, count } = this.data;
      if (count >= WIDTH) {
        this.report(`PCD8544 ${count} bytes of the picture from x ${x}, bank ${y}`);
      }

      this.data = null;
    }

    const showing = this.powerDown ? 'power-down' : `${['blank', 'all black', 'normal', 'inverse'][this.mode]}, ` +
      `VLCD ${this.vop === 0 ? 'off' : `${(3.06 + 0.06 * this.vop).toFixed(2)} V`}, bias 1/${11 - this.bias}, TC ${this.tc}`;
    if (showing !== this.showing) {
      this.showing = showing;
      this.report(`PCD8544 ${showing}`);
    }
  }

  finish() {
    if (this.file !== null) {
      const dark = (x, y) => ((this.memory[(y >> 3) * WIDTH + x] >> (y & 7)) & 1) !== 0;
      const shown = this.powerDown || this.mode === 0 ? () => false : this.mode === 1 ? () => true
        : this.mode === 2 ? dark : (x, y) => !dark(x, y);
      writePng(this.file, WIDTH, BANKS * 8, (x, y) => (shown(x, y) ? 0x1c2818 : 0xa9b89a), 4);
      this.report(`PCD8544's picture in ${this.file}`);
    }
  }
}
