// Random programs in RAM (Thumb-16 and Thumb-32, the FPU, the coprocessors, setup.mjs's patched instructions,
// exceptions taken and returned) run by rp2350js's CortexM33Core.executeInstruction on thumb32.mjs's fake chip; writes
// each program's start (state and RAM) and the state after every instruction. The C# runner's "programs" runs the same
// through CortexM33Core.ExecuteInstruction and compares. Run Node with --max-opt=2 or --jitless (the FPU's bits).
// usage: node --max-opt=2 js/programs.mjs <programs> <steps> <seed> <out>
import { closeSync, openSync, writeSync } from 'node:fs';
import { CortexM33Core } from '../out/rp2350js-m33.mjs';
import { RAM, fakeChip } from './fake-chip.mjs';
const N = +process.argv[2], STEPS = +process.argv[3], seed0 = +process.argv[4] >>> 0, outPath = process.argv[5];
const RAMSIZE = 0x8000;
const { rnd, R, reg, lowishReg, ram, ram16, ram32, mix, counts, chip, makeState, st, core, regs, sbits, fbits, ival, dval,
  groups } = fakeChip(seed0, RAMSIZE, [0x2000, 0x5000, 0x4000]);

let breakCount = 0, breakHash = 0, traceCount = 0;
core.onBreak = (code) => { breakCount++; breakHash = mix(breakHash, code); };
chip.onTrace = (coreNumber, pc, tag) => { traceCount++; for (let i = 0; i < tag.length; i++) breakHash = mix(breakHash, tag.charCodeAt(i)); };
const CODE = RAM + 0x200, CODESIZE = 0x4000;
// the file is written as it grows, 16 MB at a time, so that a long run stays small in memory
const fd = openSync(outPath, 'w');
const cur = Buffer.alloc(1 << 24);
let p = 0;
function w(v) { if (p + 4 > cur.length) { writeSync(fd, cur, 0, p); p = 0; } cur.writeUInt32LE(v >>> 0, p); p += 4; }
const f64 = new Float64Array(1), w64 = new Uint32Array(f64.buffer);
function wd(v) { f64[0] = v; w(w64[0]); w(w64[1]); }
function thumb16() {
  const k = R(100);
  if (k < 6) return 0xbf00 | (R(14) << 4) | (1 + R(15)); // IT
  if (k < 12) return 0x4770; // BX LR
  if (k < 14) return 0xbd00 | R(256); // POP {..., PC}
  if (k < 15) return 0xdf00 | R(256); // SVC
  if (k < 18) return 0xb500 | R(256); // PUSH {..., LR}
  let h; do { h = R(0x10000); } while ((h & 0xe000) === 0xe000 && (h & 0x1800) !== 0);
  return h;
}
// setup.mjs's patched instructions, often
function patched() {
  const lo = lowishReg, rgs = reg;
  switch (R(8)) {
    case 0: return [0xfbe0 | rgs(), (lo() << 12) | (lo() << 8) | rgs()]; // UMLAL
    case 1: return [0xfbc0 | rgs(), (lo() << 12) | (lo() << 8) | rgs()]; // SMLAL
    case 2: return [0xfbe0 | rgs(), (lo() << 12) | (lo() << 8) | 0x60 | rgs()]; // UMAAL
    case 3: return [0xf160 | (R(2) << 4) | (R(2) << 10) | rgs(), (R(8) << 12) | (lo() << 8) | R(256)]; // SBC(S) immediate
    case 4: return [0xeb60 | (R(2) << 4) | rgs(), (R(8) << 12) | (lo() << 8) | (R(4) << 6) | (R(4) << 4) | rgs()]; // SBC(S) register
    case 5: return [0xeac0 | rgs(), (R(8) << 12) | (lo() << 8) | (R(4) << 6) | (R(2) << 5) | rgs()]; // PKHBT, PKHTB
    default: return [0xec40 | (R(2) << 4) | lo(), (lo() << 12) | 0xb10 | (R(4) === 0 ? 0x20 : 0) | R(16)]; // VMOV core <-> double
  }
}
let totalSteps = 0, threws = 0;
const stats = { exc: 0, excFp: 0, ret: 0, retFp: 0, lazyFlush: 0, t32: 0, t16: 0, inIt: 0, t32InIt: 0, fpu: 0, fpuInHandler: 0, dcp: 0, rcp: 0, gpioc: 0,
  patched: 0, ldst32InHandler: 0, nmi: 0, svc: 0, irq: 0 };
{ const e = core.exceptionEntry.bind(core), r = core.exceptionReturn.bind(core), f = core.flushLazyFp.bind(core);
  core.exceptionEntry = (n) => { stats.exc++; if (regs.control & 4) stats.excFp++; if (n === 2) stats.nmi++; if (n === 11) stats.svc++; if (n >= 16) stats.irq++; e(n); };
  core.exceptionReturn = (x) => { stats.ret++; if ((x & 0x10) === 0) stats.retFp++; r(x); };
  core.flushLazyFp = () => { if (st[0].fpccr & 1) stats.lazyFlush++; f(); }; }
