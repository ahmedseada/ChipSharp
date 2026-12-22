// Two OLED controllers on an I2C bus, each as its datasheet describes it, for --i2c <bus>:<address>=<device>[=<file.png>]
// (catalog.mjs), at 0x3c or 0x3d (011110 and SA0):
//
//   ssd1309   Solomon Systech's SSD1309 (rev. 1.1, July 2011), 128x64 monochrome: after the address a control byte, Co
//             (bit 7: one byte, then another control byte) and D/C# (bit 6: data, else commands), then the bytes (section
//             8.1.5); the commands of tables 9-1 to 9-5 with their values, any other refused ("patterns other than
//             those given in the command table are prohibited", note 1 of table 9-6) and said once: the SSD1306's
//             charge pump, 8D, among them. The memory is 128 columns by 8 pages; page addressing from reset, horizontal
//             or vertical with the windows of 21 and 22 (table 9-3, figures 10-1 to 10-4). It powers up with noise in
//             its memory, off.
//   ssd1327   Solomon Systech's SSD1327 (rev. 1.1, December 2008), 128x128 in 16 greys: the same control byte; the
//             commands of table 9-1, with their values sent as commands; the memory is 128 rows of 64 bytes, two pixels
//             a byte, filled in the window of 15 (columns) and 75 (rows), across first (A0's bit 2 clear) or down. The
//             picture is drawn as the panel shows it with A0 51 (Adafruit_SSD1327's set-up, the panel its board has):
//             the pixel at x, y from byte y x 64 + x / 2, its high 4 bits for an even x; A0's column and nibble
//             re-maps and its COM re-map are followed from there (section 8.7, tables 8-6 to 8-10).
//
// What each prints, a line for each change, once the panel has settled (5 ms after the last write, as lcd1602.mjs):
//
//     SSD1309 0x3c on, contrast 127                 the display's state: on or off, contrast, inverse, all on
//     SSD1309 0x3c row 2: |up 5                 |   a row of text (8 pixels high, from column 0), read back from the
//                                                   memory with ChipSharp's font (font5x7.mjs): only rows that are
//                                                   text all along, with no other pixels
//     SSD1327 0x3d row 13 (grey 15): |brightest   |  the same, with the grey of its dots
//     SSD1309 0x3c command 8d is not in its command table, refused
//
// and, with a file, the picture at the end of the run, 4 pixels a side, white (greys) on black. The models are
// written from the datasheets by the same hand as the drivers: they show that the program and the driver work together
// on the chip's bus, not that the datasheet was read right. Only a real panel shows that.

import { writePng } from './picture.mjs';
import { charOf } from './font5x7.mjs';

const MS = 1e6;
const SETTLE = 5 * MS;
const SETTLE_AT_MOST = 50 * MS;

const hex = (value) => value.toString(16).padStart(2, '0');

// The values each command takes after it: SSD1309 tables 9-1 to 9-5 (D/C# 0 for all).
const SSD1309_VALUES = new Map([
  [0x81, 1], [0xa4, 0], [0xa5, 0], [0xa6, 0], [0xa7, 0], [0xae, 0], [0xaf, 0], [0xe3, 0], [0xfd, 1],
  [0x26, 7], [0x27, 7], [0x29, 7], [0x2a, 7], [0x2e, 0], [0x2f, 0], [0xa3, 2], [0x2c, 7], [0x2d, 7],
  [0x20, 1], [0x21, 2], [0x22, 2], [0xa0, 0], [0xa1, 0], [0xa8, 1], [0xc0, 0], [0xc8, 0], [0xd3, 1], [0xda, 1],
  [0xdc, 1], [0xd5, 1], [0xd9, 1], [0xdb, 1],
  ...Array.from({ length: 32 }, (_, i) => [i, 0]),          // 00 to 1F: the column, page addressing
  ...Array.from({ length: 8 }, (_, i) => [0xb0 + i, 0]),    // B0 to B7: the page, page addressing
  ...Array.from({ length: 64 }, (_, i) => [0x40 + i, 0]),   // 40 to 7F: the start line
]);

