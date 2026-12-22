// Runs a ChipSharp .uf2 for the RP2350's Arm cores (the Waveshare RP2350-Zero) in the rp2350js simulator and prints
// what the program does: every change of a GPIO pin and every line written to UART0 and UART1, each with the simulated
// time it happened at, in the words tools/rp2040-sim/run.mjs uses for the Pico.
//
// One-time setup (needs Node.js 18 or later, and git): setup.mjs fetches rp2350js at the commit ChipSharp pins and
// bundles it, which npm runs after installing this folder's packages:
//
//     cd tools/rp2350-sim
//     npm ci
//
// Usage:
//
//     node tools/rp2350-sim/run.mjs <image.uf2> [--ms <simulated milliseconds, default 1000>]
//                                              [--uart0 <file to write UART0's bytes to>]
//                                              [--input <pin>=<high|low>[@<simulated milliseconds>ms]]...
//                                              [--send <uart>=<text>[@<simulated milliseconds>ms]]...
//                                              [--adc <pin|temp>=<volts>V|<celsius>C|<reading>[@<...>ms]]...
//                                              [--i2c <bus>:<address>=<device>]... [--spi <bus>=<device>[@<pin>]]...
//                                              [--pin <pin>=<device>]...
//                                              [--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]
//                                              [--wave <pin>=<hertz>[@<simulated milliseconds>ms]]...
//                                              [--loop <pin>,<pin>=<hertz>[@<simulated milliseconds>ms]]...
//                                              [--usb-send <text>[@<ms>ms]]... [--usb-file <file>] [--usb-open <ms>]
//                                              [--usb-port <baud>:<on|off>@<ms>ms]... [--usb-pause <ms>[-<ms>]]
//                                              [--usb-touch <ms>] [--no-usb-host]
//                                              [--flash-file <file to keep the flash in>]
//                                              [--psram | --no-psram]
//                                              [--adc <address>:A<n>=<volts>V[@<...>ms]]...
//                                              [--padauk <chip>,pa3=<pin>,pa6=<pin>,...]
//                                              [--uart-timing] [--break <uart>[@<simulated milliseconds>ms]]...
//
// The options are tools/rp2040-sim/run.mjs's (it says what each does), and so are the devices on the buses
// (tools/rp2040-sim/devices/catalog.mjs, which this script imports as it is) and on the pins
// (tools/rp2040-sim/devices/ws2812-pin.mjs: --pin 16=ws2812, the RP2350-Zero's own LED), and --wave and --loop, the
// signals a program's pulse counters count (tools/rp2040-sim/devices/pin-waves.mjs, as rp2040-sim's), and --padauk, a
// Padauk chip in a programmer's socket (tools/rp2040-sim/devices/padauk-socket.mjs, as rp2040-sim's), and the UARTs'
// frame formats, breaks and sending times (--uart-timing, --break: tools/rp2040-sim/uart-line.mjs). Output lines:
//
//     [    0.252 ms] booted: the bootrom entered the image at 0x100002c4    the bootrom found the IMAGE_DEF
//     [    0.253 ms] GPIO15 high                  a pin changed: low or high when driven, else input, input pull-up or
//                                                input pull-down (printed from the boot on: the bootrom's own pin set-up
//                                                is left out)
//     [    0.300 ms] UART0 baud 115200           the program set UART0's baud rate
//     [    1.234 ms] UART0: Hello                a line written to UART0 (without its line ending); UART1's alike
//     [   12.000 ms] GPIO15 PWM 1000.00 Hz, duty 25.00% (250.00 us high)   a PWM output, as rp2040-sim measures it
//     [    2.000 ms] I2C0 0x68 write 75, read 68 a transfer on an I2C bus (catalog.mjs lists them all)
//     [    0.700 ms] WS2812 GPIO16 ff0000         the LEDs of a --pin chain, after a frame (ws2812-pin.mjs)
//     [  122.458 ms] USB port opened: ...       the USB console (a program for the board "rp2350-zero-usb"): rp2040-sim's
//                                                USB host (tools/rp2040-sim/usb-host.mjs) on rp2350js's USB controller,
//                                                the same model: the enumeration's lines, "USB: ..." for the console's,
//                                                "USB error: ..." for what it finds wrong (exit code 3)
//     [  403.068 ms] reboot: rom_reboot(...)     the program called the bootrom's reboot (the 1200-baud touch's), which
//                                                the run stops at: the chip would restart in BOOTSEL as the drive RP2350
//     [    0.300 ms] PSRAM: QPI, window 1 ...    the PSRAM on CS1 (--psram, a board like the Pico Plus 2): its window's
//                                                settings at the first access, which psram.mjs checks
//     [ 1000.000 ms] stopped: <why>              the last line
//
// --psram: the board's 8 MB PSRAM on the QMI's chip select 1 (GPIO47), checked (psram.mjs): its window answers only once
// the program has brought it up as the APS6404L needs, and a flash write must keep it (the run stops, saying what is
// wrong, exit code 3). --no-psram: nothing on chip select 1. Without either, rp2350js's own PSRAM, unchecked.
//
// Booting: unlike rp2040-sim, which does the RP2040's boot ROM's part itself, rp2350js runs Raspberry Pi's RP2350 A2
// bootrom: it scans the first 4 KB of flash for the IMAGE_DEF and enters the image through its vector table, as the
// chip does. An image the bootrom does not boot (no valid IMAGE_DEF) never reaches flash: the run stops with exit code 1.
//
// What the harness adds to rp2350js (docs/targets/rp2350.md, "The RP2350 in rp2350js", lists it with the reasons):
//   - register answers for the blocks rp2350js does not model and the start-up waits on: XOSC (its STATUS stable),
//     PLL_USB (its CS locked), TICKS (written and read back)
//   - two fixes of rp2350js's Cortex-M33 model, at the harness's side of it: the NVIC's priority registers (NVIC_IPR) at
//     their ARMv8-M addresses (rp2350js has them 0x100 too far on), and WFI woken by an interrupt PRIMASK holds back
//     (ARMv8-M ARM: WFI wakes for an interrupt that would be taken but for PRIMASK, which ChipSharp's sleep relies on;
//     rp2350js wakes only for one it takes)
//   - (in setup.mjs, before it bundles: SBC's carry, VMOV between core registers and a double register, PKHBT and
//     PKHTB, UMAAL)
//   - PIO in time to the cycle: rp2350js steps its state machines on clk_sys's cycles (with their dividers and delays),
//     all of an instruction's cycles before the clock moves on; while one has bits to send, the harness has rp2350js
//     step one cycle at a time, so that each edge has its cycle's time, and keeps stepping it while the core sleeps
//     (rp2350js would move the clock to the next alarm at once)
//
// The run stops after the simulated time, or earlier when the program has finished: when the core sleeps and nothing
// can wake it (no interrupt enabled, SysTick off, as chipsharp_halt leaves the chip). Exit code: 0 when the program ran
// (to its end or for the whole time), 1 when the image is not valid or does not boot, 2 for wrong arguments, 3 when the
// program went wrong: it hit a breakpoint (the runtime's failure stop), got stuck in an exception handler (e.g.
// HardFault), or did something the simulator stops on (an instruction it does not have, an invalid address).

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { busUsage, I2cBus, makeI2cDevices, makeSpiDevices, parseDeviceAnalog, parseI2cOption, parseSpiOption, quietPins } from
  '../rp2040-sim/devices/catalog.mjs';
