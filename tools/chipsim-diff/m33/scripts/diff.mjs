// Runs the Cortex-M33 differentials (tools/chipsim-diff/m33/README.md): each makes its cases, runs them on rp2350js
// under Node (js/, through out/rp2350js-m33.mjs) and on chipsim's port (cs/, the m33diff runner), compares the two, and
// prints a line for each run and a total. A run that differs keeps its files in out/runs/<differential>/ and shows its
// first difference; an identical run's files are removed. The exit code is 0 when every run is identical.
// usage: node tools/chipsim-diff/m33/scripts/diff.mjs <differential> [options]; without one, the list below
import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, rmSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const tool = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const repository = resolve(tool, '..', '..', '..');
const runner = join(tool, 'cs', 'bin', 'Release', 'net10.0', 'm33diff.dll');
const scenarios = join(repository, 'tests', 'scenarios', 'rp2350');

const USAGE = `usage: node tools/chipsim-diff/m33/scripts/diff.mjs <differential> [options]
  core          the core, Thumb-16, exceptions, the PPB      [--seed 1000] [--count 200] [--batches 1] [--mode random|it|exc|ppb] [--coverage]
  units         Timer32 and the unimplemented peripheral    [--seed 1] [--count 300] [--batches 1]
  fpu-helpers   the FPU's helpers                           [--cases 100000] [--seeds 1101,...] [--node "--max-opt=2"]
  thumb32       one Thumb-32 instruction a case             [--cases 50000] [--seeds 1201,...] [--group G] [--program K] [--node "--max-opt=2"] [--classify]
  programs      random programs through the core's step     [--programs 100] [--steps 1000] [--seeds 1401,...] [--node "--max-opt=2"] [--classify]
  chip          the recorded RP2350 runs, from reset        [--set all|scenarios|docs] [--max 2000000] [--chk 10000] [ids...]
  chip-programs generated programs on the whole chip        [--seeds 12345,777,4242] [--error 777] [--max 300000] [--launch] [--mode step]
  all           every differential's full batch, one after another (hours)
Each differential takes --full (its full batch, as the README lists), --jobs N (runs at once, 3) and --keep (keep
every run's files). --node gives Node's flags for the FPU's differentials ("" for Node's defaults); --classify runs Node
with its default flags and counts TurboFan's two known differences apart (README: V8).`;

// ---- small helpers ----

function parse(argv, flags) {
  const opts = {};
  const rest = [];
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (!a.startsWith('--')) rest.push(a);
    else if (flags.includes(a.slice(2))) opts[a.slice(2)] = true;
    else if (i + 1 < argv.length) opts[a.slice(2)] = argv[++i];
    else throw new Error(`${a} needs a value`);
  }
  return { opts, rest };
}

const list = (text) => String(text).split(',').filter(Boolean).map(Number);
const nodeFlags = (text) => String(text).split(' ').filter(Boolean);
const thousands = (n) => n.toLocaleString('en-US');

// runs a program, its output collected (each side prints little: a summary, or a few lines of differences); the two
// sides of a run go one after the other, so that --jobs N runs N programs at once
function exec(command, args, env) {
  return new Promise((done) => {
    const child = spawn(command, args, { env: env ?? process.env });
    let stdout = '';
    let stderr = '';
    child.stdout.on('data', (d) => { stdout += d; });
    child.stderr.on('data', (d) => { stderr += d; });
    child.on('error', (e) => done({ code: -1, stdout, stderr: stderr + e.message }));
    child.on('close', (code) => done({ code, stdout, stderr }));
  });
}

const node = (flags, script, args, env) => exec(process.execPath, [...flags, join(tool, 'js', script), ...args], env);
const dotnet = (args) => exec('dotnet', [runner, ...args]);
const tail = (text, n = 8) => text.trim().split('\n').slice(-n).join('\n');

async function pool(items, jobs, work) {
  const results = new Array(items.length);
  let next = 0;
  const one = async () => {
    while (next < items.length) {
      const i = next++;
      results[i] = await work(items[i]);
    }
  };
  await Promise.all(Array.from({ length: Math.min(jobs, items.length) }, one));
  return results;
}

