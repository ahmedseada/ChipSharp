// A chain of WS2812B LEDs (or SK6812 ones) on a pin the program times itself (ChipSharp.Hardware's Bitstream, on the
// RP2040's and RP2350's PIO, an AVR's loop counted in cycles: ChipSharp.Components' Ws2812Pin), for run.mjs's --pin
// option, in tools/rp2040-sim, tools/rp2350-sim and tools/avr-sim alike. Plain JavaScript, with no simulator's package. It watches the pin's edges with their simulated
// times, as the LED's DIN would: each bit is a high and a low (Worldsemi's WS2812B-V5/W datasheet, "Data Transfer
// Time"), the high's length the bit (a 0 short, a 1 long: the middle of the two tables' highs tells them apart, as the
// LED samples the line once the shortest 1 would still be high); the first LED keeps the first 24 bits (32 for an
// SK6812RGBW) and passes the rest on, and a low longer than the reset time ends the frame, when every LED shows what it
// took. What it prints:
//
//     WS2812 GPIO16 ff0000 000000 0000ff        a frame, once the line has been low for the reset time: each LED's
//                                               colour, the first LED first, as red, green and blue in hex (the LED
//                                               takes green, red, blue)
//     SK6812RGBW GPIO16 0a141e28 ...            the same for an RGBW chain: red, green, blue, white (in that order)
//     WS2812 GPIO16 bits: 0 is 288/960 ns, 1 is 624/624 ns   the highs and lows of a frame's bits (each low but the
//                                               frame's last, which is the reset), when they differ from the frame
//                                               before's; a range (288-296) where they vary
//     WS2812 GPIO16 a 0 is high 500 ns, low 750 ns: a WS2812B-V5 wants high 220 to 380 ns, low 580 to 1000 ns
//                                               a bit outside a datasheet's table (once a shape and table): the LEDs
//                                               would not read it right, though the colours above are what was sent
//
// The devices and their tables:
//
//     ws2812           24 bits, green, red, blue; held to the WS2812B-V5's table (T0H 220 to 380 ns, T0L, T1H and T1L
//                      580 ns to 1 µs, reset above 280 µs) and the SK6812's (0.3, 0.9, 0.6 and 0.6 µs, each ± 0.15 µs:
//                      LED Color's SK6812 rev. 01, "The data transmission time"), both, as Ws2812Timing.V5 is made for
//     ws2812-classic   24 bits; held to the earlier WS2812B datasheet's table (0.4, 0.85, 0.8 and 0.45 µs, each ±
//                      150 ns, reset above 50 µs), as Ws2812Timing.Classic is made for
//     sk6812rgbw       32 bits, red, green, blue, white; held to the SK6812RGBW's (Opsco's SPC/SK6812RGBW rev. 01: the
//                      SK6812's times, reset above 80 µs)
//
// A device is made with the simulation's clock ({ nanos, createAlarm(callback) }, whose alarms schedule(nanos) and
// cancel(), as rp2040js's clock has them), a report, which prints a line with the simulated time, and the pin's name in
// the lines (GPIO<pin> unless given: tools/avr-sim gives D6, PB1); the simulator calls level(high) at each change of the
// pin's level, while the clock reads the time of the change.

// [lowest, highest] in nanoseconds of a 0's high and low, a 1's high and low; the reset in nanoseconds
const TABLES = {
  v5: { name: 'WS2812B-V5', zero: [[220, 380], [580, 1000]], one: [[580, 1000], [580, 1000]], reset: 280_000 },
  sk6812: { name: 'SK6812', zero: [[150, 450], [750, 1050]], one: [[450, 750], [450, 750]], reset: 80_000 },
  earlier: { name: 'WS2812B before V5', zero: [[250, 550], [700, 1000]], one: [[650, 950], [300, 600]], reset: 50_000 },
  sk6812rgbw: { name: 'SK6812RGBW', zero: [[150, 450], [750, 1050]], one: [[450, 750], [450, 750]], reset: 80_000 },
};

// Each device: its name as printed, its bits an LED, the tables it is held to (the first one's reset ends a frame)
export const PIN_DEVICES = {
  ws2812: { name: 'WS2812', bits: 24, tables: [TABLES.v5, TABLES.sk6812] },
  'ws2812-classic': { name: 'WS2812', bits: 24, tables: [TABLES.earlier] },
  sk6812rgbw: { name: 'SK6812RGBW', bits: 32, tables: [TABLES.sk6812rgbw] },
};

export const PIN_USAGE = `[--pin <pin>=<${Object.keys(PIN_DEVICES).join('|')}>]...`;

// The device a --pin value names, e.g. "16=ws2812", for a chip with pins 0 to pinCount - 1; { error } when it is not
// valid.
export function parsePinOption(value, pinCount) {
  const match = /^(\d+)=([a-z0-9-]+)$/.exec(value ?? '');
  if (match === null || Number(match[1]) >= pinCount || !(match[2] in PIN_DEVICES)) {
    return { error: `--pin takes a pin (0 to ${pinCount - 1}) and a device on it (${Object.keys(PIN_DEVICES).join(', ')}), ` +
      `e.g. 16=ws2812, not '${value}'.` };
  }

  return { pin: Number(match[1]), device: match[2] };
}