import { attachPadaukRp2, PADAUK_USAGE, parsePadaukOption } from '../rp2040-sim/devices/padauk-socket.mjs';
import { LCD_USAGE, LcdOnPins, parseLcdOption } from '../rp2040-sim/devices/lcd-pins.mjs';
import { parsePinOption, PIN_USAGE, Ws2812PinChain } from '../rp2040-sim/devices/ws2812-pin.mjs';
import { parseLoopOption, parseWaveOption, startWaves, WAVE_USAGE } from '../rp2040-sim/devices/pin-waves.mjs';
import { parseUsbOption, UsbHost, USB_OPTIONS, USB_USAGE, usbOptions } from '../rp2040-sim/usb-host.mjs';
import { attachUartLine, parseUartLineOption, UART_LINE_OPTIONS, UART_LINE_USAGE, uartLineOptions } from
  '../rp2040-sim/uart-line.mjs';
import { PSRAM_USAGE, QmiPsram } from './psram.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const bundle = join(here, 'dist', 'rp2350js.mjs');
if (!existsSync(bundle)) {
  console.error(`run.mjs: ${bundle} is not there: run 'npm ci' in ${here} once (it fetches and bundles rp2350js).`);
  process.exit(1);
}

const { ConsoleLogger, GPIOPinState, I2CMode, RP2350 } = await import(pathToFileURL(bundle).href);

// rp2350js's LogLevel.Error (utils/logging.ts: Debug, Info, Warn, Error), which its index exports as a type only
const LOG_ERRORS_ONLY = 3;

const UF2_MAGIC_START0 = 0x0a324655;
const UF2_MAGIC_START1 = 0x9e5d5157;
const UF2_MAGIC_END = 0x0ab16f30;
const UF2_FLAG_FAMILY_ID = 0x00002000;
const RP2350_ARM_S_FAMILY_ID = 0xe48bff59;
const FLASH_START = 0x10000000;
const FLASH_END = 0x14000000; // the XIP window's cached alias, as rp2350js maps it
const PIN_COUNT = 30; // the RP2350A's GPIO 0-29
const BUSES = [0, 1];
const PIN_STATES = {
  [GPIOPinState.Low]: 'low',
  [GPIOPinState.High]: 'high',
  [GPIOPinState.Input]: 'input',
  [GPIOPinState.InputPullUp]: 'input pull-up',
  [GPIOPinState.InputPullDown]: 'input pull-down',
};

function usage(message) {
  console.error(`run.mjs: ${message}`);
  console.error('Usage: node run.mjs <image.uf2> [--ms <simulated milliseconds>] [--uart0 <output file>] ' +
    `[--input <pin>=<high|low>[@<milliseconds>ms]]... ${busUsage(BUSES)} ${PIN_USAGE} ${LCD_USAGE} ${WAVE_USAGE} ${PADAUK_USAGE} ` +
    '[--send <uart>=<text>[@<milliseconds>ms]]... [--adc <pin|temp|<address>:A<n>>=<volts>V|<celsius>C|<reading>[@<milliseconds>ms]]... ' +
    `${USB_USAGE} [--flash-file <file>] ${PSRAM_USAGE} ${UART_LINE_USAGE}`);
  process.exit(2);
}

function fail(message) {
  console.error(`run.mjs: ${message}`);
  process.exit(1);
}

function timeOf(milliseconds) {
  return milliseconds === undefined ? null : Number(milliseconds);
}