function folder(name) {
  const dir = join(tool, 'out', 'runs', name);
  mkdirSync(dir, { recursive: true });
  return dir;
}

function remove(...files) {
  for (const f of files) rmSync(f, { force: true });
}

// the first line where two traces part, with the lines before it, the case (or suite) it is in, and its first field
// (the words between spaces) that differs
function firstDifference(left, right, header) {
  const a = readFileSync(left, 'utf8').split('\n');
  const b = readFileSync(right, 'utf8').split('\n');
  let i = 0;
  while (i < a.length && i < b.length && a[i] === b[i]) i++;
  let start = i;
  while (start > 0 && header && !a[start].startsWith(header)) start--;
  const where = header && a[start]?.startsWith(header) ? `in ${a[start]}, ` : '';
  const cut = (s) => (s === undefined ? '(the trace ends)' : s.length > 300 ? s.slice(0, 300) + ' ...' : s);
  const lines = [`first difference ${where}line ${i + 1}:`, ...a.slice(Math.max(0, i - 2), i).map((l) => `  both: ${cut(l)}`),
    `  Node: ${cut(a[i])}`, `  C#:   ${cut(b[i])}`];
  if (a[i] !== undefined && b[i] !== undefined) {
    const fa = a[i].split(' ');
    const fb = b[i].split(' ');
    let k = 0;
    while (k < fa.length && k < fb.length && fa[k] === fb[k]) k++;
    lines.push(`  the first field that differs, the line's word ${k + 1}: Node ${cut(fa[k] ?? '(none)')}, C# ${cut(fb[k] ?? '(none)')}`);
  }
  return lines.join('\n');
}

function report(name, results) {
  const same = results.filter((r) => r.same).length;
  console.log(`${name}: ${same} of ${results.length} runs identical${results.totals ? `; ${results.totals}` : ''}`);
  return same === results.length;
}

function needBuild() {
  if (!existsSync(join(tool, 'out', 'rp2350js-m33.mjs')) || !existsSync(runner)) {
    console.error('diff.mjs: build first: node tools/chipsim-diff/m33/scripts/build.mjs');
    process.exit(2);
  }
}

// ---- core: core-gen.mjs's cases, both traces compared line for line ----

async function core(argv) {
  const { opts } = parse(argv, ['full', 'keep', 'coverage']);
  const runs = [];
  if (opts.full) {
    for (let i = 0; i < 50; i++) runs.push([100000 + i * 200, 200, 'random']);
    for (const mode of ['it', 'exc', 'ppb']) for (let i = 0; i < 15; i++) runs.push([200000 + i * 200, 200, mode]);
  } else {
    const seed = Number(opts.seed ?? 1000);
    const count = Number(opts.count ?? 200);
    for (let i = 0; i < Number(opts.batches ?? 1); i++) runs.push([seed + i * count, count, opts.mode ?? 'random']);
  }

  const dir = folder('core');
  const coverage = {};
  let steps = 0;
  let cases = 0;
  const results = await pool(runs, Number(opts.jobs ?? 3), async ([seed, count, mode]) => {
    const name = `${mode}-${seed}`;
    const [cases0, js, cs] = ['.json', '-js.txt', '-cs.txt'].map((x) => join(dir, name + x));
    const label = `core ${mode} ${seed} (${count} cases)`;
    const gen = await node([], 'core-gen.mjs', [seed, count, cases0, mode].map(String));
    if (gen.code !== 0) return fail(label, `core-gen.mjs failed:\n${tail(gen.stderr)}`);
    const j = await node([], 'core.mjs', [cases0, js]);
    const c = await dotnet(['core', cases0, cs]);
    if (j.code !== 0 || c.code !== 0) return fail(label, `Node ${j.code}, C# ${c.code}:\n${tail(j.stderr)}\n${tail(c.stderr)}`);
    const summary = /(\d+) cases, (\d+) steps, (\d+) lines/.exec(j.stderr);
    if (!summary || Number(summary[1]) !== count) return fail(label, `Node ran ${summary?.[1] ?? 'no'} cases`);
    const same = readFileSync(js).equals(readFileSync(cs));
    if (opts.coverage && existsSync(js + '.cov.json')) {
      for (const [k, v] of Object.entries(JSON.parse(readFileSync(js + '.cov.json', 'utf8')))) coverage[k] = (coverage[k] ?? 0) + v;
    }
    steps += Number(summary[2]);
    cases += count;
    if (same) {
      console.log(`${label}: identical, ${thousands(Number(summary[2]))} steps, ${thousands(Number(summary[3]))} lines`);
      if (!opts.keep) remove(cases0, js, cs, js + '.cov.json');
    } else {
      console.log(`${label}: DIFFERENT (files kept in ${dir})\n${firstDifference(js, cs, 'CASE ')}`);
    }
    return { same };
  });
  if (opts.coverage) {
    console.log('what the cases reached (instructions by class, exceptions, faults, accesses):');
    for (const [k, v] of Object.entries(coverage).sort()) console.log(String(v).padStart(10), k);
  }
  results.totals = `${thousands(cases)} cases, ${thousands(steps)} steps`;
  return report('core', results);
}

