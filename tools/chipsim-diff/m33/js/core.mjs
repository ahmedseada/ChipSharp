// Runs core-gen.mjs's cases on rp2350js's Cortex-M33 core and PPB with a fake chip, and writes the trace: the state
// after every step, the S registers, the PPB's state and core 1's when they change, every bus access, log line and
// exception. The C# runner's "core" writes the same trace from the port. Also writes <trace>.cov.json, what the cases
// reached (instruction classes, exceptions, faults), which scripts/diff.mjs sums with --coverage.
// usage: node js/core.mjs <cases.json> <trace.txt>
import { readFileSync, writeFileSync } from 'node:fs';
import { CortexM33Core, RPPPB2350, SimulationClock } from '../out/rp2350js-m33.mjs';

const SRAM_BASE = 0x20000000;
const SRAM_SIZE = 0x10000;
const hex = (n) => n.toString(16);
const f64 = new Float64Array(1);
const f64w = new Uint32Array(f64.buffer);
const dbits = (x) => {
  f64[0] = x;
  return f64w[1].toString(16).padStart(8, '0') + f64w[0].toString(16).padStart(8, '0');
};
const sanitize16 = (h) => ((h & 0xe000) === 0xe000 && (h & 0x1800) !== 0 ? h & ~0x1800 : h);
const sanitize32 = (w) => (sanitize16(w & 0xffff) | (sanitize16(w >>> 16) << 16)) >>> 0;
const isThumb32 = (h) => (h & 0xe000) === 0xe000 && (h & 0x1800) !== 0;
function openBus(a) {
  let h = Math.imul(a ^ 0x9e3779b9, 0x85ebca6b);
  h ^= h >>> 13;
  h = Math.imul(h, 0xc2b2ae35);
  h ^= h >>> 16;
  return sanitize32(h >>> 0);
}


