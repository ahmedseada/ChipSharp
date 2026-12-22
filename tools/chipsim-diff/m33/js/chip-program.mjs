// A generated RP2350 program for the chip differential (chip.mjs with --entry): each core runs a long straight line
// of random accesses, then loops: the SIO's every register (GPIO, FIFO, spinlocks, divider, interpolators, mtime,
// invalid offsets) by word, halfword and byte, the SRAM, the PSRAM window, the boot ROM and flash (writes ignored), the
// PPB and its non-secure alias (reads), the blocks' atomic aliases, byte writes, BOOTRAM. With "launch", core 0 first
// starts core 1 through the SIO FIFO (the boot ROM's launch protocol); with "error", core 0 ends on an invalid address.
// usage: node js/chip-program.mjs <out.uf2> <seed> [error|-] [launch]
import { writeFileSync } from 'node:fs';

const [outPath, seedText, tail, launchText] = process.argv.slice(2);
const launch = launchText === 'launch';
let seed = Number(seedText) >>> 0 || 1;
const rnd = () => {
  seed ^= seed << 13; seed >>>= 0;
  seed ^= seed >>> 17;
  seed ^= seed << 5; seed >>>= 0;
  return seed;
};
const pick = (list) => list[rnd() % list.length];

const FLASH = 0x10000000;
const code = []; // halfwords, from FLASH
const here = () => FLASH + code.length * 2;
const h = (v) => code.push(v & 0xffff);
const word = (v) => { h(v & 0xffff); h(v >>> 16); };
const align4 = () => { if (code.length % 2) h(0xbf00); }; // NOP

// vector table: SP, reset (patched below); at 0x80 core 1's (the harness's --entry starts it there, unless launch)
word(0x20080000); word(0);
while (code.length < 0x80 / 2) h(0);
word(launch ? 0 : 0x20070000); word(0);
while (code.length < 0x100 / 2) h(0);

// LDR rt,[pc,#..] of a literal right after: aligned block of 16 bytes: LDR r6; LDR r5; op; B next; .word a; .word b
function block(op, a, b) {
  align4();
  if ((here() & 3) !== 0) throw new Error('align');
  h(0x4800 | (6 << 8) | 1); // LDR r6,[pc,#4] -> +8
  h(0x4800 | (5 << 8) | 2); // LDR r5,[pc,#8] -> +12
  h(op);
  h(0xe000 | 3); // B +16
  word(a); word(b);
}
const STR = (t, n, m) => 0x5000 | (m << 6) | (n << 3) | t;
const STRH = (t, n, m) => 0x5200 | (m << 6) | (n << 3) | t;
const STRB = (t, n, m) => 0x5400 | (m << 6) | (n << 3) | t;
const LDRSB = (t, n, m) => 0x5600 | (m << 6) | (n << 3) | t;
const LDR = (t, n, m) => 0x5800 | (m << 6) | (n << 3) | t;
const LDRH = (t, n, m) => 0x5a00 | (m << 6) | (n << 3) | t;
const LDRB = (t, n, m) => 0x5c00 | (m << 6) | (n << 3) | t;
const LDRSH = (t, n, m) => 0x5e00 | (m << 6) | (n << 3) | t;

// r7 = 0 (absolute addresses in r6)
function loadR7Zero() { h(0x2700); } // MOVS r7,#0

const SIO = 0xd0000000;
const sioOffsets = [0x000, 0x004, 0x008, 0x010, 0x014, 0x018, 0x01c, 0x020, 0x024, 0x028, 0x02c, 0x030, 0x034, 0x038,
  0x03c, 0x040, 0x044, 0x048, 0x04c, 0x050, 0x054, 0x058, 0x05c, 0x060, 0x064, 0x068, 0x06c, 0x070, 0x074, 0x078];
for (let o = 0x80; o < 0x100; o += 4) sioOffsets.push(o);
for (let o = 0x100; o < 0x180; o += 4) sioOffsets.push(o);
sioOffsets.push(0x1a4, 0x1b0, 0x1b4, 0x1b8, 0x1bc, 0x180, 0x1c0, 0x0fc0);
const values = () => pick([0, 1, 2, 3, 7, 0xff, 0x80, 0x8000, 0x80000000, 0xffffffff, 0x7fffffff, 0xfffffffe,
  rnd(), rnd(), rnd() & 0xff, rnd() & 0xffff, rnd() % 100, (-(rnd() % 100)) >>> 0]);