function fail(label, why) {
  console.log(`${label}: FAILED: ${why}`);
  return { same: false };
}

// ---- units: Timer32, Timer32PeriodicAlarm, UnimplementedPeripheral ----

async function units(argv) {
  const { opts } = parse(argv, ['full', 'keep']);
  const count = Number(opts.count ?? (opts.full ? 200 : 300));
  const seed = Number(opts.seed ?? 1);
  const batches = opts.full ? 10 : Number(opts.batches ?? 1);
  const runs = Array.from({ length: batches }, (_, i) => seed + i);
  const dir = folder('units');
  const results = await pool(runs, Number(opts.jobs ?? 3), async (s) => {
    const [ops, js, cs] = ['.json', '-js.txt', '-cs.txt'].map((x) => join(dir, `units-${s}${x}`));
    const label = `units seed ${s} (${count} suites)`;
    const gen = await node([], 'units.mjs', ['gen', String(s), String(count), ops]);
    if (gen.code !== 0) return fail(label, tail(gen.stderr));
    const j = await node([], 'units.mjs', ['run', ops, js]);
    const c = await dotnet(['units', ops, cs]);
    if (j.code !== 0 || c.code !== 0) return fail(label, `Node ${j.code}, C# ${c.code}:\n${tail(j.stderr)}\n${tail(c.stderr)}`);
    const summary = /(\d+) suites, (\d+) lines/.exec(j.stderr);
    if (!summary || Number(summary[1]) !== count) return fail(label, `Node ran ${summary?.[1] ?? 'no'} suites`);
    if (readFileSync(js).equals(readFileSync(cs))) {
      console.log(`${label}: identical, ${thousands(Number(summary[2]))} lines`);
      if (!opts.keep) remove(ops, js, cs);
      return { same: true };
    }
    console.log(`${label}: DIFFERENT (files kept in ${dir})\n${firstDifference(js, cs, 'SUITE')}`);
    return { same: false };
  });
  return report('units', results);
}

// ---- fpu-helpers: the C# runner draws the same operands from the seed and compares with Node's results ----