const CLASSES = [
  ['ADCS', (o) => o >> 6 === 0x105], ['ADD Rd,SP,#', (o) => o >> 11 === 0x15], ['ADD SP,#', (o) => o >> 7 === 0x160],
  ['ADDS T1', (o) => o >> 9 === 0xe], ['ADDS T2', (o) => o >> 11 === 6], ['ADDS reg', (o) => o >> 9 === 0xc],
  ['ADD high', (o) => o >> 8 === 0x44], ['ADR', (o) => o >> 11 === 0x14], ['ANDS', (o) => o >> 6 === 0x100],
  ['ASRS imm', (o) => o >> 11 === 2], ['ASRS reg', (o) => o >> 6 === 0x104],
  ['B cond', (o) => o >> 12 === 0xd && ((o >> 9) & 7) !== 7], ['B', (o) => o >> 11 === 0x1c], ['BICS', (o) => o >> 6 === 0x10e],
  ['BKPT', (o) => o >> 8 === 0xbe], ['BLX reg', (o) => o >> 7 === 0x8f && (o & 7) === 0],
  ['BX', (o) => o >> 7 === 0x8e && (o & 7) === 0], ['CBZ/CBNZ', (o) => (o & 0xf500) === 0xb100],
  ['CMN', (o) => o >> 6 === 0x10b], ['CMP imm', (o) => o >> 11 === 5], ['CMP reg', (o) => o >> 6 === 0x10a],
  ['CMP high', (o) => o >> 8 === 0x45], ['CPS', (o) => (o & 0xffe8) === 0xb660], ['EORS', (o) => o >> 6 === 0x101],
  ['IT', (o) => o >> 8 === 0xbf && (o & 0xf) !== 0], ['hint', (o) => o >> 8 === 0xbf],
  ['LDMIA', (o) => o >> 11 === 0x19], ['LDR imm', (o) => o >> 11 === 0xd], ['LDR SP', (o) => o >> 11 === 0x13],
  ['LDR lit', (o) => o >> 11 === 9], ['LDR reg', (o) => o >> 9 === 0x2c], ['LDRB imm', (o) => o >> 11 === 0xf],
  ['LDRB reg', (o) => o >> 9 === 0x2e], ['LDRH imm', (o) => o >> 11 === 0x11], ['LDRH reg', (o) => o >> 9 === 0x2d],
  ['LDRSB', (o) => o >> 9 === 0x2b], ['LDRSH', (o) => o >> 9 === 0x2f], ['LSLS imm', (o) => o >> 11 === 0],
  ['LSLS reg', (o) => o >> 6 === 0x102], ['LSRS imm', (o) => o >> 11 === 1], ['LSRS reg', (o) => o >> 6 === 0x103],
  ['MOV high', (o) => o >> 8 === 0x46], ['MOVS', (o) => o >> 11 === 4], ['MULS', (o) => o >> 6 === 0x10d],
  ['MVNS', (o) => o >> 6 === 0x10f], ['ORRS', (o) => o >> 6 === 0x10c], ['POP', (o) => o >> 9 === 0x5e],
  ['PUSH', (o) => o >> 9 === 0x5a], ['REV', (o) => o >> 6 === 0x2e8], ['REV16', (o) => o >> 6 === 0x2e9],
  ['REVSH', (o) => o >> 6 === 0x2eb], ['RORS', (o) => o >> 6 === 0x107], ['NEGS', (o) => o >> 6 === 0x109],
  ['NOP 46c0', (o) => o === 0x46c0], ['SBCS', (o) => o >> 6 === 0x106], ['STMIA', (o) => o >> 11 === 0x18],
  ['STR imm', (o) => o >> 11 === 0xc], ['STR SP', (o) => o >> 11 === 0x12], ['STR reg', (o) => o >> 9 === 0x28],
  ['STRB imm', (o) => o >> 11 === 0xe], ['STRB reg', (o) => o >> 9 === 0x2a], ['STRH imm', (o) => o >> 11 === 0x10],
  ['STRH reg', (o) => o >> 9 === 0x29], ['SUB SP,#', (o) => o >> 7 === 0x161], ['SUBS T1', (o) => o >> 9 === 0xf],
  ['SUBS T2', (o) => o >> 11 === 7], ['SUBS reg', (o) => o >> 9 === 0xd], ['SVC', (o) => o >> 8 === 0xdf],
  ['SXTB', (o) => o >> 6 === 0x2c9], ['SXTH', (o) => o >> 6 === 0x2c8], ['TST', (o) => o >> 6 === 0x108],
  ['UDF', (o) => o >> 8 === 0xde], ['UXTB', (o) => o >> 6 === 0x2cb], ['UXTH', (o) => o >> 6 === 0x2ca],
];
const cov = {};
const inc = (k) => (cov[k] = (cov[k] ?? 0) + 1);
function classify(o) {
  for (const [name, test] of CLASSES) if (test(o)) return name;
  return 'undecoded';
}

class FakeChip {
  constructor(out) {
    this.out = out;
    this.sram = new Uint8Array(SRAM_SIZE);
    this.sram16 = new Uint16Array(this.sram.buffer);
    this.sram32 = new Uint32Array(this.sram.buffer);
    this.clock = new SimulationClock();
    this.clkSys = 150e6;
    this.currentCore = 0;
    this.logger = {
      debug: (c, m) => out.push(`L debug [${c}] ${m}`),
      info: (c, m) => out.push(`L info [${c}] ${m}`),
      warn: (c, m) => out.push(`L warn [${c}] ${m}`),
      error: (c, m) => out.push(`L error [${c}] ${m}`),
    };
    this.sio = {
      readUint32: (o, c) => { out.push(`SIO R ${hex(o >>> 0)} ${c}`); return 0; },
      writeUint32: (o, v, c) => out.push(`SIO W ${hex(o >>> 0)} ${hex(v >>> 0)} ${c}`),
    };
    this.ppb = new RPPPB2350(this, 'PPB');
    this.core = [new CortexM33Core(this, 'core0', 0), new CortexM33Core(this, 'core1', 1)];
    this.core[0].setOtherCore(this.core[1]);
    this.core[1].setOtherCore(this.core[0]);
  }

