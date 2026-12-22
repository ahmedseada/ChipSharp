// rp2350js's fpu-helpers.ts (and floatToBits, bitsToFloat) over random operands: writes each result's bits to a file
// the C# runner's "fpu-helpers" compares with FpuHelpers' own, drawing the same operands from the same seed.
// The bits follow V8's tier: run Node with --max-opt=2 or --jitless (the README says why).
// usage: node --max-opt=2 js/fpu-helpers.mjs <cases> <seed> <out>
import { fpu, floatToBits, bitsToFloat } from '../out/rp2350js-m33.mjs';
import { writeFileSync } from 'node:fs';
const N = +process.argv[2], seed0 = +process.argv[3] >>> 0, outPath = process.argv[4];
let x = seed0 || 1;
function rnd() { x ^= x << 13; x >>>= 0; x ^= x >>> 17; x ^= x << 5; x >>>= 0; return x; }
const f32 = new Float32Array(1), u32 = new Uint32Array(f32.buffer);
const f64 = new Float64Array(1), w64 = new Uint32Array(f64.buffer);
function load(bits) { u32[0] = bits; return f32[0]; }
const specials = [0x00000000, 0x80000000, 0x00000001, 0x80000001, 0x007fffff, 0x807fffff, 0x00800000, 0x80800000,
  0x3f800000, 0xbf800000, 0x7f7fffff, 0xff7fffff, 0x7f800000, 0xff800000, 0x7fc00000, 0xffc00000, 0x7f800001,
  0xff800001, 0x7fbfffff, 0xffbfffff, 0x7fffffff, 0xffffffff, 0x7fc12345, 0xff812345, 0x34000000, 0x33800000,
  0x4b000000, 0x4b800000, 0x00400000, 0x00000002, 0x3f7fffff, 0x3f800001, 0x00ffffff, 0x0b800000];
function operand(prev) {
  const k = rnd() % 16;
  if (k < 4) return specials[rnd() % specials.length];
  if (k < 6) return (rnd() & 0x807fffff) >>> 0; // subnormals and zeros
  if (k < 8) return ((rnd() & 0x80000000) | 0x7f800000 | (rnd() & 0x7fffff)) >>> 0; // inf and NaNs
  if (k < 10 && prev !== undefined) { // near the other operand: rounding boundaries, cancellation
    const d = (rnd() % 64) - 32;
    const e = (rnd() % 52);
    const base = (prev & 0x7fffffff);
    const exp = Math.max(0, Math.min(254, ((base >>> 23) - e)));
    return ((((rnd() & 1) ? 0x80000000 : 0) | (exp << 23) | ((base + d) & 0x7fffff)) >>> 0);
  }
  if (k < 12) return ((rnd() & 0x80000000) | (((rnd() % 40) + 107) << 23) | (rnd() & 0x7fffff)) >>> 0; // near 1
  return rnd();
}
function fpscrOf() {
  const k = rnd() % 4;
  if (k === 0) return 0;
  if (k === 1) return 0x100;
  if (k === 2) return rnd() >>> 0;
  return (rnd() & 0xf000019f) >>> 0;
}
const REC = 16; // per case: value bits (8), fpscr (4), extra (4)
const buf = Buffer.alloc(N * REC);
const out = { value: 0, fpscr: 0 };
for (let i = 0; i < N; i++) {
  const op = rnd() % 16;
  const fp = fpscrOf();
  const ab = operand(), bb = operand(ab), cb = operand(bb);
  const a = load(ab), b = load(bb), c = load(cb);
  let extra = 0;
  out.value = 0; out.fpscr = 0;
  switch (op) {
    case 0: fpu.f32add(fp, a, b, out); break;
    case 1: fpu.f32sub(fp, a, b, out); break;
    case 2: fpu.f32mul(fp, a, b, out); break;
    case 3: fpu.f32div(fp, a, b, out); break;
    case 4: case 5: case 6: case 7: fpu.f32fma(fp, c, a, b, (op & 1) !== 0, (op & 2) !== 0, out); break;
    case 8: fpu.f32sqrt(fp, a, out); break;
    case 9: out.value = 0; out.fpscr = fpu.f32cmp(fp, a, b); break;
    case 10: fpu.checkInput(a, fp, out); break;
    case 11: out.value = 0; out.fpscr = fpu.setFpscrNzcv(fp, (ab & 1) !== 0, (ab & 2) !== 0, (ab & 4) !== 0, (ab & 8) !== 0); break;
    case 12: { // a raw double through floatToBits (Float32Array store), and Math.fround
      w64[0] = rnd(); w64[1] = (rnd() % 3 === 0) ? ((rnd() & 0x800fffff) | 0x7ff00000) >>> 0 : rnd();
      const d = f64[0];
      out.value = Math.fround(d); out.fpscr = floatToBits(d); extra = (w64[0] ^ w64[1]) >>> 0; break;
    }
    case 13: out.value = bitsToFloat(ab); out.fpscr = floatToBits(a); break;
    case 14: fpu.f32add(fp, a, -a, out); break;
    default: fpu.f32mul(fp, a, a, out); break;
  }
  f64[0] = out.value;
  buf.writeUInt32LE(w64[0], i * REC); buf.writeUInt32LE(w64[1], i * REC + 4);
  buf.writeUInt32LE(out.fpscr >>> 0, i * REC + 8); buf.writeUInt32LE(extra, i * REC + 12);
}
writeFileSync(outPath, buf);
console.log(`gen: ${N} cases, seed ${seed0}`);
