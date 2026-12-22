// A Blue Pill or a Black Pill as the device of an I2C or SPI bus (ChipSharp.Hardware's I2cTarget and SpiPeripheral), in
// Renode, with a script as the controller of the bus (device-mode.cs has the models: Renode's own are controllers only).
//
//   node device-mode.mjs <bluepill|blackpill> <program.elf> [--i2c <script>] [--spi <script>] [--ms <n>]
//
// An I2C script has an operation a line, at 400 kHz:       and an SPI script, the select on PA4:
//   w <address> <bytes>             a write                  t <hertz> <bytes>   a transfer
//   r <address> <count>             a read                   select <us>         the select low without a clock
//   wr <address> <bytes> : <count>  a write, then a read     wait <us>
//   wait <us>
//
// Both start 5 ms in, and the run ends after --ms (100). It prints, for each script, the virtual time in milliseconds and
// what the controller saw (and how long the target held the clock), then what the program sent to its console. Renode is
// the one chipsharp setup installs, or CHIPSHARP_RENODE's.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const slashes = (path) => path.replaceAll('\\', '/');
const here = slashes(dirname(fileURLToPath(import.meta.url)));

function findRenode() {
  if (process.env.CHIPSHARP_RENODE) return process.env.CHIPSHARP_RENODE;
  const tools = join(process.env.LOCALAPPDATA ?? '', 'ChipSharp', 'tools');
  const folder = existsSync(tools) ? readdirSync(tools).filter((name) => name.startsWith('renode-')).sort().at(-1) : undefined;
  if (!folder) throw new Error('Renode is not there: chipsharp setup installs it, or CHIPSHARP_RENODE names it');
  return join(tools, folder, 'renode.exe');
}

const boards = {
  bluepill: {
    platform: `using "platforms/cpus/stm32f103.repl"

sysbus:
    init:
        Tag <0x40022000, 0x40022003> "FLASH_ACR" 0x00000032

timer4:
    frequency: 72000000

usart1:
    frequency: 72000000
`,
    replaced: ['i2c1', 'dma1'], mips: 72, dma: '0x40020000', dmaInterrupt: 13, rcc: '0x40021000', f4: false,
  },
  blackpill: {
    platform: `using "platforms/cpus/stm32f412.repl"

sram:
    size: 0x20000

flash:
    size: 0x80000

nvic:
    systickFrequency: 96000000

timer5:
    frequency: 96000000

usart1:
    frequency: 96000000

syscfg: Memory.ArrayMemory @ sysbus 0x40013800
    size: 0x400
`,
    replaced: ['i2c1', 'spi1', 'dma2', 'rcc'], mips: 96, dma: '0x40026400', dmaInterrupt: 59, rcc: '0x40023800', f4: true,
  },
};

const [boardName, program, ...rest] = process.argv.slice(2);
const board = boards[boardName];
if (!board || !program) {
  console.error('usage: node device-mode.mjs <bluepill|blackpill> <program.elf> [--i2c <script>] [--spi <script>] [--ms <n>]');
  process.exit(2);
}

const options = { ms: '100' };
for (let i = 0; i < rest.length; i += 2) options[rest[i].replace(/^--/, '')] = rest[i + 1];

const folder = slashes(mkdtempSync(join(tmpdir(), 'chipsharp-stm32-')));
try {
  writeFileSync(`${folder}/renode.config`, `[general]\nhistory-path = ${folder}/history\n`);
  writeFileSync(`${folder}/board.repl`, board.platform);
  writeFileSync(`${folder}/devices.repl`, `i2cDevice: Miscellaneous.DeviceModeI2c @ sysbus 0x40005400
    EventInterrupt -> nvic@31
    ErrorInterrupt -> nvic@32

spiDevice: Miscellaneous.DeviceModeSpi @ sysbus 0x40013000
    selectPort: gpioPortA

dmaDevice: Miscellaneous.DeviceModeDma @ sysbus ${board.dma}
    spi: spiDevice
    streams: ${board.f4}
    IRQ -> nvic@${board.dmaInterrupt}

rccDevice: Miscellaneous.DeviceModeRcc @ sysbus ${board.rcc}
    i2c: i2cDevice
    spi: spiDevice
    f4: ${board.f4}
`);
  const play = ['i2c', 'spi'].filter((bus) => options[bus]);
  writeFileSync(`${folder}/run.resc`, [
    'mach create "board"',
    `machine LoadPlatformDescription @${folder}/board.repl`,
    ...board.replaced.map((name) => `sysbus Unregister sysbus.${name}`),
    `include @${here}/device-mode.cs`,
    `machine LoadPlatformDescription @${folder}/devices.repl`,
    'emulation SetGlobalQuantum "0.000002"',
    `sysbus.cpu PerformanceInMips ${board.mips}`,
    `sysbus.usart1 CreateFileBackend @${folder}/console.txt true`,
    `sysbus LoadELF @${slashes(resolve(program))}`,
    'sysbus.cpu VectorTableOffset 0x08000000',
    'sysbus.gpioPortA OnGPIO 4 true',
    ...play.map((bus) => `sysbus.${bus}Device Play "${slashes(resolve(options[bus]))}" "${folder}/${bus}.txt" 5000`),
    `emulation RunFor "${(Number(options.ms) / 1000).toFixed(6)}"`,
    'quit', ''].join('\n'));
  const run = spawnSync(findRenode(), ['--disable-gui', '--console', '--plain', '--config', `${folder}/renode.config`, '-e',
    `include @${folder}/run.resc`], { encoding: 'utf8', timeout: 300000, stdio: ['ignore', 'pipe', 'pipe'] });
  const said = `${run.stdout ?? ''}${run.stderr ?? ''}`;
  if (run.error || /There was an error executing command|Traceback/.test(said)) {
    console.log(run.error?.message ?? '', said.slice(-3000));
    process.exitCode = 1;
  }

  for (const name of [...play, 'console']) {
    const file = `${folder}/${name}.txt`;
    console.log(`--- ${name}\n${existsSync(file) ? readFileSync(file, 'utf8') : '(nothing)\n'}`);
  }
} finally {
  rmSync(folder, { recursive: true, force: true });
}