// The values each command takes after it: SSD1327 table 9-1 (its values are commands too).
const SSD1327_VALUES = new Map([
  [0x15, 2], [0x75, 2], [0x81, 1], [0x84, 0], [0x85, 0], [0x86, 0], [0xa0, 1], [0xa1, 1], [0xa2, 1], [0xa4, 0],
  [0xa5, 0], [0xa6, 0], [0xa7, 0], [0xa8, 1], [0xab, 1], [0xae, 0], [0xaf, 0], [0xb1, 1], [0xb2, 0], [0xb3, 1],
  [0xb5, 1], [0xb6, 1], [0xb8, 15], [0xb9, 0], [0xbc, 1], [0xbe, 1], [0xd5, 1], [0xe3, 0], [0xfd, 1], [0x26, 7],
  [0x27, 7], [0x2e, 0], [0x2f, 0],
]);

// What an I2C OLED shares: the control byte, commands with their values, data, and the print once it settles.
class I2cOled {
  constructor(name, address, clock, log, file, values) {
    this.name = name;
    this.label = `${name} 0x${hex(address)}`;
    this.clock = clock;
    this.log = log;
    this.file = file ?? null;
    this.values = values;
    this.said = new Set();
    this.printed = { state: null, rows: new Map() };
    this.lastWrite = 0;
    this.firstWrite = null;
    this.settled = clock.createAlarm(() => this.settle());
    this.on = false;
    this.contrast = 0x7f;
    this.mode = 0xa4; // A4 the memory, A5 all on, (SSD1327: A6 all off, A7 inverse)
    this.inverse = false;
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.log(`${this.label} ${text}`);
    }
  }

  // A transfer's start: a write is answered; a read is not (the I2C mode has none, section 8.1.5).
  start(read) {
    if (read) {
      this.once('read: the I2C interface has no read, not answered');
      return false;
    }

    this.control = null;   // the next byte is a control byte
    return true;
  }

  write(value) {
    if (this.control === null) {
      this.control = value;
      return true;
    }

    if ((this.control & 0x40) !== 0) {
      this.data(value);
    } else {
      this.command(value);
    }

    if ((this.control & 0x80) !== 0) {
      this.control = null; // Co: one byte, then a control byte again
    }

    this.changed();
    return true;
  }

  // A command byte, or a value of the command before it.
  command(value) {
    if (this.pending !== undefined && this.pending.left > 0) {
      this.pending.bytes.push(value);
      if (--this.pending.left === 0) {
        this.carry(this.pending.code, this.pending.bytes);
      }

      return;
    }

    const count = this.values.get(value);
    if (count === undefined) {
      this.once(`command ${hex(value)} is not in its command table, refused`);
      return;
    }

    this.pending = { code: value, left: count, bytes: [] };
    if (count === 0) {
      this.carry(value, []);
    }
  }

  changed() {
    const now = this.clock.nanos;
    this.lastWrite = now;
    if (this.firstWrite === null) {
      this.firstWrite = now;
      this.settled.schedule(SETTLE);
    }
  }

  settle() {
    const now = this.clock.nanos;
    if (now - this.lastWrite < SETTLE && now - this.firstWrite < SETTLE_AT_MOST) {
      // at least a microsecond on: the clock's times are not whole nanoseconds, and an alarm due at once would come
      // round again with no time passing
      this.settled.schedule(Math.max(1000, this.lastWrite + SETTLE - now));
      return;
    }

    this.firstWrite = null;
    this.print();
  }

  // Prints what differs from what was printed last: the state, then each row of text.
  print() {
    const state = this.state();
    if (state !== this.printed.state) {
      this.log(`${this.label} ${state}`);
      this.printed.state = state;
    }

    for (let row = 0; row < this.height / 8; row++) {
      const text = this.rowText(row);
      if (text !== null && text !== this.printed.rows.get(row)) {
        this.log(`${this.label} row ${row}${text}`);
      }

      this.printed.rows.set(row, text);
    }
  }

  finish() {
    if (this.firstWrite !== null) {
      this.settled.cancel();
      this.firstWrite = null;
      this.print();
    }

    if (this.file !== null) {
      writePng(this.file, this.width, this.height, (x, y) => this.shown(x, y), 4);
      this.log(`${this.label}'s picture in ${this.file}`);
    }
  }

  // The text of a row of 8 pixels from column 0, as ": |text|", when every cell of 6 columns is a glyph of the font
  // with its blank column, in one level, and the columns after the last cell blank; null otherwise, or for a blank row.
  rowText(row) {
    let text = '';
    const levels = new Set();
    const cells = Math.floor(this.width / 6);
    for (let cell = 0; cell < cells; cell++) {
      const columns = [];
      for (let i = 0; i < 6; i++) {
        let bits = 0;
        for (let dot = 0; dot < 8; dot++) {
          const level = this.level(cell * 6 + i, row * 8 + dot);
          if (level !== 0) {
            bits |= 1 << dot;
            levels.add(level);
          }
        }

        columns.push(bits);
      }

      const c = columns[5] === 0 ? charOf(columns.slice(0, 5)) : null;
      if (c === null) {
        return null;
      }

      text += c;
    }

    for (let x = cells * 6; x < this.width; x++) {
      for (let dot = 0; dot < 8; dot++) {
        if (this.level(x, row * 8 + dot) !== 0) {
          return null;
        }
      }
    }

    if (text.trim() === '' || levels.size > 1) {
      return null;
    }

    return this.greys ? ` (grey ${[...levels][0]}): |${text}|` : `: |${text}|`;
  }
}

