// A Padauk chip in a programmer's socket, in programming mode: what the Easy PDK programmer and its kind (PdkSharp's
// firmware on a Pico or an RP2350-Zero) find there, for run.mjs's --padauk option in tools/rp2040-sim and
// tools/rp2350-sim. chipsim has the same device in C# for the ESP32 (src/ChipSharp.Simulators/Devices/PadaukSocket.cs);
// both read the chips from padauk-chips.json. Plain JavaScript, with no simulator's package.
//
// Written from the protocol as easypdkprog 1.3's firmware runs it (free-pdk/easy-pdk-programmer-software, tag 1.3,
// Firmware/source/Src/fpdk.c: the lines below) and as ChipSharp's study of it and PdkSharp's piece A list it, as facts:
// no code of either (both GPL-3.0) is in this file.
//
//     --padauk <chip>,pa3=<pin>,pa6=<pin>[,pa4=<pin>],vdd=<source>,vpp=<source>[,boost=<pin>][,rc=<ms>]
//              [,vdd-sense=<input>/<divider>[-<volts>]][,vpp-sense=<input>/<divider>[-<volts>]][,file=<file>]
//
//     <chip>          pfs154, pfs173, pfs172, pfs122, pms150c, pms150g, pms154c, pms171b, pms152, pms133, or empty (a
//                     socket with nothing in it, which only says what the supplies do)
//     pa3, pa6, pa4   the programmer's pins on the chip's PA3 (the clock, ICPCK), PA6 (the flash chips' data, ICPDA, and
//                     every chip's answers) and PA4 (the OTP chips' data); pa4 is needed for an OTP chip
//     vdd, vpp        what drives each supply: <pin>x<gain>, a PWM pin through RC filters into an op-amp stage of that
//                     gain (the output 3.3 V x duty x gain), or <volts>V, a fixed supply
//     rc              the RC filters' time constant in milliseconds: two equal stages (default 0.47: 4.7 kohm and
//                     100 nF, twice)
//     boost           the pin of the stages' +15 V switch: while it is low the stages give 0 V
//     vdd-sense, vpp-sense   where the programmer measures the supply: an analog input of the chip (26 to 29) or an
//                     ADS1115's channel (0x48:A0, with --i2c 0:0x48=ads1115), the supply / divider (less <volts>, an
//                     ADC that reads that much low); an --adc for that input is then overridden
//     file            the chip's program memory, kept in a file: read when it is there (2 bytes a word, low byte first;
//                     Intel HEX when the name ends in .hex or .ihx, as SDCC writes a program), written at the end, so
//                     that an OTP chip stays written from one run to the next. Without one (or before it is there) the
//                     chip is blank but for the flash chips' factory trims (padauk-chips.json's factoryWords)
//
// What the chip does (each kind as fpdk.c drives it; bits most significant first, taken on PA3's rising edges, the
// chip's own bits put on PA6 at the rising edge and held until the next, which the programmer reads while PA3 is high):
//
//   - Programming mode: VDD comes up (1.5 V) while VPP is up (3.5 V or more; fpdk.c 237-267 sets VPP, waits 100 us,
//     then VDD), and lasts until VDD goes (below 1.4 V), even with VPP at 0 V (the PFS172's reads and writes). VDD up
//     without VPP runs the chip's program, which is not modelled.
//   - The key, the first 32 bits (fpdk.c 282-319): 0xA5A5A5A0 | command on PA6 for the flash chips, which answer on the
//     next 16 clocks (FLASH_1) or 17 (FLASH_2) with their 12-bit id in the low bits, then take one more clock;
//     0xA5A5A5A0 | command (OTP1_2) or 0x5A5A5A50 | command (OTP2_1, OTP2_2) on PA4 for the OTP chips, with no answer.
//     The commands: read 0x6 (0xC on FLASH_2), write 0x7, erase 0x3 (0x5 on FLASH_2), flash only (fpdk.c 708-714,
//     883-891, 941). Another key is ignored until VDD goes.
//   - Read (fpdk.c 321-349): a word's address, then its bits on PA6, then one more clock on a flash chip; the address on
//     PA4 and the bits straight after on an OTP chip. Past the chip's words a read gives a blank word.
//   - Write (fpdk.c 351-460, 924-991): a block of words and its address, on PA6 (FLASH_1: the words first; FLASH_2: the
//     address first) or PA4 (OTP), then the programming pulses: FLASH_1, each group <pulses> clocks then one more;
//     FLASH_2, one clock, <pulses> clocks, then 4; OTP, one clock, then each group PA3 held high while PA4 pulses, then
//     one clock. The block is written once its pulses are done, a word's bits only going from 1 to 0 (a flash chip's
//     need an erase first; an OTP chip's go once): a word written over one that is not blank keeps the bits it had
//     cleared, and says so. An OTP chip puts its id on PA6 while a block's address comes in (the last 12 bits of the
//     frame): easypdkprog reads it so, from a write it leaves before its pulses (fpdk.c 626-665).
//   - Erase (fpdk.c 871-922), flash only: each PA3 high of a millisecond or more is an erase pulse (fpdk.c gives
//     <eraseClocks> of 5 ms, 40 ms on FLASH_2); with one at the erase's voltages, every word but the excluded ones
//     (the flash chips' OTP area of factory trims) is blank once VDD goes.
//   - Voltages: a write's pulses and an erase's must come at the chip's VDD and VPP for them (padauk-chips.json, within
//     5 % or 0.2 V); at others the block is not written (the erase not done), and a line says so.
//   - Scrambling (the PMS150G, padauk-chips.json's "scramble"; free-pdk's development table): the chip keeps the first
//     'length' words of every 'period' with their bits moved. The socket keeps the program's words (what the chip runs,
//     what file= holds): a read sends the word as the chip keeps it, a write's word is taken as the chip keeps it.
//
// What it prints, with the bus's time, as "socket <CHIP> ...":
//
//     socket PFS154 programming mode (VPP 4.50 V when VDD came up)
//     socket PFS154 read command at VDD 2.00 V, VPP 4.50 V; answered 0x0aa1
//     socket PMS150C write command at VDD 4.30 V, VPP 8.00 V
//     socket PMS171B key 0xa5a5a5a7 at VDD 2.00 V, VPP 4.50 V: not its own, ignored until VDD goes
//     socket PFS154 read 2048 words, 0x000 to 0x7ff, at VDD 2.50 V, VPP 5.50 V          once VDD goes, after a read
//     socket PFS154 wrote 3 blocks, 12 words from 0x000 to 0x00b, at VDD 5.80 V, VPP 8.50 V; pulses 16.1 to 16.9 us
//     socket PFS154 erased: 2 pulses of 5.0 ms at VDD 3.00 V, VPP 9.00 V
//     socket PFS154 write of 0x010 to 0x013 at VDD 5.20 V, VPP 8.50 V, not its 5.80 V and 8.50 V: not written
//     socket PMS150C word 0x001 written again: 0x0034 over 0x1234; an OTP bit only goes from 1 to 0, once; it holds 0x0034
//     socket PFS154 VDD up without VPP (VPP 0.00 V): runs its program (not modelled), no programming mode
//     socket empty VDD up with VPP 4.50 V: nothing in the socket