function countStep() {
  const pc = regs.pc & ~1; const h0 = chip.readUint16(pc), h1 = chip.readUint16(pc + 2);
  const wide = (h0 & 0xe000) === 0xe000 && (h0 & 0x1800) !== 0; const inIt = regs.itState !== 0;
  if (inIt) stats.inIt++;
  if (pc >= CODE && pc < CODE + CODESIZE) stats.inCode = (stats.inCode || 0) + 1;
  if (!wide) { stats.t16++; return; }
  stats.t32++; if (inIt) stats.t32InIt++;
  const cp = (h1 >>> 8) & 0xf, isCp = (h0 & 0xec00) === 0xec00;
  if (isCp && (cp === 10 || cp === 11)) { stats.fpu++; if (regs.ipsr) stats.fpuInHandler++; }
  if (isCp && (cp === 4 || cp === 5)) stats.dcp++;
  if (isCp && cp === 7) stats.rcp++;
  if (isCp && cp === 0) stats.gpioc++;
  if ((h0 & 0xffe0) === 0xfbe0 || (h0 & 0xfff0) === 0xfbc0 || (h0 & 0xffe0) === 0xf160 || (h0 & 0xffe0) === 0xeb60 || (h0 & 0xfff0) === 0xeac0 || ((h0 & 0xffe0) === 0xec40 && cp === 11)) stats.patched++;
  if (regs.ipsr && ((h0 & 0xfe00) === 0xf800 || (h0 & 0xfe40) === 0xe840 || (h0 & 0xfe40) === 0xe800)) stats.ldst32InHandler++;
}
// a probe core on a chip of its own, to leave out the encodings rp2350js does not decode (they throw at once)
const probeWords = [0, 0];
const probeState = makeState(); probeState.cpacr = 0x00ffcf03;
const probeChip = { readUint32: () => 0, readUint16: (a) => (a === 0x20000100 ? probeWords[0] : a === 0x20000102 ? probeWords[1] : 0),
  readUint8: () => 0, writeUint32() {}, writeUint16() {}, writeUint8() {}, sio: { readUint32: () => 0, writeUint32() {} },
  logger: { warn() {}, info() {}, debug() {}, error() {} }, onTrace() {}, ppb: { coreState: [probeState, probeState] } };