// The bytes of --send's text: its UTF-8, with \r, \n, \t, \\ and \xHH as those bytes.
function unescape(text) {
  const bytes = [];
  for (let i = 0; i < text.length; i++) {
    if (text[i] !== '\\' || i + 1 === text.length) {
      bytes.push(...Buffer.from(text[i], 'utf8'));
      continue;
    }

    const next = text[++i];
    const simple = { r: 0x0d, n: 0x0a, t: 0x09, '\\': 0x5c }[next];
    if (simple !== undefined) {
      bytes.push(simple);
    } else if (next === 'x' && /^[0-9a-fA-F]{2}$/.test(text.slice(i + 1, i + 3))) {
      bytes.push(parseInt(text.slice(i + 1, i + 3), 16));
      i += 2;
    } else {
      usage(`--send: '\\${next}' is not one of \\r, \\n, \\t, \\\\ and \\xHH.`);
    }
  }

  return bytes;
}

function escaped(bytes) {
  const named = { 0x0d: '\\r', 0x0a: '\\n', 0x09: '\\t', 0x5c: '\\\\' };
  return bytes.map((byte) => named[byte] ??
    (byte >= 0x20 && byte < 0x7f ? String.fromCharCode(byte) : `\\x${byte.toString(16).padStart(2, '0')}`)).join('');
}

const ADC_REFERENCE = 3.3; // the board's 3.3 V
const ADC_TEMPERATURE = 4; // the RP2350A's temperature sensor: the ADC's input 4 (0.706 V at 27 C, 1.721 mV less a degree)