  onTrace(coreNumber, pc, tag) {
    this.out.push(`T ${coreNumber} ${hex(pc >>> 0)} ${tag}`);
  }

  inner32(a) {
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) return this.sram32[(a - SRAM_BASE) >>> 2];
    if (a >= 0xe0020000 && a < 0xe0030000) return this.ppb.readUint32ViaCore(a & 0xfffdffff & 0xffffff, this.currentCore);
    if (a >= 0xe0000000 && a < 0xe1000000) return this.ppb.readUint32ViaCore(a & 0xffffff, this.currentCore);
    return openBus(a);
  }

  inner16(a) {
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) return this.sram16[(a - SRAM_BASE) >>> 1];
    const value = this.inner32((a & 0xfffffffc) >>> 0);
    return a & 0x2 ? (value & 0xffff0000) >>> 16 : value & 0xffff;
  }

  inner8(a) {
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) return this.sram[a - SRAM_BASE];
    const value = this.inner16((a & 0xfffffffe) >>> 0);
    return (a & 0x1 ? (value & 0xff00) >>> 8 : value & 0xff) >>> 0;
  }

  innerW32(a, v) {
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) this.sram32[(a - SRAM_BASE) >>> 2] = v;
    else if (a >= 0xe0020000 && a < 0xe0030000) this.ppb.writeUint32ViaCore(a & 0xfffdffff & 0xffffff, v, this.currentCore);
    else if (a >= 0xe0000000 && a < 0xe1000000) this.ppb.writeUint32ViaCore(a & 0xffffff, v, this.currentCore);
  }

  readUint32(a) {
    a = a >>> 0;
    if (a & 3) {
      this.out.push(`U32 ${hex(a)}`);
      throw new Error(`unaligned word read from ${hex(a)}`);
    }
    const v = this.inner32(a);
    this.out.push(`R32 ${hex(a)} ${hex(v >>> 0)}`);
    return v;
  }

  readUint16(a) {
    a = a >>> 0;
    const v = this.inner16(a);
    this.out.push(`R16 ${hex(a)} ${hex(v >>> 0)}`);
    return v;
  }

  readUint8(a) {
    a = a >>> 0;
    const v = this.inner8(a);
    this.out.push(`R8 ${hex(a)} ${hex(v >>> 0)}`);
    return v;
  }

  writeUint32(a, v) {
    a = a >>> 0;
    if (a & 3) {
      this.out.push(`UW32 ${hex(a)}`);
      throw new Error(`unaligned word write to ${hex(a)}`);
    }
    this.out.push(`W32 ${hex(a)} ${hex(v >>> 0)}`);
    // the seam (IM33Chip) takes the value as a uint32: exception entry's `returnAddr & ~1` is a negative int32 from
    // 0x80000000 up, which rp2350js's chip would hand to the PPB as it is (seen only in a frame pushed into the PPB)
    this.innerW32(a, v >>> 0);
  }

  writeUint16(a, v) {
    a = a >>> 0;
    this.out.push(`W16 ${hex(a)} ${hex(v >>> 0)}`);
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) {
      this.sram16[(a - SRAM_BASE) >>> 1] = v;
      return;
    }
    const aligned = (a & 0xfffffffc) >>> 0;
    const shift = (a & 0x3) << 3;
    const original = this.inner32(aligned);
    this.innerW32(aligned, (original & ~(0xffff << shift)) | ((v & 0xffff) << shift));
  }

  writeUint8(a, v) {
    a = a >>> 0;
    this.out.push(`W8 ${hex(a)} ${hex(v >>> 0)}`);
    if (a >= SRAM_BASE && a < SRAM_BASE + SRAM_SIZE) {
      this.sram[a - SRAM_BASE] = v;
      return;
    }
    const aligned = (a & 0xfffffffc) >>> 0;
    const shift = (a & 0x3) << 3;
    const original = this.inner32(aligned);
    this.innerW32(aligned, (original & ~(0xff << shift)) | ((v & 0xff) << shift));
  }
}

