// The PC's side of the USB classes a program has beside its console (ChipSharp.Hardware's UsbKeyboard, UsbMouse,
// UsbGamepad and UsbMidi), for usb-host.mjs: it finds their interfaces in the configuration, asks each what a PC's driver
// asks, reads and writes their endpoints, and prints what comes. What is wrong is a "USB error: ..." of the host's (exit
// code 3).
//
//   HID    GET_DESCRIPTOR of the report descriptor (its length must be the HID descriptor's), SET_IDLE 0 as Windows
//          sends it, then a read of the interrupt IN endpoint every bInterval milliseconds. The report descriptor is parsed
//          here (HID 1.11 6.2.2), and each report read by it alone: the keyboard's keys as usages of the Keyboard/Keypad
//          page (in hex), and what a PC with the US English layout would have typed; the mouse's and the gamepad's fields:
//
//              USB HID: keyboard (report 1, 9 bytes), mouse (report 2, 7 bytes)
//              USB keyboard: e1 04                        every key held in the report; "none" for no key
//              USB mouse: buttons 1, X 300, Y -300, Wheel 0
//              USB gamepad: buttons 1 16, X 0, Y 0, Z 0, Rz 0, Hat none
//              USB keyboard typed "Hello"                 at the end of the run
//
//   MIDI   the bulk IN endpoint read at all times, each event of 4 bytes on a line (USB MIDI 1.0, section 4):
//
//              USB MIDI: 90 3c 64 (note on 60, velocity 100, channel 1)
//
//   --usb-lights <0-31>@<ms>ms                  the keyboard's lights set (SET_REPORT): 1 Num, 2 Caps, 4 Scroll Lock
//   --usb-midi <hex>@<ms>ms                     a packet to the MIDI function, its events as they are, 4 bytes each
//   --usb-control <hex>[:<hex>]@<ms>ms          a control transfer: the 8 bytes of its SETUP packet, and its data; the
//                                               line "USB control ...: STALL", its answer in hex, or "done"
//
// Written from the specifications, by the hand that wrote the device's side: it shows that the two agree, not that a real
// PC's drivers do.

const hex = (bytes) => [...bytes].map((value) => value.toString(16).padStart(2, '0')).join(' ');
const parseHex = (text) => (/^([0-9a-f]{2}\s*)*$/i.test(text) ? Buffer.from(text.replace(/\s/g, ''), 'hex') : null);

export const CLASS_OPTIONS = ['--usb-lights', '--usb-midi', '--usb-control'];
export const CLASS_USAGE = '[--usb-lights <0-31>@<milliseconds>ms]... [--usb-midi <hex>@<milliseconds>ms]... ' +
  '[--usb-control <hex>[:<hex>]@<milliseconds>ms]...';

// One of CLASS_OPTIONS into usb.actions: null, or why it is wrong.
export function parseClassOption(arg, value, usb) {
  const match = /^(.*)@(\d+(?:\.\d+)?)ms$/s.exec(value);
  if (match === null) {
    return `${arg} needs its time, e.g. ...@500ms, not '${value}'.`;
  }

  const at = Number(match[2]);
  if (arg === '--usb-lights') {
    const lights = Number(match[1]);
    if (!Number.isInteger(lights) || lights < 0 || lights > 31) {
      return `--usb-lights takes a number from 0 to 31, not '${match[1]}'.`;
    }

    usb.actions.push({ at, run: (classes) => classes.lights(lights) });
    return null;
  }

  if (arg === '--usb-midi') {
    const bytes = parseHex(match[1]);
    if (bytes === null) {
      return `--usb-midi takes bytes in hex, e.g. "09 90 3c 64", not '${match[1]}'.`;
    }

    usb.actions.push({ at, run: (classes) => classes.midiSend([...bytes]) });
    return null;
  }

  const [setup, data] = match[1].split(':').map(parseHex);
  if (setup?.length !== 8 || data === null) {
    return `--usb-control takes the 8 bytes of a SETUP packet in hex, and the data after a ':', not '${match[1]}'.`;
  }

  usb.actions.push({ at, run: (classes) => classes.control([...setup], data === undefined ? null : [...data]) });
  return null;
}

// ---- The report descriptor -------------------------------------------------------------------------------------------

