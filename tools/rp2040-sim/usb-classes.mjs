// The PC's side of the USB classes a program has beside its console (ChipSharp.Hardware's UsbKeyboard, UsbMouse,
// UsbGamepad, UsbMidi and UsbDisk), for usb-host.mjs: it finds their interfaces in the configuration, asks each what a PC's driver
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
//   drive  GET_MAX_LUN and INQUIRY, then what the options ask, each command by the Bulk-Only Transport 1.0: its wrapper,
//          its data, its status, the halts cleared on the way (Figure 2), and after a phase error a Reset Recovery (5.3.4);
//          the status's signature, tag and residue are checked, and a command that takes a second is an error:
//
//              USB disk 28 00 00 00 00 00 00 00 01 00: passed, 512 bytes: eb 3c 90 ...
//              USB disk 2a 00 00 00 00 40 00 00 01 00: FAILED, residue 512, STALL
//
//   --usb-lights <0-31>@<ms>ms                  the keyboard's lights set (SET_REPORT): 1 Num, 2 Caps, 4 Scroll Lock
//   --usb-midi <hex>@<ms>ms                     a packet to the MIDI function, its events as they are, 4 bytes each
//   --usb-scsi <hex>[:in:<bytes>|:out:<hex>*<times>|:file:<path>]@<ms>ms
//                                               a command to the drive, with the data the PC expects or sends
//   --usb-disk-read <file>@<ms>ms               the whole disk read into a file, 8 blocks a command
//   --usb-disk-raw <hex>@<ms>ms                 a packet to the drive where a command belongs, and what it answers
//   --usb-disk-reset <1>@<ms>ms                 a Reset Recovery
//   --usb-control <hex>[:<hex>]@<ms>ms          a control transfer: the 8 bytes of its SETUP packet, and its data; the
//                                               line "USB control ...: STALL", its answer in hex, or "done"
//
// Written from the specifications, by the hand that wrote the device's side: it shows that the two agree, not that a real
// PC's drivers do.

import { readFileSync, writeFileSync } from 'node:fs';

const hex = (bytes) => [...bytes].map((value) => value.toString(16).padStart(2, '0')).join(' ');
const parseHex = (text) => (/^([0-9a-f]{2}\s*)*$/i.test(text) ? Buffer.from(text.replace(/\s/g, ''), 'hex') : null);

export const CLASS_OPTIONS = ['--usb-lights', '--usb-midi', '--usb-scsi', '--usb-disk-read', '--usb-disk-raw',
  '--usb-disk-reset', '--usb-control'];