export class Ssd1309 extends I2cOled {
  constructor(address, clock, log, file) {
    super('SSD1309', address, clock, log, file, SSD1309_VALUES);
    this.width = 128;
    this.height = 64;
    this.greys = false;
    this.memory = Uint8Array.from({ length: 128 * 8 }, (_, i) => (i * 97 + 13) & 0xff); // noise from power-up
    this.addressing = 2;   // page addressing (RESET)
    this.column = 0;
    this.page = 0;
    this.window = { x0: 0, x1: 127, p0: 0, p1: 7 };
    this.remap = false;    // A1: column 127 at SEG0
    this.comRemap = false; // C8: COM scan from COM[N-1]
  }

  carry(code, values) {
    if (code === 0x81) {
      this.contrast = values[0];
    } else if (code === 0xa4 || code === 0xa5) {
      this.mode = code;
    } else if (code === 0xa6 || code === 0xa7) {
      this.inverse = code === 0xa7;
    } else if (code === 0xae || code === 0xaf) {
      this.on = code === 0xaf;
    } else if (code === 0x20) {
      this.addressing = values[0] & 3;
      if (this.addressing === 3) {
        this.once('memory addressing mode 3 is not valid');
      }
    } else if (code === 0x21) {
      this.window.x0 = values[0] & 0x7f;
      this.window.x1 = values[1] & 0x7f;
      this.column = this.window.x0;
    } else if (code === 0x22) {
      this.window.p0 = values[0] & 7;
      this.window.p1 = values[1] & 7;
      this.page = this.window.p0;
    } else if (code < 0x10) {
      this.column = (this.column & 0x70) | code;
    } else if (code < 0x20) {
      this.column = (this.column & 0x0f) | ((code & 7) << 4);
    } else if (code >= 0xb0 && code <= 0xb7) {
      this.page = code & 7;
    } else if (code === 0xa0 || code === 0xa1) {
      this.remap = code === 0xa1;
    } else if (code === 0xc0 || code === 0xc8) {
      this.comRemap = code === 0xc8;
    }
  }

  data(value) {
    this.memory[this.page * 128 + this.column] = value;
    const { x0, x1, p0, p1 } = this.window;
    if (this.addressing === 0) {
      // horizontal: across the window, then the next page, and round
      this.column = this.column >= x1 ? x0 : this.column + 1;
      if (this.column === x0) {
        this.page = this.page >= p1 ? p0 : this.page + 1;
      }
    } else if (this.addressing === 1) {
      // vertical: down the window, then the next column
      this.page = this.page >= p1 ? p0 : this.page + 1;
      if (this.page === p0) {
        this.column = this.column >= x1 ? x0 : this.column + 1;
      }
    } else {
      // page: across the page to its end, the page kept
      this.column = (this.column + 1) & 0x7f;
    }
  }

  state() {
    return `${this.on ? 'on' : 'off'}, contrast ${this.contrast}${this.inverse ? ', inverse' : ''}` +
      `${this.mode === 0xa5 ? ', all on' : ''}`;
  }

  // The level of the pixel at x, y of the memory (1 lit), as the drivers lay it out: column x, bit y % 8 of page y / 8.
  level(x, y) {
    return (this.memory[(y >> 3) * 128 + x] >> (y & 7)) & 1;
  }

