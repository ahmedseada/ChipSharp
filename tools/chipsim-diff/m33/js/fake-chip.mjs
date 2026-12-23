// The fake chip thumb32.mjs and programs.mjs run rp2350js's core on, and the random inputs they draw. The C# runner's
// HashChip is the same chip: RAM at 0x20000000, elsewhere a word made from the address, the SIO's reads made the same
// way; every write (the SIO's too) and every warning hashed, so that the trace compares them without listing them.
import { CortexM33Core } from '../out/rp2350js-m33.mjs';

export const RAM = 0x20000000;

// seed: the xorshift32 seed; ramSize: the RAM's bytes; pointers: where ival's pointers go, [any from, any span,
// aligned from] as offsets into the RAM
export function fakeChip(seed, ramSize, pointers) {
  let x = seed || 1;
  const rnd = () => { x ^= x << 13; x >>>= 0; x ^= x >>> 17; x ^= x << 5; x >>>= 0; return x; };
  const RAMSIZE = ramSize;
  const ram = new Uint8Array(RAMSIZE), ram16 = new Uint16Array(ram.buffer), ram32 = new Uint32Array(ram.buffer);
  const ramInit = new Uint8Array(RAMSIZE);
  for (let i = 0; i < RAMSIZE; i += 4) { const v = rnd(); ramInit[i] = v; ramInit[i + 1] = v >>> 8; ramInit[i + 2] = v >>> 16; ramInit[i + 3] = v >>> 24; }
  const pseudo = (a) => Math.imul((a ^ 0x9e3779b9) >>> 0, 0x85ebca6b) >>> 0;
  // what a step did, hashed: the trace's wHash, wCount, warnHash, warnCount, blTaken
  const counts = { wHash: 0, wCount: 0, warnHash: 0, warnCount: 0, blCount: 0 };
  counts.reset = () => { counts.wHash = 0; counts.wCount = 0; counts.warnHash = 0; counts.warnCount = 0; counts.blCount = 0; };
  const mix = (h, v) => Math.imul((h ^ (v >>> 0)) >>> 0, 0x01000193) >>> 0;
  const logW = (kind, a, v) => { counts.wHash = mix(mix(mix(counts.wHash, kind), a), v); counts.wCount++; };
  const inRam = (a, n) => a >= RAM && a + n <= RAM + RAMSIZE;
  const chip = {
    readUint32(a) { a = a >>> 0; if (a & 3) throw new Error('unaligned word read ' + a.toString(16)); return inRam(a, 4) ? ram32[(a - RAM) >>> 2] : pseudo(a); },
    readUint16(a) { a = a >>> 0; if (inRam(a & ~1, 2)) return ram16[(a - RAM) >>> 1]; return (pseudo((a & ~3) >>> 0) >>> ((a & 2) * 8)) & 0xffff; },
    readUint8(a) { a = a >>> 0; if (inRam(a, 1)) return ram[a - RAM]; return (pseudo((a & ~3) >>> 0) >>> ((a & 3) * 8)) & 0xff; },
    writeUint32(a, v) { a = a >>> 0; if (a & 3) throw new Error('unaligned word write ' + a.toString(16)); logW(4, a, v); if (inRam(a, 4)) ram32[(a - RAM) >>> 2] = v; },
    writeUint16(a, v) { a = a >>> 0; logW(2, a, v); if (inRam(a & ~1, 2)) ram16[(a - RAM) >>> 1] = v; },
    writeUint8(a, v) { a = a >>> 0; logW(1, a, v); if (inRam(a, 1)) ram[a - RAM] = v; },
    sio: {
      readUint32(off, core) { return pseudo((off + core * 0x1000 + 0xd0000000) >>> 0); },
      writeUint32(off, v, core) { logW(16 + core, off, v); },
    },
    logger: {
      warn(label, msg) { counts.warnCount++; for (let i = 0; i < msg.length; i++) counts.warnHash = mix(counts.warnHash, msg.charCodeAt(i)); },
      info() {}, debug() {}, error() {},
    },
  };
  function makeState() {
    return { nvicPending: [0, 0], nvicEnabled: [0, 0], nvicActive: [0, 0], nvicPriority: new Uint8Array(52),
      pendingNMI: false, pendingPendSV: false, pendingSystick: false, vtor: 0, aircr: 0, scr: 0, ccr: 0, shcsr: 0,
      cfsr: 0, hfsr: 0, cpacr: 0, shpr2: 0, shpr3: 0, fpccr: 0, fpcar: 0, fpdscr: 0, dcpHalves: new Uint32Array(16),
      dcpStatus: 0, rcpSalt: 0, rcpSaltValid: false, rcpCount: 0 };
  }
  const st = [makeState(), makeState()];
  chip.ppb = { coreState: st };
  const core = new CortexM33Core(chip, 'core0', 0);
  const core1 = new CortexM33Core(chip, 'core1', 1);
  core.setOtherCore(core1); core1.setOtherCore(core);
  core.blTaken = () => { counts.blCount++; };
  const regs = core.regs;
  const sbits = new Uint32Array(regs.s.buffer);
  const fspecials = [0x00000000, 0x80000000, 0x00000001, 0x807fffff, 0x00800000, 0x3f800000, 0xbf800000, 0x7f7fffff,
    0x7f800000, 0xff800000, 0x7fc00000, 0xffc00000, 0x7f800001, 0xffbfffff, 0x7fc12345, 0xff812345, 0x4b000000,
    0x3f7fffff, 0x3f800001, 0x4f000000, 0xcf000000, 0x4f800000, 0x5f000000, 0xffb3b4c0, 0x7fa00000];
  function fbits() {
    const k = rnd() % 10;
    if (k < 3) return fspecials[rnd() % fspecials.length];
    if (k < 4) return (rnd() & 0x807fffff) >>> 0;
    if (k < 5) return ((rnd() & 0x80000000) | 0x7f800000 | (rnd() & 0x7fffff)) >>> 0;
    if (k < 8) return ((rnd() & 0x80000000) | (((rnd() % 60) + 97) << 23) | (rnd() & 0x7fffff)) >>> 0;
    if (k < 9) return (rnd() % 2000) - 1000 >>> 0; // small integers, for VCVT
    return rnd();
  }
  const ispecials = [0, 1, 0xffffffff, 0x80000000, 0x7fffffff, 0x7ffffffe, 0x80000001, 0xfffffffe, 0x10000, 0xffff, 0xa500a500, 0x00c300c3, 32, 64, 96, 128, 0x120, 33, 31, 0x7f800001, 0xffb3b4c0];
  function ival() {
    const k = rnd() % 8;
    if (k < 2) return ispecials[rnd() % ispecials.length];
    if (k < 4) return (RAM + pointers[0] + (rnd() % pointers[1])) >>> 0; // pointers into RAM (any alignment)
    if (k < 5) return (RAM + pointers[2] + ((rnd() % 0x100) << 2)) >>> 0; // aligned, in the middle
    if (k < 6) return rnd() % 64;
    return rnd();
  }
  function dval() { // a double's two halves
    const k = rnd() % 6;
    if (k === 0) return [0, [0, 0x80000000, 0x7ff00000, 0xfff00000, 0x7ff80000, 0x3ff00000, 0x7ff00001, 0xfff40000][rnd() % 8]];
    if (k === 1) return [rnd(), ((rnd() & 0x80000000) | 0x7ff00000 | (rnd() & 0xfffff)) >>> 0];
    if (k === 2) return [rnd(), (rnd() & 0x800fffff) >>> 0];
    if (k < 5) return [rnd(), ((rnd() & 0x80000000) | (((rnd() % 200) + 923) << 20) | (rnd() & 0xfffff)) >>> 0];
    return [rnd(), rnd()];
  }
  const R = (n) => rnd() % n;
  const reg = () => R(16);
  const lowishReg = () => (R(4) === 0 ? R(16) : R(13));
  function sysmOf() { const l = [0, 1, 2, 3, 5, 6, 7, 8, 9, 10, 11, 16, 17, 18, 19, 20, 0x88, 0x89, 0x8a, 0x8b, 0x90, 0x91, 0x93, 0x94]; return R(5) === 0 ? R(256) : l[R(l.length)]; }
  // instruction generators: [hw0, hw1]
  const groups = [
    () => { const ops = [0, 1, 2, 3, 4, 8, 10, 11, 13, 14, 5, 6, 7, 9, 12, 15]; const op = ops[R(R(4) === 0 ? 16 : 10)];
      return [0xf000 | (R(2) << 10) | (op << 5) | (R(2) << 4) | reg(), (R(8) << 12) | (lowishReg() << 8) | R(256)]; },
    () => { const ops = [0, 4, 10, 12, 16, 18, 20, 22, 24, 26, 28]; const op = R(6) === 0 ? R(32) : ops[R(ops.length)];
      return [0xf200 | (R(2) << 10) | (op << 4) | reg(), (R(8) << 12) | (lowishReg() << 8) | R(256)]; },
    () => [0xf000 | R(0x800), 0x8000 | R(0x8000)], // branches
    () => [0xf3ef, 0x8000 | (reg() << 8) | sysmOf()], // MRS
    () => [0xf380 | reg(), 0x8800 | sysmOf()], // MSR
    () => [0xf3bf, 0x8f00 | R(256)], // barriers, hints
    () => { const op = R(8) === 0 ? R(4) : 1 + R(2); return [0xe800 | (op << 7) | (R(2) << 5) | (R(2) << 4) | lowishReg(), R(0x10000) & (R(3) === 0 ? 0xffff : 0x5fff)]; }, // LDM/STM
    () => { const op1 = [4, 5, 0xc, 0xd][R(4)]; return [0xe800 | 0x40 | (op1 << 4) | lowishReg(), (lowishReg() << 12) | (R(2) === 0 ? 0xf00 : (reg() << 8)) | (R(16) << 4) | reg()]; }, // exclusive, TBB/TBH
    () => [0xe840 | (R(2) << 8) | (R(2) << 7) | (R(2) << 5) | (R(2) << 4) | lowishReg(), (lowishReg() << 12) | (lowishReg() << 8) | R(256)], // LDRD/STRD
    () => [0xea00 | (R(16) << 5) | (R(2) << 4) | reg(), (R(8) << 12) | (lowishReg() << 8) | (R(4) << 6) | (R(4) << 4) | reg()], // DP shifted register
    () => { const t3 = R(2); const hw0 = 0xf800 | (R(4) === 0 ? 0x100 : 0) | (t3 << 7) | (R(3) << 5) | (R(2) << 4) | lowishReg();
      let hw1; if (t3) hw1 = (lowishReg() << 12) | R(0x1000); else if (R(2)) hw1 = (lowishReg() << 12) | (R(4) << 4) | reg(); else hw1 = (lowishReg() << 12) | 0x800 | (R(8) << 8) | R(256);
      return [hw0, hw1]; }, // load/store single
    () => [0xfa00 | R(256), 0xf000 | (lowishReg() << 8) | R(256)], // DP register
    () => { const ops = [0, 1, 5, 8, 9, 10, 11, 12, 14]; const op = R(8) === 0 ? R(16) : ops[R(ops.length)]; const op2s = [0, 1, 2, 3, 6, 15];
      return [0xfb00 | (op << 4) | reg(), (reg() << 12) | (lowishReg() << 8) | ((R(3) === 0 ? R(16) : op2s[R(op2s.length)]) << 4) | reg()]; }, // multiply
    () => fpuInstr(),
    () => coprocInstr(),
    () => { switch (R(4)) { // rare ones: SG, TT, BFI/BFC of all 32 bits, the RCP's count check
      case 0: return [0xe97f, 0xe97f];
      case 1: return [0xe840 | reg(), 0xf000 | (lowishReg() << 8) | (R(4) << 6)];
      case 2: return [0xf360 | (R(2) ? 15 : reg()), 0x001f | (lowishReg() << 8)];
      default: return [0xeea0 | R(16), 0x0730 | (lowishReg() << 12) | R(16)]; } },
    () => { let hw0; do { hw0 = R(0x10000); } while (!((hw0 & 0xe000) === 0xe000 && (hw0 & 0x1800) !== 0)); return [hw0, R(0x10000)]; }, // anything
  ];
  function fpuInstr() {
    const cp = R(5) === 0 ? 11 : 10;
    const D = R(2), Vd = R(16), Vn = R(16), N = R(2), M = R(2), Vm = R(16);
    switch (R(14)) {
      case 0: { const opc1 = [0x3, 0x2, 0x8, 0xa, 0x9][R(5)]; return [0xee00 | (opc1 << 4) | (D << 6) | Vn, (Vd << 12) | (cp << 8) | (N << 7) | (R(2) << 6) | (M << 5) | Vm]; } // arithmetic, FMA
      case 1: return [0xeeb0 | (D << 6) | R(16), (Vd << 12) | (cp << 8) | (R(2) << 7) | (R(2) << 6) | (M << 5) | Vm]; // VMOV imm, unary, VCMP, VCVT
      case 2: { const opc3 = [0, 1, 4, 5, 8, 0xa, 0xc, 0xd][R(8)]; return [0xeeb0 | (D << 6) | opc3, (Vd << 12) | (cp << 8) | (R(2) << 7) | 0x40 | (M << 5) | Vm]; }
      case 3: return [0xec40 | (R(2) << 4) | lowishReg(), (lowishReg() << 12) | (cp << 8) | (R(4) === 0 ? R(4) << 6 : 0) | (R(4) === 0 ? 0 : 0x10) | (M << 5) | Vm]; // VMOV two core regs
      case 4: return [0xee00 | (R(2) << 4) | Vn, (lowishReg() << 12) | (cp << 8) | (N << 7) | 0x10]; // VMOV Sn<->Rt
      case 5: return [0xeee1 | (R(2) << 4), (lowishReg() << 12) | (cp << 8) | 0x10]; // VMRS/VMSR
      case 6: return [0xeef1, 0xf000 | (cp << 8) | 0x10]; // VMRS APSR_nzcv
      case 7: return [0xed00 | (R(2) << 7) | (D << 6) | (R(2) << 4) | lowishReg(), (Vd << 12) | (cp << 8) | R(64)]; // VLDR/VSTR
      case 8: return [0xec00 | (R(2) << 8) | ((4 + R(4)) << 5) | (R(2) << 4) | lowishReg(), (Vd << 12) | (cp << 8) | (R(3) === 0 ? R(256) : R(12))]; // VLDM/VSTM
      case 9: return [R(2) ? 0xed2d : 0xecbd, (Vd << 12) | (cp << 8) | (R(3) === 0 ? R(256) : R(16))]; // VPUSH/VPOP
      case 10: return [0xfe00 | (R(4) << 4) | (D << 6) | Vn, (Vd << 12) | (cp << 8) | (N << 7) | (M << 5) | Vm]; // VSEL
      case 11: return [0xee00 | R(256), (R(16) << 12) | (cp << 8) | R(256)]; // anything on cp10/11 with the 0xee prefix
      case 12: return [0xec00 | R(0x200), (R(16) << 12) | (cp << 8) | R(256)];
      default: return [0xfe00 | R(256), (R(16) << 12) | (cp << 8) | R(256)];
    }
  }
  function coprocInstr() {
    const cp = [0, 4, 5, 7, 0, 4, 7, 1 + R(3)][R(8)];
    const top = R(3) === 0 ? 0xfe00 : 0xee00;
    switch (R(4)) {
      case 0: return [top | (R(8) << 5) | (R(2) << 4) | R(16), (reg() << 12) | (cp << 8) | (R(8) << 5) | 0x10 | R(16)]; // MCR/MRC
      case 1: return [top | (R(16) << 4) | R(16), (R(16) << 12) | (cp << 8) | (R(8) << 5) | R(16)]; // CDP
      case 2: return [(top === 0xfe00 ? 0xfc40 : 0xec40) | (R(2) << 4) | lowishReg(), (lowishReg() << 12) | (cp << 8) | (R(16) << 4) | R(16)]; // MCRR/MRRC
      default: { // the RCP's own instructions, from pico-sdk's hardware/rcp.h
        const l = [[0xee00 | 0x10, 0x0730], [0xee00, 0x0730], [0xee30, 0xf710], [0xee20, 0x0710], [0xee40, 0x0710], [0xee60, 0x0730], [0xee80 | R(16), 0x0710 | R(16)], [0xeea0 | R(16), 0x0730 | R(16)], [0xec40 | R(16), 0x0770], [0xec40 | R(16), 0x0780 | R(2)], [0xee00, 0x0720]];
        const [a, b] = l[R(l.length)]; return [a, (b & 0x0fff) | (lowishReg() << 12) | (b & 0xf000 && (b & 0xf000) === 0xf000 ? 0xf000 : 0)];
      }
    }
  }
  return { rnd, R, reg, lowishReg, ram, ram16, ram32, ramInit, mix, counts, chip, makeState, st, core, core1, regs, sbits,
    fbits, ival, dval, groups };
}
