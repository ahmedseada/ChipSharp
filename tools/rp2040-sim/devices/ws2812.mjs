// A chain of WS2812B LEDs (or SK6812RGBW ones) on an SPI bus: TX to the first LED's DIN, SCK to nothing. The program
// draws the LEDs' bits with the bus (ChipSharp.Components' Ws2812): 4 bits of the bus for each bit of an LED, 1000 for a
// 0, 1100 or 1110 for a 1 (any other nibble is no bit an LED takes, and is reported). The first LED keeps the first 24
// bits (32 for an SK6812RGBW) and passes the rest on, the next LED the next 24, and so on; a low longer than the reset
// time (280 µs, the WS2812B-V5's RES) ends the frame, and every LED shows what it took (Worldsemi's WS2812B-V5/W
// datasheet, "Data transmission method"). What it prints:
//
//     WS2812 ff0000 000000 0000ff        a frame, when the line has been low for 280 µs: each LED's colour, the first
//                                        LED first, as red, green and blue in hex (the LED takes green, red, blue)
//     SK6812RGBW 0a141e28 ...            the same for an RGBW chain: red, green, blue, white (it takes them in that
//                                        order: Opsco's SK6812RGBW datasheet, section 13)
//     WS2812 at 2000000 Hz a 0 is high 500 ns, low 1500 ns: a WS2812B-V5 wants high 220 to 380 ns, low 580 to 1000 ns
//                                        the bus's clock makes pulses outside the datasheet's table (once a clock): the
//                                        LEDs would not read these bits right, though the colours above are what was sent
//     WS2812 byte 0x5a is not two bits of an LED (1000 a 0, 1100 or 1110 a 1)
//
// The times are each datasheet's table: for 1100, the WS2812B-V5's (T0H 220 to 380 ns, T0L, T1H and T1L 580 ns to
// 1 µs), or the SK6812RGBW's (0.3, 0.9, 0.6 and 0.6 µs, each ± 0.15 µs); for 1110, the earlier WS2812B's (0.4, 0.85, 0.8
// and 0.45 µs, each ± 150 ns). A pause between bytes is not modelled: the simulators send each byte when the program
// does, and every byte's last bit is a low.

const RESET_NANOS = 280_000;

// [lowest, highest] in nanoseconds of a 0's high and low, a 1's high and low
const TABLES = {
  v5: { name: 'WS2812B-V5', zero: [[220, 380], [580, 1000]], one: [[580, 1000], [580, 1000]] },
  earlier: { name: 'WS2812B before V5', zero: [[250, 550], [700, 1000]], one: [[650, 950], [300, 600]] },
  sk6812: { name: 'SK6812RGBW', zero: [[150, 450], [750, 1050]], one: [[450, 750], [450, 750]] },
};

function hex(value, digits = 2) {
  return value.toString(16).padStart(digits, '0');
}

export class Ws2812 {
  // rgbw: an SK6812RGBW chain (32 bits an LED: red, green, blue, white); else WS2812B (24: green, red, blue)
  constructor(rgbw, clock, report) {
    this.name = rgbw ? 'SK6812RGBW' : 'WS2812';
    this.rgbw = rgbw;
    this.clock = clock;
    this.report = report;
    this.bits = []; // the frame's bits so far
    this.one = 0b1100; // the code of a 1 the program sends (the last one seen), which says whose table it follows
    this.checked = new Set(); // the clocks and codes whose times have been checked
    this.latch = clock.createAlarm(() => this.show());
  }

  // One byte from the bus, its two nibbles two bits of an LED; nothing comes back (DOUT is not RX).
  transfer(value, mode, hertz) {
    for (const nibble of [value >> 4, value & 0x0f]) {
      if (nibble === 0b1000) {
        this.bits.push(0);
      } else if (nibble === 0b1100 || nibble === 0b1110) {
        this.bits.push(1);
        this.one = nibble;
        this.check(nibble, hertz);
      } else {
        this.report(`${this.name} byte 0x${hex(value)} is not two bits of an LED (1000 a 0, 1100 or 1110 a 1)`);
        break;
      }
    }

    this.check(0b1000, hertz);
    this.latch.schedule(RESET_NANOS);
    return null;
  }

  // The times of a code at the bus's clock against the table the program's 1 code is for (an SK6812RGBW's own):
  // reported once a clock and code. hertz is undefined from a simulator that does not say it.
  check(nibble, hertz) {
    if (hertz === undefined || hertz <= 0) {
      return;
    }

    const table = this.rgbw ? TABLES.sk6812 : this.one === 0b1110 ? TABLES.earlier : TABLES.v5;
    const key = `${hertz} ${nibble} ${table.name}`;
    if (this.checked.has(key)) {
      return;
    }

    this.checked.add(key);
    const bit = 1e9 / hertz;
    const highBits = nibble === 0b1000 ? 1 : nibble === 0b1100 ? 2 : 3;
    const high = highBits * bit;
    const low = (4 - highBits) * bit;
    const [[highMin, highMax], [lowMin, lowMax]] = nibble === 0b1000 ? table.zero : table.one;
    if (high < highMin || high > highMax || low < lowMin || low > lowMax) {
      const ns = (value) => `${Math.round(value)} ns`;
      this.report(`${this.name} at ${hertz} Hz a ${nibble === 0b1000 ? 0 : 1} is high ${ns(high)}, low ${ns(low)}: ` +
        `a ${table.name} wants high ${highMin} to ${highMax} ns, low ${lowMin} to ${lowMax} ns`);
    }
  }

  // The line has been low for the reset time: every LED shows the bits it took (no line when no bit came).
  show() {
    if (this.bits.length === 0) {
      return;
    }

    const size = this.rgbw ? 32 : 24;
    const colours = [];
    for (let at = 0; at + size <= this.bits.length; at += size) {
      const bytes = [];
      for (let channel = 0; channel < size / 8; channel++) {
        bytes.push(this.bits.slice(at + 8 * channel, at + 8 * channel + 8).reduce((byte, bit) => (byte << 1) | bit, 0));
      }

      // a WS2812B takes green, red, blue: shown as red, green, blue
      const [first, second, third, white] = bytes;
      colours.push(this.rgbw ? hex(first) + hex(second) + hex(third) + hex(white) : hex(second) + hex(first) + hex(third));
    }

    const left = this.bits.length % size;
    this.report(`${this.name} ${colours.join(' ')}${left === 0 ? '' : ` (and ${left} bits more)`}`.trimEnd());
    this.bits = [];
  }

  // The run ends with a frame not yet shown (the line not low for the reset time): shows what it has.
  finish() {
    this.latch.cancel();
    this.show();
  }
}