async function fpuHelpers(argv) {
  const { opts } = parse(argv, ['full', 'keep']);
  const runs = opts.full
    ? [...[1101, 1102, 1103, 1104, 1105].map((s) => [s, 4000000, '--max-opt=2']), [1111, 4000000, '--jitless']]
    : list(opts.seeds ?? '1101').map((s) => [s, Number(opts.cases ?? 100000), opts.node ?? '--max-opt=2']);
  const dir = folder('fpu-helpers');
  let total = 0;
  const results = await pool(runs, Number(opts.jobs ?? 3), async ([seed, cases, flags]) => {
    const file = join(dir, `fpu-${seed}.bin`);
    const label = `fpu-helpers seed ${seed} (${thousands(cases)} cases, node ${flags || 'default flags'})`;
    const gen = await node(nodeFlags(flags), 'fpu-helpers.mjs', [String(cases), String(seed), file]);
    if (gen.code !== 0) return fail(label, tail(gen.stderr));
    const c = await dotnet(['fpu-helpers', String(cases), String(seed), file]);
    const m = /fpu-helpers: (\d+) cases, (\d+) differences/.exec(c.stdout);
    const same = c.code === 0 && m !== null && Number(m[1]) === cases && m[2] === '0';
    if (same) total += cases;
    console.log(`${label}: ${same ? 'identical' : `DIFFERENT (file kept in ${dir})`}${same ? '' : '\n' + tail(c.stdout + c.stderr, 34)}`);
    if (same && !opts.keep) remove(file);
    return { same };
  });
  results.totals = `${thousands(total)} identical cases`;
  return report('fpu-helpers', results);
}

// ---- thumb32: one instruction a case, the C# runner compares word by word ----

async function thumb32(argv) {
  const { opts } = parse(argv, ['full', 'keep', 'classify']);
  const runs = [];
  const add = (seeds, cases, extra) => seeds.forEach((s) => runs.push({ seed: s, cases, ...extra }));
  if (opts.full) {
    add([1201, 1202, 1203, 1204, 1205, 1206, 1207, 1208], 250000, { flags: '--max-opt=2' });
    add([1211, 1212, 1213, 1214], 250000, { flags: '--max-opt=2', group: 13 });
    add([1221, 1222], 250000, { flags: '--max-opt=2', group: 14 });
    add([1231, 1232], 250000, { flags: '--max-opt=2', group: 15 });
    add([1241], 100000, { flags: '--jitless' });
    add([1301, 1302, 1303, 1304], 250000, { classify: true });
    add([1311, 1312, 1313], 250000, { classify: true, program: 40 });
    add([1321, 1322], 250000, { classify: true, program: 40, group: 13 });
  } else {
    add(list(opts.seeds ?? '1201'), Number(opts.cases ?? 50000), {
      flags: opts.node ?? '--max-opt=2', group: opts.group, program: opts.program, classify: !!opts.classify,
    });
  }

  const dir = folder('thumb32');
  // identical cases with --max-opt=2 or --jitless; with Node's default flags, cases and TurboFan's among them
  const tally = { same: 0, classified: 0, turbofan: 0 };
  const results = await pool(runs, Number(opts.jobs ?? 3), async (r) => {
    const env = r.program ? { ...process.env, PROGRAM: String(r.program) } : process.env;
    const extra = r.group !== undefined ? [String(r.group)] : [];
    const tags = `${r.group !== undefined ? `, group ${r.group}` : ''}${r.program ? `, the same ${r.program} instructions` : ''}`;
    const file = join(dir, `t32-${r.seed}.bin`);
    const second = join(dir, `t32-${r.seed}-max-opt-2.bin`);
    const label = `thumb32 seed ${r.seed} (${thousands(r.cases)} cases${tags}, node ${r.classify ? 'default flags, classified' : r.flags || 'default flags'})`;
    const gen = await node(r.classify ? [] : nodeFlags(r.flags), 'thumb32.mjs', [String(r.cases), String(r.seed), file, ...extra], env);
    if (gen.code !== 0) return fail(label, tail(gen.stderr));
    if (r.classify) {
      const alt = await node(['--max-opt=2'], 'thumb32.mjs', [String(r.cases), String(r.seed), second, ...extra], env);
      if (alt.code !== 0) return fail(label, tail(alt.stderr));
    }
    const c = await dotnet(['thumb32', file, ...(r.classify ? [second] : [])]);
    const m = /thumb32: (\d+) cases, (\d+) differences(?:, (\d+) matching only the second run)?/.exec(c.stdout);
    const same = c.code === 0 && m !== null && Number(m[1]) === r.cases && m[2] === '0';
    if (same && r.classify) {
      tally.classified += r.cases;
      tally.turbofan += Number(m[3]);
    } else if (same) {
      tally.same += r.cases;
    }
    const note = r.classify ? ` but for ${m?.[3]} cases that match only the --max-opt=2 run (TurboFan's)` : '';
    console.log(`${label}: ${same ? `identical${note}` : `DIFFERENT (files kept in ${dir})\n${tail(c.stdout + c.stderr, 44)}`}`);
    if (same && !opts.keep) remove(file, second);
    return { same };
  });
  results.totals = [tally.same || !tally.classified ? `${thousands(tally.same)} cases identical` : '',
    tally.classified ? `with Node's default flags, ${thousands(tally.classified)} cases identical but for ` +
      `${thousands(tally.turbofan)} TurboFan's` : ''].filter(Boolean).join('; ');
  return report('thumb32', results);
}

