// The ATtiny85 for run.mjs (--chip attiny85): runs an ATtiny85's .hex, as `chipsharp build -t attiny85` (the chip on its
// own, 8 MHz) or `-t digispark` (16.5 MHz) writes it, in avr8js, and prints what the program does, as run.mjs does for
// the Uno. Not yet tried against a real chip: the chip is modelled from its datasheet (ATtiny25/45/85, Atmel-2586Q
// 08/2013) on avr8js's CPU and peripherals:
//
//   memory      8 KB of flash (the program counter wraps round its 4K words, as the chip's RJMP and RCALL count on), 512
//               bytes of SRAM (data addresses 0x60-0x25f), 512 bytes of EEPROM (EE_RDY: vector 6)
//   the core    avr25: an instruction the ATtiny85 lacks (MUL, MULS, MULSU, FMUL*, JMP, CALL, ELPM, EIJMP, EICALL),
//               which avr8js would run all the same, stops the run as an error (exit code 3)
//   pins        port B, PB0-PB5 (PB5 the reset: no pin of a program's), printed as PB0-PB5 (on the Digispark P0-P5 are
//               the same pins: --input takes either); INT0 on PB2 (MCUCR's ISC01:ISC00, GIMSK, GIFR) and the pin change
//               interrupt PCINT0 (PCMSK), this model's own: avr8js's port takes them from an ATmega's registers
//   Timer0      avr8js's 8-bit timer on this chip's registers (TCCR0A 0x4a ... OCR0B 0x48, TIFR 0x58, TIMSK 0x59), bits
//               (TOV0 1, OCF0B 3, OCF0A 4) and vectors (TIM0_OVF 5, TIM0_COMPA 10, TIM0_COMPB 11): the runtime's clock
//   Timer1      this model's own (avr8js's counts up and down in PWM mode; the chip's counts up to OCR1C, DS 12.2.2):
//               the clock / 2^(CS1 - 1), to 255 (normal mode, TOV1 there) or to OCR1C (CTC1, or PWM mode: TOV1 there);
//               in PWM mode (PWM1A, PWM1B) OC1A on PB1 and OC1B on PB4 set at 0 and cleared at the compare (COM1x 01,
//               10; 11 inverted), OCR1A and OCR1B taken from their buffers at OCR1C; compare A (vector 3), B (9) and the
//               overflow (4). Not the PLL's clock (PCKE), the dead time or the complementary outputs on PB0 and PB3
//   the ADC     avr8js's, the input and the reference read here from ADMUX (DS Tables 17-3, 17-4): ADC0 PB5, ADC1 PB2,
//               ADC2 PB4, ADC3 PB3, the temperature sensor (1111), the band gap (1100), GND (1101); Vcc (5 V), the 1.1 V
//               and the 2.56 V references
//   the USI     this model's own (avr8js's makes the two-wire mode alone): two-wire mode with SDA on PB0, SCL on PB2,
//               open drain with the bus's pull-ups, a device holding SDA (or SCL) low, the start and stop detectors; the
//               three-wire mode with USCK on PB2, DO on PB1, DI on PB0; the 4-bit counter by USITC or USICLK strobes or
//               USCK's edges, USIOIF and USIBR at its overflow; the devices of tools/rp2040-sim/devices on the I2C bus
//               (--i2c 0:<address>=<device>) and the SPI bus (--spi 0=<device>[@<pin>])
//   the watchdog avr8js's, on WDTCR (0x41) and MCUSR, vector 12: a reset stops the run
//
// The console: a ChipSharp program sends Console.Write's text bit by bit on a pin (the board's "consoleTx": PB3 on the
// chip on its own, P0 on the Digispark), 8N1. This model reads that pin as a USB-UART adapter's RX would (the line high
// while nothing drives it low, as the adapter's pull-up holds it), and prints each line as "CONSOLE: ..."; the first
// byte's bit width as measured ("CONSOLE 115942 baud ..."); and an error line, exit code 3, for a byte whose bits are
// more than 2% off the speed or whose edges are not where its bits are, or a framing error.
//
// Usage (from run.mjs, its options where they are the same):
//
//     node tools/avr-sim/run.mjs <image.hex> --chip attiny85 [--board attiny85|digispark]
//                                [--clock <hertz>] [--console <pin>[@<baud>]]
//                                [--ms <simulated milliseconds, default 1000>] [--usart0 <file for the console's bytes>]
//                                [--input <pin>=<high|low>[@<milliseconds>ms]]...
//                                [--adc <PB2|PB3|PB4|PB5|temp>=<volts>V|<reading>|<celsius>C[@<milliseconds>ms]]...
//                                [--i2c 0:<address>=<device>]... [--spi 0=<device>[@<pin>]]...
//                                [--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]...
//                                [--eeprom-file <file to keep the EEPROM in>]
//
// --board picks the clock (8 MHz, 16.5 MHz) and the console's pin (PB3, PB0) at 115200 baud; --clock and --console
// change them (--console none: no console, its pin printed as the others, e.g. a Digispark Model B's LED on P0). The
// console's pin is not printed as a pin: what it sends is read as text. --pin puts a chain of LEDs on a pin the program
// times itself (Bitstream: ChipSharp.Components' Ws2812Pin), as run.mjs's --pin does: --pin PB1=ws2812 (or P1, 1), its
// frames printed as "WS2812 PB1 ..." in place of the pin's changes. Output lines, as run.mjs's:
//
//     [    0.123 ms] PB4 high                    a pin changed (PB0-PB5): low or high when driven, else input or
//                                                 input pull-up
//     [    1.234 ms] CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69 cycles, 0.6% fast)
//     [    2.345 ms] CONSOLE: count 1             a line sent on the console's pin (without its line ending)
//     [   12.000 ms] PB1 PWM 490.20 Hz, duty 25.00% (510.00 us high)
//     [    2.000 ms] I2C0 0x27 write 08 0c       a transfer on the USI's I2C bus (catalog.mjs lists the lines)
//     [ 1000.000 ms] stopped: <why>
//
// Exit code: 0 when the program ran, 1 for an image that is not valid, 2 for wrong arguments, 3 when the program went
// wrong (BREAK, flash the image does not fill, an instruction the avr25 core lacks) or the console's timing did.

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import {
  ADCMuxInputType, AVRADC, AVRClock, AVREEPROM, AVRIOPort, AVRTimer, AVRWatchdog, CPU, EEPROMMemoryBackend, PinState,
  adcConfig, avrInstruction, eepromConfig, timer0Config, watchdogConfig,
} from 'avr8js';
import { I2cBus, makeI2cDevices, makeSpiDevices, parseI2cOption, parseSpiOption } from '../rp2040-sim/devices/catalog.mjs';
import { PIN_DEVICES, Ws2812PinChain } from '../rp2040-sim/devices/ws2812-pin.mjs';

const FLASH_BYTES = 8 * 1024;
const FLASH_WORDS = FLASH_BYTES / 2;
const SRAM_BYTES = 512;
const EEPROM_BYTES = 512;
const SLEEP = 0x9588;
const BREAK = 0x9598;
const SREG_I = 0x80;