// The report descriptor's reports: a map of "<type> <id>" (type input, output or feature) to { application (the usage of
// its top-level collection), bits, fields: [{ page, usages, size, count, min, max, constant, variable, relative }] }.
export function parseReportDescriptor(bytes) {
  const reports = new Map();
  const errors = [];
  const stack = [];
  let globals = { page: 0, min: 0, max: 0, size: 0, count: 0, id: 0 };
  let locals = { usages: [], low: null };
  const collections = [];
  for (let at = 0; at < bytes.length;) {
    const prefix = bytes[at];
    const length = [0, 1, 2, 4][prefix & 3];
    const kind = (prefix >> 2) & 3;
    const tag = prefix >> 4;
    if (at + 1 + length > bytes.length) {
      errors.push(`an item of ${length} bytes at ${at} runs past the end`);
      break;
    }

    let value = 0;
    for (let i = 0; i < length; i++) {
      value += bytes[at + 1 + i] * 2 ** (8 * i);
    }

    const signed = length > 0 && value >= 2 ** (8 * length - 1) ? value - 2 ** (8 * length) : value;
    const usage = length === 4 ? value : globals.page * 65536 + value;
    at += 1 + length;
    if (kind === 1) { // global items (6.2.2.7)
      const names = ['page', 'min', 'max', 'physicalMin', 'physicalMax', 'exponent', 'unit', 'size', 'id', 'count'];
      if (tag === 10) {
        stack.push({ ...globals });
      } else if (tag === 11) {
        globals = stack.pop() ?? globals;
      } else {
        globals = { ...globals, [names[tag]]: [1, 2, 3, 4].includes(tag) ? signed : value };
      }
    } else if (kind === 2) { // local items (6.2.2.8)
      if (tag === 0) {
        locals.usages.push(usage);
      } else if (tag === 1) {
        locals.low = usage;
      } else if (tag === 2) {
        for (let each = locals.low; each <= usage; each++) {
          locals.usages.push(each);
        }
      }
    } else if (kind === 0) { // main items (6.2.2.4)
      if (tag === 10) {
        collections.push({ kind: value, usage: locals.usages[0] ?? 0 });
      } else if (tag === 12) {
        if (collections.pop() === undefined) {
          errors.push('an End Collection with no collection open');
        }
      } else {
        const type = { 8: 'input', 9: 'output', 11: 'feature' }[tag];
        const key = `${type} ${globals.id}`;
        const report = reports.get(key) ?? { application: collections[0]?.usage ?? 0, bits: globals.id ? 8 : 0, fields: [] };
        report.fields.push({
          at: report.bits, page: globals.page, usages: locals.usages, size: globals.size, count: globals.count,
          min: globals.min, max: globals.max, constant: (value & 1) !== 0, variable: (value & 2) !== 0,
          relative: (value & 4) !== 0, nullState: (value & 64) !== 0,
        });
        report.bits += globals.size * globals.count;
        reports.set(key, report);
      }

      locals = { usages: [], low: null };
    }
  }

  if (collections.length > 0) {
    errors.push(`${collections.length} collections are not ended`);
  }

  for (const [key, { bits }] of reports) {
    if (bits % 8 !== 0) {
      errors.push(`the ${key} report has ${bits} bits`);
    }
  }

  return { reports, errors };
}

// Each control of a report: { usage, value } of the variable ones, { usage } of the array's that are held.
function readReport(report, bytes) {
  const bit = (at) => (bytes[at >> 3] >> (at & 7)) & 1;
  const controls = [];
  for (const field of report.fields) {
    for (let i = 0; i < field.count && !field.constant; i++) {
      let value = 0;
      for (let b = 0; b < field.size; b++) {
        value += bit(field.at + i * field.size + b) * 2 ** b;
      }

      if (field.min < 0 && value >= 2 ** (field.size - 1)) {
        value -= 2 ** field.size;
      }

      const outside = value < field.min || value > field.max;
      if (field.variable) {
        controls.push({ usage: field.usages[Math.min(i, field.usages.length - 1)], value: outside ? null : value, outside, field });
      } else if (!outside && value !== 0) {
        controls.push({ usage: field.usages[value - field.min], value: 1, field });
      }
    }
  }

  return controls;
}

// ---- What a PC with the US English layout types ------------------------------------------------------------------------

