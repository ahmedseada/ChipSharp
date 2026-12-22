// Builds what the differentials run (tools/chipsim-diff/m33/README.md):
//   - out/rp2350js-m33.mjs: js/entry.ts bundled over tools/rp2350-sim's copy of rp2350js (the commit setup.mjs pins,
//     with its six patches) by that folder's own esbuild, so that no code of rp2350js is kept in this tool and nothing
//     is fetched that `npm ci` in tools/rp2350-sim has not fetched already;
//   - cs/bin/Release/net10.0/m33diff.dll: the C# runner, built on src/ChipSharp.Simulators (dotnet build -c Release).
// usage: node tools/chipsim-diff/m33/scripts/build.mjs [--rp2350-sim <folder>] [--no-dotnet]
// --rp2350-sim takes another tools/rp2350-sim where `npm ci` has run (another checkout's); its rp2350js must be at the
// commit this repository's setup.mjs pins.
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const tool = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const repository = resolve(tool, '..', '..', '..');
const usage = 'usage: node tools/chipsim-diff/m33/scripts/build.mjs [--rp2350-sim <folder>] [--no-dotnet]';
const fail = (message) => {
  console.error(`build.mjs: ${message}`);
  process.exit(1);
};

let sim = join(repository, 'tools', 'rp2350-sim');
let dotnet = true;
const args = process.argv.slice(2);
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--rp2350-sim' && i + 1 < args.length) sim = resolve(args[++i]);
  else if (args[i] === '--no-dotnet') dotnet = false;
  else {
    console.error(usage);
    process.exit(2);
  }
}

// rp2350js as setup.mjs leaves it: the pinned commit, its two patched files, and dist/COMMIT, which setup.mjs writes
// only once every patch has matched and the library is bundled
const pinned = /export const COMMIT = '([0-9a-f]{40})'/.exec(
  readFileSync(join(repository, 'tools', 'rp2350-sim', 'setup.mjs'), 'utf8'))[1];
const source = join(sim, 'rp2350js');
if (!existsSync(join(source, '.git')) || !existsSync(join(sim, 'node_modules', 'esbuild'))) {
  fail(`${sim} has no rp2350js or no esbuild: run npm ci there first (README.md, Setting up)`);
}

const git = (...gitArgs) => execFileSync('git', ['-C', source, ...gitArgs], { stdio: ['ignore', 'pipe', 'inherit'] })
  .toString().trim();
const head = git('rev-parse', 'HEAD');
if (head !== pinned) fail(`${source} is at ${head}, not the commit tools/rp2350-sim/setup.mjs pins (${pinned})`);
const stamp = join(sim, 'dist', 'COMMIT');
if (!existsSync(stamp) || readFileSync(stamp, 'utf8').trim() !== pinned) {
  fail(`${sim}'s setup.mjs has not finished (no dist/COMMIT naming ${pinned}): run npm ci there again`);
}

const patched = git('diff', '--name-only').split('\n').filter(Boolean).sort().join(', ');
if (patched !== 'src/cortex-m33/execute-fpu.ts, src/cortex-m33/execute-thumb32.ts') {
  fail(`rp2350js's changed files are not the two setup.mjs patches: ${patched || 'none'}`);
}

// the folder's own esbuild (its node_modules/esbuild, which node_modules/.bin/esbuild runs)
const { build, version } = createRequire(join(sim, 'package.json'))('esbuild');
const bundle = join(tool, 'out', 'rp2350js-m33.mjs');
await build({
  entryPoints: [join(tool, 'js', 'entry.ts')],
  bundle: true,
  platform: 'node',
  format: 'esm',
  target: 'node18',
  outfile: bundle,
  alias: { rp2350js: source },
  // rp2350js's utils/time.ts reads Node's clock through eval('require'), which an ES module has not (as setup.mjs)
  banner: {
    js: `// rp2350js ${pinned} (https://github.com/c1570/rp2350js, MIT), with tools/rp2350-sim/setup.mjs's patches, ` +
      'bundled by tools/chipsim-diff/m33/scripts/build.mjs\n' +
      "import { createRequire } from 'node:module';\nconst require = createRequire(import.meta.url);",
  },
  logLevel: 'warning',
  logOverride: { 'direct-eval': 'silent' },
});
console.log(`build.mjs: rp2350js ${pinned} from ${source} bundled into out/rp2350js-m33.mjs (esbuild ${version})`);

if (dotnet) {
  const result = spawnSync('dotnet', ['build', join(tool, 'cs'), '-c', 'Release', '-nologo', '-v', 'quiet'],
    { stdio: 'inherit' });
  if (result.status !== 0) fail(`dotnet build of cs/ failed (${result.error?.message ?? `exit code ${result.status}`})`);
  console.log('build.mjs: the C# runner built: cs/bin/Release/net10.0/m33diff.dll');
}