import { existsSync, readFileSync, writeFileSync } from 'node:fs';

const TABLE = JSON.parse(readFileSync(new URL('./padauk-chips.json', import.meta.url), 'utf8'));

// The chips by their lower-case names, 'like' resolved.
export const PADAUK_CHIPS = Object.fromEntries(TABLE.chips.map((chip) => {
  const facts = chip.like ? { ...TABLE.chips.find((other) => other.name === chip.like), name: chip.name } : chip;
  return [chip.name.toLowerCase(), facts];
}));

// The kinds, by fpdk.c: the key's preamble (the command in its low 4 bits), the line the chip takes bits on, the flash
// chips' answer, the commands, and how a write block's pulses go.
const KINDS = {
  FLASH_1: { code: 0xf1, flash: true, preamble: 0xa5a5a5a0, answerBits: 16, commands: { 6: 'read', 7: 'write', 3: 'erase' },
    addressFirst: false, leadClocks: 0, trailClocks: 1, eraseMs: 5 },
  FLASH_2: { code: 0xf2, flash: true, preamble: 0xa5a5a5a0, answerBits: 17, commands: { 12: 'read', 7: 'write', 5: 'erase' },
    addressFirst: true, leadClocks: 1, trailClocks: 4, eraseMs: 40 },
  OTP1_2: { code: 0x12, flash: false, preamble: 0xa5a5a5a0, commands: { 6: 'read', 7: 'write' } },
  OTP2_1: { code: 0x21, flash: false, preamble: 0x5a5a5a50, commands: { 6: 'read', 7: 'write' } },
  OTP2_2: { code: 0x22, flash: false, preamble: 0x5a5a5a50, commands: { 6: 'read', 7: 'write' } },
};

const POWER_ON_VOLTS = 1.5;      // VDD this high powers the chip
const POWER_OFF_VOLTS = 1.4;     // and below this it is off again
const PROGRAMMING_VPP_VOLTS = 3.5; // VPP at least this high as VDD comes up: programming mode
const TOLERANCE = 0.05;          // a write's or an erase's voltages within 5 %
const TOLERANCE_VOLTS = 0.2;     // or 0.2 V, whichever is more
const ERASE_PULSE_NANOS = 1e6;   // a PA3 high this long in an erase is an erase pulse
const OVERWRITES_SHOWN = 8;      // words written over non-blank ones, a line each; the rest counted
const PWM_HIGH_VOLTS = 3.3;      // a PWM pin's high level: the RP2's 3.3 V
const DEFAULT_RC_MS = 0.47;