function stateLine(ret, core, clock) {
  const g = core.regs;
  return `S ${ret} ${Array.from(g.r, hex).join(',')} x=${hex(g.xpsr >>> 0)} pm=${g.primask} bp=${g.basepri} ` +
    `fm=${g.faultmask} ct=${g.control} msp=${g.msp} psp=${g.psp} ml=${g.msplim} pl=${g.psplim} ` +
    `ns=${g.msp_ns},${g.psp_ns},${g.msplim_ns},${g.psplim_ns},${g.primask_ns},${g.basepri_ns},${g.faultmask_ns},` +
    `${g.control_ns} fp=${hex(g.fpscr >>> 0)} cy=${core.cycles} w=${+core.waiting} e=${+core.eventRegistered} ` +
    `iu=${+core.interruptsUpdated} sv=${+core.pendingSVCall} pf=${core.pendingFault} md=${core.currentMode} ` +
    `br=${core.breakRewind} ci=${hex(core.currentInstrAddr >>> 0)} sec=${+core.secure} t=${dbits(clock.nanos)}`;
}

function ppbLine(ppb, c) {
  const st = ppb.coreState[c];
  const h = (v) => hex(v >>> 0);
  const regions = (rs) => rs.map((r) => `${h(r.rbar)}/${h(r.rlar)}`).join(',');
  return `P${c} np=${h(st.nvicPending[0])},${h(st.nvicPending[1])} ne=${h(st.nvicEnabled[0])},${h(st.nvicEnabled[1])} ` +
    `na=${h(st.nvicActive[0])},${h(st.nvicActive[1])} pr=${Array.from(st.nvicPriority, hex).join('')} ` +
    `nmi=${+st.pendingNMI} psv=${+st.pendingPendSV} pst=${+st.pendingSystick} vtor=${h(st.vtor)} aircr=${h(st.aircr)} ` +
    `scr=${h(st.scr)} ccr=${h(st.ccr)} shcsr=${h(st.shcsr)} cfsr=${h(st.cfsr)} hfsr=${h(st.hfsr)} cpacr=${h(st.cpacr)} ` +
    `shpr2=${h(st.shpr2)} shpr3=${h(st.shpr3)} fpccr=${h(st.fpccr)} fpcar=${h(st.fpcar)} fpdscr=${h(st.fpdscr)} ` +
    `mpu=${h(st.mpuCtrl)},${h(st.mpuRnr)},${regions(st.mpuRegions)},${h(st.mpuMair[0])},${h(st.mpuMair[1])} ` +
    `sau=${h(st.sauCtrl)},${h(st.sauRnr)},${regions(st.sauRegions)},${h(st.sfsr)},${h(st.sfar)} ` +
    `st=${+st.systickCountFlag},${+st.systickClkSource},${+st.systickIntEnable},${st.systickReload},` +
    `${+st.systickTimer.enable},${st.systickTimer.counter},${dbits(st.systickTimer.rawCounter)} ` +
    `dcp=${Array.from(st.dcpHalves, hex).join(',')},${st.dcpStatus},${h(st.rcpSalt)},${+st.rcpSaltValid},${st.rcpCount}`;
}