// The registers this model uses, as data addresses (the I/O address + 0x20; DS 22, Register Summary)
const PINB = 0x36;
const DDRB = 0x37;
const PORTB = 0x38;
const PCMSK = 0x35;
const GIMSK = 0x5b;
const GIFR = 0x5a;
const MCUCR = 0x55;
const MCUSR = 0x54;
const TIFR = 0x58;
const TIMSK = 0x59;
const TCCR1 = 0x50;
const TCNT1 = 0x4f;
const OCR1A = 0x4e;
const OCR1C = 0x4d;
const GTCCR = 0x4c;
const OCR1B = 0x4b;
const USICR = 0x2d;
const USISR = 0x2e;
const USIDR = 0x2f;
const USIBR = 0x30;
const WDRF = 0x08;

// PinOverrideMode (avr8js's gpio.js, not exported by its index): how a timer or the USI drives a pin
const OVERRIDE = { None: 0, Enable: 1, Set: 2, Clear: 3 };

const PIN_STATES = {
  [PinState.Low]: 'low',
  [PinState.High]: 'high',
  [PinState.Input]: 'input',
  [PinState.InputPullUp]: 'input pull-up',
};

// The boards: their clock and the console's pin (targets/chip/attiny85.json, targets/board/digispark.json).
const BOARDS = {
  attiny85: { clock: 8e6, console: 3, baud: 115200 },
  digispark: { clock: 16.5e6, console: 0, baud: 115200 },
};

class UsageError extends Error {}
class ImageError extends Error {}

function usage(message) {
  throw new UsageError(message);
}

// A pin by its name or number: PB0-PB5, the Digispark's P0-P5, 0-5; null for none.
function pinOf(text) {
  const match = /^(?:PB|P)?([0-5])$/i.exec(String(text));
  return match === null ? null : Number(match[1]);
}

function timeOf(milliseconds) {
  return milliseconds === undefined ? null : Number(milliseconds);
}

function parseArguments(args) {
  const options = {
    image: null, ms: 1000, usart0: null, eepromFile: null, inputs: [], adc: [], buses: [], pins: [], board: 'attiny85',
    clock: null, consolePin: null, consoleBaud: null,
  };
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    const value = () => {
      const next = args[++i];
      if (next === undefined) {
        usage(`${arg} needs a value.`);
      }

      return next;
    };
    if (arg === '--chip') {
      value();
    } else if (arg === '--board') {
      options.board = value();
      if (BOARDS[options.board] === undefined) {
        usage(`--board takes attiny85 (the chip on its own, 8 MHz) or digispark (16.5 MHz), not '${options.board}'.`);
      }
    } else if (arg === '--clock') {
      const text = value();
      options.clock = Number(text);
      if (!Number.isFinite(options.clock) || options.clock < 1e6 || options.clock > 20e6) {
        usage(`--clock takes the chip's clock in hertz, 1000000 to 20000000, not '${text}'.`);
      }
    } else if (arg === '--console') {
      const text = value();
      const match = /^(\w+?)(?:@(\d+))?$/.exec(text);
      const pin = match === null ? null : text === 'none' ? -1 : pinOf(match[1]);
      if (pin === null) {
        usage(`--console takes the console's pin and maybe its speed, e.g. PB3 or PB0@9600, or none (its pin printed ` +
          `as the others), not '${text}'.`);
      }

      options.consolePin = pin;
      options.consoleBaud = match[2] === undefined ? null : Number(match[2]);
    } else if (arg === '--ms') {
      const text = value();
      options.ms = Number(text);
      if (!Number.isFinite(options.ms) || options.ms <= 0) {
        usage(`--ms must be a positive number of milliseconds, not '${text}'.`);
      }
    } else if (arg === '--usart0' || arg === '--console-file') {
      options.usart0 = value();
    } else if (arg === '--eeprom-file') {
      options.eepromFile = value();
    } else if (arg === '--input') {
      const text = value();
      const match = /^(\w+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/i.exec(text);
      const pin = match === null ? null : pinOf(match[1]);
      if (pin === null) {
        usage(`--input takes an ATtiny85 pin (PB0 to PB5, or P0 to P5), a level and maybe a time, e.g. PB2=low or ` +
          `P2=high@100ms, not '${text}'.`);
      }

      options.inputs.push({ pin, high: match[2].toLowerCase() === 'high', at: timeOf(match[3]) });
    } else if (arg === '--adc') {
      const text = value();
      const match = /^(\w+)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/.exec(text);
      const temp = match !== null && match[1] === 'temp';
      const pin = match === null || temp ? null : pinOf(match[1]);
      if (match === null || (!temp && (pin === null || pin < 2)) || temp !== (match[3] === 'C')) {
        usage(`--adc takes an analog pin (PB2, PB3, PB4, PB5) and volts or a reading (0 to 1023), or temp and degrees ` +
          `Celsius, and maybe a time, e.g. PB2=2.5V, PB4=512, temp=30C or PB3=1V@100ms, not '${text}'.`);
      }

      options.adc.push({ pin, temp, number: Number(match[2]), volts: match[3] === 'V', at: timeOf(match[4]) });
    } else if (arg === '--i2c' || arg === '--spi') {
      const text = value();
      const device = arg === '--i2c' ? parseI2cOption(text, [0])
        : parseSpiOption(text, [0], (name) => pinOf(name), 'PB3');
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.buses.push(device);
    } else if (arg === '--pin') {
      // a chain of LEDs on a pin the program times itself (tools/rp2040-sim/devices/ws2812-pin.mjs)
      const text = value();
      const match = /^(\w+)=([a-z0-9-]+)$/.exec(text);
      const pin = match === null ? null : pinOf(match[1]);
      if (pin === null || pin > 4 || !(match[2] in PIN_DEVICES)) {
        usage(`--pin takes an ATtiny85 pin (PB0 to PB4, or P0 to P4) and a device on it ` +
          `(${Object.keys(PIN_DEVICES).join(', ')}), e.g. PB1=ws2812, not '${text}'.`);
      }

      options.pins.push({ pin, device: match[2] });
    } else if (arg.startsWith('--')) {
      usage(`unknown option '${arg}' (with --chip attiny85).`);
    } else if (options.image === null) {
      options.image = arg;
    } else {
      usage(`only one image, please ('${options.image}' and '${arg}').`);
    }
  }

  if (options.image === null) {
    usage('which .hex image?');
  }

  const board = BOARDS[options.board];
  options.clock ??= board.clock;
  options.consolePin ??= board.console;
  options.consoleBaud ??= board.baud;
  return options;
}