export const CLASS_USAGE = '[--usb-lights <0-31>@<milliseconds>ms]... [--usb-midi <hex>@<milliseconds>ms]... ' +
  '[--usb-scsi <hex>[:in:<bytes>|:out:<hex>*<times>|:file:<path>]@<milliseconds>ms]... ' +
  '[--usb-disk-read <file>@<milliseconds>ms]... [--usb-disk-raw <hex>@<milliseconds>ms]... ' +
  '[--usb-disk-reset 1@<milliseconds>ms]... [--usb-control <hex>[:<hex>]@<milliseconds>ms]...';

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

  if (arg === '--usb-disk-read') {
    usb.actions.push({ at, run: (classes) => classes.diskRead(match[1]) });
    return null;
  }

  if (arg === '--usb-disk-reset') {
    usb.actions.push({ at, run: (classes) => classes.diskQueue((then) => classes.recover(then)) });
    return null;
  }

  if (arg === '--usb-disk-raw') {
    const bytes = parseHex(match[1]);
    if (bytes === null) {
      return `--usb-disk-raw takes bytes in hex, not '${match[1]}'.`;
    }

    usb.actions.push({ at, run: (classes) => classes.diskRaw([...bytes]) });
    return null;
  }

  if (arg === '--usb-scsi') {
    const [, text, kind, rest] = /^([^:]*)(?::(in|out|file):(.*))?$/s.exec(match[1]) ?? [];
    const command = parseHex(text ?? 'x');
    const [, pattern, times] = /^([^*]*)(?:\*(\d+))?$/.exec(rest ?? '') ?? [];
    const out = kind === 'file' ? readFileSync(rest) : kind === 'out' ? parseHex(pattern) : null;
    if (command === null || command.length < 1 || command.length > 16 || (kind === 'out' && out === null)
      || (kind === 'in' && !/^\d+$/.test(rest))) {
      return `--usb-scsi takes a command of 1 to 16 bytes in hex, then ":in:<bytes>", ":out:<hex>*<times>" or ":file:<path>", ` +
        `not '${match[1]}'.`;
    }

    const data = out === null ? null : kind === 'file' ? [...out] : Array.from({ length: Number(times ?? 1) }, () => [...out]).flat();
    usb.actions.push({ at, run: (classes) => classes.scsiPrinted([...command], kind === 'in' ? Number(rest) : 0, data) });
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
    this.disk = null;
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
    this.disk = null;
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

    const disk = interfaces.find(({ kind }) => kind[0] === 8 && kind[1] === 6 && kind[2] === 0x50);
    if (disk !== undefined) {
      this.disk = this.bulkPair('disk', disk);
      if (this.disk !== null) {
        Object.assign(this.disk, { tag: 0x10, reading: null, waiting: [], busy: false });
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
      const out = this.outs.get(endpoint);
      if (direction === 'out' && out !== undefined) {
        this.outs.delete(endpoint);
        this.soon(() => out.then?.('STALL'));
      } else if (direction === 'in' && this.disk?.input.number === endpoint) {
        const { reading } = this.disk; // the packet before the STALL is on its way (onEndpointWrite is 10 microseconds late)
        this.soon(() => reading !== null && this.disk.reading === reading && this.readEnds('STALL'));
      }
    } else {
      this.halts.delete(`${endpoint} ${direction}`);
    }
  }

  soon(run) {
    this.host.io.alarm(run).schedule(20e3);
  }

  // bytes to a pair's OUT endpoint, a packet at a time as the device takes them; then at the end ('STALL' when it did not).
  bulkOut({ output }, bytes, then) {
    if (this.halts.has(`${output.number} out`)) {
      this.soon(() => then?.('STALL'));
      return;
    }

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

  // ---- The drive --------------------------------------------------------------------------------------------------------

  // Reads up to want bytes of the drive's IN endpoint, a short packet or a STALL ending it: then(bytes, 'STALL' or null).
  bulkIn(want, then) {
    this.disk.reading = { want, got: [], then };
    if (this.halts.has(`${this.disk.input.number} in`)) {
      this.readEnds('STALL');
    } else {
      this.host.readSoon();
    }
  }

  readEnds(why) {
    const { got, then } = this.disk.reading;
    this.disk.reading = null;
    this.soon(() => then(got, why));
  }

  diskPacket(bytes) {
    const { reading, input } = this.disk;
    reading.got.push(...bytes);
    if (reading.got.length > reading.want) {
      this.host.error(`the drive sent ${reading.got.length} bytes, ${reading.want} were asked for`);
    }

    if (bytes.length < input.size || reading.got.length >= reading.want) {
      this.readEnds(null);
    }
  }

  clearHalt(address, then) {
    this.host.request([2, 1, 0, 0, address, 0, 0, 0], null, () => {
      this.host.toggles.set(`${address & 0x0f}${address & 0x80 ? 'in' : 'out'}`, 0);
      then();
    });
  }

  recover(then) {
    this.host.print('USB disk: Reset Recovery');
    this.disk.reading = null;
    this.outs.delete(this.disk.output.number);
    this.host.request([0x21, 0xff, 0, 0, this.disk.number, 0, 0, 0], null, () =>
      this.clearHalt(0x80 | this.disk.input.number, () => this.clearHalt(this.disk.output.number, then)));
  }

  // One thing at a time: run(then).
  diskQueue(run) {
    const { disk } = this;
    if (disk === null) {
      this.host.error('the device has no drive');
      return;
    }

    disk.waiting.push(run);
    const next = () => {
      const first = disk.waiting.shift();
      disk.busy = first !== undefined;
      first?.(() => this.soon(next));
    };
    if (!disk.busy) {
      disk.busy = true;
      next();
    }
  }

  // A command by BOT: then({ status, residue, data, stalls, left: whether the drive needs a Reset Recovery }).
  scsi(command, expected, out, then) {
    const { disk, host } = this;
    const tag = disk.tag++;
    const length = out?.length ?? expected;
    const word = (value) => [value & 0xff, (value >>> 8) & 0xff, (value >>> 16) & 0xff, value >>> 24];
    const result = { status: null, residue: 0, data: [], stalls: 0, broken: false };
    const late = host.io.alarm(() => host.error(`the drive has not answered ${hex(command)} for a second`));
    late.schedule(1e9);
    const done = () => {
      late.cancel();
      then(result);
    };
    const status = (again) => this.bulkIn(13, (bytes, stall) => {
      if (stall !== null && again) {
        result.stalls++;
        this.clearHalt(0x80 | disk.input.number, () => status(false));
        return;
      }

      if (stall !== null) {
        result.broken = true;
        done();
        return;
      }

      const read = (at) => (bytes[at] | (bytes[at + 1] << 8) | (bytes[at + 2] << 16) | (bytes[at + 3] << 24)) >>> 0;
      result.status = bytes[12];
      result.residue = read(8);
      if (bytes.length !== 13 || read(0) !== 0x53425355 || read(4) !== tag || result.status > 2
        || (result.status < 2 && result.residue > length)) {
        host.error(`the drive's status is ${hex(bytes)}`);
      }

      if (result.status === 2) {
        this.recover(done);
      } else {
        done();
      }
    });
    const wrapper = [0x55, 0x53, 0x42, 0x43, ...word(tag), ...word(length), out === null && expected > 0 ? 0x80 : 0, 0,
      command.length, ...command, ...new Array(16 - command.length).fill(0)];
    this.bulkOut(disk, wrapper, (stall) => {
      if (stall === 'STALL') {
        result.stalls++;
        result.broken = true;
        done();
      } else if (out !== null && out.length > 0) {
        this.bulkOut(disk, out, (halted) => {
          result.stalls += halted === 'STALL' ? 1 : 0;
          (halted === 'STALL' ? (next) => this.clearHalt(disk.output.number, next) : (next) => next())(() => status(true));
        });
      } else if (expected > 0) {
        this.bulkIn(expected, (bytes, halted) => {
          result.data = bytes;
          result.stalls += halted === null ? 0 : 1;
          (halted === null ? (next) => next() : (next) => this.clearHalt(0x80 | disk.input.number, next))(() => status(true));
        });
      } else {
        status(true);
      }
    });
  }

  scsiPrinted(command, expected, out) {
    this.diskQueue((then) => this.scsi(command, expected, out, ({ status, residue, data, stalls, broken }) => {
      const says = broken ? 'no status, both endpoints halted' : ['passed', 'FAILED', 'PHASE ERROR'][status];
      this.host.print(`USB disk ${hex(command)}: ${says}${residue !== 0 && status !== 2 ? `, residue ${residue}` : ''}` +
        `${stalls > 0 ? ', STALL' : ''}${data.length > 0 ? `, ${data.length} bytes: ${hex(data.slice(0, 36))}` : ''}` +
        `${data.length > 36 ? ' ...' : ''}`);
      then();
    }));
  }

  diskRead(file) {
    this.diskQueue((then) => this.scsi([0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0], 8, null, ({ data, status }) => {
      if (status !== 0 || data.length !== 8) {
        this.host.error(`the disk's size cannot be read (status ${status})`);
        then();
        return;
      }

      const blocks = Buffer.from(data).readUInt32BE(0) + 1;
      const all = [];
      const more = () => {
        const at = all.length / 512;
        if (at === blocks) {
          writeFileSync(file, Buffer.from(all));
          this.host.print(`USB disk: ${blocks} blocks read`);
          then();
          return;
        }

        const count = Math.min(8, blocks - at);
        this.scsi([0x28, 0, at >>> 24, (at >>> 16) & 255, (at >>> 8) & 255, at & 255, 0, 0, count, 0], count * 512, null, (read) => {
          if (read.status !== 0 || read.data.length !== count * 512) {
            this.host.error(`block ${at} of the disk cannot be read (status ${read.status}, ${read.data.length} bytes)`);
            then();
            return;
          }

          all.push(...read.data);
          more();
        });
      };
      more();
    }));
  }

  // A packet where a command belongs, and what the drive does with the status the PC then asks for.
  diskRaw(bytes) {
    this.diskQueue((then) => this.bulkOut(this.disk, bytes, (stall) => {
      const end = this.host.io.alarm(() => {
        this.disk.reading = null;
        this.host.print(`USB disk raw ${hex(bytes)}: no answer`);
        then();
      });
      if (stall === 'STALL') {
        this.host.print(`USB disk raw ${hex(bytes)}: STALL of the bulk OUT endpoint`);
        then();
        return;
      }

      end.schedule(5e6);
      this.bulkIn(64, (got, halted) => {
        end.cancel();
        this.host.print(`USB disk raw ${hex(bytes)}: ${halted ?? hex(got)}`);
        then();
      });
    }));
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

    if (this.disk !== null) {
      this.host.request([0xa1, 0xfe, 0, 0, this.disk.number, 0, 1, 0], null, (bytes) => {
        if (bytes.length !== 1 || bytes[0] !== 0) {
          this.host.error(`GET_MAX_LUN answered ${hex(bytes)}`);
        }
      });
      this.diskQueue((then) => this.scsi([0x12, 0, 0, 0, 36, 0], 36, null, ({ data }) => {
        const text = Buffer.from(data).toString('latin1');
        this.host.print(`USB disk: "${text.slice(8, 16)}" "${text.slice(16, 32)}" "${text.slice(32, 36)}", type ${data[0]}` +
          `${data[1] & 0x80 ? ', removable' : ''}`);
        then();
      }));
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

    if (reader === this.disk) {
      return this.disk.reading !== null;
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
    } else if (reader === this.disk) {
      this.diskPacket(bytes);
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