function hex(value) {
  return value.toString(16).padStart(2, '0');
}

// "288" or "288-296": the lowest and highest of some times, in whole nanoseconds.
function span(times) {
  const low = Math.round(Math.min(...times));
  const high = Math.round(Math.max(...times));
  return low === high ? `${low}` : `${low}-${high}`;
}

export class Ws2812PinChain {
  constructor(kind, pin, clock, report, pinName = `GPIO${pin}`) {
    const device = PIN_DEVICES[kind];
    this.name = device.name;
    this.label = `${device.name} ${pinName}`;
    this.size = device.bits;
    this.tables = device.tables;
    // the middle between the longest 0 and the shortest 1 the first table takes: the LED reads a high that long or
    // longer as a 1
    this.threshold = (this.tables[0].zero[0][1] + this.tables[0].one[0][0]) / 2;
    this.clock = clock;
    this.report = report;
    this.high = false;
    this.rise = null; // when the line last went high
    this.fall = null; // when it last went low, ending the bit last read (null: no bit yet since the frame started)
    this.bits = []; // the frame's bits so far
    this.times = { zero: [[], []], one: [[], []] }; // the frame's highs and lows, by bit
    this.printedTimes = null;
    this.checked = new Set();
    this.latch = clock.createAlarm(() => this.show());
  }

  // The pin's level changed to high (true) or low, at the clock's time.
  level(high) {
    if (high === this.high) {
      return;
    }

    const now = this.clock.nanos;
    this.high = high;
    if (high) {
      // the low of the bit before, when it ended no frame
      if (this.fall !== null && this.bits.length > 0) {
        this.check(this.bits.at(-1), null, now - this.fall);
      }

      this.latch.cancel();
      this.rise = now;
      return;
    }

    if (this.rise === null) {
      return; // low before the first high: the line resting
    }

    const width = now - this.rise;
    const bit = width >= this.threshold ? 1 : 0;
    this.bits.push(bit);
    this.check(bit, width, null);
    this.fall = now;
    this.latch.schedule(this.tables[0].reset);
  }

  // A bit's high (or low, the other null) against each table: what is outside is reported once a shape and table.
  check(bit, high, low) {
    const times = bit ? this.times.one : this.times.zero;
    if (high !== null) {
      times[0].push(high);
    } else {
      times[1].push(low);
    }

    for (const table of this.tables) {
      const [[highMin, highMax], [lowMin, lowMax]] = bit ? table.one : table.zero;
      const value = high ?? low;
      const [min, max] = high !== null ? [highMin, highMax] : [lowMin, lowMax];
      if (value >= min && value <= max) {
        continue;
      }

      const what = high !== null ? 'high' : 'low';
      const key = `${table.name} ${bit} ${what} ${Math.round(value)}`;
      if (!this.checked.has(key)) {
        this.checked.add(key);
        this.report(`${this.label} a ${bit} is ${what} ${Math.round(value)} ns: a ${table.name} wants ${what} ${min} ` +
          `to ${max} ns`);
      }
    }
  }

  // The line has been low for the reset time: every LED shows the bits it took (no line when no bit came).
  show() {
    if (this.bits.length === 0) {
      return;
    }

    const { zero, one } = this.times;
    const shapes = [];
    if (zero[0].length > 0) {
      shapes.push(`0 is ${span(zero[0])}/${zero[1].length > 0 ? span(zero[1]) : '-'} ns`);
    }

    if (one[0].length > 0) {
      shapes.push(`1 is ${span(one[0])}/${one[1].length > 0 ? span(one[1]) : '-'} ns`);
    }

    const times = shapes.join(', ');
    if (times !== this.printedTimes) {
      this.report(`${this.label} bits: ${times}`);
      this.printedTimes = times;
    }

    const colours = [];
    for (let at = 0; at + this.size <= this.bits.length; at += this.size) {
      const bytes = [];
      for (let channel = 0; channel < this.size / 8; channel++) {
        bytes.push(this.bits.slice(at + 8 * channel, at + 8 * channel + 8).reduce((byte, bit) => (byte << 1) | bit, 0));
      }

      // a WS2812B takes green, red, blue: shown as red, green, blue; an SK6812RGBW red, green, blue, white
      const [first, second, third, white] = bytes;
      colours.push(this.size === 32 ? hex(first) + hex(second) + hex(third) + hex(white)
        : hex(second) + hex(first) + hex(third));
    }

    const left = this.bits.length % this.size;
    this.report(`${this.label} ${colours.join(' ')}${left === 0 ? '' : ` (and ${left} bits more)`}`.trimEnd());
    this.bits = [];
    this.times = { zero: [[], []], one: [[], []] };
    this.fall = null;
  }

  // The run ends with a frame not yet shown (the line not low for the reset time): shows what it has.
  finish() {
    this.latch.cancel();
    this.show();
  }
}