// Reads an Intel HEX file into flash, as run.mjs does: data records at their addresses (with extended segment and
// linear address records), every checksum checked. Returns how many bytes were loaded; marks each word in `loaded`.
function loadHex(path, flash, loaded) {
  let text;
  try {
    text = readFileSync(path, 'latin1');
  } catch (e) {
    throw new ImageError(`cannot read '${path}': ${e.message}`);
  }

  let base = 0;
  let bytes = 0;
  let ended = false;
  const lines = text.split('\n');
  for (let number = 1; number <= lines.length; number++) {
    const line = lines[number - 1].trim();
    if (line.length === 0) {
      continue;
    }

    const where = `line ${number} of '${path}'`;
    if (ended || !/^:([0-9A-Fa-f]{2})+$/.test(line) || line.length < 11) {
      throw new ImageError(`${where} is not an Intel HEX record, or comes after the end-of-file record: '${line}'.`);
    }

    const record = Buffer.from(line.slice(1), 'hex');
    const [length, addressHigh, addressLow, type] = record;
    if (record.length !== length + 5 || (record.reduce((sum, byte) => sum + byte, 0) & 0xff) !== 0) {
      throw new ImageError(`${where} has a wrong length or checksum.`);
    }

    const data = record.subarray(4, 4 + length);
    if (type === 0x00) {
      const address = base + ((addressHigh << 8) | addressLow);
      if (address + length > FLASH_BYTES) {
        throw new ImageError(`${where} writes ${length} bytes at 0x${address.toString(16)}, past the ATtiny85's 8 KB of flash.`);
      }

      flash.set(data, address);
      for (let at = address; at < address + length; at++) {
        loaded[at >> 1] = 1;
      }

      bytes += length;
    } else if (type === 0x01) {
      ended = true;
    } else if (type === 0x02 && length === 2) {
      base = ((data[0] << 8) | data[1]) << 4;
    } else if (type === 0x04 && length === 2) {
      base = ((data[0] << 8) | data[1]) * 0x10000;
    } else if (!((type === 0x03 || type === 0x05) && length === 4)) {
      throw new ImageError(`${where} is a record of type ${type}, which is not one Intel HEX has.`);
    }
  }

  if (!ended || bytes === 0) {
    throw new ImageError(`'${path}' has no end-of-file record or no data.`);
  }

  return bytes;
}

// The instructions the avr25 core does not have (AVR Instruction Set Manual, its tables of the cores), by opcode.
function missingInstruction(opcode) {
  return (opcode & 0xfc00) === 0x9c00 ? 'mul'
    : (opcode & 0xff00) === 0x0200 ? 'muls'
      : (opcode & 0xff00) === 0x0300 ? 'mulsu or fmul'
        : (opcode & 0xfe0e) === 0x940c ? 'jmp'
          : (opcode & 0xfe0e) === 0x940e ? 'call'
            : opcode === 0x95d8 || (opcode & 0xfe0e) === 0x9006 ? 'elpm'
              : opcode === 0x9419 ? 'eijmp'
                : opcode === 0x9519 ? 'eicall'
                  : null;
}

// Timer/Counter1 (DS 12), as the module's header says.
class Timer1 {
  constructor(cpu, port, onEdge) {
    this.cpu = cpu;
    this.port = port;
    this.onEdge = onEdge; // (pin, high): a compare output's level changed
    this.tcnt = 0; // the count at cycle `last`
    this.last = 0;
    this.divider = 0;
    this.ocrA = 0;
    this.ocrB = 0;
    this.bufferA = 0;
    this.bufferB = 0;
    this.ocrC = 0;
    this.pending = null; // the clock event of the next count that matters
    this.levels = { 1: false, 4: false }; // OC1A (PB1) and OC1B (PB4)
    this.OVF = { address: 4, flagRegister: TIFR, flagMask: 0x04, enableRegister: TIMSK, enableMask: 0x04 };
    this.COMPA = { address: 3, flagRegister: TIFR, flagMask: 0x40, enableRegister: TIMSK, enableMask: 0x40 };
    this.COMPB = { address: 9, flagRegister: TIFR, flagMask: 0x20, enableRegister: TIMSK, enableMask: 0x20 };
    this.interrupts = [this.OVF, this.COMPA, this.COMPB];
    this.fire = () => {
      this.pending = null;
      this.step();
    };

    cpu.readHooks[TCNT1] = () => (cpu.data[TCNT1] = this.count());
    cpu.writeHooks[TCNT1] = (value) => {
      this.tcnt = value;
      this.last = this.cpu.cycles;
      this.schedule();
      return true;
    };
    cpu.writeHooks[OCR1A] = (value) => {
      cpu.data[OCR1A] = value;
      this.bufferA = value;
      if (!this.pwm) {
        this.ocrA = value;
      }

      this.resync();
      return true;
    };
    cpu.writeHooks[OCR1B] = (value) => {
      cpu.data[OCR1B] = value;
      this.bufferB = value;
      if (!this.pwm) {
        this.ocrB = value;
      }

      this.resync();
      return true;
    };
    cpu.writeHooks[OCR1C] = (value) => {
      cpu.data[OCR1C] = value;
      this.ocrC = value;
      this.resync();
      return true;
    };
    cpu.writeHooks[TCCR1] = (value) => {
      this.tcnt = this.count();
      this.last = this.cpu.cycles;
      cpu.data[TCCR1] = value;
      const cs = value & 0x0f;
      this.divider = cs === 0 ? 0 : 2 ** (cs - 1);
      this.outputs();
      this.schedule();
      return true;
    };
    cpu.writeHooks[GTCCR] = (value) => {
      if (value & 0x02) {
        this.tcnt = this.count(); // PSR1: the prescaler starts again
        this.last = this.cpu.cycles;
      }

      cpu.data[GTCCR] = value & ~0x0e; // FOC1B, FOC1A and PSR1 read as 0
      this.outputs();
      this.schedule();
      return true;
    };
  }

  get pwm() {
    return (this.cpu.data[TCCR1] & 0x40) !== 0 || (this.cpu.data[GTCCR] & 0x40) !== 0;
  }

  get top() {
    return this.pwm || (this.cpu.data[TCCR1] & 0x80) !== 0 ? this.ocrC : 0xff;
  }

  com(pin) {
    return ((pin === 1 ? this.cpu.data[TCCR1] : this.cpu.data[GTCCR]) >> 4) & 0x03;
  }

  // The count now, between the counts that matter (which step() handles at their times).
  count() {
    if (this.divider === 0) {
      return this.tcnt;
    }

    const counts = Math.floor((this.cpu.cycles - this.last) / this.divider);
    return Math.min(this.tcnt + counts, this.top);
  }

  resync() {
    this.tcnt = this.count();
    this.last = this.cpu.cycles - ((this.cpu.cycles - this.last) % (this.divider || 1));
    this.schedule();
  }

  // The compare outputs connected (COM1x not 0, in PWM mode) or let go: the pins then follow PORTB.
  outputs() {
    for (const pin of [1, 4]) {
      const on = this.pwm && this.com(pin) !== 0 && (pin === 1 ? this.cpu.data[TCCR1] & 0x40 : this.cpu.data[GTCCR] & 0x40);
      this.port.timerOverridePin(pin, on ? OVERRIDE.Enable : OVERRIDE.None);
      if (on) {
        this.drive(pin, this.levels[pin]);
      }
    }
  }

  // The pin's compare output to high or low, at cycle `at` (the count's own: a clock event runs after the instruction
  // it falls in).
  drive(pin, high, at = this.cpu.cycles) {
    this.levels[pin] = high;
    this.port.timerOverridePin(pin, high ? OVERRIDE.Set : OVERRIDE.Clear);
    this.onEdge(pin, high, at);
  }