const PLAIN = 'abcdefghijklmnopqrstuvwxyz1234567890\n\x1b\b\t -=[]\\\0;\'`,./'; // usages 4 to 56 (HUT 10)
const SHIFTED = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ!@#$%^&*()\n\x1b\b\t _+{}|\0:"~<>?';
const APPLICATIONS = { 0x10006: 'keyboard', 0x10002: 'mouse', 0x10005: 'gamepad' };
const MESSAGES = {
  8: (a, b) => `note off ${a}, velocity ${b}`, 9: (a, b) => `note on ${a}, velocity ${b}`, 10: (a, b) => `key pressure ${a}, ${b}`,
  11: (a, b) => `control ${a}, ${b}`, 12: (a) => `program ${a}`, 13: (a) => `channel pressure ${a}`,
  14: (a, b) => `pitch bend ${(a | (b << 7)) - 8192}`,
};
const NAMES = { 0x10030: 'X', 0x10031: 'Y', 0x10032: 'Z', 0x10035: 'Rz', 0x10038: 'Wheel', 0x10039: 'Hat' };

// ---- The host's side of the classes --------------------------------------------------------------------------------

export class UsbClasses {
  constructor(host) {
    this.host = host;
    this.endpoints = new Map(); // "4 in" to what reads or writes it
    this.hid = null;
    this.midi = null;
    this.halts = new Set(); // "5 in" whose buffer the device made a STALL
    this.outs = new Map(); // an OUT endpoint's packets to send: { packets, then }
    this.typed = '';
    this.held = new Set();
  }

  // The configuration's interfaces after the console's; what each is, printed.
  configuration(bytes) {
    this.endpoints = new Map();
    this.hid = null;
    this.midi = null;
    this.halts = new Set();
    this.outs = new Map();
    const interfaces = [];
    for (let at = 0; at + 1 < bytes.length && bytes[at] >= 2; at += bytes[at]) {
      const descriptor = bytes.slice(at, at + bytes[at]);
      if (descriptor[1] === 4) {
        interfaces.push({ number: descriptor[2], count: descriptor[4], kind: descriptor.slice(5, 8), endpoints: [], others: [] });
      } else if (descriptor[1] === 5) {
        interfaces.at(-1)?.endpoints.push({
          number: descriptor[2] & 0x0f, direction: descriptor[2] & 0x80 ? 'in' : 'out', type: descriptor[3] & 3,
          size: descriptor[4] | (descriptor[5] << 8), interval: descriptor[6],
        });
      } else {
        interfaces.at(-1)?.others.push(descriptor);
      }
    }

    const seen = new Set();
    for (const each of interfaces) {
      if (each.endpoints.length !== each.count) {
        this.host.error(`interface ${each.number} has ${each.endpoints.length} endpoints, its bNumEndpoints says ${each.count}`);
      }

      for (const { number, direction } of each.endpoints) {
        if (seen.has(`${number} ${direction}`)) {
          this.host.error(`endpoint ${number} ${direction.toUpperCase()} is in the configuration twice`);
        }

        seen.add(`${number} ${direction}`);
      }
    }

    const numbers = interfaces.map(({ number }) => number);
    if (numbers.some((number, i) => number !== i) || numbers.length !== bytes[4]) {
      this.host.error(`the configuration's interfaces are ${numbers.join(', ')}, its bNumInterfaces says ${bytes[4]}`);
    }

    const hid = interfaces.find(({ kind }) => kind[0] === 3);
    if (hid !== undefined) {
      const descriptor = hid.others.find((other) => other[1] === 0x21);
      const input = hid.endpoints.find(({ direction, type }) => direction === 'in' && type === 3);
      if (descriptor?.length !== 9 || input === undefined) {
        this.host.error('the HID interface has no HID descriptor, or no interrupt IN endpoint');
        return;
      }

      this.hid = { number: hid.number, length: descriptor[7] | (descriptor[8] << 8), input, reports: null, polled: -Infinity };
      this.endpoints.set(`${input.number} in`, this.hid);
      this.host.print(`USB HID interface ${hid.number}, interrupt IN 0x8${input.number.toString(16)} of ${input.size} bytes ` +
        `every ${input.interval} ms`);
    }

    const midi = interfaces.find(({ kind }) => kind[0] === 1 && kind[1] === 3);
    if (midi !== undefined) {
      this.midi = this.bulkPair('MIDI', midi);
      const header = midi.others.find((other) => other[1] === 0x24 && other[2] === 1);
      const jacks = midi.others.filter((other) => other[1] === 0x24);
      if (header === undefined || (header[5] | (header[6] << 8)) !== jacks.reduce((sum, jack) => sum + jack.length, 0)) {
        this.host.error('the MIDIStreaming header has not the length of its jacks');
      }
    }
  }