const probe = new CortexM33Core(probeChip, 'probe', 0);
probe.setOtherCore(new CortexM33Core(probeChip, 'probe1', 1));
function decodes(h0, h1) {
  probe.regs.reset(); probe.waiting = false; probe.interruptsUpdated = false; probe.pendingFault = -1; probeState.cfsr = 0;
  probe.regs.pc = 0x20000100; probe.regs.sp = 0x20000800; probeWords[0] = h0; probeWords[1] = h1;
  try { probe.executeInstruction(); } catch (e) { if (String(e.message).startsWith('Unimplemented')) return false; }
  return true;
}
const groupsNoAny = groups.length - 1;
for (let c = 0; c < N; c++) {
  // RAM: random data, a vector table at its start, then the program
  for (let i = 0; i < RAMSIZE; i += 4) { const v = R(2) ? rnd() : (CODE + (R(CODESIZE >>> 1) << 1)) | 1; ram[i] = v; ram[i + 1] = v >>> 8; ram[i + 2] = v >>> 16; ram[i + 3] = v >>> 24; }
  for (let i = 1; i < 0x80; i++) ram32[i] = (CODE + (R(CODESIZE >>> 1) << 1)) | 1;
  ram32[0] = RAM + 0x7f00;
  for (let a = 0; a < CODESIZE;) {
    if (R(10) < 7 && a + 4 <= CODESIZE) {
      let h0, h1;
      do {
        const g = R(groupsNoAny);
        if (g === 2) { const off = R(0x4000) - 0x2000; const s = off < 0 ? 1 : 0, imm = off & 0x1fffff; // a branch near by
          h0 = 0xf000 | (s << 10) | (R(3) === 0 ? (R(14) << 6) | ((imm >>> 11) & 0x3f) : (imm >>> 11) & 0x3ff); h1 = 0x8000 | (R(3) << 12) | (s ? 0x2800 : 0) | (imm & 0x7ff); }
        else [h0, h1] = R(5) === 0 ? patched() : groups[g]();
      } while (!decodes(h0, h1));
      ram16[(CODE - RAM + a) >>> 1] = h0; ram16[(CODE - RAM + a + 2) >>> 1] = h1; a += 4;
    } else { let h; do { h = thumb16(); } while (!decodes(h, 0)); ram16[(CODE - RAM + a) >>> 1] = h; a += 2; }
  }
  core.reset();
  core.cycles = 0;
  for (let i = 0; i < 13; i++) regs.r[i] = R(10) < 6 ? (RAM + 0x4400 + (R(0xb00) << 2)) >>> 0 : R(4) === 0 ? (CODE + (R(CODESIZE >>> 1) << 1)) | 1 : ival();
  regs.r[14] = (CODE + (R(CODESIZE >>> 1) << 1)) | 1;
  for (let i = 0; i < 32; i++) sbits[i] = fbits();
  regs.fpscr = R(3) === 0 ? 0 : (R(2) ? (rnd() & 0xf000019f) >>> 0 : rnd());
  regs.xpsr = ((rnd() & 0xf8000000) | 0x01000000) >>> 0;
  const s0 = st[0], s1 = st[1];
  for (const s of st) { s.nvicPending = [0, 0]; s.nvicEnabled = [0, 0]; s.nvicActive = [0, 0]; s.nvicPriority.fill(0); s.pendingNMI = false; s.pendingPendSV = false; s.pendingSystick = false; s.shpr2 = 0; s.shpr3 = 0; s.fpdscr = 0; }
  s0.cpacr = R(12) === 0 ? rnd() : 0x00ffcf03;
  regs.primask = R(4) === 0 ? 1 : 0; regs.basepri = R(6) === 0 ? R(256) : 0; regs.faultmask = R(10) === 0 ? 1 : 0;
  regs.control = (R(4) === 0 ? 2 : 0) | (R(2) === 0 ? 4 : 0);
  s0.nvicPending = [R(3) === 0 ? rnd() : 0, R(4) === 0 ? rnd() & 0xfffff : 0]; s0.nvicEnabled = [R(2) ? rnd() : 0, R(2) ? rnd() & 0xfffff : 0];
  for (let i = 0; i < 52; i++) s0.nvicPriority[i] = R(16);
  s0.pendingNMI = R(20) === 0; s0.pendingPendSV = R(6) === 0; s0.pendingSystick = R(6) === 0; core.pendingSVCall = R(8) === 0;
  s0.shpr2 = rnd(); s0.shpr3 = rnd(); core.interruptsUpdated = R(2) === 0;
  regs.msp = (RAM + 0x7f00 - (R(64) << 2)) >>> 0; regs.psp = (RAM + 0x7000 - (R(64) << 2)) >>> 0;
  regs.r[13] = (regs.control & 2) ? regs.psp : regs.msp;
  regs.msplim = 0; regs.psplim = 0;
  for (let i = 0; i < 8; i++) { const [lo, hi] = dval(); s0.dcpHalves[2 * i] = lo; s0.dcpHalves[2 * i + 1] = hi; }
  s0.dcpStatus = R(16); s0.rcpSalt = rnd(); s0.rcpSaltValid = R(2) === 1; s0.rcpCount = R(256);
  s1.rcpSalt = rnd(); s1.rcpSaltValid = R(2) === 1; s1.rcpCount = 0;
  core.secure = R(4) !== 0;
  s0.cfsr = 0; s0.shcsr = R(2) ? 0x70000 : 0; s0.vtor = RAM; s0.hfsr = 0; s0.fpccr = R(2) === 0 ? 0x40000000 : 0; s0.fpcar = 0;
  const pc0 = (CODE + (R(64) << 1)) >>> 0;
  regs.pc = pc0;
  // the program's start
  w(0x50524f47); w(c);
  for (let i = 0; i < 16; i++) w(regs.r[i]); for (let i = 0; i < 32; i++) w(sbits[i]);
  w(regs.fpscr); w(regs.xpsr); w(s0.cpacr); w(regs.primask); w(regs.control); w(regs.msp); w(regs.psp);
  for (let i = 0; i < 16; i++) w(s0.dcpHalves[i]);
  w(s0.dcpStatus); w(s0.rcpSalt); w(s0.rcpSaltValid ? 1 : 0); w(s0.rcpCount); w(s1.rcpSalt); w(s1.rcpSaltValid ? 1 : 0);
  w(core.secure ? 1 : 0); w(s0.shcsr); w(s0.fpccr);
  w(regs.basepri); w(regs.faultmask); w(s0.nvicPending[0]); w(s0.nvicPending[1]); w(s0.nvicEnabled[0]); w(s0.nvicEnabled[1]);
  for (let i = 0; i < 52; i += 4) w(s0.nvicPriority[i] | (s0.nvicPriority[i + 1] << 8) | (s0.nvicPriority[i + 2] << 16) | (s0.nvicPriority[i + 3] << 24));
  w(s0.pendingNMI ? 1 : 0); w(s0.pendingPendSV ? 1 : 0); w(s0.pendingSystick ? 1 : 0); w(core.pendingSVCall ? 1 : 0); w(s0.shpr2); w(s0.shpr3); w(core.interruptsUpdated ? 1 : 0);
  for (let i = 0; i < RAMSIZE / 4; i++) w(ram32[i]);
  let waitingSteps = 0, progThrows = 0;
  for (let step = 0; step < STEPS; step++) {
    counts.reset(); breakCount = 0; breakHash = 0; traceCount = 0;
    let ret = 0, threw = 0, msgHash = 0;
    countStep();
    try { ret = core.executeInstruction(); } catch (e) { threw = 1; const m = String(e.message); if (process.env.SHOWTHROW) console.log(m); for (let i = 0; i < m.length; i++) msgHash = mix(msgHash, m.charCodeAt(i)); }
    totalSteps++;
    w(0x53544550); wi(ret); w(threw); w(msgHash);
    for (let i = 0; i < 16; i++) w(regs.r[i]); for (let i = 0; i < 32; i++) w(sbits[i]);
    w(regs.fpscr); w(regs.xpsr); w(s0.cfsr); wi(core.pendingFault); w(core.secure ? 1 : 0); w(core.interruptsUpdated ? 1 : 0);
    wd(regs.msp); wd(regs.psp); wd(core.cycles);
    for (const v of [regs.primask, regs.basepri, regs.faultmask, regs.control, regs.msplim, regs.psplim, regs.msp_ns, regs.psp_ns, regs.msplim_ns, regs.psplim_ns, regs.primask_ns, regs.basepri_ns, regs.faultmask_ns, regs.control_ns]) wi(v);
    for (let i = 0; i < 16; i++) w(s0.dcpHalves[i]);
    w(s0.dcpStatus); w(s0.rcpSalt); w(s0.rcpSaltValid ? 1 : 0); wi(s0.rcpCount); w(s1.rcpSalt); w(s1.rcpSaltValid ? 1 : 0); wi(s1.rcpCount);
    w(counts.blCount); w(counts.wHash); w(counts.wCount); w(counts.warnHash); w(counts.warnCount); w(s0.hfsr); w(s0.fpccr); w(s0.fpcar); w(core.currentMode); w(core.eventRegistered ? 1 : 0);
    w(core.waiting ? 1 : 0); w(core.currentInstrAddr); wi(core.breakRewind); w(breakCount); w(breakHash); w(traceCount); w(core.pendingSVCall ? 1 : 0);
    w(s0.nvicActive[0]); w(s0.nvicActive[1]); w(s0.nvicPending[0]); w(s0.pendingNMI ? 1 : 0); w(s0.nvicPending[1]); w(s0.pendingPendSV ? 1 : 0); w(s0.pendingSystick ? 1 : 0);
    // a PC that left the program goes back into it, the same on both sides (the new PC is in the record)
    let repc = 0;
    if (!((regs.pc & ~1) >= CODE && (regs.pc & ~1) < CODE + CODESIZE)) { repc = (CODE + (R(CODESIZE >>> 1) << 1)) >>> 0; regs.pc = repc; stats.repc = (stats.repc || 0) + 1; }
    w(repc);
    if (threw) { threws++; if (++progThrows >= 30) break; }
    waitingSteps = core.waiting ? waitingSteps + 1 : 0;
    if (waitingSteps > 3) break;
  }
  w(0x454e4421);
}
function wi(v) { w(v | 0); }
writeSync(fd, cur, 0, p);
closeSync(fd);
console.log(`gen3: ${N} programs, ${totalSteps} steps, ${threws} JS exceptions, seed ${seed0}; ${JSON.stringify(stats)}`);
