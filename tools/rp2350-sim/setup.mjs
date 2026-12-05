// Fetches rp2350js at the commit ChipSharp pins and bundles it into dist/rp2350js.mjs, which run.mjs imports. npm runs
// it after installing this folder's packages (npm ci: "postinstall"), so the one-time setup is, as for tools/rp2040-sim:
//
//     cd tools/rp2350-sim
//     npm ci
//
// rp2350js (https://github.com/c1570/rp2350js, MIT: c1570's fork of Uri Shaked's rp2040js, with the RP2350's
// Cortex-M33 and Hazard3 cores) is on npm as 2.0.1, from July 2026; the commit pinned here is from December 2026 and has
// the Cortex-M33 fixes since (the long multiply-accumulate, UMLAL and SMLAL, exact in all 64 bits; the alignment of
// unaligned loads and stores; SPI's modes), which ChipSharp's runtime needs (compiler-rt's doubles multiply with UMLAL).
// A git dependency in package.json would not do: npm packs a git dependency by its "files", which are its dist/ alone,
// and rp2350js builds dist/ only for npm's own release. So this script takes the commit itself, with git, which checks
// every object against its hash (the commit's hash is the integrity check), and bundles its TypeScript with esbuild
// (pinned in package.json, with npm's own integrity check in package-lock.json), as rp2350js's own build would compile
// it. Nothing of rp2350js runs here: it is only read and bundled.
//
// The commit and its folder: rp2350js/ (a shallow clone of the one commit) and dist/ are not in ChipSharp's repository
// (.gitignore); a commit other than the pinned one in rp2350js/ is fetched again.

import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';

export const REPOSITORY = 'https://github.com/c1570/rp2350js';
export const COMMIT = 'b0d4cd4494bf80ee5497934113276da66e73f954'; // 2026-12-02, "riscv fix: clear bit 0 of JALR/ret targets"

const here = dirname(fileURLToPath(import.meta.url));
const source = join(here, 'rp2350js');
const bundle = join(here, 'dist', 'rp2350js.mjs');

function git(...args) {
  return execFileSync('git', ['-C', source, ...args], { stdio: ['ignore', 'pipe', 'inherit'] }).toString().trim();
}

function head() {
  try {
    return git('rev-parse', 'HEAD');
  } catch {
    return null;
  }
}

if (!existsSync(join(source, '.git')) || head() !== COMMIT) {
  console.log(`setup.mjs: fetching rp2350js ${COMMIT} from ${REPOSITORY}`);
  rmSync(source, { recursive: true, force: true });
  mkdirSync(source, { recursive: true });
  git('init', '-q');
  git('config', 'core.autocrlf', 'false');
  git('remote', 'add', 'origin', REPOSITORY);
  git('fetch', '-q', '--depth', '1', 'origin', COMMIT);
  git('checkout', '-q', '--detach', 'FETCH_HEAD');
}

const fetched = head();
if (fetched !== COMMIT) {
  console.error(`setup.mjs: rp2350js is at ${fetched}, not the pinned ${COMMIT}.`);
  process.exit(1);
}