// ---- programs: random programs through the core's step, the C# runner compares after every instruction ----

async function programs(argv) {
  const { opts } = parse(argv, ['full', 'keep', 'classify']);
  const runs = opts.full
    ? [...[1401, 1402, 1403, 1404, 1405, 1406].map((s) => ({ seed: s, programs: 800, steps: 1000, flags: '--max-opt=2' })),
      ...[1501, 1502, 1503].map((s) => ({ seed: s, programs: 800, steps: 1000, classify: true }))]
    : list(opts.seeds ?? '1401').map((s) => ({
      seed: s, programs: Number(opts.programs ?? 100), steps: Number(opts.steps ?? 1000), flags: opts.node ?? '--max-opt=2',
      classify: !!opts.classify,
    }));
  const dir = folder('programs');
  // identical programs and steps with --max-opt=2 or --jitless; with Node's default flags, those without an unexplained
  // difference
  const tally = { programs: 0, steps: 0, classifiedPrograms: 0, classifiedSteps: 0 };
  const results = await pool(runs, Number(opts.jobs ?? 3), async (r) => {
    const file = join(dir, `programs-${r.seed}.bin`);
    const label = `programs seed ${r.seed} (${r.programs} programs of up to ${r.steps} steps, node ${r.classify ? 'default flags, classified' : r.flags || 'default flags'})`;
    const gen = await node(r.classify ? [] : nodeFlags(r.flags), 'programs.mjs', [r.programs, r.steps, r.seed, file].map(String));
    if (gen.code !== 0) return fail(label, tail(gen.stderr));
    const c = await dotnet(['programs', file, ...(r.classify ? ['-c'] : [])]);
    const m = /programs: (\d+) programs, (\d+) steps, (\d+) steps differ in (\d+) programs/.exec(c.stdout);
    const same = c.code === 0 && m !== null && Number(m[1]) === r.programs && (r.classify || m[3] === '0');
    const classified = /classified: (.*)$/m.exec(c.stdout)?.[1];
    if (same && r.classify) {
      tally.classifiedPrograms += r.programs;
      tally.classifiedSteps += Number(m[2]);
    } else if (same) {
      tally.programs += r.programs;
      tally.steps += Number(m[2]);
    }
    const result = r.classify ? `no unexplained difference in ${thousands(Number(m?.[2]))} steps; first differences: ${classified} ` +
      '(the rest of those programs not compared)' : `identical, ${thousands(Number(m?.[2]))} steps`;
    console.log(`${label}: ${same ? result : `DIFFERENT (file kept in ${dir})\n${tail(c.stdout + c.stderr, 34)}`}`);
    if (same && !opts.keep) remove(file);
    return { same };
  });
  results.totals = [tally.programs || !tally.classifiedPrograms ? `${thousands(tally.programs)} programs, ` +
    `${thousands(tally.steps)} steps identical` : '', tally.classifiedPrograms ? `with Node's default flags, ` +
    `${thousands(tally.classifiedPrograms)} programs, ${thousands(tally.classifiedSteps)} steps without an unexplained ` +
    'difference' : ''].filter(Boolean).join('; ');
  return report('programs', results);
}

// ---- chip: the recorded runs, both sides' traces compared; a difference narrowed to its first event ----