export const PADAUK_USAGE = '[--padauk <chip|empty>,pa3=<pin>,pa6=<pin>[,pa4=<pin>],vdd=<pin>x<gain>|<volts>V,' +
  'vpp=<pin>x<gain>|<volts>V[,boost=<pin>][,rc=<ms>][,vdd-sense=<input>/<divider>[-<volts>]]' +
  '[,vpp-sense=<input>/<divider>[-<volts>]][,file=<file>]]';

function hex(value, digits) {
  return `0x${(value >>> 0).toString(16).padStart(digits, '0')}`;
}

function volts(value) {
  return `${value.toFixed(2)} V`;
}

// The socket a --padauk value describes, e.g. "pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,vdd-sense=26/6";
// pinOf(text) is the simulator's pin a name or number stands for (null when it has none), adcOf(text) the chip's analog
// input (null when it is none). { error } when it is not valid.
export function parsePadaukOption(value, pinOf, adcOf) {
  const parts = (value ?? '').split(',');
  const name = parts[0].toLowerCase();
  const error = (why) => ({ error: `--padauk ${why}, e.g. pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,boost=7,` +
    `vdd-sense=26/6,vpp-sense=27/6 (the chips: ${[...Object.keys(PADAUK_CHIPS), 'empty'].join(', ')}), not '${value}'.` });
  if (name !== 'empty' && !(name in PADAUK_CHIPS)) {
    return error('takes a chip first');
  }

  const config = { chip: name === 'empty' ? null : PADAUK_CHIPS[name], pins: {}, rc: DEFAULT_RC_MS, senses: {}, boost: null,
    file: null };
  for (const part of parts.slice(1)) {
    const match = /^([a-z0-9-]+)=(.+)$/.exec(part);
    if (match === null) {
      return error(`takes key=value after the chip ('${part}')`);
    }

    const [, key, text] = match;
    if (key === 'pa3' || key === 'pa6' || key === 'pa4' || key === 'boost') {
      const pin = pinOf(text);
      if (pin === null) {
        return error(`has no pin '${text}' for ${key}`);
      }

      if (key === 'boost') {
        config.boost = pin;
      } else {
        config.pins[key] = pin;
      }
    } else if (key === 'vdd' || key === 'vpp') {
      const fixed = /^(\d+(?:\.\d+)?)V$/.exec(text);
      const driven = /^(.+)x(\d+(?:\.\d+)?)$/.exec(text);
      const pin = driven === null ? null : pinOf(driven[1]);
      if (fixed !== null) {
        config[key] = { volts: Number(fixed[1]) };
      } else if (pin !== null) {
        config[key] = { pin, gain: Number(driven[2]) };
      } else {
        return error(`takes ${key}=<pin>x<gain> or ${key}=<volts>V ('${text}')`);
      }
    } else if (key === 'rc') {
      const ms = Number(text);
      if (!(ms >= 0 && ms <= 100)) {
        return error(`takes rc=<milliseconds> from 0 to 100 ('${text}')`);
      }

      config.rc = ms;
    } else if (key === 'vdd-sense' || key === 'vpp-sense') {
      const sense = /^(.+)\/(\d+(?:\.\d+)?)(?:-(\d+(?:\.\d+)?))?$/.exec(text);
      const device = sense === null ? null : /^(0x[0-9a-fA-F]+|\d+):A([0-3])$/.exec(sense[1]);
      const adc = sense === null || device !== null ? null : adcOf(sense[1]);
      if (sense === null || (device === null && adc === null) || !(Number(sense[2]) > 0)) {
        return error(`takes ${key}=<analog input or ADS1115 channel, e.g. 26 or 0x48:A0>/<divider>[-<volts>] ('${text}')`);
      }

      config.senses[key.slice(0, 3)] = {
        target: device !== null ? { address: Number(device[1]), channel: Number(device[2]) } : { adc },
        divider: Number(sense[2]),
        offset: sense[3] === undefined ? 0 : Number(sense[3]),
        text: sense[1],
      };
    } else if (key === 'file') {
      config.file = text;
    } else {
      return error(`has no key '${key}'`);
    }
  }

  if (config.pins.pa3 === undefined || config.pins.pa6 === undefined || config.vdd === undefined || config.vpp === undefined) {
    return error('needs pa3, pa6, vdd and vpp');
  }

  if (config.chip !== null && !KINDS[config.chip.kind].flash && config.pins.pa4 === undefined) {
    return error(`needs pa4 for an OTP chip (${config.chip.name})`);
  }

  return config;
}

// Two equal RC stages in a row, fed a level (volts) that changes at instants: each stage's output follows its input
// with the time constant, worked out exactly between the instants (for a step u, the first stage u + a e^(-t/tau),
// the second u + (b + a t / tau) e^(-t/tau)); with no time constant the output is the level itself.
class RcFilter {
  constructor(tauNanos) {
    this.tau = tauNanos;
    this.input = 0;
    this.first = 0;
    this.second = 0;
    this.at = 0;
  }

