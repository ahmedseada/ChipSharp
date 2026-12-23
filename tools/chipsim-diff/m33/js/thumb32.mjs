// One Thumb-32 instruction per case (the FPU's and the coprocessors' among them), run by rp2350js's executeThumb32 on a
// fake chip from a random state. Writes each case's input and output words; the C# runner's "thumb32" runs the same
// input through ExecuteThumb32.Execute and compares. group: only that group of instructions (13 the FPU, 14 the
// coprocessors, 15 the rare ones; see groups below). PROGRAM=k in the environment: the same k instructions over and
// over, so that V8 optimises them. The FPU's bits follow V8's tier: run Node with --max-opt=2 or --jitless.
// usage: node --max-opt=2 js/thumb32.mjs <cases> <seed> <out> [group]
import { writeFileSync } from 'node:fs';
import { executeThumb32 } from '../out/rp2350js-m33.mjs';
import { RAM, fakeChip } from './fake-chip.mjs';
const N = +process.argv[2], seed0 = +process.argv[3] >>> 0, outPath = process.argv[4];
const onlyGroup = process.argv[5] !== undefined ? +process.argv[5] : -1;
const RAMSIZE = 0x1000;
const { rnd, R, ram, ramInit, mix, counts, st, core, regs, sbits, fbits, ival, dval, groups } =
  fakeChip(seed0, RAMSIZE, [0, RAMSIZE, 0x800]);