  // The next count that matters (a compare's, the wrap to 0) as a clock event.
  schedule() {
    if (this.pending !== null) {
      this.cpu.clearClockEvent(this.pending);
      this.pending = null;
    }

    if (this.divider === 0) {
      return;
    }

    const top = this.top;
    let distance = top + 1 - this.tcnt; // to 0
    for (const value of [this.ocrA, this.ocrB]) {
      if (value > this.tcnt && value <= top) {
        distance = Math.min(distance, value - this.tcnt);
      }
    }

    this.pending = this.cpu.addClockEvent(this.fire, Math.max(1, this.last + distance * this.divider - this.cpu.cycles));
  }

  // The count reaches a value that matters: the wrap to 0 (TOV1; in PWM mode the buffers taken and the outputs set),
  // and the compares' matches (OCF1x; in PWM mode the outputs cleared).
  step() {
    const top = this.top;
    const counts = Math.max(1, Math.floor((this.cpu.cycles - this.last) / this.divider));
    const before = this.tcnt;
    this.last += counts * this.divider;
    this.tcnt = before + counts > top ? 0 : before + counts;
    const pwm = this.pwm;
    if (this.tcnt === 0) {
      if (pwm || top === 0xff) {
        this.cpu.setInterruptFlag(this.OVF);
      }

      if (pwm) {
        this.ocrA = this.bufferA;
        this.ocrB = this.bufferB;
        for (const pin of [1, 4]) {
          const com = this.com(pin);
          if (com !== 0 && (pin === 1 ? this.cpu.data[TCCR1] & 0x40 : this.cpu.data[GTCCR] & 0x40)) {
            this.drive(pin, com !== 3, this.last);
          }
        }
      }
    }

    for (const [pin, ocr, irq] of [[1, this.ocrA, this.COMPA], [4, this.ocrB, this.COMPB]]) {
      if (this.tcnt === ocr && ocr <= top) {
        this.cpu.setInterruptFlag(irq);
        const com = this.com(pin);
        if (pwm && com !== 0 && (pin === 1 ? this.cpu.data[TCCR1] & 0x40 : this.cpu.data[GTCCR] & 0x40)) {
          this.drive(pin, com === 3, this.last);
        }
      }
    }

    this.schedule();
  }
}