function randomOp(core) {
  const kind = rnd() % 100;
  let address;
  if (kind < 70) {
    let off = pick(sioOffsets);
    // core 1 keeps off the mtime registers and GPIO, core 0 off nothing
    address = SIO + off;
  } else if (kind < 78) {
    address = 0x20000000 + ((rnd() % 0x2000) & ~3) + 0x40000 * core;
  } else if (kind < 82) {
    address = pick([0x11000000, 0x15000000, 0x19000000, 0x1d000000]) + ((rnd() % 0x1000) & ~3);
  } else if (kind < 84) {
    address = (rnd() % 0x8000) & ~3; // boot ROM
  } else if (kind < 86) {
    address = 0x10000000 + ((rnd() % 0x1000) & ~3); // flash
  } else if (kind < 90) {
    address = pick([0xe000ed00, 0xe002ed00, 0xe000e100, 0xe000ed04, 0xe000e010, 0xe000e018]);
    const width = pick([4, 4, 2, 1]);
    const sub = width === 4 ? 0 : width === 2 ? (rnd() & 2) : (rnd() & 3);
    block(width === 4 ? LDR(4, 7, 6) : width === 2 ? LDRH(4, 7, 6) : LDRB(4, 7, 6), address + sub, 0);
    return;
  } else {
    // the stand-ins: atomic aliases, byte and halfword writes, BOOTRAM
    const base = pick([0x40000000, 0x40008000, 0x40020000, 0x400e0000, 0x400e0000, 0x40160000, 0x400f8000]);
    address = base + pick([0, 0x1000, 0x2000, 0x3000]) + ((rnd() % 0x40) & ~3);
  }
  const width = pick([4, 4, 4, 2, 1]);
  const sub = width === 4 ? 0 : width === 2 ? (rnd() & 2) : (rnd() & 3);
  const write = rnd() % 2 === 0;
  let op;
  if (write) op = width === 4 ? STR(5, 7, 6) : width === 2 ? STRH(5, 7, 6) : STRB(5, 7, 6);
  else op = width === 4 ? LDR(4, 7, 6) : width === 2 ? pick([LDRH(4, 7, 6), LDRSH(4, 7, 6)])
    : pick([LDRB(4, 7, 6), LDRSB(4, 7, 6)]);
  block(op, address + sub, values());
}

function farJump(target) {
  // LDR r0,[pc,#0] / BX r0 / .word target|1 (aligned)
  align4();
  if ((here() & 3) !== 0) throw new Error('align');
  h(0x4800); // LDR r0,[pc,#0] -> +4
  h(0x4700); // BX r0
  word(target | 1);
}

// core 0: the launch protocol, then its random line
const core0Start = here();
loadR7Zero();
const launchWords = launch ? [0, 0, 1, FLASH, 0x20070000, 0] : []; // entry patched
const entryPatch = [];
for (const w of launchWords) {
  // wait for RDY: LDR r0,[r1,#0x50] with r1 = SIO
  align4();
  h(0x4900); // LDR r1,[pc,#0] -> +4
  h(0xe001); // B +6 (over the word)
  word(SIO);
  const waitRdy = here();
  h(0x6800 | ((0x50 >> 2) << 6) | (1 << 3) | 0); // LDR r0,[r1,#0x50]
  h(0x2202); // MOVS r2,#2
  h(0x4210 | 0); // TST r0,r2
  const b1 = code.length; h(0xd000); // BEQ waitRdy (patched)
  code[b1] = 0xd000 | (((waitRdy - (FLASH + b1 * 2 + 4)) >> 1) & 0xff);
  align4();
  h(0x4b00); // LDR r3,[pc,#0] -> +4
  h(0xe001); // B +6
  const at = code.length;
  word(w);
  h(0x6000 | ((0x54 >> 2) << 6) | (1 << 3) | 3); // STR r3,[r1,#0x54]
  h(0xbf40); // SEV
  const waitVld = here();
  h(0x6800 | ((0x50 >> 2) << 6) | (1 << 3) | 0); // LDR r0,[r1,#0x50]
  h(0x2201); // MOVS r2,#1
  h(0x4210); // TST r0,r2
  const b2 = code.length; h(0xd000);
  code[b2] = 0xd000 | (((waitVld - (FLASH + b2 * 2 + 4)) >> 1) & 0xff);
  h(0x6800 | ((0x58 >> 2) << 6) | (1 << 3) | 4); // LDR r4,[r1,#0x58]
  entryPatch.push(at);
}
const loop0 = here();
for (let i = 0; i < 3000; i++) randomOp(0);
if (tail === 'error') {
  block(LDR(4, 7, 6), 0x30000000, 0); // an invalid address: the chip's Error
}
farJump(loop0);

// core 1: its random line
const core1Start = here();
loadR7Zero();
const loop1 = here();
for (let i = 0; i < 2000; i++) randomOp(1);
farJump(loop1);

// patch the reset vector and the launch's entry word (the sixth)
code[2] = (core0Start | 1) & 0xffff; code[3] = (core0Start | 1) >>> 16;
if (launch) {
  const e = entryPatch[5];
  code[e] = (core1Start | 1) & 0xffff; code[e + 1] = (core1Start | 1) >>> 16;
} else {
  code[0x42] = (core1Start | 1) & 0xffff; code[0x43] = (core1Start | 1) >>> 16;
}

// UF2, 256-byte payloads
const bytes = Buffer.alloc(code.length * 2);
code.forEach((v, i) => bytes.writeUInt16LE(v, i * 2));
const blocks = Math.ceil(bytes.length / 256);
const uf2 = Buffer.alloc(blocks * 512);
for (let b = 0; b < blocks; b++) {
  const o = b * 512;
  uf2.writeUInt32LE(0x0a324655, o); uf2.writeUInt32LE(0x9e5d5157, o + 4); uf2.writeUInt32LE(0x2000, o + 8);
  uf2.writeUInt32LE(FLASH + b * 256, o + 12); uf2.writeUInt32LE(256, o + 16); uf2.writeUInt32LE(b, o + 20);
  uf2.writeUInt32LE(blocks, o + 24); uf2.writeUInt32LE(0xe48bff59, o + 28);
  bytes.copy(uf2, o + 32, b * 256, b * 256 + 256);
  uf2.writeUInt32LE(0x0ab16f30, o + 508);
}
writeFileSync(outPath, uf2);
console.log(`${outPath}: ${bytes.length} bytes, core0 ${core0Start.toString(16)}, core1 ${core1Start.toString(16)}`);