  // What the panel shows at x, y: the modules' panels show column x at x with A1, and row y at y with C8; the other
  // settings mirror them.
  shown(x, y) {
    if (!this.on) {
      return 0x000000;
    }

    const lit = this.mode === 0xa5 ? 1 : this.level(this.remap ? x : 127 - x, this.comRemap ? y : 63 - y);
    return (lit ^ (this.inverse ? 1 : 0)) !== 0 ? 0xffffff : 0x000000;
  }
}

export class Ssd1327 extends I2cOled {
  constructor(address, clock, log, file) {
    super('SSD1327', address, clock, log, file, SSD1327_VALUES);
    this.width = 128;
    this.height = 128;
    this.greys = true;
    this.memory = Uint8Array.from({ length: 128 * 64 }, (_, i) => (i * 131 + 7) & 0xff); // noise from power-up
    this.window = { x0: 0, x1: 63, y0: 0, y1: 127 };
    this.column = 0;
    this.row = 0;
    this.remap = 0;          // A0's value (RESET 0)
  }

  carry(code, values) {
    if (code === 0x81) {
      this.contrast = values[0];
    } else if (code >= 0xa4 && code <= 0xa7) {
      this.mode = code;
    } else if (code === 0xae || code === 0xaf) {
      this.on = code === 0xaf;
    } else if (code === 0x15) {
      this.window.x0 = values[0] & 0x3f;
      this.window.x1 = values[1] & 0x3f;
      this.column = this.window.x0;
    } else if (code === 0x75) {
      this.window.y0 = values[0] & 0x7f;
      this.window.y1 = values[1] & 0x7f;
      this.row = this.window.y0;
    } else if (code === 0xa0) {
      this.remap = values[0];
    } else if (code === 0xab && (values[0] & 1) === 0) {
      this.once('the internal VDD regulator off (AB 00): the modules have no VDD of their own');
    }
  }

  data(value) {
    this.memory[this.row * 64 + this.column] = value;
    const { x0, x1, y0, y1 } = this.window;
    if ((this.remap & 4) === 0) {
      // horizontal address increment: across the window, then the next row
      this.column = this.column >= x1 ? x0 : this.column + 1;
      if (this.column === x0) {
        this.row = this.row >= y1 ? y0 : this.row + 1;
      }
    } else {
      this.row = this.row >= y1 ? y0 : this.row + 1;
      if (this.row === y0) {
        this.column = this.column >= x1 ? x0 : this.column + 1;
      }
    }
  }

  state() {
    const modes = { 0xa4: '', 0xa5: ', all on', 0xa6: ', all off', 0xa7: ', inverse' };
    return `${this.on ? 'on' : 'off'}, contrast ${this.contrast}${modes[this.mode]}` +
      `${this.remap !== 0x51 ? `, re-map ${hex(this.remap)} (drawn as the panel shows 51)` : ''}`;
  }

  // The grey (0 to 15) of the pixel at x, y as the panel shows it, from the memory: with A0 51 the byte at y x 64 + x / 2,
  // its high 4 bits for an even x. A column re-map (bit 0) and a nibble re-map (bit 1) other than 51's move the pixels
  // across as tables 8-6 to 8-8 do, a COM re-map (bit 4) other than 51's turns the rows over.
  level(x, y) {
    // the segment the panel's pixel x is on: x = 127 - SEG, as with 51 the high nibble of column 0 is SEG127
    const seg = 127 - x;
    const pixel = (this.remap & 1) !== 0 ? 127 - seg : seg;   // the pixel of the memory's row, 0 = column 0's first
    const column = pixel >> 1;
    const high = ((pixel & 1) !== 0) !== ((this.remap & 3) === 1 || (this.remap & 3) === 2);
    const row = (this.remap & 0x10) !== 0 ? y : 127 - y;
    const byte = this.memory[row * 64 + column];
    return high ? byte >> 4 : byte & 0x0f;
  }

  shown(x, y) {
    if (!this.on || this.mode === 0xa6) {
      return 0x000000;
    }

    const grey = this.mode === 0xa5 ? 15 : this.mode === 0xa7 ? 15 - this.level(x, y) : this.level(x, y);
    return grey * 0x111111;
  }
}
