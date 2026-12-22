// An I2S microphone and an I2S speaker on three pins each, for run.mjs's --i2s option (tools/rp2040-sim; plain
// JavaScript, with no simulator's package, so that tools/rp2350-sim may import it as it is). The chip is the bus's
// controller (ChipSharp.Hardware.I2s, on the RP2040's PIO): it drives SCK and WS, and the devices watch their edges
// with the simulated times, as the parts do, in the Philips format (the I2S bus specification, Philips 1986, Figure 3:
// WS changes one SCK before a slot's most significant bit; data changes on SCK's falling edge and is read on its rising
// edge; a slot as long as the SCKs between two changes of WS).
//
//     --i2s mic@<sck>,<ws>,<sd>[=<hertz>|=<file>]     an INMP441 (TDK InvenSense's datasheet DS-INMP441-00, "I2S Data
//                                                     Interface", Figure 7): its L/R pin low, so it sends in the left
//                                                     slot (WS low), 24 bits from the most significant, then zeros to
//                                                     the slot's end, and nothing (its SD at rest, low) in the right; a
//                                                     sine of the frequency (1000 Hz unless given) at half its full
//                                                     scale, or a file's samples one a frame (16-bit little-endian,
//                                                     mono, raw: the file's samples in the top 16 of the 24 bits, then
//                                                     from the start again)
//     --i2s mic-right@<sck>,<ws>,<sd>[=...]           the same with L/R high: the right slot
//     --i2s speaker@<sck>,<ws>,<din>[=<file>]         a MAX98357A (Analog Devices' datasheet 19-7258, "I2S/Left-
//                                                     Justified Mode", Figure 4) that keeps both slots: every 10 ms of
//                                                     what it heard a line, and the samples into the file at the end
//                                                     (16-bit little-endian, stereo, raw: each slot's top 16 bits)
//
// What it prints:
//
//     I2S microphone GPIO14/15/16: a 1000 Hz sine, left slot          once, when the run starts
//     I2S microphone GPIO14/15/16: 512 slots sent (16000 Hz, 32-bit slots)   at the end
//     I2S speaker GPIO26/27/15: 160 frames, 16000 Hz, 32-bit slots; left peak 8000, 500 Hz; right silent
//                                                     each 10 ms: the frames, the rate and the slot's width as heard,
//                                                     each slot's largest sample (its top 16 bits) and its frequency
//                                                     by the rising zero crossings
//
// A device is made with the simulation's clock ({ nanos }), a report, which prints a line with the simulated time, and
// drive(pin, high), which drives an input pin from outside (the microphone's SD); the simulator calls level(pin, high)
// at each change of a pin it watches, while the clock reads the time of the change.

import { readFileSync, writeFileSync } from 'node:fs';

export const I2S_USAGE = '[--i2s <mic|mic-right|speaker>@<sck>,<ws>,<data>[=<hertz>|=<file>]]...';

// The device an --i2s value names, e.g. "mic@14,15,16=440", for a chip with pins 0 to pinCount - 1; { error } when
// it is not valid.
export function parseI2sOption(value, pinCount) {
  const match = /^(mic|mic-right|speaker)@(\d+),(\d+),(\d+)(?:=(.+))?$/.exec(value ?? '');
  const pins = match === null ? [] : [Number(match[2]), Number(match[3]), Number(match[4])];
  if (match === null || pins.some((pin) => pin >= pinCount) || new Set(pins).size !== 3) {
    return { error: `--i2s takes a device (mic, mic-right or speaker), its SCK, WS and data pins (0 to ${pinCount - 1}, ` +
      `three of them), and for a microphone a frequency or a file, e.g. mic@14,15,16=440, not '${value}'.` };
  }

  const kind = match[1];
  const extra = match[5] ?? null;
  if (kind !== 'speaker' && extra !== null && /^\d+(\.\d+)?$/.test(extra)) {
    return { kind, pins, hertz: Number(extra), file: null };
  }

  return { kind, pins, hertz: kind === 'speaker' || extra !== null ? null : 1000, file: extra };
}

function names(pins) {
  return `GPIO${pins[0]}/${pins[1]}/${pins[2]}`;
}

// What the chip drives, as a device reads it: SCK's and WS's levels, and at each change of WS the length of the slot
// that ended, in SCK's rising edges
class Bus {
  constructor(pins) {
    [this.sck, this.ws, this.data] = pins;
    this.levels = new Map(pins.map((pin) => [pin, false]));
  }
}

export class I2sMicrophone {
  constructor({ kind, pins, hertz, file }, clock, report, drive) {
    this.bus = new Bus(pins);
    this.clock = clock;
    this.report = report;
    this.drive = drive;
    this.slot = kind === 'mic-right' ? 1 : 0;
    this.hertz = hertz;
    this.samples = file === null ? null : readFileSync(file);
    this.label = `I2S microphone ${names(pins)}`;
    this.word = 0;         // the 32 bits of the slot being sent, most significant first
    this.bit = 32;         // the next bit of it to send (32: none)
    this.wsAtRise = null;  // WS as the last rising edge of SCK saw it
    this.sent = 0;
    this.frame = 0;
    this.edges = 0;        // rising edges of SCK in the slot so far, for the slot's width
    this.width = 0;
    this.lastSlotAt = null;
    this.rate = 0;
    report(`${this.label}: ${hertz !== null ? `a ${hertz} Hz sine` : `the samples of ${file}`}, ` +
      `${this.slot === 0 ? 'left' : 'right'} slot`);
    drive(this.bus.data, false);
  }