  // The bulk endpoints of a function with one each way.
  bulkPair(name, { number, endpoints }) {
    const [input, output] = ['in', 'out'].map((each) => endpoints.find(({ direction, type }) => direction === each && type === 2));
    if (input === undefined || output === undefined) {
      this.host.error(`the ${name} interface has no bulk endpoint each way`);
      return null;
    }

    const pair = { number, input, output };
    this.endpoints.set(`${input.number} in`, pair);
    this.endpoints.set(`${output.number} out`, pair);
    this.host.print(`USB ${name} interface ${number}, bulk IN 0x8${input.number.toString(16)} and OUT ` +
      `0x0${output.number.toString(16)} of ${input.size} bytes`);
    return pair;
  }

  // ---- Bulk OUT -------------------------------------------------------------------------------------------------------

  // The device made an endpoint's buffer a STALL, or not any more.
  stalled(endpoint, direction, halted) {
    if (halted) {
      this.halts.add(`${endpoint} ${direction}`);
    } else {
      this.halts.delete(`${endpoint} ${direction}`);
    }
  }

  // bytes to a pair's OUT endpoint, a packet at a time as the device takes them; then at the end.
  bulkOut({ output }, bytes, then) {
    const packets = [];
    for (let at = 0; at < bytes.length || at === 0; at += output.size) {
      packets.push(bytes.slice(at, at + output.size));
    }

    this.outs.set(output.number, { packets: [...(this.outs.get(output.number)?.packets ?? []), ...packets], then });
    this.outArmed(output.number);
  }

  outArmed(endpoint) {
    const out = this.outs.get(endpoint);
    if (out === undefined || !this.host.outReady.has(endpoint)) {
      return;
    }

    if (out.packets.length === 1) {
      this.outs.delete(endpoint);
    }

    this.host.sendTo(endpoint, out.packets.shift());
    if (out.packets.length === 0) {
      out.then?.();
    }
  }

  // ---- MIDI -----------------------------------------------------------------------------------------------------------

  midiSend(bytes) {
    if (this.midi === null) {
      this.host.error('--usb-midi: the device has no MIDI function');
      return;
    }

    this.host.print(`USB MIDI sent: ${hex(bytes)}`);
    this.bulkOut(this.midi, bytes);
  }

  midiReceived(bytes) {
    if (bytes.length % 4 !== 0 || bytes.length > this.midi.input.size) {
      this.host.error(`a MIDI packet of ${bytes.length} bytes (${hex(bytes)})`);
    }

    for (let at = 0; at + 4 <= bytes.length; at += 4) {
      const [head, status, first, second] = bytes.slice(at, at + 4);
      const says = MESSAGES[head];
      if (says === undefined || status >> 4 !== head || (first | second) > 127) {
        this.host.error(`a MIDI event that is no channel message of cable 0: ${hex(bytes.slice(at, at + 4))}`);
        continue;
      }

      this.host.print(`USB MIDI: ${hex([status, first, second])} (${says(first, second)}, channel ${(status & 15) + 1})`);
    }
  }

  // SET_CONFIGURATION is done: what each driver asks first, then the options' actions at their times.
  configured() {
    const { hid } = this;
    if (hid !== null) {
      // a PC asks for more than the length (Windows: 64 bytes more); the device answers what it has
      const asked = hid.length + 64;
      this.host.request([0x81, 6, 0, 0x22, hid.number, 0, asked & 0xff, asked >> 8], null, (bytes) => {
        if (bytes.length !== hid.length) {
          this.host.error(`the report descriptor has ${bytes.length} bytes, the HID descriptor says ${hid.length}`);
        }

        const { reports, errors } = parseReportDescriptor(bytes);
        for (const error of errors) {
          this.host.error(`the report descriptor: ${error}`);
        }

        hid.reports = reports;
        this.host.print(`USB HID: ${[...reports].filter(([key]) => key.startsWith('input')).map(([key, report]) =>
          `${APPLICATIONS[report.application] ?? '?'} (report ${key.slice(6)}, ${report.bits / 8} bytes)`).join(', ')}`);
        this.host.readSoon();
      });
      this.host.request([0x21, 0x0a, 0, 0, hid.number, 0, 0, 0], null);
    }

    for (const { at, run } of this.host.options.actions ?? []) {
      this.host.io.alarm(() => run(this)).schedule(Math.max(0, at * 1e6 - this.host.io.now()));
    }
  }

