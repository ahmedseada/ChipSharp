// The chip-level trace of rp2350js's RP2350 (its Arm side): the chip from reset through the A2 boot ROM and the
// program, as run.mjs sets it up (its answered blocks, the PPB's moved registers, its pins' pulls, the temperature
// sensor), each core's state after every instruction (registers, flags, S registers, cycles, NVIC, every bus access)
// and the SIO's, and every log line, pin change, UART byte and tick. Every event is hashed; the file holds a check line
// every K snapshots, the end line, and the events from A to B in full. The C# runner's "chip" writes the same from
// chipsim's port. The devices, the USB host and PSRAM are not attached: options for them are left out (scripts/diff.mjs).
// usage: node js/chip.mjs <image.uf2> <out.txt> [--entry] [--mode inst|step] [--max N] [--ms MS] [--chk K]
//   [--from A] [--to B] [--input pin=high|low[@ms]]... [--send port=text[@ms]]... [--adcset input=reading[@ms]]...
// --entry starts each core at the image's own vector table (core 1's at 128), without the boot ROM, as chip-program.mjs's
// programs need; --mode step runs the chip's own step in place of run.mjs's core loop.
import { readFileSync, writeFileSync } from 'node:fs';
import { RP2350, GPIOPinState } from '../out/rp2350js-m33.mjs';