function parseArguments(args) {
  const options = {
    image: null, ms: 1000, uart0: null, flashFile: null, inputs: [], buses: [], sends: [], adc: [], pins: [], waves: [], loops: [],
    usb: usbOptions(), psram: null, padauk: null, uartLine: uartLineOptions(),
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
    if (arg === '--ms') {
      const text = value();
      options.ms = Number(text);
      if (!Number.isFinite(options.ms) || options.ms <= 0) {
        usage(`--ms must be a positive number of milliseconds, not '${text}'.`);
      }
    } else if (arg === '--uart0') {
      options.uart0 = value();
    } else if (UART_LINE_OPTIONS.has(arg)) {
      // the UARTs' frame formats, breaks and sending times, as rp2040-sim's (tools/rp2040-sim/uart-line.mjs)
      const error = parseUartLineOption(arg, arg === '--uart-timing' ? undefined : value(), options);
      if (error !== null) {
        usage(error);
      }
    } else if (arg === '--flash-file') {
      // the flash kept in a file, as rp2040-sim's: read before the image is loaded over it, written after the run
      options.flashFile = value();
    } else if (arg === '--psram' || arg === '--no-psram') {
      // the PSRAM on chip select 1, checked (psram.mjs), or nothing there
      options.psram = arg === '--psram';
    } else if (arg === '--input') {
      const text = value();
      const match = /^(\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(text);
      if (match === null || Number(match[1]) >= PIN_COUNT) {
        usage(`--input takes a pin from 0 to 29, a level and maybe a time, e.g. 3=high or 3=high@100ms, not '${text}'.`);
      }

      options.inputs.push({ pin: Number(match[1]), high: match[2] === 'high', at: timeOf(match[3]) });
    } else if (arg === '--send') {
      const text = value();
      const match = /^([01])=(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(text);
      if (match === null) {
        usage(`--send takes a UART (0 or 1), text and maybe a time, e.g. "0=led on\\r", not '${text}'.`);
      }

      options.sends.push({ port: Number(match[1]), bytes: unescape(match[2]), at: timeOf(match[3]) });
    } else if (arg === '--adc' && parseDeviceAnalog(args[i + 1]) !== null) {
      // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options
      const device = parseDeviceAnalog(value());
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.buses.push(device);
    } else if (arg === '--padauk') {
      // a Padauk chip in a programmer's socket (tools/rp2040-sim/devices/padauk-socket.mjs)
      const socket = parsePadaukOption(value(), (text) => (/^\d+$/.test(text) && Number(text) < PIN_COUNT ? Number(text) : null),
        (text) => (/^(26|27|28|29)$/.test(text) ? Number(text) - 26 : null));
      if (socket.error !== undefined) {
        usage(socket.error);
      }

      options.padauk = socket;
    } else if (arg === '--adc') {
      const text = value();
      const match = /^(26|27|28|29|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/.exec(text);
      if (match === null || (match[1] === 'temp') !== (match[3] === 'C')) {
        usage(`--adc takes an analog pin (26 to 29) and volts or a reading (0 to 4095), or temp and degrees Celsius, ` +
          `and maybe a time, e.g. 26=1.65V or temp=30C, not '${text}'.`);
      }

      const number = Number(match[2]);
      const volts = match[1] === 'temp' ? 0.706 - (number - 27) * 0.001721 : match[3] === 'V' ? number : null;
      const reading = volts === null ? number : Math.round((volts / ADC_REFERENCE) * 4096);
      if (!Number.isInteger(reading) || reading < 0 || reading > 4096) {
        usage(`--adc: '${text}' is outside what the ADC reads: 0 to 3.3 V, 0 to 4095.`);
      }

      const shown = volts ?? (reading * ADC_REFERENCE) / 4096;
      options.adc.push({
        input: match[1] === 'temp' ? ADC_TEMPERATURE : Number(match[1]) - 26,
        what: match[1] === 'temp' ? `temperature ${number} C` : `GPIO${match[1]} ${shown.toFixed(3)} V`,
        reading: Math.min(reading, 4095),
        at: timeOf(match[4]),
      });
    } else if (arg === '--i2c' || arg === '--spi') {
      const text = value();
      const device = arg === '--i2c'
        ? parseI2cOption(text, BUSES)
        : parseSpiOption(text, BUSES, (pin) => (/^\d+$/.test(pin) && Number(pin) < PIN_COUNT ? Number(pin) : null), 9);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.buses.push(device);
    } else if (arg === '--pin') {
      const device = parsePinOption(value(), PIN_COUNT);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.pins.push(device);
    } else if (arg === '--lcd') {
      // a character LCD on pins of its own (lcd-pins.mjs)
      const lcd = parseLcdOption(value(), (text) => (/^\d+$/.test(text) && Number(text) < PIN_COUNT ? Number(text) : null));
      if (lcd.error !== undefined) {
        usage(lcd.error);
      }

      options.lcd = lcd;
    } else if (arg === '--wave' || arg === '--loop') {
      // a signal driven on pins (tools/rp2040-sim/devices/pin-waves.mjs)
      const signal = arg === '--wave' ? parseWaveOption(value(), PIN_COUNT) : parseLoopOption(value(), PIN_COUNT);
      if (signal.error !== undefined) {
        usage(signal.error);
      }

      (arg === '--wave' ? options.waves : options.loops).push(signal);
    } else if (USB_OPTIONS.has(arg)) {
      const error = parseUsbOption(arg, arg === '--no-usb-host' ? undefined : args[++i], options, unescape, escaped);
      if (error !== null) {
        usage(error);
      }
    } else if (arg.startsWith('--')) {
      usage(`unknown option '${arg}'.`);
    } else if (options.image === null) {
      options.image = arg;
    } else {
      usage(`only one image, please ('${options.image}' and '${arg}').`);
    }
  }

  if (options.image === null) {
    usage('which .uf2 image?');
  }

  return options;
}

// Writes every block's payload into flash; returns how many blocks there were. Only the RP2350's Arm Secure family.
function loadUf2(path, flash) {
  let data;
  try {
    data = readFileSync(path);
  } catch (e) {
    fail(`cannot read '${path}': ${e.message}`);
  }

  if (data.length === 0 || data.length % 512 !== 0) {
    fail(`'${path}' is ${data.length} bytes long; a UF2 file is made of 512-byte blocks.`);
  }

  const view = new DataView(data.buffer, data.byteOffset, data.length);
  const blocks = data.length / 512;
  for (let block = 0; block < blocks; block++) {
    const at = block * 512;
    const word = (offset) => view.getUint32(at + offset, true);
    if (word(0) !== UF2_MAGIC_START0 || word(4) !== UF2_MAGIC_START1 || word(508) !== UF2_MAGIC_END) {
      fail(`block ${block} of '${path}' does not have the UF2 magic numbers.`);
    }

    if ((word(8) & UF2_FLAG_FAMILY_ID) === 0 || word(28) !== RP2350_ARM_S_FAMILY_ID) {
      fail(`block ${block} is for family 0x${word(28).toString(16)}, not the RP2350's Arm Secure image ` +
        `(0x${RP2350_ARM_S_FAMILY_ID.toString(16)}).`);
    }

    const address = word(12);
    const size = word(16);
    if (size > 476 || address < FLASH_START || address + size > FLASH_START + flash.length) {
      fail(`block ${block} writes ${size} bytes at 0x${address.toString(16)}, which is not in flash.`);
    }

    flash.set(data.subarray(at + 32, at + 32 + size), address - FLASH_START);
  }

  return blocks;
}

function milliseconds(nanos) {
  return `[${(nanos / 1e6).toFixed(3).padStart(10)} ms]`;
}

function hex(value) {
  return `0x${(value >>> 0).toString(16).padStart(8, '0')}`;
}

function exceptionName(number) {
  const names = { 2: 'NMI', 3: 'HardFault', 4: 'MemManage', 5: 'BusFault', 6: 'UsageFault', 7: 'SecureFault',
    11: 'SVCall', 14: 'PendSV', 15: 'SysTick' };
  return names[number] ?? (number >= 16 ? `IRQ ${number - 16}` : `exception ${number}`);
}

// ---- The register answers and the fixes of the core's model ---------------------------------------------------------

// A block rp2350js does not model, answered as far as the start-up needs: its registers keep what is written (the
// atomic aliases too), and a read sees that with the bits of `always` set.
class AnsweredBlock {
  constructor(always) {
    this.always = always;
    this.registers = new Map();
  }

  byteAddressable() {
    return false;
  }

  readUint32(offset) {
    const register = offset & 0xfff;
    return ((this.registers.get(register) ?? 0) | (this.always[register] ?? 0)) >>> 0;
  }

  readUint32ViaCore(offset) {
    return this.readUint32(offset);
  }

  writeUint32(offset, value) {
    this.registers.set(offset & 0xfff, value >>> 0);
  }

  writeUint32ViaCore(offset, value) {
    this.writeUint32(offset, value);
  }

  writeUint32Atomic(offset, value, atomicType) {
    const before = this.readUint32(offset);
    const after = [value, before ^ value, before | value, before & ~value][atomicType] ?? value;
    this.writeUint32(offset, after);
  }
}

function installAnswers(mcu) {
  // XOSC (datasheet 8.2): STATUS (0x04) reads STABLE (bit 31) and ENABLED (bit 12) once the crystal is on
  mcu.peripherals[0x40048] = new AnsweredBlock({ 0x04: 0x80001000 });
  // PLL_USB (8.6): CS (0x00) reads LOCK (bit 31), so the ADC's clock (48 MHz) starts
  mcu.peripherals[0x40058] = new AnsweredBlock({ 0x00: 0x80000000 });
  // TICKS (8.5): TIMER0's generator is written; rp2350js's TIMER0 counts microseconds of the simulated time on its own
  mcu.peripherals[0x40108] = new AnsweredBlock({});
}

// rp2350js's PPB has NVIC_IPR at 0xe500-0xe53f (its NVIC_BASE 0xe100 plus an offset, 0x400, that already counts from
// 0xe000): the program's accesses at the architecture's addresses (NVIC_IPR0-12, 0xE000E400-0xE000E430, as on
// ARMv7-M: its ARM's B3.4.9) are moved there, so that the interrupts' priorities are the ones the start-up gives them
// and BASEPRI masks them. Its SysTick registers are 0x10 too far on in the same way (its SYSTICK_BASE 0xe010 plus
// offsets 0x10-0x1c): SYST_CSR, RVR, CVR and CALIB (0xE000E010-0xE000E01C) are moved there too, for Uart.DetectBaud,
// which times a character's edges on SysTick.
function fixSystemRegisters(mcu) {
  const ppb = mcu.ppb;
  const read = ppb.readUint32ViaCore.bind(ppb);
  const write = ppb.writeUint32ViaCore.bind(ppb);
  const moved = (offset) => (offset >= 0xe400 && offset <= 0xe43f ? offset + 0x100
    : offset >= 0xe010 && offset <= 0xe01f ? offset + 0x10 : offset);
  ppb.readUint32ViaCore = (offset, core) => read(moved(offset), core);
  ppb.writeUint32ViaCore = (offset, value, core) => write(moved(offset), value, core);
}

// WFI wakes the core for an interrupt that would preempt but for PRIMASK (ARMv8-M ARM, WFI: "a WFI wakeup event"):
// ChipSharp's sleep sets PRIMASK, looks, then WFI, so that an interrupt between the look and the WFI is not lost. rp2350js
// wakes a core only for an interrupt it takes, so with PRIMASK set it never would: the harness wakes it when an enabled
// interrupt (or SysTick's) is pending above BASEPRI's mask. True when it did.
function wakeForMaskedInterrupt(mcu, core) {
  if (!core.waiting || !core.regs.primask) {
    return false;
  }

  const state = mcu.ppb.coreState[0];
  const mask = core.regs.basepri & 0xe0;
  const above = (priority) => mask === 0 || (priority & 0xe0) < mask;
  let pending = state.pendingSystick && state.systickIntEnable && above(state.shpr3 >>> 24);
  for (let irq = 0; irq < 52 && !pending; irq++) {
    const bank = irq >> 5;
    const bit = 1 << (irq & 31);
    pending = (state.nvicPending[bank] & state.nvicEnabled[bank] & bit) !== 0 && above(state.nvicPriority[irq] << 4);
  }

  if (pending) {
    core.waiting = false;
  }

  return pending;
}

// ---- PIO in time to the cycle ---------------------------------------------------------------------------------------

const WAIT_PIN = 1; // rp2350js's WaitType.Pin: a WAIT on a pin or a GPIO stalled
const WAIT_TX_FIFO = 3; // WaitType.txFIFO: a PULL stalled
const WAIT_OUT = 5; // WaitType.Out: an OUT with autopull stalled

// True while a state machine runs and has something to do: not one stalled on an empty TX FIFO with no delay left,
// which does nothing until the program writes it, nor one whose WAIT waits for a level its pin does not have, which does
// nothing until the pin changes (rp2350js's gpioInputValueHasBeenSet then completes the WAIT itself: a pulse counter's
// state machine, waiting for its pin's next edge).
function pioBusy(mcu) {
  for (let i = 0; i < mcu.pioActiveSmCount; i++) {
    const machine = mcu.pioActiveSms[i];
    const resting = machine.waiting && machine.remainingDelay === 0
      && (((machine.waitType === WAIT_OUT || machine.waitType === WAIT_TX_FIFO) && machine.txFIFO.empty)
        || (machine.waitType === WAIT_PIN
          && mcu.gpio[machine.waitIndex + machine.pio.gpiobase]?.inputValue !== machine.waitPolarity));
    if (!resting) {
      return true;
    }
  }

  return false;
}

// rp2350js's stepThings, one cycle at a time while a PIO is busy: its state machines' cycle, then the clock's, so that
// a pin a state machine drives changes at its cycle's time, not at the instruction's start.
function stepPiosByTheCycle(mcu) {
  const stepThings = mcu.stepThings.bind(mcu);
  mcu.stepThings = (cycles) => {
    if (!pioBusy(mcu)) {
      stepThings(cycles);
      return;
    }

    for (let cycle = 0; cycle < cycles; cycle++) {
      stepThings(1);
    }
  };
}

// True when nothing can wake the sleeping core: no interrupt enabled in the NVIC, SysTick's interrupt off (as
// chipsharp_halt leaves the chip).
function nothingCanWake(mcu) {
  const state = mcu.ppb.coreState[0];
  return state.nvicEnabled[0] === 0 && state.nvicEnabled[1] === 0
    && !(state.systickIntEnable && state.systickTimer.enable);
}

// ---- Serial ports, analog inputs, PWM, the buses ------------------------------------------------------------------

const FUNCTION_PWM = 4;
const pwmOutputs = new Map();

// As rp2040-sim's: a PWM output's whole period printed when it differs from the one before; no edge for 2.5 periods is
// printed as steady.
function pwmEdge(mcu, index, state) {
  const pin = mcu.gpio[index];
  let output = pwmOutputs.get(index);
  if (pin.functionSelect !== FUNCTION_PWM) {
    output?.steady.cancel();
    pwmOutputs.delete(index);
    return false;
  }

  const clock = mcu.clock;
  const print = (text) => {
    if (text !== output.printed) {
      console.log(`${milliseconds(clock.nanos)} GPIO${index} PWM ${text}`);
      output.printed = text;
    }
  };
  if (output === undefined) {
    output = { rise: null, fall: null, printed: null };
    output.steady = clock.createAlarm({
      fire: () => {
        print(`steady ${pin.outputValue ? 'high' : 'low'}`);
        output.rise = null;
        output.fall = null;
      },
    });
    pwmOutputs.set(index, output);
  }

  const now = clock.nanos;
  const high = state === GPIOPinState.High;
  if (high && output.rise !== null && output.fall !== null && output.fall > output.rise) {
    const period = now - output.rise;
    const highTime = output.fall - output.rise;
    print(`${(1e9 / period).toFixed(2)} Hz, duty ${((100 * highTime) / period).toFixed(2)}% ` +
      `(${(highTime / 1000).toFixed(2)} us high)`);
  }

  if (high) {
    output.rise = now;
  } else {
    output.fall = now;
  }

  const slice = mcu.pwm.channels[(index >> 1) & 7];
  output.steady.schedule((2.5 * (slice.timer.top + 1) * slice.timer.prescaler * 1e9) / mcu.clkSys);
  return true;
}

function attachI2c(mcu, bus, devices, log) {
  const controller = mcu.i2c[bus];
  const i2c = new I2cBus(`I2C${bus}`, devices, log);
  controller.onStart = () => {
    i2c.start();
    controller.completeStart();
  };
  controller.onConnect = (target, mode) => {
    const hertz = Math.round(mcu.clkSys / (controller.sclHighPeriod + controller.sclLowPeriod));
    const answered = i2c.connect(target, mode === I2CMode.Read, hertz);
    if (answered !== null) {
      controller.completeConnect(answered);
    }
  };
  controller.onWriteByte = (value) => controller.completeWrite(i2c.write(value));
  controller.onReadByte = () => controller.completeRead(i2c.read());
  controller.onStop = () => {
    i2c.stop();
    controller.completeStop();
  };
}

function attachSpi(mcu, bus, devices, log) {
  const controller = mcu.spi[bus];
  let settings = null;
  controller.onTransmit = (value) => {
    const mode = (controller.control0 & 0x40 ? 2 : 0) + (controller.control0 & 0x80 ? 1 : 0);
    const divisor = controller.clockDivisor * (1 + ((controller.control0 >> 8) & 0xff));
    const now = `mode ${mode}, ${divisor === 0 ? 0 : Math.round(mcu.clkPeri / divisor)} Hz`;
    if (now !== settings) {
      log(`SPI${bus} ${now}`);
      settings = now;
    }

    let answer = 0;
    for (const { device, select } of devices) {
      if (select === null || mcu.gpio[select].value === GPIOPinState.Low) {
        answer = device.transfer(value, mode) ?? answer;
      }
    }

    controller.completeTransmit(answer);
  };
}

// The devices of catalog.mjs (rp2040js's clock: an alarm's callback is a function) on rp2350js's clock (an object with
// fire()).
function deviceClock(clock) {
  return {
    get nanos() {
      return clock.nanos;
    },
    createAlarm: (callback) => clock.createAlarm(typeof callback === 'function' ? { fire: callback } : callback),
  };
}

// (drive(pin, high) drives a pin from outside, as --input does: a part's busy or interrupt line.)
function attachBuses(mcu, devices, log, drive) {
  const pins = { level: (pin) => mcu.gpio[pin].value === GPIOPinState.High, drive };
  const all = [];
  const clock = deviceClock(mcu.clock);
  for (const bus of BUSES) {
    const i2cDevices = makeI2cDevices(devices, bus, clock, log);
    all.push(...i2cDevices.values());
    attachI2c(mcu, bus, i2cDevices, log);
    const spiDevices = makeSpiDevices(devices, bus, (text) => log(`SPI${bus} ${text}`), (pin, latched) => {
      mcu.gpio[pin].addListener((state, previous) => {
        if (state === GPIOPinState.High && previous !== GPIOPinState.High) {
          latched();
        }
      });
    }, clock, pins);
    all.push(...spiDevices.map(({ device }) => device));
    attachSpi(mcu, bus, spiDevices, log);
  }

  return () => all.forEach((device) => device.finish?.());
}

function startSerialAnalog(mcu, options) {
  const clock = mcu.clock;
  for (const port of [0, 1]) {
    const queue = options.sends.filter((send) => send.port === port);
    if (queue.length === 0) {
      continue;
    }

    const uart = mcu.uart[port];
    let send = null;
    let next = 0;
    const alarm = clock.createAlarm({
      fire: () => {
        if (send === null) {
          send = queue.shift();
          next = 0;
          console.log(`${milliseconds(clock.nanos)} input: UART${port} "${escaped(send.bytes)}"`);
        }

        if (next < send.bytes.length) {
          uart.feedByte(send.bytes[next++]);
        }

        const byteNanos = (10 * 1e9) / (uart.baudRate || 115200);
        if (next < send.bytes.length) {
          alarm.schedule(byteNanos);
        } else if (queue.length > 0) {
          send = null;
          alarm.schedule(Math.max(byteNanos, (queue[0].at ?? 0) * 1e6 - clock.nanos));
        }
      },
    });
    alarm.schedule((queue[0].at ?? 0) * 1e6);
  }

  mcu.adc.channelValues[ADC_TEMPERATURE] = Math.round((0.706 / ADC_REFERENCE) * 4096);
  for (const { input, what, reading, at } of options.adc) {
    if (at === null) {
      mcu.adc.channelValues[input] = reading;
    } else {
      clock.createAlarm({
        fire: () => {
          console.log(`${milliseconds(clock.nanos)} input: ${what} (${reading})`);
          mcu.adc.channelValues[input] = reading;
        },
      }).schedule(at * 1e6);
    }
  }
}

// ---- The run --------------------------------------------------------------------------------------------------------

const options = parseArguments(process.argv.slice(2));
const mcu = new RP2350({ coreArch: 'arm' });
// errors only (the blocks rp2350js does not model warn on every access); an error stops the run
mcu.logger = new ConsoleLogger(LOG_ERRORS_ONLY, true);
if (options.flashFile !== null && existsSync(options.flashFile)) {
  mcu.flash.set(readFileSync(options.flashFile).subarray(0, mcu.flash.length));
}

const blocks = loadUf2(options.image, mcu.flash);
installAnswers(mcu);
fixSystemRegisters(mcu);
stepPiosByTheCycle(mcu);
if (options.psram !== null) {
  new QmiPsram(mcu, options.psram, (text) => console.log(`${milliseconds(mcu.clock.nanos)} ${text}`)).install();
}
mcu.reset(); // the bootrom runs from here, and finds the image in flash

console.log(`booting ${options.image} (${blocks} UF2 blocks), running ${options.ms} ms of simulated time`);

const { clock } = mcu;
const core = mcu.core[0];
let booted = false;

// the devices on pins (--pin): each takes its pin's highs and lows, which are not printed
const pinDevices = new Map(options.pins.map(({ pin, device }) => [pin,
  new Ws2812PinChain(device, pin, deviceClock(clock), (text) => console.log(`${milliseconds(clock.nanos)} ${text}`))]));

if (options.lcd !== undefined) {
  // a character LCD's pins (--lcd): their edges are the display's, not printed
  const lcd = new LcdOnPins(options.lcd, deviceClock(clock), (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));
  lcd.parts.forEach((part) => pinDevices.set(part.pin, part));
}

// the pins: printed from the boot on; an --input drives a pin, the others follow their pad's pull
const driven = new Set();
const quiet = new Set(quietPins(options.buses)); // (chip selects that would drown the rest)
mcu.gpio.slice(0, PIN_COUNT).forEach((pin, index) => {
  pin.addListener((state) => {
    if (!driven.has(index) && (state === GPIOPinState.Input || state === GPIOPinState.InputPullUp
      || state === GPIOPinState.InputPullDown)) {
      pin.setInputValue(state === GPIOPinState.InputPullUp);
    }

    if (!booted || pwmEdge(mcu, index, state)) {
      return;
    }

    if (pinDevices.has(index) && (state === GPIOPinState.High || state === GPIOPinState.Low)) {
      pinDevices.get(index).level(state === GPIOPinState.High);
      return; // a device's pin: its edges are the device's
    }

    if (quiet.has(index)) {
      return;
    }

    console.log(`${milliseconds(clock.nanos)} GPIO${index} ${PIN_STATES[state] ?? `state ${state}`}`);
  });
});

const uartBytes = [];
const lines = [[], []];
for (const port of [0, 1]) {
  mcu.uart[port].onByte = (value) => {
    if (port === 0) {
      uartBytes.push(value);
    }

    if (value === 0x0a) {
      console.log(`${milliseconds(clock.nanos)} UART${port}: ${Buffer.from(lines[port]).toString('latin1').replace(/\r$/, '')}`);
      lines[port] = [];
    } else {
      lines[port].push(value);
    }
  };
  mcu.uart[port].onBaudRateChange = (baud) => {
    if (booted) {
      console.log(`${milliseconds(clock.nanos)} UART${port} baud ${baud}`);
    }
  };
}

// a Padauk chip in a programmer's socket (--padauk): the pins it drives are driven as an --input drives them; its
// supplies' measurements on an ADS1115 go to the device with the bus options
const padauk = options.padauk === null ? null : attachPadaukRp2(mcu, options.padauk, GPIOPinState, deviceClock(clock),
  (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  }, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));

const finishBuses = attachBuses(mcu, padauk === null ? options.buses : [...options.buses, ...padauk.sources],
  (text) => console.log(`${milliseconds(clock.nanos)} ${text}`), (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  });

// the USB host on the USB controller (tools/rp2040-sim/usb-host.mjs): a program whose console is the USB port meets it
// once its pull-up is on; any other never does
const usbHost = new UsbHost({
  usb: mcu.usbCtrl,
  dpram: mcu.usbDPRAMView,
  now: () => clock.nanos,
  alarm: (callback) => clock.createAlarm({ fire: callback }),
  deliver: (endpoint, bytes) => mcu.usbCtrl.endpointReadDone(endpoint, Uint8Array.from(bytes), bytes.length),
  print: (text) => console.log(`${milliseconds(clock.nanos)} ${text}`),
}, options.usb);

// The bootrom's reboot into BOOTSEL, as the program finds it (pico-sdk's rom_func_lookup: rom_table_lookup, its 16-bit
// pointer at 0x16, called with the code 'RB' and RT_FLAG_FUNC_ARM_SEC): the lookup's answer is caught as it returns, the
// call of that address as it starts; the run stops there, with the arguments
const ROM_TABLE_LOOKUP = mcu.readUint16(0x16) & ~1;
const ROM_REBOOT = 'R'.charCodeAt(0) | ('B'.charCodeAt(0) << 8);
const rom = { watching: false, lookupReturn: null, reboot: null, called: null };
function watchRom() {
  const pc = core.PC >>> 0;
  const r = core.regs.r;
  if (pc === ROM_TABLE_LOOKUP && (r[0] >>> 0) === ROM_REBOOT) {
    rom.lookupReturn = (r[14] & ~1) >>> 0;
  } else if (rom.lookupReturn !== null && pc === rom.lookupReturn) {
    rom.reboot = (r[0] & ~1) >>> 0;
    rom.lookupReturn = null;
  } else if (rom.reboot !== null && pc === rom.reboot) {
    rom.called = [r[0] >>> 0, r[1] >>> 0, r[2] >>> 0, r[3] >>> 0];
    console.log(`${milliseconds(clock.nanos)} reboot: rom_reboot(${rom.called.map(hex).join(', ')}): ` +
      `${(rom.called[0] & 0xf) === 2 ? 'the chip restarts in BOOTSEL mode, as the drive RP2350' : 'not into BOOTSEL'}`);
  }
}

for (const { pin, high, at } of options.inputs) {
  if (at === null) {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  } else {
    clock.createAlarm({
      fire: () => {
        console.log(`${milliseconds(clock.nanos)} input: GPIO${pin} ${high ? 'high' : 'low'}`);
        driven.add(pin);
        mcu.gpio[pin].setInputValue(high);
      },
    }).schedule(at * 1e6);
  }
}

startSerialAnalog(mcu, options);
attachUartLine(mcu.uart, deviceClock(clock), options.uartLine, (nanos, text) => console.log(`${milliseconds(nanos)} ${text}`));

// the waves and loops on pins (--wave, --loop): their pins driven as an --input drives them, their edges not printed
startWaves({ now: () => clock.nanos, alarm: (callback) => clock.createAlarm({ fire: callback }) }, options.waves,
  options.loops, (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  }, (pin) => mcu.gpio[pin].value === GPIOPinState.High, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));

let breakpoint = null;
core.onBreak = (code) => {
  breakpoint = code;
};

const end = options.ms * 1e6;
let reason = `${options.ms} ms of simulated time have passed`;
let exitCode = 0;
while (clock.nanos < end) {
  if (core.waiting && pioBusy(mcu)) {
    // asleep while a PIO has bits to send: its cycles, one at a time, until it rests or the core wakes
    const until = Math.min(clock.nanos + Math.max(clock.nanosToNextAlarm, 0), end);
    do {
      mcu.stepThings(1);
    } while (clock.nanos < until && core.waiting && pioBusy(mcu));
    continue;
  }

  if (core.waiting) {
    if (wakeForMaskedInterrupt(mcu, core)) {
      continue;
    }

    if (booted && nothingCanWake(mcu)) {
      reason = core.regs.ipsr === 0
        ? 'the program has finished: the core sleeps and nothing is scheduled to wake it'
        : `the program is stuck in the ${exceptionName(core.regs.ipsr)} handler: the core sleeps there and nothing ` +
          'is scheduled to wake it';
      exitCode = core.regs.ipsr === 0 ? 0 : 3;
      break;
    }

    const nanos = clock.nanosToNextAlarm;
    if (nanos <= 0) {
      reason = 'the core sleeps and nothing is scheduled to wake it';
      exitCode = booted ? 0 : 1;
      break;
    }

    clock.tick(Math.min(nanos, end - clock.nanos));
    continue;
  }

  const pc = core.PC >>> 0;
  try {
    mcu.step();
  } catch (e) {
    reason = `the simulator stopped at pc ${hex(pc)}: ${e.message}`;
    exitCode = 3;
    break;
  }

  rom.watching ||= usbHost.attached;
  if (rom.watching) {
    watchRom();
    if (rom.called !== null) {
      reason = "the program rebooted the chip through the bootrom's reboot, as the 1200-baud touch asks";
      break;
    }
  }

  if (!booted && core.PC >>> 0 >= FLASH_START && core.PC >>> 0 < FLASH_END) {
    booted = true;
    console.log(`${milliseconds(clock.nanos)} booted: the bootrom entered the image at ${hex(core.PC)}`);
  }

  if (breakpoint !== null) {
    reason = `the program hit a breakpoint (bkpt #${breakpoint}) at pc ${hex(pc)}, e.g. its failure stop`;
    exitCode = 3;
    break;
  }
}

if (!booted && exitCode === 0) {
  reason = 'the bootrom did not start the image: it found no valid IMAGE_DEF in the first 4 KB of flash';
  exitCode = 1;
}

// what the USB controller had already sent when the run stopped (the model hands an IN packet to the host 10
// microseconds after the program makes it AVAILABLE), for a program whose USB port is attached
if (usbHost.attached) {
  const settled = clock.nanos + 100e3;
  while (clock.nanosToNextAlarm > 0 && clock.nanos + clock.nanosToNextAlarm <= settled) {
    clock.tick(clock.nanosToNextAlarm);
  }
}

usbHost.finish();
if (options.usb.file !== null) {
  writeFileSync(options.usb.file, Buffer.from(usbHost.consoleBytes));
}

if (usbHost.errors > 0 && exitCode === 0) {
  exitCode = 3;
}

finishBuses();
pinDevices.forEach((device) => device.finish());
padauk?.socket.finish();
for (const port of [0, 1]) {
  if (lines[port].length > 0) {
    console.log(`${milliseconds(clock.nanos)} UART${port}: ${Buffer.from(lines[port]).toString('latin1')} (no line ending)`);
  }
}

if (options.uart0 !== null) {
  writeFileSync(options.uart0, Buffer.from(uartBytes));
}

if (options.flashFile !== null) {
  writeFileSync(options.flashFile, mcu.flash);
}

console.log(`${milliseconds(clock.nanos)} stopped: ${reason}`);
process.exitCode = exitCode;