  advance(now) {
    const dt = now - this.at;
    if (dt <= 0) {
      return;
    }

    this.at = now;
    if (this.tau === 0) {
      this.first = this.second = this.input;
      return;
    }

    const decay = Math.exp(-dt / this.tau);
    const a = this.first - this.input;
    const b = this.second - this.input;
    this.first = this.input + a * decay;
    this.second = this.input + (b + (a * dt) / this.tau) * decay;
  }

  set(now, level) {
    this.advance(now);
    this.input = level;
    if (this.tau === 0) {
      this.first = this.second = level;
    }
  }

  output(now) {
    this.advance(now);
    return this.second;
  }

  settled(now) {
    this.advance(now);
    return Math.abs(this.first - this.input) < 1e-4 && Math.abs(this.second - this.input) < 1e-4;
  }
}

// The chip's program memory from a file: 2 bytes a word, low byte first, or Intel HEX (records 00, 01, 04).
function readWords(file, words, blank) {
  const memory = new Uint16Array(words).fill(blank);
  const bytes = /\.(hex|ihx)$/i.test(file) ? intelHex(readFileSync(file, 'latin1')) : readFileSync(file);
  for (let word = 0; word < words && 2 * word + 1 < bytes.length; word++) {
    if (bytes[2 * word] !== undefined) {
      memory[word] = (bytes[2 * word] | (bytes[2 * word + 1] << 8)) & blank;
    }
  }

  return memory;
}

function intelHex(text) {
  const bytes = [];
  let base = 0;
  for (const line of text.split(/\r?\n/)) {
    const record = /^:([0-9a-fA-F]{2})([0-9a-fA-F]{4})([0-9a-fA-F]{2})([0-9a-fA-F]*)$/.exec(line.trim());
    if (record === null) {
      continue;
    }

    const type = parseInt(record[3], 16);
    const data = Buffer.from(record[4], 'hex').subarray(0, parseInt(record[1], 16));
    if (type === 0) {
      const at = base + parseInt(record[2], 16);
      data.forEach((byte, i) => {
        bytes[at + i] = byte;
      });
    } else if (type === 4) {
      base = ((data[0] << 8) | data[1]) << 16;
    }
  }

  // a byte the file does not give is blank
  for (let i = 0; i < bytes.length; i++) {
    bytes[i] ??= 0xff;
  }

  return bytes;
}

function writeWords(file, memory) {
  const bytes = Buffer.alloc(memory.length * 2);
  memory.forEach((word, i) => bytes.writeUInt16LE(word, 2 * i));
  if (!/\.(hex|ihx)$/i.test(file)) {
    writeFileSync(file, bytes);
    return;
  }

  const lines = [];
  for (let at = 0; at < bytes.length; at += 16) {
    const data = bytes.subarray(at, at + 16);
    const record = [data.length, (at >> 8) & 0xff, at & 0xff, 0, ...data];
    const sum = (0x100 - (record.reduce((total, byte) => total + byte, 0) & 0xff)) & 0xff;
    lines.push(`:${Buffer.from([...record, sum]).toString('hex').toUpperCase()}`);
  }

  lines.push(':00000001FF');
  writeFileSync(file, `${lines.join('\n')}\n`);
}

// A chip's scrambling (padauk-chips.json's "scramble"): in each run of 'period' words, the first 'length' have their
// bits moved; programBit[n] is the program word's bit the chip's bit n holds (the 'bits' text's digit p, MSB first, names
// the program bit of the chip's bit 15 - p).
function scrambling({ length, period, bits }) {
  const programBit = new Array(16);
  for (let p = 0; p < 16; p++) {
    programBit[15 - p] = 15 - parseInt(bits[p], 16);
  }

  const moves = (address) => address % period < length;
  return {
    toChip: (address, word) => {
      if (!moves(address)) {
        return word;
      }

      let chip = 0;
      for (let bit = 0; bit < 16; bit++) {
        chip |= ((word >> programBit[bit]) & 1) << bit;
      }

      return chip;
    },
    fromChip: (address, word) => {
      if (!moves(address)) {
        return word;
      }

      let program = 0;
      for (let bit = 0; bit < 16; bit++) {
        program |= ((word >> bit) & 1) << programBit[bit];
      }

      return program;
    },
  };
}

