// Runs two chips at once and wires them together: the first one's I2C or SPI controller to the second one's, which its
// program has made a device (ChipSharp.Hardware's I2cTarget and SpiPeripheral). Each is an RP2040 (rp2040js) or an RP2350
// (rp2350js, tools/rp2350-sim, whose folder needs its own npm ci); device-mode.mjs is the device's side, which neither
// simulator has, and says how far to trust it. run.mjs runs one chip, and does not use this.
//
// Usage:
//
//     node tools/rp2040-sim/two-chips.mjs <controller.uf2> <device.uf2> [--ms <simulated milliseconds, default 100>]
//                                         [--i2c <controller's bus>=<device's bus>]
//                                         [--spi <controller's bus>=<device's bus>@<chip select>=<select>]
//                                         [--wire <controller's pin>=<device's pin>]... [--late <microseconds>]
//
//     --i2c 0=0             the two chips' I2C0 on one bus
//     --spi 0=0@17=17       the two chips' SPI0, each TX to the other's RX; the controller's GPIO 17, an output of its
//                           program, to the device's select pin, GPIO 17
//     --wire 15=14          the controller's GPIO 15, an output, to the device's GPIO 14
//     --late 300            the device starts so many microseconds after the controller
//
// Output: each chip's lines on UART0 ("A: " the controller's, "B: " the device's), the I2C transfers on the bus, what the
// device's model says is wrong, and why the run stopped. Exit code 0 when it ran for its time, 3 when a program went wrong
// (a breakpoint, or an access the simulator stops on), 1 and 2 for a bad image or arguments.

import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as rp2040js from 'rp2040js';
import { peripheralMode, resetBlocks, targetMode, wireI2c, wireSpi } from './device-mode.mjs';

const FLASH_START = 0x10000000;
const UF2_MAGIC = [0x0a324655, 0x9e5d5157, 0x0ab16f30];
const RP2040_FAMILY = 0xe48bff56;
const RP2350_FAMILY = 0xe48bff59;
const BOOT2_RAM = 0x20041f00;

function stop(message, code) {
  console.error(`two-chips.mjs: ${message}`);
  process.exit(code);
}

function parse(args) {
  const options = { images: [], ms: 100, i2c: null, spi: null, wires: [], late: 0 };
  const numbers = (text, pattern, what) => {
    const match = pattern.exec(text ?? '');
    return match ? match.slice(1).map(Number) : stop(`${what}: not '${text}' (see the comment at the top of the file).`, 2);
  };
  for (let i = 0; i < args.length; i++) {
    switch (args[i]) {
      case '--ms': [options.ms] = numbers(args[++i], /^(\d+(?:\.\d+)?)$/, '--ms'); break;
      case '--late': [options.late] = numbers(args[++i], /^(\d+)$/, '--late'); break;
      case '--i2c': options.i2c = numbers(args[++i], /^([01])=([01])$/, '--i2c'); break;
      case '--spi': options.spi = numbers(args[++i], /^([01])=([01])@(\d+)=(\d+)$/, '--spi'); break;
      case '--wire': options.wires.push(numbers(args[++i], /^(\d+)=(\d+)$/, '--wire')); break;
      default: options.images.push(args[i]);
    }
  }

  return options.images.length === 2 ? options : stop('it needs two images, the controller\'s and the device\'s.', 2);
}

// The image's bytes into flash, and which chip's it is.
function read(path) {
  const data = existsSync(path) ? readFileSync(path) : stop(`there is no '${path}'.`, 1);
  const word = (at) => data.readUInt32LE(at);
  const blocks = [];
  for (let at = 0; at + 512 <= data.length; at += 512) {
    if (word(at) !== UF2_MAGIC[0] || word(at + 4) !== UF2_MAGIC[1] || word(at + 508) !== UF2_MAGIC[2]) {
      stop(`'${path}' is not a UF2 file.`, 1);
    }

    blocks.push({ address: word(at + 12) - FLASH_START, bytes: data.subarray(at + 32, at + 32 + word(at + 16)), family: word(at + 28) });
  }

  const family = blocks[0]?.family;
  return family === RP2040_FAMILY || family === RP2350_FAMILY ? { blocks, family }
    : stop(`'${path}' is not for the RP2040 or the RP2350.`, 1);
}