const argv = process.argv.slice(2);
const image = argv[0];
const outPath = argv[1];
let entry = false;
let mode = 'inst';
let max = Infinity;
let ms = 1000;
let chk = 1000;
let from = -1;
let to = -1;
const inputs = [];
const sends = [];
const adcs = [];
function unescape(text) {
  const bytes = [];
  for (let i = 0; i < text.length; i++) {
    if (text[i] !== '\\' || i + 1 === text.length) { bytes.push(...Buffer.from(text[i], 'utf8')); continue; }
    const next = text[++i];
    const simple = { r: 0x0d, n: 0x0a, t: 0x09, '\\': 0x5c }[next];
    if (simple !== undefined) bytes.push(simple);
    else { bytes.push(parseInt(text.slice(i + 1, i + 3), 16)); i += 2; }
  }
  return bytes;
}
for (let i = 2; i < argv.length; i++) {
  const a = argv[i];
  if (a === '--entry') entry = true;
  else if (a === '--mode') mode = argv[++i];
  else if (a === '--max') max = Number(argv[++i]);
  else if (a === '--ms') ms = Number(argv[++i]);
  else if (a === '--chk') chk = Number(argv[++i]);
  else if (a === '--from') from = Number(argv[++i]);
  else if (a === '--to') to = Number(argv[++i]);
  else if (a === '--input') {
    const m = /^(\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(argv[++i]);
    inputs.push({ pin: Number(m[1]), high: m[2] === 'high', at: m[3] === undefined ? null : Number(m[3]) });
  } else if (a === '--adcset') {
    const m = /^(\d+)=(\d+)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(argv[++i]);
    adcs.push({ input: Number(m[1]), reading: Number(m[2]), at: m[3] === undefined ? null : Number(m[3]) });
  } else if (a === '--send') {
    const m = /^([01])=(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(argv[++i]);
    sends.push({ port: Number(m[1]), bytes: unescape(m[2]), at: m[3] === undefined ? null : Number(m[3]) });
  } else throw new Error('bad arg ' + a);
}

// ---- the trace: every event hashed (FNV-1a over its UTF-16 units and a newline), lines in [from, to) written ----
const out = [];
let eventIndex = 0;
let hash = 0x811c9dc5;
function event(line) {
  for (let i = 0; i < line.length; i++) {
    hash = Math.imul(hash ^ line.charCodeAt(i), 16777619) >>> 0;
  }
  hash = Math.imul(hash ^ 10, 16777619) >>> 0;
  if (eventIndex >= from && eventIndex < to) {
    out.push(`${eventIndex} ${line}`);
  }
  eventIndex++;
}

const h8 = (v) => (v >>> 0).toString(16).padStart(8, '0');
const f64 = new Float64Array(1);
const f64u = new Uint32Array(f64.buffer);
const dbits = (v) => {
  f64[0] = v;
  return h8(f64u[1]) + h8(f64u[0]);
};

const mcu = new RP2350({ coreArch: 'arm' });
const clock = mcu.clock;

// the logger: every line an event; an error throws, as ConsoleLogger does
mcu.logger = {
  currentLogLevel: 0,
  debug: (c, m) => event(`log debug [${c}] ${m}`),
  info: (c, m) => event(`log info [${c}] ${m}`),
  warn: (c, m) => event(`log warn [${c}] ${m}`),
  error: (c, m) => {
    event(`log error [${c}] ${m}`);
    throw new Error(`[${c}] ${m}`);
  },
};
console.warn = (...args) => event(`console.warn ${args.map(String).join(' ')}`);
console.error = (...args) => event(`console.error ${args.map(String).join(' ')}`);

// the image, as run.mjs's loadUf2 puts it in flash
{
  const data = readFileSync(image);
  const view = new DataView(data.buffer, data.byteOffset, data.length);
  for (let at = 0; at + 512 <= data.length; at += 512) {
    const address = view.getUint32(at + 12, true);
    const size = view.getUint32(at + 16, true);
    mcu.flash.set(data.subarray(at + 32, at + 32 + size), address - 0x10000000);
  }
}

const P = mcu.peripherals;

// run.mjs's installAnswers and fixSystemRegisters
class AnsweredBlock {
  registers = new Map();
  constructor(always) {
    this.always = always;
  }
  byteAddressable() { return false; }
  readUint32(offset) {
    const register = offset & 0xfff;
    return ((this.registers.get(register) ?? 0) | (this.always[register] ?? 0)) >>> 0;
  }
  readUint32ViaCore(offset) { return this.readUint32(offset); }
  writeUint32(offset, value) { this.registers.set(offset & 0xfff, value >>> 0); }
  writeUint32ViaCore(offset, value) { this.writeUint32(offset, value); }
  writeUint32Atomic(offset, value, atomicType) {
    const before = this.readUint32(offset);
    const after = [value, before ^ value, before | value, before & ~value][atomicType] ?? value;
    this.writeUint32(offset, after);
  }
}
P[0x40048] = new AnsweredBlock({ 0x04: 0x80001000 });
P[0x40058] = new AnsweredBlock({ 0x00: 0x80000000 });
P[0x40108] = new AnsweredBlock({});
{
  const ppb = mcu.ppb;
  const read = ppb.readUint32ViaCore.bind(ppb);
  const write = ppb.writeUint32ViaCore.bind(ppb);
  const moved = (offset) => (offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
    : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset);
  ppb.readUint32ViaCore = (offset, core) => read(moved(offset), core);
  ppb.writeUint32ViaCore = (offset, value, core) => write(moved(offset), value, core);
}

// the cores' bus, traced: each access the core makes, in order, with its value
let bus = [];
function tracing(target) {
  const wrap = {
    readUint8: (a) => { const v = target.readUint8(a); bus.push(`r1 ${h8(a)} ${h8(v)}`); return v; },
    readUint16: (a) => { const v = target.readUint16(a); bus.push(`r2 ${h8(a)} ${h8(v)}`); return v; },
    readUint32: (a) => { const v = target.readUint32(a); bus.push(`r4 ${h8(a)} ${h8(v)}`); return v; },
    writeUint8: (a, v) => { bus.push(`w1 ${h8(a)} ${h8(v)}`); target.writeUint8(a, v); },
    writeUint16: (a, v) => { bus.push(`w2 ${h8(a)} ${h8(v)}`); target.writeUint16(a, v); },
    writeUint32: (a, v) => { bus.push(`w4 ${h8(a)} ${h8(v)}`); target.writeUint32(a, v); },
  };
  return new Proxy(target, {
    get(t, prop) {
      if (prop in wrap) return wrap[prop];
      const v = t[prop];
      return typeof v === 'function' ? v.bind(t) : v;
    },
    set(t, prop, value) { t[prop] = value; return true; },
  });
}
const chipView = tracing(mcu);
for (const c of mcu.core) {
  c.chip = chipView;
}

mcu.reset(); // as run.mjs: the boot ROM runs from here
if (entry) {
  // the image's own vector table, without the boot ROM (core 1 still runs the boot ROM)
  mcu.ppb.coreState[0].vtor = 0x10000000;
  mcu.core[0].reset(true);
  if (mcu.readUint32(0x10000080) !== 0) {
    mcu.ppb.coreState[1].vtor = 0x10000080;
    mcu.core[1].reset(true);
  }
}
event(`reset ns=${dbits(clock.nanos)}`);

// run.mjs's pins: printed (here: traced) always; an undriven pin follows its pad's pull
const PIN_COUNT = 30;
const driven = new Set();
mcu.gpio.forEach((pin, index) => {
  pin.addListener((state, old) => event(`gpio ${index} ${state} ${old} ns=${dbits(clock.nanos)}`));
  if (index < PIN_COUNT) {
    pin.addListener((state) => {
      if (!driven.has(index) && (state === GPIOPinState.Input || state === GPIOPinState.InputPullUp
        || state === GPIOPinState.InputPullDown)) {
        pin.setInputValue(state === GPIOPinState.InputPullUp);
      }
    });
  }
});
mcu.qspi.forEach((pin, index) => pin.addListener((state, old) => event(`qspi ${index} ${state} ${old}`)));

for (const port of [0, 1]) {
  mcu.uart[port].onByte = (value) => event(`uart ${port} ${value} ns=${dbits(clock.nanos)}`);
  mcu.uart[port].onBaudRateChange = (baud) => event(`baud ${port} ${dbits(baud)}`);
}

for (const { pin, high, at } of inputs) {
  if (at === null) {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  } else {
    clock.createAlarm({
      fire: () => {
        event(`input ${pin} ${high} ns=${dbits(clock.nanos)}`);
        driven.add(pin);
        mcu.gpio[pin].setInputValue(high);
      },
    }).schedule(at * 1e6);
  }
}

for (const port of [0, 1]) {
  const queue = sends.filter((x) => x.port === port);
  if (queue.length === 0) continue;
  const uart = mcu.uart[port];
  let send = null;
  let next = 0;
  const alarm = clock.createAlarm({
    fire: () => {
      if (send === null) { send = queue.shift(); next = 0; event(`send ${port} ns=${dbits(clock.nanos)}`); }
      if (next < send.bytes.length) uart.feedByte(send.bytes[next++]);
      const byteNanos = (10 * 1e9) / (uart.baudRate || 115200);
      if (next < send.bytes.length) alarm.schedule(byteNanos);
      else if (queue.length > 0) { send = null; alarm.schedule(Math.max(byteNanos, (queue[0].at ?? 0) * 1e6 - clock.nanos)); }
    },
  });
  alarm.schedule((queue[0].at ?? 0) * 1e6);
}

// run.mjs's startSerialAnalog: the temperature sensor's reading at 27 C, then each --adc (here --adcset, its reading)
mcu.adc.channelValues[4] = Math.round((0.706 / 3.3) * 4096);
for (const { input, reading, at } of adcs) {
  if (at === null) {
    mcu.adc.channelValues[input] = reading;
  } else {
    clock.createAlarm({
      fire: () => {
        event(`adc ${input} ${reading} ns=${dbits(clock.nanos)}`);
        mcu.adc.channelValues[input] = reading;
      },
    }).schedule(at * 1e6);
  }
}

let breakpoint = null;
mcu.core[0].onBreak = (code) => { breakpoint = code; };
mcu.core[1].onBreak = (code) => { event(`break1 ${code}`); };

const sio = mcu.sio;
function sioState() {
  const parts = [h8(sio.gpioValue), h8(sio.gpioOutputEnable), h8(sio.gpioHiValue), h8(sio.gpioHiOutputEnable),
    h8(sio.spinLock), sio.rxFIFO.items.map(h8).join(','), sio.txFIFO.items.map(h8).join(',')];
  for (const sc of sio.sioCore) {
    const i0 = sc.interp0;
    const i1 = sc.interp1;
    parts.push([h8(sc.divDividend), h8(sc.divDivisor), dbits(sc.divQuotient), dbits(sc.divRemainder), h8(sc.divCSR),
      sc.ROE ? 1 : 0, sc.WOF ? 1 : 0].join(','));
    for (const it of [i0, i1]) {
      parts.push([dbits(it.accum0), dbits(it.accum1), h8(it.base0), h8(it.base1), h8(it.base2), h8(it.ctrl0),
        h8(it.ctrl1), h8(it.result0), h8(it.result1), h8(it.result2), h8(it.smresult0), h8(it.smresult1)].join(','));
    }
  }
  return parts.join(' ');
}

let snaps = 0;
function snap(c) {
  const core = mcu.core[c];
  const regs = core.regs;
  const s32 = new Uint32Array(regs.s.buffer);
  const st = mcu.ppb.coreState[c];
  const nv = [h8(st.nvicPending[0]), h8(st.nvicPending[1]), h8(st.nvicEnabled[0]), h8(st.nvicEnabled[1]),
    h8(st.nvicActive[0]), h8(st.nvicActive[1]), st.pendingSystick ? 1 : 0, st.pendingPendSV ? 1 : 0].join(',');
  let s = '';
  for (let i = 0; i < 32; i++) s += (s32[i] === 0 ? '0' : h8(s32[i])) + ',';
  event(`S${c} ${snaps} ${Array.from(regs.r).map(h8).join(',')} x=${h8(regs.xpsr)} pm=${regs.primask} ` +
    `bp=${regs.basepri} fm=${regs.faultmask} ct=${regs.control} msp=${h8(regs.msp)} psp=${h8(regs.psp)} ` +
    `fp=${h8(regs.fpscr)} s=${s} cyc=${core.cycles} w=${core.waiting ? 1 : 0} ev=${core.eventRegistered ? 1 : 0} ` +
    `nv=${nv} b=${bus.join(';')}`);
  bus = [];
  event(`sio ${sioState()}`);
  snaps++;
  if (snaps % chk === 0) {
    out.push(`chk ${snaps} ${eventIndex} ${h8(hash)}`);
  }
}

function wakeForMaskedInterrupt(core) {
  if (!core.waiting || !core.regs.primask) return false;
  const state = mcu.ppb.coreState[0];
  const mask = core.regs.basepri & 0xe0;
  const above = (priority) => mask === 0 || (priority & 0xe0) < mask;
  let pending = state.pendingSystick && state.systickIntEnable && above(state.shpr3 >>> 24);
  for (let irq = 0; irq < 52 && !pending; irq++) {
    const bank = irq >> 5;
    const bit = 1 << (irq & 31);
    pending = (state.nvicPending[bank] & state.nvicEnabled[bank] & bit) !== 0 && above(state.nvicPriority[irq] << 4);
  }
  if (pending) core.waiting = false;
  return pending;
}

function nothingCanWake() {
  const state = mcu.ppb.coreState[0];
  return state.nvicEnabled[0] === 0 && state.nvicEnabled[1] === 0
    && !(state.systickIntEnable && state.systickTimer.enable);
}

const core0 = mcu.core[0];
const core1 = mcu.core[1];
const end = ms * 1e6;
let booted = false;
let reason = 'time';
let steps = 0;
while (clock.nanos < end) {
  if (snaps >= max) {
    reason = 'max';
    break;
  }
  if (core0.waiting) {
    if (wakeForMaskedInterrupt(core0)) {
      event('wake');
      continue;
    }
    if (booted && nothingCanWake()) {
      reason = `finished ipsr=${core0.regs.xpsr & 0x1ff}`;
      break;
    }
    const nanos = clock.nanosToNextAlarm;
    if (nanos <= 0) {
      reason = 'sleeps';
      break;
    }
    clock.tick(Math.min(nanos, end - clock.nanos));
    event(`tick ns=${dbits(clock.nanos)}`);
    continue;
  }
  try {
    if (mode === 'step') {
      mcu.step();
      snap(0);
      snap(1);
    } else {
      mcu.currentCore = 0;
      const elapsed = core0.executeInstruction();
      snap(0);
      mcu.currentCore = 1;
      if (core1.waiting) {
        if (core1.cycles < core0.cycles) core1.cycles = core0.cycles;
      } else {
        while (core1.cycles < core0.cycles) {
          core1.executeInstruction();
          snap(1);
        }
      }
      mcu.stepThings(elapsed);
    }
  } catch (e) {
    event(`error ${e.message}`);
    reason = 'error';
    break;
  }
  steps++;
  event(`ns=${dbits(clock.nanos)}`);
  if (!booted && core0.PC >>> 0 >= 0x10000000 && core0.PC >>> 0 < 0x14000000) {
    booted = true;
    event(`booted ${h8(core0.PC)}`);
  }
  if (breakpoint !== null) {
    event(`breakpoint ${breakpoint}`);
    reason = 'breakpoint';
    break;
  }
}
event(`end ${reason} steps=${steps} snaps=${snaps}`);
out.push(`end ${reason} steps=${steps} snaps=${snaps} events=${eventIndex} hash=${h8(hash)} booted=${booted}`);
writeFileSync(outPath, out.join('\n') + '\n');