const cases = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const out = [];
const consoleWarn = console.warn;
console.warn = (m) => out.push(`CW ${m}`);
let steps = 0;
for (const c of cases) {
  out.push(`CASE ${c.seed}`);
  const chip = new FakeChip(out);
  let x = c.fill >>> 0;
  for (let i = 0; i < SRAM_SIZE / 4; i++) {
    x ^= x << 13; x >>>= 0;
    x ^= x >>> 17;
    x ^= x << 5; x >>>= 0;
    chip.sram32[i] = sanitize32(x);
  }
  c.code.forEach((h, i) => { chip.sram16[c.codeAt / 2 + i] = h; });
  c.stubs.forEach((h, i) => { chip.sram16[c.stubsAt / 2 + i] = h; });
  c.vectors.forEach((v, i) => { chip.sram32[0xf000 / 4 + i] = v; });
  const core = chip.core[0];
  const g = core.regs;
  const q = c.regs;
  g.r.set(q.r);
  Object.assign(g, {
    xpsr: q.xpsr, primask: q.primask, basepri: q.basepri, faultmask: q.faultmask, control: q.control, msp: q.msp,
    psp: q.psp, msplim: q.msplim, psplim: q.psplim, msp_ns: q.mspNs, psp_ns: q.pspNs, msplim_ns: q.msplimNs,
    psplim_ns: q.psplimNs, primask_ns: q.primaskNs, basepri_ns: q.basepriNs, faultmask_ns: q.faultmaskNs,
    control_ns: q.controlNs, fpscr: q.fpscr,
  });
  new Uint32Array(g.s.buffer).set(q.s);
  for (const k of [0, 1]) {
    chip.core[k].onBreak = (code) => out.push(`B${k} ${code}`);
    chip.core[k].blTaken = (cc, blx) => out.push(`BL ${cc.coreIndex} ${+blx}`);
  }
  if (c.fix) {
    const ppb = chip.ppb;
    const read = ppb.readUint32ViaCore.bind(ppb);
    const write = ppb.writeUint32ViaCore.bind(ppb);
    const moved = (offset) => (offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
      : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset);
    ppb.readUint32ViaCore = (offset, k) => read(moved(offset), k);
    ppb.writeUint32ViaCore = (offset, value, k) => write(moved(offset), value, k);
  }
  {
    const entry = core.exceptionEntry.bind(core);
    core.exceptionEntry = (n) => {
      const st = chip.ppb.coreState[0];
      const cfsr = st.cfsr;
      inc(`entry ${n < 16 ? n : 'irq'}`);
      if (n === 3 && g.ipsr === 3) inc('entry lockup (HardFault in HardFault)');
      if (g.control & 4) inc(st.fpccr & 0x40000000 ? 'entry FP frame lazy' : 'entry FP frame stacked');
      if (g.ipsr === 0 && (g.control & 2)) inc('entry from PSP');
      if ((g.r[13] & 7) !== 0) inc('entry padded');
      if (g.r[13] >= 0x80000000) inc('entry SP >= 0x80000000');
      if (g.ipsr !== 0) inc('entry nested');
      entry(n);
      if ((st.cfsr & ~cfsr) & 0x100000) inc('entry STKOF');
    };
    const ret = core.exceptionReturn.bind(core);
    core.exceptionReturn = (e) => {
      const cfsr = chip.ppb.coreState[0].cfsr;
      inc(`return to ${e & 8 ? 'thread' : 'handler'}${e & 4 ? ' psp' : ''}${e & 0x10 ? '' : ' FP frame'}`);
      ret(e);
      if ((chip.ppb.coreState[0].cfsr & ~cfsr) & 0x20000) inc('return INVPC');
    };
    const flush = core.flushLazyFp.bind(core);
    core.flushLazyFp = () => { inc('flushLazyFp'); flush(); };
    const fault = core.deliverFault.bind(core);
    core.deliverFault = (f) => { inc(`deliverFault ${f}`); fault(f); };
  }
  const clock = chip.clock;
  let lastF = '';
  const lastP = ['', ''];
  let lastC1 = '';
  const extras = () => {
    const f = `F ${Array.from(new Uint32Array(g.s.buffer), hex).join(',')}`;
    if (f !== lastF) { out.push(f); lastF = f; }
    for (const k of [0, 1]) {
      const p = ppbLine(chip.ppb, k);
      if (p !== lastP[k]) { out.push(p); lastP[k] = p; }
    }
    const c1 = chip.core[1];
    const l1 = `C1 w=${+c1.waiting} e=${+c1.eventRegistered} iu=${+c1.interruptsUpdated}`;
    if (l1 !== lastC1) { out.push(l1); lastC1 = l1; }
  };
  let stopped = false;
  for (const a of c.actions) {
    if (stopped) break;
    switch (a[0]) {
      case 'vw': chip.ppb.writeUint32ViaCore(a[2], a[3], a[1]); break;
      case 'vr': out.push(`VR ${hex(chip.ppb.readUint32ViaCore(a[2], a[1]) >>> 0)}`); break;
      case 'r':
        try {
          if (a[1] === 8) chip.readUint8(a[2]); else if (a[1] === 16) chip.readUint16(a[2]); else chip.readUint32(a[2]);
        } catch (e) { out.push(`X ${e.message}`); }
        break;
      case 'w':
        try {
          if (a[1] === 8) chip.writeUint8(a[2], a[3]); else if (a[1] === 16) chip.writeUint16(a[2], a[3]);
          else chip.writeUint32(a[2], a[3]);
        } catch (e) { out.push(`X ${e.message}`); }
        break;
      case 'i': core.setInterrupt(a[1], a[2] !== 0); break;
      case 'wk': core.waiting = false; break;
      case 't': clock.tick(a[1]); break;
      case 'f': chip.ppb.setSystickFrequency(a[1]); break;
      case 'reset':
        try { core.reset(a[1] !== 0); } catch (e) { out.push(`X ${e.message}`); }
        break;
      case 'u': {
        if (!core.waiting) { out.push('U skip'); break; } // a running core could reach a Thumb-32 instruction inside
        const before = core.cycles;
        try { core.executeInstructionsUpTo(core.cycles + a[1]); } catch (e) { out.push(`X ${e.message}`); }
        clock.tick(((core.cycles - before) * 1e9) / chip.clkSys);
        out.push(stateLine('u', core, clock));
        break;
      }
      case 's':
        for (let n = 0; n < a[1]; n++) {
          if (!core.waiting) {
            const pc = (g.pc & ~1) >>> 0;
            if (pc >= 0xe0000000 && pc < 0xe1000000) { out.push('STOP ppbfetch'); stopped = true; break; }
            const half = pc >= SRAM_BASE && pc < SRAM_BASE + SRAM_SIZE ? chip.sram16[(pc - SRAM_BASE) >>> 1]
              : (pc & 2 ? openBus((pc & ~3) >>> 0) >>> 16 : openBus((pc & ~3) >>> 0) & 0xffff);
            if (isThumb32(half)) { out.push('STOP t32'); stopped = true; break; }
            inc(classify(half));
            if (g.itState !== 0) inc('in IT block');
            inc(pc >= SRAM_BASE && pc < SRAM_BASE + SRAM_SIZE ? 'pc in SRAM' : 'pc in open bus');
          }
          let ret;
          try {
            ret = core.executeInstruction();
            clock.tick((ret * 1e9) / chip.clkSys);
          } catch (e) {
            ret = 'x';
            out.push(`X ${e.message}`);
          }
          steps++;
          out.push(stateLine(ret, core, clock));
          extras();
        }
        break;
    }
  }
  let hsh = 0x811c9dc5;
  for (let i = 0; i < SRAM_SIZE; i++) hsh = Math.imul(hsh ^ chip.sram[i], 16777619);
  out.push(`M ${hex(hsh >>> 0)}`);
}
console.warn = consoleWarn;
writeFileSync(process.argv[3], out.join('\n') + '\n');
console.error(`${cases.length} cases, ${steps} steps, ${out.length} lines`);
for (const l of out) { const k = l.split(' ')[0]; if (k === 'X') inc('throw: ' + l.slice(2).replace(/0x-?[0-9a-f]+/g, '#').replace(/ [0-9a-f]+$/, ' #')); else if (['T', 'CW', 'B0', 'BL', 'VR'].includes(k)) inc('line ' + k); else if (k === 'L') inc('logger ' + l.split(' ')[1]); else if (/^[RW](8|16|32)$/.test(k) && parseInt(l.split(' ')[1], 16) >= 0xe0000000 && parseInt(l.split(' ')[1], 16) < 0xe1000000) inc('PPB access ' + k); }
writeFileSync(process.argv[3] + '.cov.json', JSON.stringify(cov));
