// Runs two chips at once and wires them together: the first one's I2C or SPI controller to the second one's, which its
// program has made a device (ChipSharp.Hardware's I2cTarget and SpiPeripheral), or a serial port of each (Uart). Each is an RP2040 (a .uf2; rp2040js), an
// RP2350 (a .uf2; rp2350js, tools/rp2350-sim, whose folder needs its own npm ci) or an Arduino Uno or Nano (a .hex;
// avr8js, tools/avr-sim, the same). The device's side, which none of the three simulators has, is in device-mode.mjs here
// and in tools/avr-sim, which say how far to trust it. run.mjs runs one chip, and does not use this.
//
// Usage:
//
//     node tools/rp2040-sim/two-chips.mjs <controller's image> <device's image> [--ms <simulated ms, default 100>]
//                                         [--i2c <controller's bus>=<device's bus>]
//                                         [--spi <controller's bus>=<device's bus>@<chip select>=<select>]
//                                         [--uart <controller's port>=<device's port>]
//                                         [--lin <controller's port>=<device's port>]
//                                         [--low <microseconds>us@<milliseconds>ms]... [--show <A|B><pin>]...
//                                         [--input <A|B><pin>=<high|low>[@<milliseconds>ms]]...
//                                         [--wire <controller's pin>=<device's pin>]... [--late <microseconds>]
//
//     --i2c 0=0             the two chips' I2C0 on one bus
//     --spi 0=0@17=17       the two chips' SPI0, each TX to the other's RX; the controller's GPIO 17, an output of its
//                           program, to the device's select pin, GPIO 17
//     --uart 1=0            the first chip's UART1 to the second's UART0, each TX to the other's RX, as levels on a wire:
//                           bits, breaks, disturbances (uart-wire.mjs). An Uno's one port is 0
//     --lin 1=1             the two UARTs on one wire, as on a LIN bus: low when either holds it low, and each hears itself
//     --low 60us@12.3ms     something else holds that line low from 12.3 ms on, for 60 us (noise, a short to GND)
//     --show B13            prints each change of the second chip's pin 13: low, high, or input while it is no output
//     --input B14=low       drives the second chip's pin 14 from outside, as a button would; with @100ms from then on
//     --wire 15=14          the controller's GPIO 15, an output, to the device's GPIO 14 (an Uno's pins: 0 to 13 are D0 to
//                           D13, 14 to 19 A0 to A5)
//     --late 300            the device starts so many microseconds after the controller
//
// Output: each chip's lines on its first serial port ("A: " the controller's, "B: " the device's; not of a port --uart or
// --lin wires), the I2C transfers on the bus, the frames on the serial line ("line: ", uart-wire.mjs says how), what the
// device's model says is wrong, and why the run stopped. Exit code 0 when it ran for its time, 3 when a program went wrong
// (a breakpoint, or an access the simulator stops on), 1 and 2 for a bad image or arguments.

import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as rp2040js from 'rp2040js';
import { peripheralMode, resetBlocks, spiController, targetMode, wireI2c, wireSpi } from './device-mode.mjs';
import { pl011End, usart0End, wireUarts } from './uart-wire.mjs';

const FLASH_START = 0x10000000;
const UF2_MAGIC = [0x0a324655, 0x9e5d5157, 0x0ab16f30];
const RP2040_FAMILY = 0xe48bff56;
const RP2350_FAMILY = 0xe48bff59;
const UNO = 'uno';
const UNO_HZ = 16e6;
const BOOT2_RAM = 0x20041f00;

function stop(message, code) {
  console.error(`two-chips.mjs: ${message}`);
  process.exit(code);
}

function parse(args) {
  const options = { images: [], ms: 100, i2c: null, spi: null, uart: null, lows: [], shows: [], inputs: [], wires: [], late: 0 };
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
      case '--uart':
      case '--lin': options.uart = [...numbers(args[i + 1], /^([01])=([01])$/, args[i]), args[i++] === '--lin']; break;
      case '--low': {
        const [long, at] = numbers(args[++i], /^(\d+(?:\.\d+)?)us@(\d+(?:\.\d+)?)ms$/, '--low');
        options.lows.push({ at: at * 1e6, long: long * 1e3 });
        break;
      }

      case '--input': {
        const match = /^([AB])(\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(args[++i] ?? '');
        options.inputs.push(match ? { name: match[1], pin: Number(match[2]), high: match[3] === 'high', at: Number(match[4] ?? 0) * 1e6 }
          : stop(`--input: not '${args[i]}' (see the comment at the top of the file).`, 2));
        break;
      }

      case '--show': options.shows.push([args[++i]?.[0], ...numbers(args[i], /^[AB](\d+)$/, '--show')]); break;
      case '--wire': options.wires.push(numbers(args[++i], /^(\d+)=(\d+)$/, '--wire')); break;
      default: options.images.push(args[i]);
    }
  }

  return options.images.length === 2 ? options : stop('it needs two images, the controller\'s and the device\'s.', 2);
}