const IN = 88, OUT = 108;
const buf = Buffer.alloc(4 * RAMSIZE / 4 + N * (IN + OUT) * 4);
let p = 0;
function w(v) { buf.writeUInt32LE(v >>> 0, p); p += 4; }
function wi(v) { buf.writeInt32LE(v | 0, p); p += 4; }
const f64 = new Float64Array(1), w64 = new Uint32Array(f64.buffer);
function wd(v) { f64[0] = v; w(w64[0]); w(w64[1]); }
for (let i = 0; i < RAMSIZE; i += 4) w(ramInit[i] | (ramInit[i + 1] << 8) | (ramInit[i + 2] << 16) | (ramInit[i + 3] << 24));
const groupCount = new Array(groups.length).fill(0);
const PROGRAM = +(process.env.PROGRAM || 0);
const program = [];
for (let i = 0; i < PROGRAM; i++) { const g = onlyGroup >= 0 ? onlyGroup : R(groups.length); program.push([g, groups[g]()]); }
for (let c = 0; c < N; c++) {
  let g, hw0, hw1;
  if (PROGRAM) { [g, [hw0, hw1]] = program[c % PROGRAM]; } else { g = onlyGroup >= 0 ? onlyGroup : R(groups.length); [hw0, hw1] = groups[g](); }
  groupCount[g]++;
  const opcodePC = (RAM + 0x100 + (R(64) << 1)) >>> 0;
  ram.set(ramInit);
  regs.reset();
  for (let i = 0; i < 15; i++) regs.r[i] = ival();
  regs.r[13] = (RAM + 0xc00 + (R(64) << 2)) >>> 0;
  regs.r[15] = (opcodePC + 4) >>> 0;
  for (let i = 0; i < 32; i++) sbits[i] = fbits();
  regs.fpscr = R(3) === 0 ? 0 : (R(2) ? (rnd() & 0xf000019f) >>> 0 : rnd());
  regs.xpsr = ((rnd() & 0xf8000000) | 0x01000000 | (R(10) === 0 ? 3 + R(20) : 0)) >>> 0;
  const s0 = st[0], s1 = st[1];
  s0.cpacr = R(12) === 0 ? rnd() : 0x00ffcf03;
  regs.primask = R(2); regs.basepri = R(4) === 0 ? R(256) : 0; regs.faultmask = R(8) === 0 ? 1 : 0; regs.control = R(4);
  regs.msp = regs.r[13]; regs.psp = (RAM + 0xa00 + (R(64) << 2)) >>> 0;
  if (regs.control & 2 && !regs.inHandlerMode()) { regs.psp = regs.r[13]; regs.msp = (RAM + 0xb00) >>> 0; }
  regs.msplim = R(8) === 0 ? (RAM + 0xd00) : 0; regs.psplim = 0;
  regs.msp_ns = 0; regs.psp_ns = 0; regs.msplim_ns = 0; regs.psplim_ns = 0; regs.primask_ns = 0; regs.basepri_ns = 0; regs.faultmask_ns = 0; regs.control_ns = 0;
  for (let i = 0; i < 8; i++) { const [lo, hi] = dval(); s0.dcpHalves[2 * i] = lo; s0.dcpHalves[2 * i + 1] = hi; }
  s0.dcpStatus = R(16); s0.rcpSalt = rnd(); s0.rcpSaltValid = R(2) === 1; s0.rcpCount = R(3) === 0 ? (((hw0 & 0xf) << 4) | (hw1 & 0xf)) : R(256);
  s1.rcpSalt = rnd(); s1.rcpSaltValid = R(2) === 1; s1.rcpCount = 0;
  core.secure = R(4) !== 0;
  s0.cfsr = R(6) === 0 ? (1 << 21) : 0; s0.shcsr = R(2) ? 0x70000 : 0; s0.vtor = R(2) ? RAM : 0; s0.hfsr = 0; s0.fpccr = 0; s0.fpcar = 0;
  core.pendingFault = -1; core.interruptsUpdated = false; core.eventRegistered = false; core.currentMode = regs.inHandlerMode() ? 1 : 0;
  core.currentInstrAddr = opcodePC;
  // input
  w(hw0); w(hw1); w(opcodePC); for (let i = 0; i < 16; i++) w(regs.r[i]); for (let i = 0; i < 32; i++) w(sbits[i]);
  w(regs.fpscr); w(regs.xpsr); w(s0.cpacr); w(regs.primask); w(regs.basepri); w(regs.faultmask); w(regs.control);
  w(regs.msp); w(regs.psp); w(regs.msplim); w(regs.psplim); for (let i = 0; i < 16; i++) w(s0.dcpHalves[i]);
  w(s0.dcpStatus); w(s0.rcpSalt); w(s0.rcpSaltValid ? 1 : 0); w(s0.rcpCount); w(s1.rcpSalt); w(s1.rcpSaltValid ? 1 : 0);
  w(core.secure ? 1 : 0); w(s0.cfsr); w(s0.shcsr); w(s0.vtor);
  // run
  counts.reset();
  let ret = 0, threw = 0;
  try { ret = executeThumb32(core, opcodePC, hw0, hw1); } catch (e) { threw = 1; counts.warnHash = mix(counts.warnHash, 0xdead); }
  // output
  wi(ret); w(threw); for (let i = 0; i < 16; i++) w(regs.r[i]); for (let i = 0; i < 32; i++) w(sbits[i]);
  w(regs.fpscr); w(regs.xpsr); w(s0.cfsr); wi(core.pendingFault); w(core.secure ? 1 : 0); w(core.interruptsUpdated ? 1 : 0);
  wd(regs.msp); wd(regs.psp);
  for (const v of [regs.primask, regs.basepri, regs.faultmask, regs.control, regs.msplim, regs.psplim, regs.msp_ns, regs.psp_ns, regs.msplim_ns, regs.psplim_ns, regs.primask_ns, regs.basepri_ns, regs.faultmask_ns, regs.control_ns]) wi(v);
  for (let i = 0; i < 16; i++) w(s0.dcpHalves[i]);
  w(s0.dcpStatus); w(s0.rcpSalt); w(s0.rcpSaltValid ? 1 : 0); wi(s0.rcpCount); w(s1.rcpSalt); w(s1.rcpSaltValid ? 1 : 0); wi(s1.rcpCount);
  w(counts.blCount); w(counts.wHash); w(counts.wCount); w(counts.warnHash); w(counts.warnCount); w(s0.hfsr); w(s0.fpccr); w(s0.fpcar); w(core.currentMode); w(core.eventRegistered ? 1 : 0);
  w(0);
}
writeFileSync(outPath, buf.subarray(0, p));
console.log(`gen: ${N} cases, seed ${seed0}, per group ${groupCount.join(' ')}`);