// run.mjs's options the chip trace takes (--ms, --input, --send, and --adc on the chip's own ADC, as a reading); the
// others (the devices, the USB host, PSRAM, the files) are left out and listed
function chipArgs(args) {
  const out = [];
  const dropped = [];
  for (let i = 0; i < args.length; i++) {
    const a = args[i];
    if (['--ms', '--input', '--send'].includes(a)) out.push(a, args[++i]);
    else if (['--uart0', '--usb-file', '--flash-file'].includes(a)) i++;
    else if (a === '--adc' && /^(26|27|28|29|temp)=/.test(args[i + 1])) {
      // the reading run.mjs works out (Math.round of a positive number)
      const m = /^(26|27|28|29|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/.exec(args[++i]);
      const number = Number(m[2]);
      const volts = m[1] === 'temp' ? 0.706 - (number - 27) * 0.001721 : m[3] === 'V' ? number : null;
      const reading = volts === null ? number : Math.floor((volts / 3.3) * 4096 + 0.5);
      const input = m[1] === 'temp' ? 4 : Number(m[1]) - 26;
      out.push('--adcset', `${input}=${Math.trunc(Math.min(reading, 4095))}${m[4] ? `@${m[4]}ms` : ''}`);
    } else if (['--psram', '--no-psram', '--no-usb-host', '--uart-timing'].includes(a)) dropped.push(a);
    else if (a.startsWith('--')) { dropped.push(a); i++; }
  }
  return { out, dropped };
}

async function chipCompare(dir, id, image, args, keep) {
  const js = join(dir, `${id}-js.txt`);
  const cs = join(dir, `${id}-cs.txt`);
  const j = await node([], 'chip.mjs', [image, js, ...args]);
  const c = await dotnet(['chip', image, cs, ...args]);
  if (j.code !== 0 || c.code !== 0 || !existsSync(js) || !existsSync(cs)) {
    return { same: false, text: `FAILED: Node ${j.code}, C# ${c.code}\n${tail(j.stderr)}\n${tail(c.stdout + c.stderr)}` };
  }
  const a = readFileSync(js, 'utf8');
  const b = readFileSync(cs, 'utf8');
  const end = a.trim().split('\n').at(-1);
  if (a === b) {
    if (!keep) remove(js, cs);
    return { same: true, text: end };
  }

  // the first check line (or the end line) that differs bounds the first event that differs: run both again with the
  // events between the check before it and it written in full
  const la = a.trim().split('\n');
  const lb = b.trim().split('\n');
  let i = 0;
  while (i < la.length && i < lb.length && la[i] === lb[i]) i++;
  const before = i > 0 ? Number(la[i - 1].split(' ')[2]) : 0;
  const at = /^chk \d+ (\d+) /.exec(la[i] ?? '')?.[1];
  const range = ['--from', String(before), '--to', at ? String(Number(at) + 1) : '1000000000000000'];
  const [nj, nc] = [join(dir, `${id}-js-events.txt`), join(dir, `${id}-cs-events.txt`)];
  await node([], 'chip.mjs', [image, nj, ...args, ...range]);
  await dotnet(['chip', image, nc, ...args, ...range]);
  const shown = existsSync(nj) && existsSync(nc) ? firstDifference(nj, nc) : '(the narrowed runs failed)';
  return { same: false, text: `DIFFERENT (files kept in ${dir}): Node ${la[i] ?? '(ends)'}, C# ${lb[i] ?? '(ends)'}\n` +
    `events ${before} on, in full:\n${shown}` };
}

async function chip(argv) {
  const { opts, rest } = parse(argv, ['full', 'keep']);
  const sets = { scenarios: ['scenarios.jsonl'], docs: ['docs.jsonl'], all: ['scenarios.jsonl', 'docs.jsonl'] }[opts.set ?? 'all'];
  if (!sets) throw new Error(`--set is all, scenarios or docs, not ${opts.set}`);
  let runs = sets.flatMap((f) => readFileSync(join(scenarios, f), 'utf8').trim().split('\n').map((l) => JSON.parse(l)));
  if (rest.length) runs = runs.filter((r) => rest.includes(r.id));
  const dir = folder('chip');
  const go = async (max) => pool(runs, Number(opts.jobs ?? 3), async (r) => {
    const { out, dropped } = chipArgs(r.args);
    const result = await chipCompare(dir, r.id, join(scenarios, r.program),
      ['--max', String(max), '--chk', String(opts.chk ?? 10000), ...out], opts.keep);
    console.log(`chip ${r.id}: ${result.same ? 'identical, ' : ''}${result.text}${dropped.length ? `  (left out: ${dropped.join(' ')})` : ''}`);
    return { ...result, id: r.id };
  });
  const max = Number(opts.max ?? 2000000);
  let results = await go(max);
  let ok = report(`chip (at most ${thousands(max)} snapshots)`, results);
  if (opts.full) {
    // the runs the cap stopped, again with five times the cap
    const capped = new Set(results.filter((r) => r.same && r.text.startsWith('end max ')).map((r) => r.id));
    runs = runs.filter((r) => capped.has(r.id));
    if (runs.length) {
      results = await go(max * 5);
      ok = report(`chip, the runs the cap stopped (${runs.length}), again with at most ${thousands(max * 5)} snapshots`, results) && ok;
    }
  }
  return ok;
}

// ---- chip-programs: chip-program.mjs's generated programs on the whole chip ----

async function chipPrograms(argv) {
  const { opts } = parse(argv, ['full', 'keep', 'launch']);
  const dir = folder('chip-programs');
  // the seeds whose core 0 ends its line on an invalid address (the chip's error)
  const errors = list(opts.error ?? '777');
  const runs = opts.full
    ? [12345, 777, 4242, 11, 22, 33, 44, 55, 66].map((s) => ({ seed: s, error: errors.includes(s), max: 300000 }))
      .concat([{ seed: 4242, max: 400000, step: true }])
    : list(opts.seeds ?? '12345,777,4242').map((s) => ({
      seed: s, error: errors.includes(s), launch: !!opts.launch, max: Number(opts.max ?? 300000), step: opts.mode === 'step',
    }));
  const results = await pool(runs, Number(opts.jobs ?? 3), async (r) => {
    const name = `program-${r.seed}${r.step ? '-step' : ''}`;
    const image = join(dir, `${name}.uf2`);
    const gen = await node([], 'chip-program.mjs', [image, String(r.seed), r.error ? 'error' : '-', ...(r.launch ? ['launch'] : [])]);
    const label = `chip-programs seed ${r.seed}${r.error ? ', ending on an invalid address' : ''}${r.launch ? ', launched' : ''}${r.step ? ', the chip\'s step' : ''}`;
    if (gen.code !== 0) return fail(label, tail(gen.stderr));
    const args = ['--entry', '--max', String(r.max), '--chk', '10000', ...(r.step ? ['--mode', 'step'] : [])];
    const result = await chipCompare(dir, name, image, args, opts.keep);
    console.log(`${label}: ${result.same ? 'identical, ' : ''}${result.text}`);
    if (result.same && !opts.keep) remove(image);
    return result;
  });
  return report('chip-programs', results);
}

// ---- the command line ----

const differentials = { core, units, 'fpu-helpers': fpuHelpers, thumb32, programs, chip, 'chip-programs': chipPrograms };
const [which, ...argv] = process.argv.slice(2);
if (which === 'all') {
  needBuild();
  let ok = true;
  for (const [name, run] of Object.entries(differentials)) {
    console.log(`== ${name}`);
    ok = (await run(['--full', ...argv])) && ok;
  }
  process.exit(ok ? 0 : 1);
} else if (differentials[which]) {
  needBuild();
  try {
    process.exit((await differentials[which](argv)) ? 0 : 1);
  } catch (e) {
    console.error(`diff.mjs: ${e.message}`);
    process.exit(2);
  }
} else {
  console.error(USAGE);
  process.exit(2);
}
