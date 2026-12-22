// The cases of the core's differential (core.mjs and the C# runner's "core"): random Thumb-16 code in SRAM, handler
// stubs and a vector table, a random register state, the PPB set up, then a list of actions (steps, interrupts, PPB
// reads and writes through the bus and through the core, clock ticks, SysTick's frequency, wakes and resets).
// usage: node js/core-gen.mjs <firstSeed> <count> <out.json> [mode]
// mode: "random" (default), "it" (dense IT blocks), "exc" (dense exceptions), "ppb" (PPB register traffic)
import { writeFileSync } from 'node:fs';

const [first, count, out, mode = 'random'] = [Number(process.argv[2]), Number(process.argv[3]), process.argv[4], process.argv[5]];

function mulberry32(a) {
  return () => {
    a |= 0; a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const SRAM = 0x20000000;
const CODE = 0x20004000; // main code, 0x20004000..0x20005000, in the middle of SRAM so that short branches stay in it
const CODE_HALFWORDS = 2048;
const STUBS = 0x20005000; // 16 handler stubs of 64 bytes
const VTOR = 0x2000f000;

function sanitize16(h) {
  return (h & 0xe000) === 0xe000 && (h & 0x1800) !== 0 ? h & ~0x1800 : h;
}

const PPB_OFFSETS = [0xed00, 0xed04, 0xed08, 0xed0c, 0xed10, 0xed14, 0xed18, 0xed1c, 0xed20, 0xed24, 0xed28, 0xed2c,
  0xed30, 0xed34, 0xed38, 0xed88, 0xed8c, 0xed90, 0xed94, 0xed98, 0xed9c, 0xeda0, 0xedc0, 0xedc4, 0xedd0, 0xedd4, 0xedd8,
  0xeddc, 0xede0, 0xede4, 0xede8, 0xef34, 0xef38, 0xef3c, 0xef40, 0xef44, 0xef48, 0xe010, 0xe014, 0xe018, 0xe01c, 0xe020,
  0xe024, 0xe028, 0xe02c, 0xe100, 0xe104, 0xe180, 0xe184, 0xe200, 0xe204, 0xe280, 0xe284, 0xe300, 0xe304, 0xe400, 0xe404,
  0xe430, 0xe500, 0xe504, 0xe520, 0xe530, 0xe53c, 0xe540, 0x1000, 0x0, 0xe000, 0xe004, 0xef00];

function makeCase(seed) {
  const rnd = mulberry32(seed);
  const ri = (n) => Math.floor(rnd() * n);
  const chance = (p) => rnd() < p;
  const u32 = () => (ri(0x10000) | (ri(0x10000) << 16)) >>> 0;
  const itDense = mode === 'it' ? 0.15 : 0.04;
  const excDense = mode === 'exc';

  function randomInstr(inHandlerStub) {
    const p = rnd();
    let acc = 0;
    const pick = (w) => (acc += w) > p;
    if (pick(itDense)) {
      const firstcond = chance(0.05) ? 15 : ri(15);
      return 0xbf00 | (firstcond << 4) | (1 + ri(15));
    }
    if (pick(excDense ? 0.03 : 0.01)) return 0xdf00 | ri(256); // SVC
    if (pick(inHandlerStub ? 0.08 : 0.02)) return 0x4770; // BX LR
    if (pick(0.01)) return 0xbd00 | ri(256); // POP {.., pc}
    if (pick(0.01)) return 0xb500 | ri(256); // PUSH {.., lr}
    if (pick(0.005)) return 0x4700 | (ri(16) << 3); // BX Rm
    if (pick(0.004)) return 0x4780 | (ri(16) << 3); // BLX Rm
    if (pick(0.004)) return [0xbf00, 0xbf10, 0xbf20, 0xbf30, 0xbf40][ri(5)];
    if (pick(0.01)) return [0xb662, 0xb672, 0xb661, 0xb671, 0xb663, 0xb673][ri(6)]; // CPSIE/CPSID i, f
    if (pick(0.004)) return 0x4600 | (ri(16) << 3) | 0x87; // MOV PC, Rm
    if (pick(0.004)) return 0x4680 | (ri(16) << 3) | 0x6; // MOV LR, Rm
    if (pick(0.01)) return 0xbe00 | ri(256); // BKPT
    if (pick(0.003)) return 0xde00 | ri(256); // UDF
    if (pick(0.003)) return 0xe7fe; // B . with the trace magic possibly after
    return sanitize16(ri(0x10000));
  }

  const code = [];
  for (let i = 0; i < CODE_HALFWORDS; i++) {
    code.push(randomInstr(false));
  }
  // a trace magic after a branch, now and then
  if (chance(0.3)) {
    const at = ri(CODE_HALFWORDS - 16);
    code[at] = 0xe000 | ri(0x800);
    code[at + 1] = 0xabcd;
    code[at + 2] = 0xffff;
    const tag = 'tag' + ri(1000);
    for (let i = 0; i < tag.length; i += 2) {
      code[at + 3 + i / 2] = tag.charCodeAt(i) | ((tag.charCodeAt(i + 1) || 0) << 8);
    }
    code[at + 3 + Math.ceil((tag.length + 1) / 2)] = 0;
  }
  const stubs = [];
  for (let s = 0; s < 16; s++) {
    const k = ri(8);
    for (let i = 0; i < 32; i++) {
      stubs.push(i < k ? randomInstr(true) : i === k ? 0x4770 : sanitize16(ri(0x10000)));
    }
  }
  const vectors = [];
  for (let v = 0; v < 68; v++) {
    vectors.push((chance(0.7) ? STUBS + 64 * ri(16) : CODE + 2 * ri(CODE_HALFWORDS)) | (chance(0.9) ? 1 : 0));
  }

  const sramPtr = () => (SRAM + (chance(0.7) ? ri(0x10000) & ~3 : ri(0x10000))) >>> 0;
  const ppbPtr = () => {
    const base = [0xe000e000, 0xe000ed00, 0xe000e100, 0xe000e400, 0xe000e010, 0xe002e000, 0xe000ef00, 0xe0001000][ri(8)];
    return (base + (ri(0x100) & ~3) + (chance(0.1) ? ri(4) : 0)) >>> 0;
  };
  const anyValue = () => {
    const p = rnd();
    if (p < 0.5) return sramPtr();
    if (p < 0.62) return ppbPtr();
    if (p < 0.75) return ri(256);
    if (p < 0.88) return u32();
    if (p < 0.93) return (0xffffffe0 | ri(32)) >>> 0;
    return [0x80000000, 0x7fffffff, 0xffffffff, 0, 1, 0x80000004, 0xfffffffc][ri(7)];
  };

  const r = [];
  for (let i = 0; i < 13; i++) r.push(anyValue());
  const ipsrChoices = [0, 0, 0, 0, 0, 3, 11, 14, 15, 16, 20, 40];
  const ipsr = ipsrChoices[ri(ipsrChoices.length)];
  const control = chance(0.6) ? 0 : ri(8);
  let sp = (0x20008000 - (ri(0x2000) & ~3)) >>> 0;
  if (chance(0.15)) sp = (sp + 4) >>> 0; // 8-misaligned
  if (chance(0.08)) sp = (0x80000040 + (ri(0x100) & ~3)) >>> 0; // above 0x80000000: rp2350js's padding quirk
  r.push(sp);
  r.push(chance(0.5) ? (CODE + 2 * ri(CODE_HALFWORDS)) | 1 : (0xffffffe0 | ri(32)) >>> 0);
  r.push((CODE + 2 * ri(64)) >>> 0);
  const other = chance(0.9) ? (0x2000c000 - (ri(0x1000) & ~3)) >>> 0 : (0x80000100 + (ri(0x100) & ~3)) >>> 0;
  const usePspNow = ipsr === 0 && (control & 2) !== 0;
  let msp = usePspNow ? other : sp;
  let psp = usePspNow ? sp : other;
  // MSR's int32 view, now and then (an MSP or PSP of 0x80000000 and up as a negative number)
  if (chance(0.3) && msp >= 0x80000000) msp = msp | 0;
  if (chance(0.3) && psp >= 0x80000000) psp = psp | 0;
  const limit = () => (chance(0.8) ? 0 : chance(0.5) ? ((sp - ri(0x200)) & ~7) | 0 : ((sp + ri(0x40)) & ~7) | 0);
  const itState = chance(0.08) ? ri(256) : 0;
  const xpsr = (((u32() & 0xf80f0000) | 0x01000000 | ipsr | ((itState & 0xc0) << 19) | ((itState & 0x3f) << 10)) >>> 0);
  const s = [];
  for (let i = 0; i < 32; i++) {
    const p = rnd();
    let bits;
    if (p < 0.3) bits = new Uint32Array(new Float32Array([ri(100000) - 50000]).buffer)[0];
    else if (p < 0.4) bits = new Uint32Array(new Float32Array([rnd() * 1e10]).buffer)[0];
    else if (p < 0.45) bits = [0x7fc00000, 0x7f800001, 0xffc00000, 0x7f800000, 0xff800000, 0x80000000][ri(6)];
    else bits = u32();
    s.push(bits >>> 0);
  }
  const regs = {
    r, xpsr, primask: chance(0.2) ? 1 : 0, basepri: chance(0.3) ? ri(256) : 0, faultmask: chance(0.1) ? 1 : 0,
    control, msp, psp, msplim: limit(), psplim: limit(), mspNs: u32() | 0, pspNs: u32() | 0, msplimNs: u32() | 0,
    psplimNs: u32() | 0, primaskNs: ri(2), basepriNs: ri(256), faultmaskNs: ri(2), controlNs: ri(8),
    fpscr: u32(), s,
  };

  // the PPB set up through writeUint32ViaCore, then the run
  const actions = [];
  const vw = (offset, value, core = 0) => actions.push(['vw', core, offset, value >>> 0]);
  vw(0xed08, VTOR);
  if (chance(0.1)) vw(0xed08, VTOR, 1);
  vw(0xed1c, u32());
  vw(0xed20, u32());
  vw(0xe100, chance(0.8) ? u32() : 0xffffffff);
  vw(0xe104, u32());
  for (let i = 0; i < 13; i++) {
    if (chance(0.5)) vw(0xe500 + 4 * i, u32());
  }
  if (chance(0.5)) vw(0xed24, u32() & 0x70000);
  if (chance(0.4)) vw(0xef34, [0x40000000, 0x40000001, 0x00000001, 0xc0000000, 0][ri(5)]);
  if (chance(0.4)) vw(0xef38, chance(0.5) ? 0 : sramPtr());
  if (chance(0.6)) {
    vw(0xe014, 20 + ri(800));
    vw(0xe018, 0);
    vw(0xe010, [7, 3, 5, 1, 6][ri(5)]);
  }
  const fix = chance(0.5);
  const reset = chance(0.05);
  if (reset) actions.push(['reset', ri(2)]);

  const totalSteps = mode === 'ppb' ? 120 : 300;
  let done = 0;
  while (done < totalSteps) {
    const n = 1 + ri(mode === 'ppb' ? 4 : 20);
    actions.push(['s', n]);
    done += n;
    const ev = rnd();
    const evScale = mode === 'ppb' ? 4 : excDense ? 2 : 1;
    if (ev < 0.15 * evScale) actions.push(['i', chance(0.95) ? ri(52) : [52, 60, -1][ri(3)], chance(0.8) ? 1 : 0]);
    else if (ev < 0.25 * evScale) {
      const width = [8, 16, 32][ri(3)];
      const base = chance(0.15) ? 0xe002e000 : 0xe0000000;
      let addr = (base + PPB_OFFSETS[ri(PPB_OFFSETS.length)]) >>> 0;
      if (width === 16) addr += 2 * ri(2);
      if (width === 8) addr += ri(4);
      if (chance(0.5)) actions.push(['r', width, addr >>> 0]);
      else actions.push(['w', width, addr >>> 0, width === 8 ? ri(256) : width === 16 ? ri(0x10000) : u32()]);
    } else if (ev < 0.28 * evScale) {
      actions.push(chance(0.5) ? ['vr', ri(2), PPB_OFFSETS[ri(PPB_OFFSETS.length)]]
        : ['vw', ri(2), PPB_OFFSETS[ri(PPB_OFFSETS.length)], u32()]);
    }
    if (chance(excDense ? 0.12 : 0.05)) actions.push(['vw', chance(0.9) ? 0 : 1, 0xed04, [1 << 28, 1 << 26, 1 << 31, 1 << 27, 1 << 25, (1 << 28) | (1 << 26)][ri(6)] >>> 0]);
    if (chance(0.03)) actions.push(['t', [115e6, 112e6, 2e6, 30e3, 1e3][ri(5)]]); // the clock alone: SysTick's first wrap takes 2^24 cycles
    if (chance(0.08)) actions.push(['wk']);
    if (chance(0.01)) actions.push(['f', [150e6, 125e6, 48e6, 12e6, 133e6][ri(5)]]);
    if (chance(0.01)) actions.push(['u', 1 + ri(40)]);
    if (chance(0.003)) actions.push(['reset', ri(2)]);
  }
  return { seed, codeAt: CODE - SRAM, stubsAt: STUBS - SRAM, fill: (seed * 2654435761 >>> 0) || 1, code, stubs, vectors, regs, fix, actions };
}

const cases = [];
for (let i = 0; i < count; i++) cases.push(makeCase(first + i));
writeFileSync(out, JSON.stringify(cases));