// The socket, on a simulator's pins (host: now() in nanoseconds; level(pin), the line's level as the chip reads it;
// drive(pin, high), the chip driving a line the programmer reads; alarm(callback), an alarm whose schedule(nanos) runs
// it once that much later and cancel() stops it; report(text), a line with the time). The simulator calls
// pinChanged(pin, high) for every level change of the pins in watched, and sense(supply) gives what a programmer's
// measurement input reads ('vdd' or 'vpp'); finish() at the end of the run.
export class PadaukSocket {
  constructor(config, host) {
    this.config = config;
    this.host = host;
    this.chip = config.chip;
    this.kind = this.chip === null ? null : KINDS[this.chip.kind];
    this.name = this.chip === null ? 'empty' : this.chip.name;
    this.blank = this.chip === null ? 0 : (1 << this.chip.dataBits) - 1;
    if (this.chip !== null) {
      this.memory = config.file !== null && existsSync(config.file)
        ? readWords(config.file, this.chip.words, this.blank)
        : new Uint16Array(this.chip.words).fill(this.blank);
      if (config.file === null || !existsSync(config.file)) {
        for (const [word, value] of Object.entries(this.chip.factoryWords ?? {})) {
          this.memory[Number(word)] = Number(value);
        }
      }

      this.excluded = this.chip.excluded.map(Number);
      this.scramble = this.chip.scramble === undefined ? null : scrambling(this.chip.scramble);
    }

    const tau = config.rc * 1e6;
    this.filters = { vdd: new RcFilter(config.vdd.pin === undefined ? 0 : tau),
      vpp: new RcFilter(config.vpp.pin === undefined ? 0 : tau) };
    this.boostOn = config.boost === null;
    this.watched = new Set([config.pins.pa3, config.pins.pa4, config.vdd.pin, config.vpp.pin, config.boost]
      .filter((pin) => pin !== undefined && pin !== null));
    this.clockHigh = false;
    this.powered = false;
    this.session = null;
    this.settle = host.alarm(() => this.settleCheck());
    this.settling = false;
  }

  // ---- the supplies ----

  supply(name, now) {
    const source = this.config[name];
    if (source.volts !== undefined) {
      return source.volts;
    }

    return this.boostOn ? this.filters[name].output(now) * source.gain : 0;
  }

  supplies() {
    const now = this.host.now();
    return { vdd: this.supply('vdd', now), vpp: this.supply('vpp', now) };
  }

  // What a measurement input reads now: the supply / the divider, less the input's offset (never below 0).
  sense(name) {
    const sense = this.config.senses[name];
    return sense === undefined ? 0 : Math.max(0, this.supply(name, this.host.now()) / sense.divider - sense.offset);
  }

  settleCheck() {
    this.settling = false;
    this.checkPower();
    const now = this.host.now();
    if (!this.filters.vdd.settled(now) || !this.filters.vpp.settled(now)) {
      this.settling = true;
      this.settle.schedule(this.config.rc * 1e6);
    }
  }

  // VDD's comings and goings: programming mode, the chip's own program, or out.
  checkPower() {
    const { vdd, vpp } = this.supplies();
    if (!this.powered && vdd >= POWER_ON_VOLTS) {
      this.powered = true;
      if (this.chip === null) {
        this.report(`VDD up with VPP ${volts(vpp)}: nothing in the socket`);
      } else if (vpp >= PROGRAMMING_VPP_VOLTS) {
        this.report(`programming mode (VPP ${volts(vpp)} when VDD came up)`);
        this.session = this.newSession();
      } else {
        this.report(`VDD up without VPP (VPP ${volts(vpp)}): runs its program (not modelled), no programming mode`);
      }
    } else if (this.powered && vdd < POWER_OFF_VOLTS) {
      this.powered = false;
      this.leave();
    }
  }

  report(text) {
    this.host.report(`socket ${this.name} ${text}`);
  }

  // ---- the pins ----

  pinChanged(pin, high) {
    const now = this.host.now();
    const { pins } = this.config;
    if (pin === this.config.vdd.pin || pin === this.config.vpp.pin || pin === this.config.boost) {
      if (pin === this.config.boost) {
        this.boostOn = high;
      }

      for (const name of ['vdd', 'vpp']) {
        if (pin === this.config[name].pin) {
          this.filters[name].set(now, high ? PWM_HIGH_VOLTS : 0);
        }
      }

      this.checkPower();
      if (!this.settling && this.config.rc > 0) {
        this.settling = true;
        this.settle.schedule(this.config.rc * 1e6);
      }
    }

    if (pin === pins.pa3 && high !== this.clockHigh) {
      this.clockHigh = high;
      this.checkPower();
      if (this.session !== null) {
        if (high) {
          this.rise(now);
        } else {
          this.fall(now);
        }
      }
    } else if (pin === pins.pa4 && this.session !== null && this.session.phase === 'trailer') {
      this.pa4Changed(now, high);
    }
  }

  // ---- programming mode ----

  newSession() {
    return {
      phase: 'key', count: 0, key: 0, command: null, value: 0, address: 0, words: [], frame: [], rise: 0,
      reads: { count: 0, first: null, last: null, low: Infinity, high: -Infinity, volts: null },
      writes: { blocks: 0, words: 0, low: Infinity, high: -Infinity, volts: null, pulses: [], overwrites: 0 },
      erase: { pulses: 0, nanos: 0, volts: null, refused: false },
      pulseVolts: null, groups: 0, edges: 0, pa4Pulses: 0, pa4Rise: 0,
      driving: false,
    };
  }

