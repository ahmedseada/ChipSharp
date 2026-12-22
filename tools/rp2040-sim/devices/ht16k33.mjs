// Holtek's HT16K33 LED driver with key scan (rev. 1.10, May 2011) on an I2C bus, at 0x70 to 0x77 (1110 A2 A1 A0), for
// --i2c <bus>:<address>=ht16k33[@<view and keys>] (catalog.mjs):
//
//   - each write's first byte is a command ("Command Summary"): 0x00 to 0x0F the display memory's address, the bytes
//     after it filling the memory from there (16 bytes, round to 0x00 after 0x0F); 0x20 + S the system setup (the
//     oscillator); 0x80 + B1 B0 D the display setup (blink, on); 0xA0 to 0xA3 the ROW/INT setup; 0xE0 + 0 to 15 the
//     dimming; 0x40 to 0x45 the key memory's address and 0x60 the interrupt flag's, read after it. Any other byte is said
//     once ("If programmed command data is not defined, the function will not be affected")
//   - the display memory: two bytes for each of COM0 to COM7, ROW0 to ROW7 then ROW8 to ROW15, bit 0 the first
//     ("Display Memory - RAM Structure"); it keeps what it had from power-up (zeros here)
//   - the keys: a held key is in the key memory (6 bytes from 0x40: KS0's K1 to K8, then K9 to K13, then KS1's, KS2's)
//     two key scans (2 frames of 9.504 ms) after the oscillator starts, and the interrupt flag (0x60) reads 0xFF; a read
//     of the key memory to its end clears it and the flag, and a key still held is not reported again ("Key Data
//     Memory - RAM Structure"). Read from 0x40 only, in one go: a read from elsewhere is said once
//
// What follows '@', any of these joined by '-': rows (the default: each COM line's 16 bits, as the memory has them),
// matrix (8 rows of 8 pixels, as an 8x8 matrix backpack shows them: Adafruit_LEDBackpack's 8x8, ROW (x + 7) % 8 the pixel
// at x, '#' on and '.' off), digits (4 digits and the colon, as a 4-digit 7-segment backpack shows them: Adafruit_7segment,
// COM0, COM1, COM3, COM4 and the colon in COM2's bit 1), and k<line>:<key> a key held from the start (k0:1 for K1 on KS0).
//
// What it prints, a line when it changes, at the end of a transfer:
//
//     HT16K33 0x70 on, 16/16, blink off           the display's state (standby: the oscillator off; display off)
//     HT16K33 0x70 COM 0000 0066 00ff ...          the memory (rows)
//     HT16K33 0x71 ........ .##..##. ########...   the 8 rows of the matrix (matrix)
//     HT16K33 0x70 "12:34"                         the digits, as a 7-segment display draws them ('?' for a shape not a
//                                                  char, '.' after a digit for its point; digits)

const FRAME_NS = 9.504e6;   // a frame: 1056 us x 9 (the 1/9 duty's waveforms)
const hex = (value, width = 2) => value.toString(16).padStart(width, '0');

// The segments of the chars a 7-segment display draws (SevenSegment.Pattern's shapes), to read the digits back.
const SHAPES = new Map([
  [0x3f, '0'], [0x06, '1'], [0x5b, '2'], [0x4f, '3'], [0x66, '4'], [0x6d, '5'], [0x7d, '6'], [0x07, '7'], [0x7f, '8'],
  [0x6f, '9'], [0x77, 'A'], [0x7c, 'b'], [0x39, 'C'], [0x5e, 'd'], [0x79, 'E'], [0x71, 'F'], [0x40, '-'], [0x08, '_'],
  [0x00, ' '],
]);

// The digits a 7-segment display shows for its segment bytes (bit 7 the point): "12:34", "-1.5", "?" for a shape that is
// no char.
export function digitsText(bytes, colonAfter = -1, colon = false) {
  let text = '';
  bytes.forEach((value, i) => {
    text += SHAPES.get(value & 0x7f) ?? '?';
    if ((value & 0x80) !== 0) {
      text += '.';
    }

    if (i === colonAfter) {
      text += colon ? ':' : ' ';
    }
  });
  return text;
}

// The view and the held keys an '@' gives, e.g. "digits-k0:1"; null when it is not valid.
export function parseHt16k33(text) {
  const result = { view: 'rows', keys: [] };
  for (const part of (text ?? 'rows').split('-')) {
    const key = /^k([0-2]):(\d{1,2})$/.exec(part);
    if (key !== null && Number(key[2]) >= 1 && Number(key[2]) <= 13) {
      result.keys.push([Number(key[1]), Number(key[2])]);
    } else if (part === 'rows' || part === 'matrix' || part === 'digits') {
      result.view = part;
    } else {
      return null;
    }
  }

  return result;
}