export async function runAttiny85(args) {
  let options;
  try {
    options = parseArguments(args);
  } catch (e) {
    if (e instanceof UsageError) {
      console.error(`run.mjs: ${e.message}`);
      console.error('Usage: node run.mjs <image.hex> --chip attiny85 [--board attiny85|digispark] [--clock <hertz>] ' +
        '[--console <pin>[@<baud>]] [--ms <simulated milliseconds>] [--usart0 <output file>] ' +
        '[--input <pin>=<high|low>[@<milliseconds>ms]]... [--adc <PB2-PB5|temp>=<volts>V|<reading>|<celsius>C' +
        '[@<milliseconds>ms]]... [--i2c 0:<address>=<device>]... [--spi 0=<device>[@<pin>]]... ' +
        `[--pin <pin>=<${Object.keys(PIN_DEVICES).join('|')}>]... [--eeprom-file <file>]`);
      return 2;
    }

    throw e;
  }

  const CLOCK_HZ = options.clock;
  const program = new Uint16Array(FLASH_WORDS);
  const loaded = new Uint8Array(FLASH_WORDS);
  let bytes;
  try {
    bytes = loadHex(options.image, new Uint8Array(program.buffer), loaded);
  } catch (e) {
    if (e instanceof ImageError) {
      console.error(`run.mjs: ${e.message}`);
      return 1;
    }

    throw e;
  }

  const cpu = new CPU(program, SRAM_BYTES);
  const milliseconds = (cycles) => `[${((cycles * 1000) / CLOCK_HZ).toFixed(3).padStart(10)} ms]`;
  const print = (text) => console.log(`${milliseconds(cpu.cycles)} ${text}`);
  let failure = null; // what went wrong, which stops the run with exit code 3

  console.log(`booting ${options.image} (${bytes} bytes of flash), running ${options.ms} ms of simulated time on an ` +
    `ATtiny85 at ${CLOCK_HZ / 1e6} MHz (${options.board})`);

  // the EEPROM, kept in --eeprom-file from one run to the next
  const eeprom = new EEPROMMemoryBackend(EEPROM_BYTES);
  if (options.eepromFile !== null && existsSync(options.eepromFile)) {
    eeprom.memory.set(readFileSync(options.eepromFile).subarray(0, EEPROM_BYTES));
  }

  new AVREEPROM(cpu, eeprom, {
    ...eepromConfig, eepromReadyInterrupt: 6, EECR: 0x3c, EEDR: 0x3d, EEARL: 0x3e, EEARH: 0x3f,
    eraseCycles: Math.round(0.0018 * CLOCK_HZ), writeCycles: Math.round(0.0018 * CLOCK_HZ),
  });

  // the simulation's clock, as the devices of tools/rp2040-sim take it: its time in nanoseconds, and alarms
  const clock = {
    get nanos() {
      return (cpu.cycles * 1e9) / CLOCK_HZ;
    },
    createAlarm(callback) {
      let pending = null;
      const fire = () => {
        pending = null;
        callback();
      };
      return {
        schedule(nanos) {
          this.cancel();
          pending = cpu.addClockEvent(fire, Math.max(1, Math.round((nanos * CLOCK_HZ) / 1e9)));
        },
        cancel() {
          if (pending !== null) {
            cpu.clearClockEvent(pending);
            pending = null;
          }
        },
      };
    },
  };

  // ---- Port B ------------------------------------------------------------------------------------------------------

  // avr8js's port, with no interrupts of its own (INT0 and PCINT0 are this model's, below)
  const port = new AVRIOPort(cpu, { PIN: PINB, DDR: DDRB, PORT: PORTB, externalInterrupts: [] });

  // the levels a device on the I2C bus pulls low (SDA PB0, SCL PB2), and the pins an --input drives
  const deviceLow = { 0: false, 2: false };
  const driven = new Set();

  // PINB as the pins read: avr8js's, but for SDA and SCL in the USI's two-wire mode, open drain: low when the chip or a
  // device pulls them low, else high (the bus's pull-ups)
  const twoWire = () => (cpu.data[USICR] & 0x30) >> 4 >= 2;
  const busLow = (bit) => usi.pulls(bit) || deviceLow[bit];
  cpu.readHooks[PINB] = () => {
    let value = cpu.data[PINB];
    if (twoWire()) {
      for (const bit of [0, 2]) {
        value = busLow(bit) ? value & ~(1 << bit) : value | (1 << bit);
      }
    }

    return value;
  };

  // ---- INT0 and the pin change interrupt (DS 9.2, 9.3) --------------------------------------------------------------

  const INT0 = { address: 1, flagRegister: GIFR, flagMask: 0x40, enableRegister: GIMSK, enableMask: 0x40 };
  const PCINT = { address: 2, flagRegister: GIFR, flagMask: 0x20, enableRegister: GIMSK, enableMask: 0x20 };
  cpu.writeHooks[GIMSK] = (value) => {
    cpu.data[GIMSK] = value;
    cpu.updateInterruptEnable(INT0, value);
    cpu.updateInterruptEnable(PCINT, value);
    return true;
  };
  cpu.writeHooks[GIFR] = (value) => {
    cpu.clearInterruptByFlag(INT0, value); // write one to clear
    cpu.clearInterruptByFlag(PCINT, value);
    return true;
  };

  // A pin's level changed (PINB's bit, driven or read): INT0's edge on PB2 (ISC01:ISC00: 0 low, 1 any change, 2
  // falling, 3 rising), a change of a pin PCMSK has, the USI's clock and data.
  const pinChanged = (bit, high) => {
    if (bit === 2) {
      const sense = cpu.data[MCUCR] & 0x03;
      if (sense === 1 || (sense === 2 && !high) || (sense === 3 && high) || (sense === 0 && !high)) {
        cpu.setInterruptFlag(INT0);
      }
    }

    if (cpu.data[PCMSK] & (1 << bit)) {
      cpu.setInterruptFlag(PCINT);
    }

    // the USI's part once the port has done with this change (it drives pins too), at the end of the instruction
    cpu.addClockEvent(() => usi.pinChanged(bit, high), 0);
  };
  for (let bit = 0; bit < 6; bit++) {
    port.externalClockListeners[bit] = (high) => pinChanged(bit, high);
  }

  // ---- Timer0, Timer1, and TIFR ------------------------------------------------------------------------------------

  // Timer0: avr8js's 8-bit timer on this chip's registers, bits and vectors (word addresses: the vectors are a word each)
  new AVRTimer(cpu, {
    ...timer0Config, TIFR, TIMSK, TCNT: 0x52, TCCRA: 0x4a, TCCRB: 0x53, OCRA: 0x49, OCRB: 0x48, TOV: 0x02, OCFA: 0x10,
    OCFB: 0x08, TOIE: 0x02, OCIEA: 0x10, OCIEB: 0x08, ovfInterrupt: 5, compAInterrupt: 10, compBInterrupt: 11,
    compPortA: PORTB, compPinA: 0, compPortB: PORTB, compPinB: 1, externalClockPort: 0, externalClockPin: 0,
  });

  // the PWM outputs, measured from their edges, as run.mjs measures the Uno's
  const pwmOutputs = new Map();
  const pwmEdge = (pin, high, at) => {
    const name = `PB${pin}`;
    let output = pwmOutputs.get(name);
    const say = (text) => {
      if (text !== output.printed) {
        print(`${name} PWM ${text}`);
        output.printed = text;
      }
    };
    if (output === undefined) {
      output = { rise: null, fall: null, period: null, printed: null };
      output.steady = clock.createAlarm(() => {
        say(`steady ${port.pinState(pin) === PinState.High ? 'high' : 'low'}`);
        output.rise = null;
        output.fall = null;
      });
      pwmOutputs.set(name, output);
    }

    const now = (at * 1e9) / CLOCK_HZ;
    if (high && output.rise !== null && output.fall !== null && output.fall > output.rise) {
      const period = now - output.rise;
      const highTime = output.fall - output.rise;
      output.period = period;
      say(`${(1e9 / period).toFixed(2)} Hz, duty ${((100 * highTime) / period).toFixed(2)}% ` +
        `(${(highTime / 1000).toFixed(2)} us high)`);
    }

    if (high) {
      output.rise = now;
    } else {
      output.fall = now;
    }

    output.steady.schedule(2.5 * (output.period ?? 1e9));
  };
  const timer1 = new Timer1(cpu, port, pwmEdge);

  // TIFR, which Timer0 and Timer1 share: a one written clears that flag and leaves the others (avr8js's Timer0 would
  // write the whole register)
  const timer0Flags = cpu.writeHooks[TIFR];
  cpu.writeHooks[TIFR] = (value, old, address, mask) => {
    const before = cpu.data[TIFR];
    timer0Flags(value, old, address, mask);
    for (const irq of timer1.interrupts) {
      cpu.clearInterruptByFlag(irq, value);
    }

    cpu.data[TIFR] = before & ~value;
    return true;
  };
  const timer0Mask = cpu.writeHooks[TIMSK];
  cpu.writeHooks[TIMSK] = (value, old, address, mask) => {
    timer0Mask(value, old, address, mask);
    cpu.data[TIMSK] = value;
    for (const irq of timer1.interrupts) {
      cpu.updateInterruptEnable(irq, value);
    }

    return true;
  };

  // ---- The watchdog ------------------------------------------------------------------------------------------------

  new AVRWatchdog(cpu, { ...watchdogConfig, watchdogInterrupt: 12, MCUSR, WDTCSR: 0x41 },
    new AVRClock(cpu, CLOCK_HZ, { CLKPR: 0x46 }));

  // ---- The ADC -----------------------------------------------------------------------------------------------------

  const VCC = 5;
  const channelVolts = [0, 0, 0, 0]; // ADC0 (PB5), ADC1 (PB2), ADC2 (PB4), ADC3 (PB3)
  const channelOf = { 5: 0, 2: 1, 4: 2, 3: 3 };
  // the temperature sensor's volts at a temperature: what reads, against 1.1 V, as the runtime's formula
  // (attiny85_adc.c) turns into those degrees: 300 at 25 C, 1.12 more a degree
  const sensorVolts = (celsius) => ((Math.round(300 + (celsius - 25) * 1.12) + 0.5) * 1.1) / 1024;
  let temperatureVolts = sensorVolts(25);
  const adc = new AVRADC(cpu, {
    ...adcConfig, ADMUX: 0x27, ADCSRA: 0x26, ADCSRB: 0x23, ADCL: 0x24, ADCH: 0x25, DIDR0: 0x34, adcInterrupt: 8,
    numChannels: 4, muxInputMask: 0x0f, muxChannels: {},
  });
  adc.onADCRead = () => {
    const admux = cpu.data[0x27];
    const refs = ((admux >> 6) & 0x03) | ((admux >> 2) & 0x04); // REFS2 (bit 4), REFS1:0 (bits 7:6)
    const reference = (refs & 0x03) === 0 ? VCC : (refs & 0x03) === 1 ? VCC : (refs & 0x04) !== 0 ? 2.56 : 1.1;
    const mux = admux & 0x0f;
    const volts = mux <= 3 ? channelVolts[mux] : mux === 0x0f ? temperatureVolts : mux === 0x0c ? 1.1 : 0;
    const reading = Math.min(Math.max(Math.floor((volts / reference) * 1024), 0), 1023);
    cpu.addClockEvent(() => adc.completeADCRead(reading), adc.sampleCycles);
  };
  for (const { pin, temp, number, volts, at } of options.adc) {
    const value = temp ? sensorVolts(number) : volts ? number : ((number + 0.5) * VCC) / 1024;
    const set = () => {
      if (temp) {
        temperatureVolts = value;
      } else {
        channelVolts[channelOf[pin]] = value;
      }
    };
    if (at === null) {
      set();
    } else {
      cpu.addClockEvent(() => {
        print(`input: ${temp ? `temperature ${number} C` : `PB${pin} ${value.toFixed(3)} V`}`);
        set();
      }, Math.round((at * CLOCK_HZ) / 1000));
    }
  }

  // ---- The USI (DS 15) and the buses' devices ----------------------------------------------------------------------

  const i2cDevices = makeI2cDevices(options.buses, 0, clock, print);
  const i2c = new I2cBus('I2C0', i2cDevices, print);
  const latches = new Map(); // pin: what to call when it goes high (a shift register's latch)
  const spiDevices = makeSpiDevices(options.buses, 0, (text) => print(`SPI0 ${text}`), (pin, latched) => {
    latches.set(pin, [...(latches.get(pin) ?? []), latched]);
  }, clock, {
    level: (pin) => port.pinState(pin) === PinState.High,
    drive: (pin, high) => {
      driven.add(pin);
      port.setPin(pin, high);
    },
  });
  const usi = {
    sdaLatch: 1, // two-wire: USIDR's bit 7 as SDA's output latch holds it
    doLatch: 0, // three-wire: DO's
    edges: [], // the times of this SPI byte's USCK edges, for its clock
    inByte: false, // an SPI byte is going: its first strobe has come, its counter's overflow not yet
    spiSettings: null,
    answer: 0, // the SPI byte the devices send back, bit by bit on DI
    // the I2C devices' side: where in a byte the bus is, and what the device answers
    bus: { phase: 'idle', bits: 0, byte: 0, read: false, ack: null, rises: [] },

    get mode() {
      return (cpu.data[USICR] >> 4) & 0x03;
    },
    get clockSource() {
      return (cpu.data[USICR] >> 2) & 0x03;
    },

    // Whether the chip pulls bit (0 SDA, 2 SCL) low in two-wire mode: DDRB set and PORTB clear (or, for SDA, the latch).
    pulls(bit) {
      const mask = 1 << bit;
      return (cpu.data[DDRB] & mask) !== 0 && ((cpu.data[PORTB] & mask) === 0 || (bit === 0 && this.sdaLatch === 0));
    },

    // USIDR shifts: in two-wire mode SDA's level, in three-wire DI's (PB0).
    shift() {
      const input = twoWire() ? (busLow(0) ? 0 : 1) : (cpu.data[PINB] & 0x01);
      cpu.data[USIDR] = ((cpu.data[USIDR] << 1) | input) & 0xff;
    },

    // The 4-bit counter counts; at 16 (its overflow) USIOIF, and USIBR takes USIDR.
    count() {
      const counter = (cpu.data[USISR] + 1) & 0x0f;
      cpu.data[USISR] = (cpu.data[USISR] & 0xf0) | counter;
      if (counter === 0) {
        cpu.data[USIBR] = cpu.data[USIDR];
        cpu.setInterruptFlag(this.OVF);
        if (this.mode === 1) {
          this.spiByteDone();
        }
      }
    },

    // SDA's output latch (two-wire): USIDR's bit 7, taken while SCL is low; DO's (three-wire), taken in the first half of
    // USCK's period (while it is low for USICS0 0, high for 1).
    setSda(value) {
      if (value !== this.sdaLatch) {
        this.sdaLatch = value;
        this.busChanged(0);
      }
    },

    setDo(value) {
      this.doLatch = value;
      if (this.mode === 1) {
        port.timerOverridePin(1, value ? OVERRIDE.Set : OVERRIDE.Clear);
      }
    },

    // A pin's level changed (PINB, as avr8js has it: the chip's own outputs and inputs).
    pinChanged(bit, high) {
      if (this.mode === 1 && bit === 2) {
        this.usckEdge(high);
      } else if (twoWire() && (bit === 0 || bit === 2)) {
        this.busChanged(bit);
      }
    },

    // Three-wire: USCK's edge, from a USITC strobe or PORTB. DI is read on the rising edge (USICS1:0 10) or the falling
    // one (11); the counter counts both edges when no strobe does (USICLK clear).
    usckEdge(high) {
      if (this.clockSource < 2) {
        return;
      }

      this.edges.push(cpu.cycles);
      const sample = (this.clockSource === 2) === high;
      if (sample) {
        this.shift();
        this.answer = (this.answer << 1) & 0xff;
        port.setPin(0, (this.answer & 0x80) !== 0);
      } else {
        this.setDo((cpu.data[USIDR] & 0x80) !== 0 ? 1 : 0);
      }

      if ((cpu.data[USICR] & 0x02) === 0) {
        this.count();
      }
    },

    // A three-wire byte's first strobe: the devices take the byte and give theirs back, bit 7 first on DI.
    spiByteStart() {
      const value = cpu.data[USIDR];
      const mode = (cpu.data[USICR] & 0x04) !== 0 ? 1 : 0;
      let answer = 0;
      for (const { device, select } of spiDevices) {
        if (select === null || port.pinState(select) === PinState.Low) {
          answer = device.transfer(value, mode) ?? answer;
        }
      }

      this.answer = answer;
      this.edges = [];
      this.inByte = true;
      port.setPin(0, (answer & 0x80) !== 0);
    },

    spiByteDone() {
      this.inByte = false;
      const mode = (cpu.data[USICR] & 0x04) !== 0 ? 1 : 0;
      if (this.edges.length >= 2) {
        const half = (this.edges.at(-1) - this.edges[0]) / (this.edges.length - 1);
        const now = `mode ${mode}, ${Math.round(CLOCK_HZ / (2 * half))} Hz`;
        if (now !== this.spiSettings) {
          print(`SPI0 ${now}`);
          this.spiSettings = now;
        }
      }
    },

    // Two-wire: SDA (bit 0) or SCL (bit 2) on the bus may have changed (the chip's side or a device's), against the level
    // it had.
    levels: { 0: false, 2: false }, // whether each was low
    busChanged(bit) {
      const low = busLow(bit);
      if (low === this.levels[bit]) {
        return;
      }

      this.levels[bit] = low;
      const scl = !busLow(2);
      if (bit === 0 && scl) {
        if (low) {
          cpu.data[USISR] |= 0x80; // USISIF: a start condition
          if (cpu.data[USICR] & 0x80) {
            cpu.setInterruptFlag(this.START);
          }

          this.deviceStart();
        } else {
          cpu.data[USISR] |= 0x20; // USIPF: a stop condition
          this.deviceStop();
        }

        return;
      }

      if (bit === 2) {
        if (!low) {
          // SCL rising: USIDR shifts (USICS1:0 10, the runtime's), the device reads the bit
          if (this.clockSource === 2) {
            this.shift();
          }

          this.deviceRise();
        } else {
          if (this.clockSource === 3) {
            this.shift();
          }

          this.setSda((cpu.data[USIDR] & 0x80) !== 0 ? 1 : 0); // SCL low: the latch open
          this.deviceFall();
        }

        if (this.clockSource >= 2 && (cpu.data[USICR] & 0x02) === 0) {
          this.count();
        }
      }
    },

    // The device's side of the I2C bus: the start, the address, the bytes and their acknowledges, the stop.
    deviceSet(sda) {
      deviceLow[0] = sda;
      this.busChanged(0);
    },
    deviceStart() {
      i2c.start();
      Object.assign(this.bus, { phase: 'address', bits: 0, byte: 0, ack: null, rises: [] });
      if (deviceLow[0]) {
        deviceLow[0] = false;
      }
    },
    deviceStop() {
      if (this.bus.phase !== 'idle') {
        i2c.stop();
      }

      this.bus.phase = 'idle';
      deviceLow[0] = false;
    },
    deviceRise() {
      const bus = this.bus;
      if (bus.phase === 'idle' || bus.phase === 'held') {
        return;
      }

      bus.rises.push(cpu.cycles);
      if (bus.bits < 8) {
        if (bus.phase !== 'read') {
          bus.byte = ((bus.byte << 1) | (busLow(0) ? 0 : 1)) & 0xff;
        }

        bus.bits++;
      } else {
        bus.masterAck = busLow(0); // the 9th bit: the controller's acknowledge (a read), the device's (a write)
        bus.bits++;
      }
    },
    deviceFall() {
      const bus = this.bus;
      if (bus.phase === 'idle' || bus.phase === 'held') {
        return;
      }

      if (bus.bits === 8 && bus.ack === null && bus.phase !== 'read') {
        // the 8th bit is in: the device acknowledges (SDA low) or not
        let ack;
        if (bus.phase === 'address') {
          const rises = bus.rises;
          const hertz = rises.length >= 2
            ? Math.round(CLOCK_HZ / ((rises.at(-1) - rises[0]) / (rises.length - 1))) : 0;
          ack = i2c.connect(bus.byte >> 1, (bus.byte & 1) !== 0, hertz);
          if (ack === null) {
            bus.phase = 'held'; // the device holds SCL low
            deviceLow[2] = true;
            this.busChanged(2);
            return;
          }

          bus.read = (bus.byte & 1) !== 0;
        } else {
          ack = i2c.write(bus.byte);
        }

        bus.ack = ack;
        this.deviceSet(ack);
        return;
      }

      if (bus.bits === 8 && bus.phase === 'read') {
        this.deviceSet(false); // the 8th bit out: SDA let go for the controller's acknowledge
        return;
      }

      if (bus.bits === 9) {
        // the 9th clock is over
        this.deviceSet(false);
        const next = bus.phase === 'address' ? (bus.ack ? (bus.read ? 'read' : 'write') : 'done')
          : bus.phase === 'write' ? (bus.ack ? 'write' : 'done')
            : bus.masterAck ? 'read' : 'done';
        Object.assign(bus, { phase: next, bits: 0, byte: 0, ack: null, rises: [] });
        if (next === 'read') {
          bus.out = i2c.read();
          this.deviceSet((bus.out & 0x80) === 0);
        }

        return;
      }

      if (bus.phase === 'read' && bus.bits < 8) {
        this.deviceSet(((bus.out << bus.bits) & 0x80) === 0); // the next bit, while SCL is low
      }
    },
  };
  usi.START = { address: 13, flagRegister: USISR, flagMask: 0x80, enableRegister: USICR, enableMask: 0x80 };
  usi.OVF = { address: 14, flagRegister: USISR, flagMask: 0x40, enableRegister: USICR, enableMask: 0x40 };

  cpu.writeHooks[USIDR] = (value) => {
    cpu.data[USIDR] = value;
    if (usi.mode === 1) {
      const usck = (cpu.data[PINB] & 0x04) !== 0;
      if (usck === ((cpu.data[USICR] & 0x04) !== 0)) {
        usi.setDo((value & 0x80) !== 0 ? 1 : 0);
      }
    } else if (twoWire() && busLow(2)) {
      usi.setSda((value & 0x80) !== 0 ? 1 : 0);
    }

    return true;
  };
  cpu.writeHooks[USISR] = (value) => {
    // USISIF, USIOIF and USIPF: a one written clears; the counter is written as it is; USIDC is read only
    cpu.data[USISR] = (cpu.data[USISR] & 0xf0 & ~(value & 0xe0)) | (value & 0x0f);
    cpu.clearInterruptByFlag(usi.START, value);
    cpu.clearInterruptByFlag(usi.OVF, value);
    return true;
  };
  cpu.writeHooks[USICR] = (value) => {
    const before = cpu.data[USICR];
    const source = (value >> 2) & 0x03;
    // USITC is a strobe, it reads 0; USICLK too with no external clock, else it selects USITC as the counter's clock
    cpu.data[USICR] = value & ~(source >= 2 ? 0x01 : 0x03);
    cpu.updateInterruptEnable(usi.START, value);
    cpu.updateInterruptEnable(usi.OVF, value);
    const mode = (value >> 4) & 0x03;
    if (((before >> 4) & 0x03) !== mode) {
      port.timerOverridePin(1, mode === 1 ? OVERRIDE.Enable : OVERRIDE.None); // DO drives PB1 in three-wire mode
      if (mode === 1) {
        usi.setDo((cpu.data[USIDR] & 0x80) !== 0 ? 1 : 0);
      }
    }

    if ((value & 0x02) && source === 0) {
      usi.shift(); // USICLK with no external clock: a strobe of the data register and the counter
      usi.count();
    }

    if (value & 0x01) {
      // USITC: USCK (SCL) toggles, as a one written to PINB2 does; with USICLK the counter counts the strobe
      if (mode === 1 && (cpu.data[USISR] & 0x0f) === 0 && !usi.inByte) {
        usi.spiByteStart();
      }

      cpu.writeHooks[PINB](0x04, cpu.data[PINB], PINB, 0xff);
      if ((value & 0x02) && source >= 2) {
        usi.count();
      }
    }

    return true;
  };

  // ---- The console: the bits on its pin, read as a USB-UART adapter would ----------------------------------------

  const consoleName = `PB${options.consolePin}`;
  const bitCycles = CLOCK_HZ / options.consoleBaud;
  const consoleBytes = [];
  let consoleLine = [];
  let line = true; // high while nothing drives it low (the adapter's pull-up)
  let frame = null; // the byte coming: its start, its edges
  let lastStart = null;
  let measured = false;
  const consoleError = (text) => {
    print(`CONSOLE error: ${text}`);
    failure ??= `the console's timing went wrong: ${text}`;
  };
  const decode = () => {
    const { start, edges } = frame;
    frame = null;
    // the bit width: from the edges after the start, each a whole number of bits from it, that number taken with the
    // width the edges before it gave (so a width some bits off is still counted right)
    let width = bitCycles;
    let span = 0;
    for (const edge of edges) {
      const offset = edge.at - start;
      const n = Math.round(offset / width);
      if (n >= 1 && n <= 9 && n >= span) {
        span = n;
        width = offset / n;
      }
    }

    const error = width / bitCycles - 1;
    const jitter = Math.max(0, ...edges.map((edge) => {
      const offset = edge.at - start;
      return Math.abs(offset - Math.round(offset / width) * width) / width;
    }));
    if (!measured && span >= 5) {
      measured = true;
      const baud = CLOCK_HZ / width;
      print(`CONSOLE ${Math.round(baud)} baud, 8N1 on ${consoleName} (bit ${((width * 1e6) / CLOCK_HZ).toFixed(3)} us = ` +
        `${width.toFixed(2)} cycles, ${Math.abs(baud / options.consoleBaud * 100 - 100).toFixed(1)}% ` +
        `${baud >= options.consoleBaud ? 'fast' : 'slow'})`);
    }

    if (span > 0 && Math.abs(error) > 0.02) {
      consoleError(`the bits of a byte are ${(Math.abs(error) * 100).toFixed(1)}% ${error < 0 ? 'short of' : 'long for'} ` +
        `${options.consoleBaud} baud`);
      return;
    }

    if (jitter > 0.05) {
      consoleError(`an edge is ${(jitter * 100).toFixed(1)}% of a bit off the byte's bit times`);
      return;
    }

    // each bit's level at its middle
    const levelAt = (time) => {
      let level = false; // the start bit
      for (const edge of edges) {
        if (edge.at <= time) {
          level = edge.high;
        }
      }

      return level;
    };
    const bits = [];
    for (let k = 0; k < 10; k++) {
      bits.push(levelAt(start + (k + 0.5) * bitCycles) ? 1 : 0);
    }

    if (bits[0] !== 0 || bits[9] !== 1) {
      consoleError(`a framing error at ${milliseconds(start).trim()}: ${bits[0] !== 0 ? 'the start bit is high' : 'no stop bit'}`);
      return;
    }

    let value = 0;
    for (let k = 1; k <= 8; k++) {
      value |= bits[k] << (k - 1);
    }

    consoleBytes.push(value);
    if (value === 0x0a) {
      print(`CONSOLE: ${Buffer.from(consoleLine).toString('latin1').replace(/\r$/, '')}`);
      consoleLine = [];
    } else {
      consoleLine.push(value);
    }
  };
  const consoleLevel = (high) => {
    if (high === line) {
      return;
    }

    line = high;
    const now = cpu.cycles;
    if (frame !== null) {
      frame.edges.push({ at: now, high });
    } else if (!high) {
      if (lastStart !== null && now - lastStart < 9.75 * bitCycles) {
        consoleError(`a start bit ${((now - lastStart) / bitCycles).toFixed(2)} bits after the one before: the stop bit ` +
          'is too short');
      }

      lastStart = now;
      frame = { start: now, edges: [] };
      cpu.addClockEvent(decode, Math.ceil(9.6 * bitCycles));
    }
  };

  // ---- The pins: every change printed --------------------------------------------------------------------------------

  const states = [0, 1, 2, 3, 4, 5].map(() => PinState.Input);
  // --pin: each chain on its pin, reading its edges at the simulated time they come, its changes not printed
  const chains = new Map(options.pins.map(({ pin, device }) => [pin, new Ws2812PinChain(device, pin, clock, print, `PB${pin}`)]));
  port.addListener(() => {
    for (let bit = 0; bit < 6; bit++) {
      const state = port.pinState(bit);
      // an input reads its pull-up, but a pin an --input drives, the I2C bus's and SPI's DI (the devices drive them)
      if (!driven.has(bit) && !(twoWire() && (bit === 0 || bit === 2)) && !(usi.mode === 1 && bit === 0)) {
        port.setPin(bit, state === PinState.InputPullUp);
      }

      if (bit === options.consolePin) {
        consoleLevel(state !== PinState.Low);
      }

      if (state === states[bit]) {
        continue;
      }

      const before = states[bit];
      states[bit] = state;
      if (bit === options.consolePin) {
        continue; // the console's line: read as text, not printed as a pin
      }

      if (chains.has(bit)) {
        chains.get(bit).level(state === PinState.High); // its bits decoded, not printed
        continue;
      }

      const pwm = (bit === 1 && timer1.pwm && timer1.com(1) !== 0 && (cpu.data[TCCR1] & 0x40))
        || (bit === 4 && timer1.pwm && timer1.com(4) !== 0 && (cpu.data[GTCCR] & 0x40));
      if (pwm || (usi.mode === 1 && (bit === 1 || bit === 2)) || (twoWire() && (bit === 0 || bit === 2))) {
        continue; // measured as PWM, or the buses' clock and data
      }

      if (pwmOutputs.has(`PB${bit}`)) {
        pwmOutputs.get(`PB${bit}`).steady.cancel();
        pwmOutputs.delete(`PB${bit}`);
      }

      print(`PB${bit} ${PIN_STATES[state] ?? `state ${state}`}`);
      if (state === PinState.High && before !== PinState.High) {
        latches.get(bit)?.forEach((latched) => latched());
      }
    }
  });

  for (const { pin, high, at } of options.inputs) {
    const drive = () => {
      driven.add(pin);
      port.setPin(pin, high);
    };
    if (at === null) {
      drive();
    } else {
      cpu.addClockEvent(() => {
        print(`input: PB${pin} ${high ? 'high' : 'low'}`);
        drive();
      }, Math.round((at * CLOCK_HZ) / 1000));
    }
  }

  // ---- The run -----------------------------------------------------------------------------------------------------

  const hex = (wordAddress) => `0x${(wordAddress * 2).toString(16).padStart(4, '0')}`;
  const end = Math.round((options.ms * CLOCK_HZ) / 1000);
  let reason = `${options.ms} ms of simulated time have passed`;
  let exitCode = 0;
  while (cpu.cycles < end) {
    if (cpu.pc < 0) {
      cpu.pc += FLASH_WORDS; // RJMP and RCALL wrap round the 4K words, as the chip's program counter does
    }

    const pc = cpu.pc;
    const opcode = program[pc];
    if (!loaded[pc]) {
      reason = `the program ran into flash the image does not fill, at pc ${hex(pc)}`;
      exitCode = 3;
      break;
    }

    const missing = missingInstruction(opcode);
    if (missing !== null) {
      reason = `the program ran ${missing} at pc ${hex(pc)}, an instruction the ATtiny85's avr25 core does not have`;
      exitCode = 3;
      break;
    }

    if (opcode === BREAK) {
      reason = `the program hit a breakpoint (break) at pc ${hex(pc)}, e.g. a division by zero`;
      exitCode = 3;
      break;
    }

    if (opcode === SLEEP && !(cpu.SREG & SREG_I)) {
      reason = 'the program has finished: the CPU sleeps with interrupts off, so nothing can wake it';
      break;
    }

    avrInstruction(cpu);
    if (cpu.pc < 0) {
      cpu.pc += FLASH_WORDS;
    }

    cpu.tick();
    if (cpu.data[MCUSR] & WDRF) {
      print('watchdog reset: MCUSR WDRF set');
      reason = 'the watchdog reset the chip';
      break;
    }

    if (failure !== null) {
      reason = failure;
      exitCode = 3;
      break;
    }
  }

  i2cDevices.forEach((device) => device.finish?.());
  spiDevices.forEach(({ device }) => device.finish?.());
  chains.forEach((chain) => chain.finish());
  if (consoleLine.length > 0) {
    print(`CONSOLE: ${Buffer.from(consoleLine).toString('latin1')} (no line ending)`);
  }

  if (options.usart0 !== null) {
    writeFileSync(options.usart0, Buffer.from(consoleBytes));
  }

  if (options.eepromFile !== null) {
    writeFileSync(options.eepromFile, eeprom.memory);
  }

  print(`stopped: ${reason}`);
  return exitCode;
}