  // The line the chip takes its bits from: PA6 on a flash chip, PA4 on an OTP chip.
  input() {
    return this.host.level(this.kind.flash ? this.config.pins.pa6 : this.config.pins.pa4) ? 1 : 0;
  }

  out(bit) {
    this.session.driving = true;
    this.host.drive(this.config.pins.pa6, bit !== 0);
  }

  release() {
    if (this.session.driving) {
      this.session.driving = false;
      this.host.drive(this.config.pins.pa6, false);
    }
  }

  rise(now) {
    const s = this.session;
    s.rise = now;
    s.pa4Pulses = 0;
    switch (s.phase) {
      case 'key':
        s.key = ((s.key << 1) | this.input()) >>> 0;
        if (++s.count === 32) {
          this.key();
        }

        break;
      case 'answer':
        this.out((s.value >> (this.kind.answerBits - 1 - s.count)) & 1);
        if (++s.count === this.kind.answerBits) {
          s.phase = 'answered';
        }

        break;
      case 'answered':
        // the one more clock after the answer: the programmer drives PA6 again
        this.release();
        this.startCommand();
        break;
      case 'address':
        this.release();
        s.address = (s.address << 1) | this.input();
        if (++s.count === this.chip.addressBits) {
          s.phase = 'data';
          s.count = 0;
          s.value = this.read(s.address);
        }

        break;
      case 'data':
        this.out((s.value >> (this.chip.dataBits - 1 - s.count)) & 1);
        if (++s.count === this.chip.dataBits) {
          s.phase = this.kind.flash ? 'data-end' : 'address';
          s.count = 0;
          s.address = 0;
        }

        break;
      case 'data-end':
        this.release();
        s.phase = 'address';
        break;
      case 'frame':
        this.frameBit();
        break;
      case 'pulses':
        this.flashPulse(now);
        break;
      case 'trailer':
        this.release();
        break;
      default:
        break;
    }
  }

  fall(now) {
    const s = this.session;
    const high = now - s.rise;
    if (s.phase === 'pulses' && s.longPulse) {
      s.writes.pulses.push(high);
    } else if (s.phase === 'erase' && high >= ERASE_PULSE_NANOS) {
      this.erasePulse(high);
    } else if (s.phase === 'trailer') {
      this.otpGroupEnd();
    }
  }

  // The 32 bits of the key are in.
  key() {
    const s = this.session;
    const { vdd, vpp } = this.supplies();
    const at = `at VDD ${volts(vdd)}, VPP ${volts(vpp)}`;
    if ((s.key & 0xfffffff0) >>> 0 !== this.kind.preamble) {
      if (s.key !== 0) {
        this.report(`key ${hex(s.key, 8)} ${at}: not its own, ignored until VDD goes`);
      }

      s.phase = 'ignore';
      return;
    }

    const code = s.key & 0xf;
    s.command = this.kind.commands[code] ?? null;
    const what = s.command === null ? `command ${hex(code, 1)}` : `${s.command} command`;
    if (this.kind.flash) {
      // the answer: the id in the low 12 of the 16 or 17 bits
      s.value = Number(this.chip.id);
      s.phase = 'answer';
      s.count = 0;
      this.report(`${what} ${at}; answered ${hex(s.value, 4)}`);
    } else {
      this.report(`${what} ${at}`);
      this.startCommand();
    }
  }

  startCommand() {
    const s = this.session;
    s.count = 0;
    s.address = 0;
    s.words = [];
    s.frame = [];
    if (s.command === 'read') {
      s.phase = 'address';
    } else if (s.command === 'write') {
      s.phase = 'frame';
    } else if (s.command === 'erase') {
      s.phase = 'erase';
    } else {
      s.phase = 'ignore';
    }
  }

  read(address) {
    const s = this.session;
    const reads = s.reads;
    if (reads.count === 0) {
      reads.volts = this.supplies();
    }

    reads.count++;
    reads.low = Math.min(reads.low, address);
    reads.high = Math.max(reads.high, address);
    if (address >= this.chip.words) {
      if (!s.pastEnd) {
        this.report(`read of ${hex(address, 3)}, past its ${this.chip.words} words: a blank word`);
        s.pastEnd = true;
      }

      return this.blank;
    }

    // a chip that scrambles its words sends them as it keeps them
    return this.scramble === null ? this.memory[address] : this.scramble.toChip(address, this.memory[address]);
  }