// An Intel HEX file's data records (run.mjs of tools/avr-sim checks the file's form; the address records are not needed
// for 32 KB).
function readHex(path, text) {
  return text.split('\n').map((line) => Buffer.from(line.trim().slice(1), 'hex')).filter((record) => record[3] === 0)
    .map((record) => ({ address: record.readUInt16BE(1), bytes: record.subarray(4, 4 + record[0]) }));
}

// The image's bytes into flash, and which chip's it is.
function read(path) {
  const data = existsSync(path) ? readFileSync(path) : stop(`there is no '${path}'.`, 1);
  if (path.endsWith('.hex')) {
    return { family: UNO, blocks: readHex(path, data.toString('latin1')) };
  }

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

// A chip started at its image, with what every kind has in common: its name, its time, its lines.
class Chip {
  constructor(name, clock, alarm) {
    Object.assign(this, { name, clock, alarm, broken: null });
    this.warn = (text) => this.log(`! ${text}`);
    const line = [];
    this.serial = (value) => {
      if (value !== 0x0a) {
        line.push(value);
        return;
      }

      this.log(Buffer.from(line).toString('latin1').replace(/\r$/, ''));
      line.length = 0;
    };
  }

  log(text) {
    console.log(`[${(this.clock.nanos / 1e6).toFixed(3).padStart(10)} ms] ${this.name}: ${text}`);
  }
}

// The RP2040 and the RP2350, whose simulators have the same shapes
class Rp2 extends Chip {
  constructor(name, mcu, core, resets, resetBits, alarm) {
    super(name, mcu.clock, alarm);
    Object.assign(this, { mcu, core });
    this.targets = mcu.i2c.map((i2c) => targetMode(i2c, this.warn));
    this.peripherals = mcu.spi.map((spi) => peripheralMode(spi, this.warn));
    resetBlocks(resets, [
      ...this.targets.map((target, bus) => [resetBits.i2c + bus, () => target.reset()]),
      ...this.peripherals.map((peripheral, bus) => [resetBits.spi + bus, () => peripheral.reset()]),
    ]);
    mcu.uart[0].onByte = this.serial;

    // a pin nothing drives follows its pad's pull, as run.mjs has it
    mcu.gpio.slice(0, 30).forEach((pin) => pin.addListener((state) => {
      if (!pin.wired && state >= rp2040js.GPIOPinState.Input) {
        pin.setInputValue(state === rp2040js.GPIOPinState.InputPullUp);
      }
    }));
  }

  get pc() {
    return this.core.PC >>> 0;
  }

  i2cController(bus) {
    return this.mcu.i2c[bus];
  }

  i2cBitNanos(bus) {
    const i2c = this.mcu.i2c[bus];
    return ((i2c.fsClockHighPeriod + i2c.fsClockLowPeriod) * 1e9) / this.mcu.clkSys;
  }

  spiController(bus) {
    return spiController(this.mcu.spi[bus], () => this.mcu.clkPeri);
  }

  // What it does with a pin, now and at each change
  show(pin, changed) {
    const gpio = this.mcu.gpio[pin];
    const { Low, High } = rp2040js.GPIOPinState;
    const follow = () => changed(gpio.value === Low ? 'low' : gpio.value === High ? 'high' : 'input');
    gpio.addListener(follow);
    follow();
  }

  // A serial port as an end of the line between the chips: what it sends is no longer printed as text
  uartEnd(port) {
    const { clock, alarm } = this;
    this.mcu.uart[port].onByte = () => {};
    return pl011End(this.name, this.mcu.uart[port], {
      get nanos() { return clock.nanos; },
      createAlarm: (callback) => ({ schedule: (nanos) => alarm(nanos, callback) }), // (rp2350js takes its callbacks otherwise)
    }, (text) => this.log(text));
  }

  // An output's level: low(true or false) now and at each change
  watch(pin, low) {
    const gpio = this.mcu.gpio[pin];
    const follow = () => low(gpio.value === rp2040js.GPIOPinState.Low);
    gpio.addListener(follow);
    follow();
  }

  drive(pin, high) {
    this.mcu.gpio[pin].wired = true;
    this.mcu.gpio[pin].setInputValue(high);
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

class Rp2040 extends Rp2 {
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

class Rp2350 extends Rp2 {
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

// An Arduino Uno (or a Nano): the ATmega328P at 16 MHz
class Uno extends Chip {
  static load() {
    const avr = join(dirname(fileURLToPath(import.meta.url)), '../avr-sim');
    return existsSync(join(avr, 'node_modules')) ? import(pathToFileURL(join(avr, 'device-mode.mjs')).href)
      : stop('an Uno image needs avr8js: run npm ci in tools/avr-sim.', 1);
  }

  constructor(name, image, avr) {
    const program = new Uint16Array(0x4000);
    image.blocks.forEach(({ address, bytes }) => new Uint8Array(program.buffer).set(bytes, address));
    const cpu = new avr.CPU(program, 2048);
    super(name, { get nanos() { return (cpu.cycles * 1e9) / UNO_HZ; } },
      (nanos, callback) => cpu.addClockEvent(callback, Math.round((nanos * UNO_HZ) / 1e9)));
    Object.assign(this, { avr, cpu, program, wired: new Set() });
    [avr.timer0Config, avr.timer1Config, avr.timer2Config].forEach((config) => new avr.AVRTimer(cpu, config));
    this.ports = [avr.portDConfig, avr.portBConfig, avr.portCConfig].map((config, index) => {
      const port = new avr.AVRIOPort(cpu, config);
      port.addListener(() => {
        for (let bit = 0; bit < 8; bit++) {
          if (!this.wired.has(index * 8 + bit)) {
            port.setPin(bit, port.pinState(bit) === avr.PinState.InputPullUp); // follows its pull-up
          }
        }
      });
      return port;
    });
    this.usart = new avr.AVRUSART(cpu, avr.usart0Config, UNO_HZ);
    this.usart.onByteTransmit = this.serial;
    this.twi = new avr.AVRTWI(cpu, avr.twiConfig, UNO_HZ);
    this.spi = new avr.AVRSPI(cpu, avr.spiConfig, UNO_HZ);
    this.targets = [avr.targetMode(cpu, this.twi, this.warn)];
    this.peripherals = [avr.peripheralMode(cpu, this.spi, this.warn)];
  }

  get pc() {
    return this.cpu.pc * 2;
  }

  // D0-D7 are port D, D8-D13 port B, A0-A5 port C
  place(pin) {
    return pin < 8 ? [0, pin] : pin < 14 ? [1, pin - 8] : [2, pin - 14];
  }

  // avr8js's TWI with the callbacks rp2040js's I2C has
  i2cController() {
    const { twi } = this;
    const controller = {
      completeStart: () => twi.completeStart(),
      completeConnect: (answered) => twi.completeConnect(answered),
      completeWrite: (taken) => twi.completeWrite(taken),
      completeRead: (value) => twi.completeRead(value),
      completeStop: () => twi.completeStop(),
    };
    twi.eventHandler = {
      start: (restart) => controller.onStart(restart),
      stop: () => controller.onStop(),
      connectToSlave: (address, write) => controller.onConnect(address, write ? 0 : 1),
      writeByte: (value) => controller.onWriteByte(value),
      readByte: (more) => controller.onReadByte(more),
    };
    return controller;
  }

  i2cBitNanos() {
    return 1e9 / this.twi.sclFrequency;
  }

  spiController() {
    const { cpu, spi } = this;
    return {
      mode: () => (cpu.data[this.avr.spiConfig.SPCR] >> 2) & 3,
      bitNanos: () => 1e9 / spi.spiFrequency,
      set onTransmit(callback) {
        spi.onByte = callback;
      },
      completeTransmit: (value) => spi.completeTransfer(value),
    };
  }

  show(pin, changed) {
    const [port, bit] = this.place(pin);
    const { Low, High } = this.avr.PinState;
    const follow = () => {
      const state = this.ports[port].pinState(bit);
      changed(state === Low ? 'low' : state === High ? 'high' : 'input');
    };
    this.ports[port].addListener(follow);
    follow();
  }

  uartEnd(port) {
    const { PinState } = this.avr;
    return port === 0
      ? usart0End(this.name, this.usart, () => this.ports[0].pinState(1) !== PinState.Low, (changed) => this.ports[0].addListener(changed),
        (text) => this.log(text))
      : stop('an Uno has one serial port, 0.', 2);
  }

  watch(pin, low) {
    const [port, bit] = this.place(pin);
    const follow = () => low(this.ports[port].pinState(bit) === this.avr.PinState.Low);
    this.ports[port].addListener(follow);
    follow();
  }

  drive(pin, high) {
    const [port, bit] = this.place(pin);
    this.wired.add(port * 8 + bit);
    this.ports[port].setPin(bit, high);
  }

  step(until) {
    const { cpu } = this;
    const opcode = this.program[cpu.pc];
    if (opcode === 0x9598) {
      this.broken = 1; // BREAK: the runtime's stop after a failure
    } else if (opcode === 0x9588 && !cpu.interruptsEnabled) {
      cpu.cycles += Math.max(1, Math.ceil(((until - this.clock.nanos) * UNO_HZ) / 1e9)); // SLEEP: the program is over
      cpu.tick();
    } else {
      this.avr.avrInstruction(cpu);
      cpu.tick();
    }
  }
}

const options = parse(process.argv.slice(2));
const images = options.images.map(read);
const simulator = images.some((image) => image.family === RP2350_FAMILY) ? await Rp2350.load() : null;
const avr = images.some((image) => image.family === UNO) ? await Uno.load() : null;
const [a, b] = images.map((image, i) => (image.family === UNO ? new Uno('AB'[i], image, avr)
  : image.family === RP2040_FAMILY ? new Rp2040('AB'[i], image) : new Rp2350('AB'[i], image, simulator)));

// the wires: an output of the controller's program, on a pin of the device's
const wire = (from, to, changed) => a.watch(from, (low) => {
  b.drive(to, !low);
  changed?.(low);
});
options.wires.forEach(([from, to]) => wire(from, to));
if (options.i2c !== null) {
  const [bus, device] = options.i2c;
  wireI2c(a.i2cController(bus), a.targets[bus], b.targets[device] ?? stop('the device has no such I2C bus.', 2), a.alarm,
    () => a.i2cBitNanos(bus), (text) => a.log(`I2C ${text}`));
}

if (options.spi !== null) {
  const [bus, device, from, to] = options.spi;
  const peripheral = b.peripherals[device] ?? stop('the device has no such SPI bus.', 2);
  wire(from, to, (low) => peripheral.select(low));
  wireSpi(a.spiController(bus), peripheral, a.alarm);
}

let line = null;
if (options.uart !== null) {
  const [from, to, oneWire] = options.uart;
  if (options.late > 0) {
    stop('--late is not for a serial line: both ends keep one time.', 2);
  }

  line = wireUarts(a.uartEnd(from), b.uartEnd(to), oneWire, options.lows, (nanos, text) =>
    console.log(`[${(nanos / 1e6).toFixed(3).padStart(10)} ms] ${text}`));
}

for (const { name, pin, high, at } of options.inputs) {
  const chip = name === 'A' ? a : b;
  if (at === 0) {
    chip.drive(pin, high);
  } else {
    chip.alarm(at, () => {
      chip.log(`input: pin ${pin} ${high ? 'high' : 'low'}`);
      chip.drive(pin, high);
    });
  }
}

for (const [name, pin] of options.shows) {
  const chip = name === 'A' ? a : b;
  let was = null;
  chip.show(pin, (state) => {
    if (state !== was) {
      was = state;
      chip.log(`pin ${pin} ${state}`);
    }
  });
}

// in step: the chip that is behind goes on, an instruction at a time, asleep no more than 100 ns past the other
const end = options.ms * 1e6;
const late = options.late * 1000;
let reason = `${options.ms} ms of simulated time have passed`;
while (a.clock.nanos < end) {
  const chip = a.clock.nanos <= b.clock.nanos + late ? a : b;
  const other = chip === a ? b.clock.nanos + late : a.clock.nanos - late;
  line?.advance(Math.min(a.clock.nanos, b.clock.nanos));
  try {
    chip.step(other + 100);
  } catch (e) {
    reason = `${chip.name}'s simulator stopped at pc 0x${chip.pc.toString(16)}: ${e.message}`;
    process.exitCode = 3;
    break;
  }

  if (chip.broken !== null) {
    reason = `${chip.name}'s program hit a breakpoint at pc 0x${chip.pc.toString(16)}`;
    process.exitCode = 3;
    break;
  }
}

line?.end();
console.log(`stopped: ${reason}`);
