// Timer32, Timer32PeriodicAlarm and BasePeripheral (UnimplementedPeripheral) of rp2350js, driven by random operations;
// the C# runner's "units" drives the port's with the same operations and writes the same trace.
// usage: node js/units.mjs gen <seed> <count> <ops.json> | node js/units.mjs run <ops.json> <trace.txt>
import { readFileSync, writeFileSync } from 'node:fs';
import { Timer32, Timer32PeriodicAlarm, UnimplementedPeripheral, SimulationClock } from '../out/rp2350js-m33.mjs';

const f64 = new Float64Array(1);
const f64w = new Uint32Array(f64.buffer);
const dbits = (x) => { f64[0] = x; return f64w[1].toString(16).padStart(8, '0') + f64w[0].toString(16).padStart(8, '0'); };

if (process.argv[2] === 'gen') {
  let a = Number(process.argv[3]);
  const rnd = () => { a |= 0; a = (a + 0x6d2b79f5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
  const ri = (n) => Math.floor(rnd() * n);
  const pick = (xs) => xs[ri(xs.length)];
  const suites = [];
  for (let c = 0; c < Number(process.argv[4]); c++) {
    const ops = [];
    const tops = [0xffffffff, 0xffff, 0xff, 1000, 7, 0xffffff];
    for (let i = 0; i < 200; i++) {
      const p = rnd();
      if (p < 0.3) ops.push(['tick', ri(200000) + rnd()]);
      else if (p < 0.37) ops.push(['set', pick([0, 1, 5, 100, 0xfffe, ri(0x10000), 4294967295, -3, 7.5]), ri(2)]);
      else if (p < 0.4) ops.push(['reset']);
      else if (p < 0.44) ops.push(['advance', pick([1, -1, 100, -100, 0x8000, 2.5])]);
      else if (p < 0.5) ops.push(['top', pick(tops)]);
      else if (p < 0.54) ops.push(['freq', pick([1e6, 12e6, 125e6, 150e6, 48e6])]);
      else if (p < 0.58) ops.push(['prescaler', pick([1, 2, 3.5, 16, 256])]);
      else if (p < 0.66) ops.push(['enable', ri(2)]);
      else if (p < 0.72) ops.push(['mode', ri(3)]);
      else if (p < 0.8) ops.push(['aenable', ri(2)]);
      else if (p < 0.88) ops.push(['target', pick([0, 1, 3, 6, 7, 8, 100, 999, 1000, 0xff, 0xffff, 0x10000, 0xfffffff0, ri(0x10000)])]);
      else ops.push(['per', ri(4), pick([0, 4, 0x10, 0x1000, 0x1004, 0x2abc, 0x3ffc, ri(0x4000)]), pick([0, 1, 0xffffffff, -1, -2147483648, ri(0x10000), 0x80000000]), ri(5)]);
    }
    suites.push({ freq: pick([1e6, 12e6, 125e6, 150e6]), ops });
  }
  writeFileSync(process.argv[5], JSON.stringify(suites));
} else {
  const suites = JSON.parse(readFileSync(process.argv[3], 'utf8'));
  const out = [];
  console.warn = (...args) => out.push('CW ' + args.join(' '));
  for (const s of suites) {
    out.push('SUITE');
    const clock = new SimulationClock();
    const timer = new Timer32('T', clock, s.freq);
    const alarm = new Timer32PeriodicAlarm('A', timer, { fire: () => out.push(`fire ${dbits(clock.nanos)} ${timer.counter}`) });
    const logger = { debug: (c, m) => out.push(`L debug [${c}] ${m}`), info: (c, m) => out.push(`L info [${c}] ${m}`), warn: (c, m) => out.push(`L warn [${c}] ${m}`), error: (c, m) => out.push(`L error [${c}] ${m}`) };
    const per = new UnimplementedPeripheral({ logger }, 'UNI');
    let fires = 0;
    for (const o of s.ops) {
      switch (o[0]) {
        case 'tick': clock.tick(o[1]); break;
        case 'set': timer.set(o[1], o[2] !== 0); break;
        case 'reset': timer.reset(); break;
        case 'advance': timer.advance(o[1]); break;
        case 'top': timer.top = o[1]; break;
        case 'freq': timer.frequency = o[1]; break;
        case 'prescaler': timer.prescaler = o[1]; break;
        case 'enable': timer.enable = o[1] !== 0; break;
        case 'mode': timer.mode = o[1]; break;
        case 'aenable': alarm.enable = o[1] !== 0; break;
        case 'target': alarm.target = o[1]; break;
        case 'per':
          if (o[1] === 0) out.push(`PR ${per.readUint32(o[2]) >>> 0}`);
          else if (o[1] === 1) out.push(`PRV ${per.readUint32ViaCore(o[2], 1) >>> 0}`);
          else if (o[1] === 2) per.writeUint32ViaCore(o[2], o[3], 0);
          else per.writeUint32Atomic(o[2], o[3], o[4]);
          break;
      }
      out.push(`${o[0]} c=${timer.counter} raw=${dbits(timer.rawCounter)} top=${timer.top} en=${+timer.enable} m=${timer.mode} f=${timer.frequency} p=${timer.prescaler} t=${dbits(clock.nanos)} a=${+alarm.enable},${alarm.target}`);
    }
  }
  writeFileSync(process.argv[4], out.join('\n') + '\n');
  process.stderr.write(`${suites.length} suites, ${out.length} lines\n`);
}