  // A bit of a write's frame: a block of words and its address (FLASH_2: the address first). An OTP chip puts its id
  // on PA6 while the address comes in.
  frameBit() {
    const s = this.session;
    const { addressBits, dataBits } = this.chip;
    const blockWords = this.chip.block.words;
    const wordBits = blockWords * dataBits;
    const addressStart = this.kind.addressFirst ? 0 : wordBits;
    if (!this.kind.flash) {
      const index = s.count - addressStart;
      if (index >= 0 && index < 12) {
        this.out((Number(this.chip.id) >> (11 - index)) & 1);
      }
    }

    s.frame.push(this.input());
    if (++s.count === wordBits + addressBits) {
      const field = (from, bits) => s.frame.slice(from, from + bits).reduce((value, bit) => (value << 1) | bit, 0);
      const wordsStart = this.kind.addressFirst ? addressBits : 0;
      s.address = field(addressStart, addressBits);
      s.words = Array.from({ length: blockWords }, (_, i) => field(wordsStart + i * dataBits, dataBits));
      s.frame = [];
      s.count = 0;
      s.edges = 0;
      s.groups = 0;
      s.pulseVolts = null;
      s.phase = this.kind.flash ? 'pulses' : 'trailer';
    }
  }

  // A flash chip's clock after a frame: FLASH_1, each group <pulses> clocks then one more; FLASH_2, one, <pulses>,
  // then 4. The block is written with the last.
  flashPulse() {
    const s = this.session;
    const { groups, pulses } = this.chip.block;
    const perGroup = this.kind.leadClocks + pulses + this.kind.trailClocks;
    const inGroup = s.edges % perGroup;
    s.longPulse = inGroup >= this.kind.leadClocks && inGroup < this.kind.leadClocks + pulses;
    if (s.longPulse && s.pulseVolts === null) {
      s.pulseVolts = this.supplies();
    }

    if (++s.edges === groups * perGroup) {
      this.writeBlock(s.pulseVolts ?? this.supplies());
      s.phase = 'frame';
    }
  }

  pa4Changed(now, high) {
    const s = this.session;
    if (high && this.clockHigh) {
      if (s.pa4Pulses === 0 && s.groups === 0) {
        s.pulseVolts = this.supplies();
      }

      s.pa4Pulses++;
      s.pa4Rise = now;
    } else if (!high && s.pa4Rise > 0) {
      s.writes.pulses.push(now - s.pa4Rise);
      s.pa4Rise = 0;
    }
  }

  // PA3 falls after a frame on an OTP chip: a high with PA4's pulses is a group (the block written with the first);
  // one without, after the groups, ends the block.
  otpGroupEnd() {
    const s = this.session;
    if (s.pa4Pulses > 0) {
      if (s.groups === 0) {
        this.writeBlock(s.pulseVolts ?? this.supplies());
      }

      s.groups++;
    } else if (s.groups >= Math.max(this.chip.block.groups, 1)) {
      s.phase = 'frame';
      s.count = 0;
    }
  }

  // Each voltage near the chip's for the operation: within 5 % or 0.2 V.
  near(actual, wanted) {
    return Math.abs(actual - wanted) <= Math.max(TOLERANCE * wanted, TOLERANCE_VOLTS);
  }

  writeBlock(at) {
    const s = this.session;
    const { words, address } = s;
    const last = address + words.length - 1;
    const range = `${hex(address, 3)} to ${hex(last, 3)}`;
    const wanted = this.chip.volts.write;
    if (wanted === undefined) {
      this.report(`write of ${range}, which easypdkprog 1.3 does not have for this chip: not modelled, nothing written`);
      return;
    }

    if (!this.near(at.vdd, wanted[0]) || !this.near(at.vpp, wanted[1])) {
      this.report(`write of ${range} at VDD ${volts(at.vdd)}, VPP ${volts(at.vpp)}, not its ${volts(wanted[0])} and ` +
        `${volts(wanted[1])}: not written`);
      return;
    }

    const writes = s.writes;
    writes.volts ??= at;
    writes.blocks++;
    words.forEach((wire, i) => {
      const where = address + i;
      if (where >= this.chip.words || wire === this.blank) {
        return;
      }

      // the word as the chip keeps it, scrambled on a chip that scrambles (a blank word stays blank): the program's here
      const word = this.scramble === null ? wire : this.scramble.fromChip(where, wire);

      writes.words++;
      writes.low = Math.min(writes.low, where);
      writes.high = Math.max(writes.high, where);
      const old = this.memory[where];
      const now = old & word;
      if (old !== this.blank && word !== old) {
        writes.overwrites++;
        if (writes.overwrites <= OVERWRITES_SHOWN) {
          this.report(`word ${hex(where, 3)} written again: ${hex(word, 4)} over ${hex(old, 4)}; ` +
            `${this.kind.flash ? 'a flash bit only goes from 1 to 0 until an erase' : 'an OTP bit only goes from 1 to 0, once'}; ` +
            `it holds ${hex(now, 4)}`);
        }
      }

      this.memory[where] = now;
    });
  }

  erasePulse(high) {
    const s = this.session;
    const at = this.supplies();
    const wanted = this.chip.volts.erase;
    if (!this.near(at.vdd, wanted[0]) || !this.near(at.vpp, wanted[1])) {
      if (!s.erase.refused) {
        this.report(`erase pulse at VDD ${volts(at.vdd)}, VPP ${volts(at.vpp)}, not its ${volts(wanted[0])} and ` +
          `${volts(wanted[1])}: not erased`);
        s.erase.refused = true;
      }

      return;
    }

    s.erase.pulses++;
    s.erase.nanos += high;
    s.erase.volts ??= at;
  }