  // The 24-bit sample of the frame now: the sine at the simulated time, or the file's next sample
  sample() {
    if (this.samples !== null && this.samples.length >= 2) {
      const at = (this.frame * 2) % (this.samples.length - (this.samples.length % 2));
      return this.samples.readInt16LE(at) * 256;
    }

    return Math.round(Math.sin((2 * Math.PI * this.hertz * this.clock.nanos) / 1e9) * 0x3fffff);
  }

  level(pin, high) {
    const { bus } = this;
    bus.levels.set(pin, high);
    if (pin !== bus.sck) {
      return;
    }

    const ws = bus.levels.get(bus.ws) ? 1 : 0;
    if (high) {
      // a rising edge: WS changed since the last one, so the next falling edge starts a slot (one SCK later, Philips)
      this.edges++;
      if (this.wsAtRise !== null && ws !== this.wsAtRise) {
        this.width = this.edges;
        this.edges = 0;
        if (ws === this.slot) {
          const now = this.clock.nanos;
          if (this.lastSlotAt !== null) {
            this.rate = Math.round(1e9 / (now - this.lastSlotAt));
          }

          this.lastSlotAt = now;
          this.word = (this.sample() & 0xffffff) << 8;
          this.bit = 0;
          this.frame++;
          this.sent++;
        } else {
          this.bit = 32; // the other slot: SD at rest
        }
      }

      this.wsAtRise = ws;
    } else {
      // a falling edge: the next bit out, the most significant first; low past the 24th and in the other slot
      const out = this.bit < 32 ? ((this.word >>> (31 - this.bit)) & 1) === 1 : false;
      if (this.bit < 32) {
        this.bit++;
      }

      this.drive(bus.data, out);
    }
  }

  finish() {
    this.report(`${this.label}: ${this.sent} slots sent (${this.rate} Hz, ${this.width}-bit slots)`);
  }
}

export class I2sSpeaker {
  constructor({ pins, file }, clock, report) {
    this.bus = new Bus(pins);
    this.clock = clock;
    this.report = report;
    this.file = file;
    this.label = `I2S speaker ${names(pins)}`;
    this.word = 0;
    this.bits = 0;
    this.wsAtRise = null;
    this.width = 0;
    this.window = this.fresh();
    this.windowStart = null;
    this.kept = [];
  }

  fresh() {
    return { frames: 0, peak: [0, 0], crossings: [0, 0], last: [0, 0], heard: [false, false] };
  }

  level(pin, high) {
    const { bus } = this;
    bus.levels.set(pin, high);
    if (pin !== bus.sck || !high) {
      return;
    }

    // a rising edge: the data bit read; at a change of WS it is the last bit of the slot that ends (Philips)
    const ws = bus.levels.get(bus.ws) ? 1 : 0;
    const bit = bus.levels.get(bus.data) ? 1 : 0;
    this.word = ((this.word << 1) | bit) >>> 0;
    this.bits++;
    if (this.wsAtRise !== null && ws !== this.wsAtRise) {
      this.slotEnded(this.wsAtRise);
    }

    this.wsAtRise = ws;
  }

  slotEnded(slot) {
    const width = this.bits;
    const top = width >= 16 ? (this.word >>> (width - 16)) & 0xffff : (this.word << (16 - width)) & 0xffff;
    const sample = top >= 0x8000 ? top - 0x10000 : top;
    this.word = 0;
    this.bits = 0;
    if (width !== 16 && width !== 32) {
      return; // the first, cut short by the run's start
    }

    this.width = width;
    const now = this.clock.nanos;
    if (this.windowStart === null) {
      this.windowStart = now;
    }

    const w = this.window;
    w.peak[slot] = Math.max(w.peak[slot], Math.abs(sample));
    w.heard[slot] = w.heard[slot] || sample !== 0;
    if (w.last[slot] < 0 && sample >= 0) {
      w.crossings[slot]++;
    }

    w.last[slot] = sample;
    if (slot === 1) {
      w.frames++;
    }

    if (this.file !== null) {
      this.kept.push(sample);
    }

    if (now - this.windowStart >= 10e6) {
      this.print(now - this.windowStart);
      this.windowStart = now;
      this.window = this.fresh();
    }
  }

  print(nanos) {
    const w = this.window;
    const seconds = nanos / 1e9;
    const slot = (index, name) => (w.heard[index]
      ? `${name} peak ${w.peak[index]}, ${Math.round(w.crossings[index] / seconds)} Hz`
      : `${name} silent`);
    this.report(`${this.label}: ${w.frames} frames, ${Math.round(w.frames / seconds)} Hz, ${this.width}-bit slots; ` +
      `${slot(0, 'left')}; ${slot(1, 'right')}`);
  }

  finish() {
    if (this.window.frames > 0 && this.windowStart !== null) {
      this.print(this.clock.nanos - this.windowStart);
    }

    if (this.file !== null) {
      const bytes = Buffer.alloc(this.kept.length * 2);
      this.kept.forEach((sample, i) => bytes.writeInt16LE(sample, i * 2));
      writeFileSync(this.file, bytes);
      this.report(`${this.label}: ${this.kept.length} samples written to ${this.file}`);
    }
  }
}

// The device an option names (parseI2sOption's), its three pins watched
export function createI2sDevice(option, clock, report, drive) {
  return option.kind === 'speaker'
    ? new I2sSpeaker(option, clock, report)
    : new I2sMicrophone(option, clock, report, drive);
}