// A chip started at its image, with what both kinds have in common.
class Chip {
  constructor(name, mcu, core, resets, resetBits, alarm) {
    Object.assign(this, { name, mcu, core, clock: mcu.clock, alarm, broken: null });
    this.warn = (text) => this.log(`! ${text}`);
    this.targets = mcu.i2c.map((i2c) => targetMode(i2c, this.warn));
    this.peripherals = mcu.spi.map((spi) => peripheralMode(spi, this.warn));
    resetBlocks(resets, [
      ...this.targets.map((target, bus) => [resetBits.i2c + bus, () => target.reset()]),
      ...this.peripherals.map((peripheral, bus) => [resetBits.spi + bus, () => peripheral.reset()]),
    ]);
    const line = [];
    mcu.uart[0].onByte = (value) => {
      if (value !== 0x0a) {
        line.push(value);
        return;
      }

      this.log(Buffer.from(line).toString('latin1').replace(/\r$/, ''));
      line.length = 0;
    };

    // a pin nothing drives follows its pad's pull, as run.mjs has it
    mcu.gpio.slice(0, 30).forEach((pin) => pin.addListener((state) => {
      if (!pin.wired && state >= rp2040js.GPIOPinState.Input) {
        pin.setInputValue(state === rp2040js.GPIOPinState.InputPullUp);
      }
    }));
  }

  log(text) {
    console.log(`[${(this.clock.nanos / 1e6).toFixed(3).padStart(10)} ms] ${this.name}: ${text}`);
  }

  // One instruction, or asleep until the next alarm but no further than until.
  step(until) {
    for (const block of [...this.targets, ...this.peripherals]) {
      block.poll();
    }

    if (this.core.waiting && !this.wake()) {
      const next = this.clock.nextAlarm ? this.clock.nanosToNextAlarm : Infinity;
      this.clock.tick(Math.max(Math.min(next > 0 ? next : 100, until - this.clock.nanos), 1));
      return;
    }

    this.execute();
  }
}

class Rp2040 extends Chip {
  constructor(name, image) {
    const mcu = new rp2040js.RP2040();
    mcu.logger = new rp2040js.ConsoleLogger(rp2040js.LogLevel.Error, true);
    image.blocks.forEach(({ address, bytes }) => mcu.flash.set(bytes, address));
    super(name, mcu, mcu.core, mcu.peripherals[0x4000c], { i2c: 3, spi: 16 },
      (nanos, callback) => mcu.clock.createAlarm(callback).schedule(nanos));
    // the boot ROM's part: boot2 in RAM, run with lr 0 (run.mjs checks its CRC too)
    mcu.sram.set(mcu.flash.subarray(0, 256), BOOT2_RAM - 0x20000000);
    Object.assign(mcu.core, { SP: BOOT2_RAM, LR: 0, PC: BOOT2_RAM });
    mcu.onBreak = (code) => {
      this.broken = code;
    };
    // the NVIC clears an interrupt's pending bit as its handler starts (ARMv6-M ARM B3.4.1), and a block whose line is
    // still high sets it again (poll); rp2040js leaves it to the block, so one the program made pending would never end
    const enter = mcu.core.exceptionEntry.bind(mcu.core);
    mcu.core.exceptionEntry = (number) => {
      if ([...mcu.i2c, ...mcu.spi].some(({ irq }) => irq === number - 16)) {
        mcu.core.pendingInterrupts &= ~(1 << (number - 16));
      }

      enter(number);
    };
  }

  wake() {
    return false;
  }

  execute() {
    const cycles = this.core.executeInstruction();
    this.clock.tick((cycles * 1e9) / this.mcu.clkSys);
  }
}

// Read-only answers of blocks rp2350js does not model (as tools/rp2350-sim/run.mjs has them: XOSC stable, PLL_USB locked).
class Answers {
  constructor(answers) {
    this.answers = answers;
  }

  readUint32(offset) {
    return this.answers[offset] ?? 0;
  }

  writeUint32() {}

  writeUint32Atomic() {}
}

class Rp2350 extends Chip {
  static async load() {
    const bundle = join(dirname(fileURLToPath(import.meta.url)), '../rp2350-sim/dist/rp2350js.mjs');
    return existsSync(bundle) ? import(pathToFileURL(bundle).href)
      : stop('an RP2350 image needs rp2350js: run npm ci in tools/rp2350-sim.', 1);
  }

