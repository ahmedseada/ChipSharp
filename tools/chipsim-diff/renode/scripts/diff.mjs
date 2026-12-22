// Runs the Renode model differentials (tools/chipsim-diff/renode/README.md): builds the C# runner, then has it run
// each steps file in Renode 1.17.1 and on chipsim's port and compare them. Prints a line a differential (its lines,
// how many are identical, how many differ) and a total; exits with 0 when no run differs.
//
//   node tools/chipsim-diff/renode/scripts/diff.mjs [names] [--jobs N] [--keep] [--renode <file>] [--coarse]
//
// names: steps files under steps/ without .steps (models/timer_f1), or a folder (models, replay, framework); none: all.
import { spawnSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const tool = join(dirname(fileURLToPath(import.meta.url)), '..');
const dotnet = process.platform === 'win32' ? 'dotnet.exe' : 'dotnet';

const build = spawnSync(dotnet, ['build', join(tool, 'cs'), '-c', 'Release', '-v', 'q', '-nologo'], { stdio: 'inherit' });
if (build.status !== 0) {
  console.error('diff.mjs: the runner did not build');
  process.exit(build.status ?? 2);
}

const runner = join(tool, 'cs', 'bin', 'Release', 'net10.0', 'renodediff.dll');
const run = spawnSync(dotnet, [runner, 'run', ...process.argv.slice(2)], { stdio: 'inherit' });
process.exit(run.status ?? 2);