  has(endpoint, direction) {
    return this.endpoints.has(`${endpoint} ${direction}`);
  }

  // Whether the host reads endpoint's packet now: an interrupt endpoint once its interval is over, and it is polled then.
  reads(endpoint) {
    const reader = this.endpoints.get(`${endpoint} in`);
    if (reader === undefined) {
      return true; // for the host's error: an endpoint nobody reads
    }

    if (reader === this.hid) {
      const now = this.host.io.now();
      if (reader.reports === null || now - reader.polled < reader.input.interval * 1e6) {
        return false;
      }

      reader.polled = now;
    }

    return true;
  }

  // A packet of endpoint, its toggle checked.
  packet(endpoint, bytes) {
    const reader = this.endpoints.get(`${endpoint} in`);
    if (reader === this.hid) {
      this.report(bytes);
    } else if (reader === this.midi) {
      this.midiReceived(bytes);
    }
  }

  // ---- HID ------------------------------------------------------------------------------------------------------------

  report(bytes) {
    const { reports, input } = this.hid;
    const report = reports.get(`input ${bytes[0]}`);
    if (report === undefined || bytes.length * 8 !== report.bits || bytes.length > input.size) {
      this.host.error(`a HID report of ${bytes.length} bytes (${hex(bytes)}) that the report descriptor does not have`);
      return;
    }

    const controls = readReport(report, bytes);
    const name = APPLICATIONS[report.application] ?? '?';
    const usages = (page) => controls.filter((control) => control.usage >>> 16 === page && control.value)
      .map((control) => control.usage & 0xffff);
    if (name === 'keyboard') {
      const keys = usages(7);
      this.host.print(`USB keyboard: ${keys.map((key) => key.toString(16).padStart(2, '0')).join(' ') || 'none'}`);
      const shift = keys.includes(0xe1) || keys.includes(0xe5);
      const other = keys.some((key) => key >= 0xe0 && key !== 0xe1 && key !== 0xe5);
      for (const key of keys) {
        if (!this.held.has(key) && key >= 4 && key <= 56 && !other) {
          this.typed += (shift ? SHIFTED : PLAIN)[key - 4];
        }
      }

      this.held = new Set(keys);
      return;
    }

    const others = controls.filter((control) => control.usage >>> 16 !== 9).map((control) =>
      `${NAMES[control.usage] ?? control.usage.toString(16)} ${control.outside ? (control.field.nullState ? 'none' : 'OUTSIDE') : control.value}`);
    this.host.print(`USB ${name}: buttons ${usages(9).join(' ') || 'none'}, ${others.join(', ')}`);
  }

  lights(value) {
    if (this.hid === null) {
      this.host.error('--usb-lights: the device has no HID interface');
      return;
    }

    this.host.print(`USB keyboard lights: ${value}`);
    this.host.request([0x21, 9, 1, 2, this.hid.number, 0, 2, 0], [1, value]);
  }

  control(setup, data) {
    this.host.request(setup, data ?? [], (answer) => {
      if (answer === null && setup[0] === 2 && setup[1] === 1) { // CLEAR_FEATURE(ENDPOINT_HALT): DATA0 next (USB 2.0 9.4.5)
        this.host.toggles.set(`${setup[4] & 0x0f}${setup[4] & 0x80 ? 'in' : 'out'}`, 0);
      }

      this.host.print(`USB control ${hex(setup)}${data === null ? '' : `, data ${hex(data)}`}: ` +
        (answer === 'STALL' ? answer : answer === null ? 'done' : hex(answer)));
    }, true);
  }

  finish() {
    if (this.typed !== '') {
      this.host.print(`USB keyboard typed ${JSON.stringify(this.typed)}`);
    }
  }
}