  constructor(name, image, simulator) {
    const mcu = new simulator.RP2350({ coreArch: 'arm' });
    mcu.logger = new simulator.ConsoleLogger(3, true);
    image.blocks.forEach(({ address, bytes }) => mcu.flash.set(bytes, address));
    mcu.peripherals[0x40048] = new Answers({ 0x04: 0x80001000 });
    mcu.peripherals[0x40058] = new Answers({ 0x00: 0x80000000 });
    mcu.peripherals[0x40108] = new Answers({});
    // the NVIC's priorities and SysTick where the architecture has them (run.mjs's fixSystemRegisters says why)
    const read = mcu.ppb.readUint32ViaCore.bind(mcu.ppb);
    const write = mcu.ppb.writeUint32ViaCore.bind(mcu.ppb);
    const moved = (offset) => offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
      : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset;
    mcu.ppb.readUint32ViaCore = (offset, core) => read(moved(offset), core);
    mcu.ppb.writeUint32ViaCore = (offset, value, core) => write(moved(offset), value, core);
    mcu.reset();
    super(name, mcu, mcu.core[0], mcu.resets, { i2c: 4, spi: 18 },
      (nanos, callback) => mcu.clock.createAlarm({ fire: callback }).schedule(nanos));
    mcu.core[0].onBreak = (code) => {
      this.broken = code;
    };
  }

  // WFI wakes for an interrupt PRIMASK holds back (run.mjs's wakeForMaskedInterrupt)
  wake() {
    const state = this.mcu.ppb.coreState[0];
    if (this.core.regs.primask && [0, 1].some((bank) => (state.nvicPending[bank] & state.nvicEnabled[bank]) !== 0)) {
      this.core.waiting = false;
    }

    return !this.core.waiting;
  }

  execute() {
    this.mcu.step();
  }
}

const options = parse(process.argv.slice(2));
const images = options.images.map(read);
const simulator = images.some((image) => image.family === RP2350_FAMILY) ? await Rp2350.load() : null;
const [a, b] = images.map((image, i) => (image.family === RP2040_FAMILY ? new Rp2040('AB'[i], image)
  : new Rp2350('AB'[i], image, simulator)));

// the wires: an output of the controller's program, on a pin of the device's
const wire = (from, to, changed) => {
  const input = b.mcu.gpio[to];
  input.wired = true;
  const follow = () => {
    const low = a.mcu.gpio[from].value === rp2040js.GPIOPinState.Low;
    input.setInputValue(!low);
    changed?.(low);
  };
  a.mcu.gpio[from].addListener(follow);
  follow();
};
options.wires.forEach(([from, to]) => wire(from, to));
if (options.i2c !== null) {
  const controller = a.mcu.i2c[options.i2c[0]];
  wireI2c(controller, a.targets[options.i2c[0]], b.targets[options.i2c[1]], a.alarm,
    () => ((controller.fsClockHighPeriod + controller.fsClockLowPeriod) * 1e9) / a.mcu.clkSys,
    (text) => a.log(`I2C ${text}`));
}

if (options.spi !== null) {
  const [bus, device, from, to] = options.spi;
  const peripheral = b.peripherals[device];
  wire(from, to, (low) => peripheral.select(low));
  wireSpi(a.mcu.spi[bus], peripheral, a.alarm, () => a.mcu.clkPeri);
}

// in step: the chip that is behind goes on, an instruction at a time, asleep no more than 100 ns past the other
const end = options.ms * 1e6;
const late = options.late * 1000;
let reason = `${options.ms} ms of simulated time have passed`;
while (a.clock.nanos < end) {
  const chip = a.clock.nanos <= b.clock.nanos + late ? a : b;
  const other = chip === a ? b.clock.nanos + late : a.clock.nanos - late;
  try {
    chip.step(other + 100);
  } catch (e) {
    reason = `${chip.name}'s simulator stopped at pc 0x${(chip.core.PC >>> 0).toString(16)}: ${e.message}`;
    process.exitCode = 3;
    break;
  }

  if (chip.broken !== null) {
    reason = `${chip.name}'s program hit a breakpoint at pc 0x${(chip.core.PC >>> 0).toString(16)}`;
    process.exitCode = 3;
    break;
  }
}

console.log(`stopped: ${reason}`);