// What this commit of rp2350js gets wrong that ChipSharp's programs reach, fixed in the source before it is bundled
// (docs/targets/rp2350.md lists them): each patch must match exactly once, or the setup stops.
//   - SBC and SBCS (32-bit encodings, register and immediate): they subtract shifted + (C ? 0 : 1), which is
//     0x100000000 for 0xffffffff with no carry, and a carry out computed on its low 32 bits, 0, is set; a 64-bit compare
//     with a high word of 0xffffffff (ChipSharp's "never" deadline, a negative long) comes out wrong. They become the
//     architecture's own definition, AddWithCarry(Rn, NOT(operand), C) (ARMv8-M ARM, SBC), on the adder's exact carry
//   - VMOV between two core registers and a double register (VMOV Rt, Rt2, Dm and VMOV Dm, Rt, Rt2: coprocessor 11),
//     which the hard-float ABI passes every double through (d0), is not there: the two-single-register form's (the
//     same instruction on coprocessor 10) takes it too, Dm being S(2m) and S(2m+1)
//   - PKHBT and PKHTB (the DSP extension's halfword packing, which LLVM uses for the Cortex-M33) are not there: added
//     to the 32-bit data-processing (shifted register) group, op 0110
//   - UMAAL (RdHi:RdLo = Rn * Rm + RdLo + RdHi), which compiler-rt's double division uses, runs as UMLAL (the same op,
//     another op2): it gets its own case, on the exact 32-bit words the UMLAL fix above uses
const PATCHES = [
  {
    file: 'src/cortex-m33/execute-thumb32.ts',
    from: 'writeDpResult(core, rd, addSubFlags(core, rnVal, imm + (regs.C ? 0 : 1), false, 0, sBit));',
    to: 'writeDpResult(core, rd, addSubFlags(core, rnVal, ~imm >>> 0, true, regs.C ? 1 : 0, sBit));',
  },
  {
    file: 'src/cortex-m33/execute-thumb32.ts',
    from: 'addSubFlags(core, rnVal, shifted + (regs.C ? 0 : 1), false, 0, setFlags)',
    to: 'addSubFlags(core, rnVal, ~shifted >>> 0, true, regs.C ? 1 : 0, setFlags)',
  },
  {
    file: 'src/cortex-m33/execute-fpu.ts',
    from: "if (((hw0 & 0xfff0) === 0xec40 || (hw0 & 0xfff0) === 0xec50) && coproc === 10) {",
    to: "if (((hw0 & 0xfff0) === 0xec40 || (hw0 & 0xfff0) === 0xec50) && (coproc === 10 || coproc === 11)) {",
  },
  {
    file: 'src/cortex-m33/execute-fpu.ts',
    from: 'const sn = ((crm & 1) << 4) | ((crm >>> 1) << 1);',
    to: 'const sn = coproc === 11 ? ((((hw1 >>> 5) & 1) << 4) | crm) * 2 : ((crm & 1) << 4) | ((crm >>> 1) << 1);',
  },
  {
    file: 'src/cortex-m33/execute-thumb32.ts',
    from: '    case 0b1010: // ADC\n      writeDpResult(core, rd, addSubFlags(core, rnVal, shifted, true, regs.C ? 1 : 0, setFlags));',
    to: '    case 0b0110: // PKHBT (tb 0: the bottom half of Rn, the top of the shifted Rm), PKHTB (tb 1)\n' +
      '      writeDpResult(core, rd, (hw1 & 0x20) !== 0 ? ((rnVal & 0xffff0000) | (shifted & 0xffff)) >>> 0\n' +
      '        : ((shifted & 0xffff0000) | (rnVal & 0xffff)) >>> 0);\n' +
      '      return 1;\n' +
      '    case 0b1010: // ADC\n      writeDpResult(core, rd, addSubFlags(core, rnVal, shifted, true, regs.C ? 1 : 0, setFlags));',
  },
  {
    file: 'src/cortex-m33/execute-thumb32.ts',
    from: '  if (op === 0b1110) {\n    // UMLAL: unsigned Rn*Rm + RdHi:RdLo',
    to: '  if (op === 0b1110 && ((hw1 >>> 4) & 0xf) === 0b0110) {\n' +
      '    // UMAAL: Rn*Rm + RdLo + RdHi, each word added on its own, never as a JS Number of 64 bits\n' +
      '    mul64(regs.r[rn] >>> 0, regs.r[rm] >>> 0, core.mul64Scratch);\n' +
      '    const addLo = regs.r[rdLo] >>> 0;\n' +
      '    const addHi = regs.r[rdHi] >>> 0;\n' +
      '    const lo1 = ((core.mul64Scratch.lo >>> 0) + addLo) >>> 0;\n' +
      '    const hi1 = ((core.mul64Scratch.hi >>> 0) + (lo1 < addLo ? 1 : 0)) >>> 0;\n' +
      '    const lo2 = (lo1 + addHi) >>> 0;\n' +
      '    regs.r[rdLo] = lo2;\n' +
      '    regs.r[rdHi] = (hi1 + (lo2 < addHi ? 1 : 0)) >>> 0;\n' +
      '    return 2;\n' +
      '  }\n' +
      '  if (op === 0b1110) {\n    // UMLAL: unsigned Rn*Rm + RdHi:RdLo',
  },
];

for (const { file, from, to } of PATCHES) {
  const path = join(source, file);
  const text = readFileSync(path, 'utf8');
  if (text.includes(to)) {
    continue; // patched already (a second npm ci)
  }

  const count = text.split(from).length - 1;
  if (count !== 1) {
    console.error(`setup.mjs: the patch of ${file} matches ${count} times, not once: ${from}`);
    process.exit(1);
  }

  writeFileSync(path, text.replace(from, to));
}

mkdirSync(dirname(bundle), { recursive: true });
await build({
  entryPoints: [join(source, 'src', 'index.ts')],
  bundle: true,
  platform: 'node',
  format: 'esm',
  target: 'node18',
  outfile: bundle,
  // rp2350js's utils/time.ts reads Node's clock through eval('require'), which an ES module has not: the bundle gets a
  // require of its own
  banner: {
    js: `// rp2350js ${COMMIT} (${REPOSITORY}, MIT), bundled by tools/rp2350-sim/setup.mjs\n` +
      "import { createRequire } from 'node:module';\nconst require = createRequire(import.meta.url);",
  },
  logLevel: 'warning',
  logOverride: { 'direct-eval': 'silent' }, // the eval above, which the banner's require serves
});
writeFileSync(join(here, 'dist', 'COMMIT'), `${COMMIT}\n`);
console.log(`setup.mjs: rp2350js ${COMMIT} bundled into dist/rp2350js.mjs`);