export class Ht16k33 {
  constructor(address, clock, log, at) {
    this.name = 'HT16K33';
    this.label = `HT16K33 0x${hex(address)}`;
    this.clock = clock;
    this.log = log;
    const { view, keys } = parseHt16k33(at);
    this.view = view;
    this.held = keys;
    this.memory = new Uint8Array(16);
    this.keys = new Uint8Array(6);
    this.flag = false;
    this.reported = false;    // the held keys are in the key memory once, after the oscillator starts
    this.oscillator = false;
    this.started = null;      // when the oscillator started
    this.display = false;
    this.blink = 0;
    this.dimming = 15;
    this.pointer = 0;
    this.said = new Set();
    this.printed = { state: null, memory: null };
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.log(`${this.label} ${text}`);
    }
  }

  start(read) {
    this.first = !read;
    this.dataWrite = false;
    this.scan();
    return true;
  }

  // The keys held come into the key memory two key scans after the oscillator starts.
  scan() {
    if (!this.reported && this.oscillator && this.held.length > 0 && this.clock.nanos - this.started >= 2 * FRAME_NS) {
      for (const [line, key] of this.held) {
        this.keys[2 * line + ((key - 1) >> 3)] |= 1 << ((key - 1) & 7);
      }

      this.flag = true;
      this.reported = true;
    }
  }

  write(value) {
    if (!this.first) {
      if (this.dataWrite) {
        this.memory[this.pointer] = value;
        this.pointer = (this.pointer + 1) & 0x0f;
      }

      return true;
    }

    this.first = false;
    if (value < 0x10) {
      this.pointer = value;
      this.dataWrite = true;
    } else if ((value & 0xf0) === 0x20) {
      const on = (value & 1) !== 0;
      if (on && !this.oscillator) {
        this.started = this.clock.nanos;
      }

      this.oscillator = on;
    } else if ((value & 0xf0) === 0x80) {
      this.display = (value & 1) !== 0;
      this.blink = (value >> 1) & 3;
    } else if ((value & 0xf0) === 0xa0) {
      if ((value & 1) !== 0) {
        this.once(`ROW/INT ${hex(value)}: the shared pin an interrupt output, not a row`);
      }
    } else if ((value & 0xf0) === 0xe0) {
      this.dimming = value & 0x0f;
    } else if ((value >= 0x40 && value <= 0x45) || value === 0x60) {
      this.pointer = value;
      if (value !== 0x40 && value !== 0x60) {
        this.once(`key memory read from ${hex(value)}: the datasheet asks for 0x40, in one go`);
      }
    } else {
      this.once(`command ${hex(value)} is not in the command summary`);
    }

    return true;
  }

  read() {
    if (this.pointer === 0x60) {
      return this.flag ? 0xff : 0x00;
    }

    if (this.pointer >= 0x40 && this.pointer <= 0x45) {
      const value = this.keys[this.pointer - 0x40];
      if (this.pointer === 0x45) {
        this.keys.fill(0);  // read to its end: cleared, and the flag with it
        this.flag = false;
        this.pointer = 0x40;
      } else {
        this.pointer++;
      }

      return value;
    }

    const value = this.memory[this.pointer];
    this.pointer = (this.pointer + 1) & 0x0f;
    return value;
  }

  stop() {
    const state = !this.oscillator ? 'standby' : !this.display ? 'display off'
      : `on, ${this.dimming + 1}/16, blink ${['off', '2 Hz', '1 Hz', '0.5 Hz'][this.blink]}`;
    if (state !== this.printed.state) {
      this.log(`${this.label} ${state}`);
      this.printed.state = state;
    }

    const shown = this.shown();
    if (shown !== this.printed.memory) {
      this.log(`${this.label} ${shown}`);
      this.printed.memory = shown;
    }
  }

  // The memory as the view shows it.
  shown() {
    const word = (com) => this.memory[2 * com] | (this.memory[2 * com + 1] << 8);
    if (this.view === 'matrix') {
      return Array.from({ length: 8 }, (_, y) => Array.from({ length: 8 },
        (_, x) => ((this.memory[2 * y] >> ((x + 7) & 7)) & 1 ? '#' : '.')).join('')).join(' ');
    }

    if (this.view === 'digits') {
      const digits = [0, 1, 3, 4].map((com) => this.memory[2 * com]);
      return `"${digitsText(digits, 1, (this.memory[4] & 0x02) !== 0)}"`;
    }

    return `COM ${Array.from({ length: 8 }, (_, com) => hex(word(com), 4)).join(' ')}`;
  }
}