  // VDD has gone: what the session did, and the erase carried out.
  leave() {
    const s = this.session;
    this.session = null;
    if (s === null) {
      return;
    }

    if (s.driving) {
      this.host.drive(this.config.pins.pa6, false);
    }

    const { reads, writes, erase } = s;
    if (reads.count > 0) {
      this.report(`read ${reads.count} word${reads.count === 1 ? '' : 's'}, ${hex(reads.low, 3)} to ${hex(reads.high, 3)}, ` +
        `at VDD ${volts(reads.volts.vdd)}, VPP ${volts(reads.volts.vpp)}`);
    }

    if (writes.blocks > 0) {
      const pulses = writes.pulses.map((nanos) => nanos / 1000);
      const span = pulses.length === 0 ? '' : `; pulses ${Math.min(...pulses).toFixed(1)} to ${Math.max(...pulses).toFixed(1)} us`;
      const range = writes.words === 0 ? 'no word but blank ones' : `${writes.words} word${writes.words === 1 ? '' : 's'} ` +
        `from ${hex(writes.low, 3)} to ${hex(writes.high, 3)}`;
      this.report(`wrote ${writes.blocks} block${writes.blocks === 1 ? '' : 's'}, ${range}, at VDD ${volts(writes.volts.vdd)}, ` +
        `VPP ${volts(writes.volts.vpp)}${span}` +
        (writes.overwrites > OVERWRITES_SHOWN ? `; ${writes.overwrites} words over ones not blank` : ''));
    }

    if (erase.pulses > 0) {
      const [start, end] = this.excluded;
      for (let word = 0; word < this.chip.words; word++) {
        if (word < start || word >= end) {
          this.memory[word] = this.blank;
        }
      }

      this.report(`erased: ${erase.pulses} pulse${erase.pulses === 1 ? '' : 's'} of ` +
        `${(erase.nanos / erase.pulses / 1e6).toFixed(1)} ms at VDD ${volts(erase.volts.vdd)}, VPP ${volts(erase.volts.vpp)}`);
    }
  }

  // The run ends: a session still open says what it did; the memory goes to its file.
  finish() {
    if (this.session !== null) {
      this.leave();
    }

    if (this.chip !== null && this.config.file !== null) {
      writeWords(this.config.file, this.memory);
    }
  }
}

// The socket on rp2040js's or rp2350js's pins (GPIOPinState, the simulator's; clock: { nanos, createAlarm(callback) },
// rp2040js's or deviceClock's), driving a pin as an --input does (drive(pin, high)), each line printed with report.
// The measurement inputs on the chip's ADC are set as each conversion starts (rp2040js's onADCRead); those on an
// ADS1115 are { kind: 'analog-source' } entries for catalog.mjs's devices, returned to go with the --i2c options.
export function attachPadaukRp2(mcu, config, GPIOPinState, clock, drive, report) {
  const socket = new PadaukSocket(config, {
    now: () => clock.nanos,
    level: (pin) => {
      const state = mcu.gpio[pin].value;
      return state === GPIOPinState.High ? true : state === GPIOPinState.Low ? false : mcu.gpio[pin].rawInputValue;
    },
    drive,
    alarm: (callback) => {
      // a signal's alarm (pin-waves.mjs): it does not keep a program that has finished running
      const alarm = clock.createAlarm(callback);
      alarm.signal = true;
      return alarm;
    },
    report,
  });
  // each watched pin's level: the programmer's when it drives the pin, else what is outside it (its pad's pull)
  for (const pin of socket.watched) {
    let high = false;
    mcu.gpio[pin].addListener((state) => {
      const now = state === GPIOPinState.High || (state !== GPIOPinState.Low && mcu.gpio[pin].rawInputValue);
      if (now !== high) {
        high = now;
        socket.pinChanged(pin, now);
      }
    });
  }

  socket.checkPower();

  const adcSenses = Object.entries(config.senses).filter(([, sense]) => sense.target.adc !== undefined);
  if (adcSenses.length > 0) {
    const start = mcu.adc.onADCRead;
    mcu.adc.onADCRead = (channel) => {
      for (const [name, sense] of adcSenses) {
        mcu.adc.channelValues[sense.target.adc] = Math.min(4095, Math.round((socket.sense(name) / PWM_HIGH_VOLTS) * 4096));
      }

      start.call(mcu.adc, channel);
    };
  }

  const sources = Object.entries(config.senses).filter(([, sense]) => sense.target.address !== undefined)
    .map(([name, sense]) => ({ kind: 'analog-source', address: sense.target.address, channel: sense.target.channel,
      volts: () => socket.sense(name) }));
  return { socket, sources };
}
