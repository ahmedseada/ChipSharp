// Runs a Raspberry Pi Pico .uf2 image in the rp2040js simulator and prints what the program does: every change
// of a GPIO pin and every line written to UART0, each with the simulated time it happened at.
//
// One-time setup (needs Node.js 18 or later):
//
//     cd tools/rp2040-sim
//     npm ci
//
// Usage:
//
//     node tools/rp2040-sim/run.mjs <image.uf2> [--ms <simulated milliseconds, default 1000>]
//                                              [--uart0 <file to write UART0's bytes to>]
//                                              [--input <pin>=<high|low>[@<simulated milliseconds>ms]]...
//                                              [--send <uart>=<text>[@<simulated milliseconds>ms]]...
//                                              [--send-file <uart>=<file>[@<simulated milliseconds>ms]]...
//                                              [--serial <uart>=<device>[@<option>]]...
//                                              [--uart-timing] [--break <uart>[@<simulated milliseconds>ms]]...
//                                              [--flash-file <file to keep the flash in>]
//                                              [--adc <pin|temp>=<volts>V|<celsius>C|<reading>[@<...>ms]]...
//                                              [--i2c <bus>:<address>=<device>]... [--spi <bus>=<device>[@<pin>]]...
//                                              [--adc <address>:A<n>=<volts>V[@<...>ms]]...
//                                              [--padauk <chip>,pa3=<pin>,pa6=<pin>,...]
//                                              [--pin <pin>=<device>]...
//                                              [--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]
//                                              [--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]
//                                              [--wave <pin>=<hertz>[@<simulated milliseconds>ms]]...
//                                              [--i2s <mic|mic-right|speaker>@<sck>,<ws>,<data>[=<hertz>|=<file>]]...
//                                              [--loop <pin>,<pin>=<hertz>[@<simulated milliseconds>ms]]...
//                                              [--profile <file> [--profile-from <address>] [--profile-waits <file>]]
//                                              [the USB console's options, below]
//
// --input drives a pin from outside, as a button or another chip would; the program reads it with Pin.Read, and
// Pin.Watch... sees it change. Without a time it is the level from the start; with one, e.g. --input 15=high@100ms,
// the pin changes then (as a button pressed after 100 ms), and the change is printed. Give a pin several times to
// change it several times. A pin no --input drives follows its pad: it reads high with its pull-up on, else low. (rp2040js
// reads only outside levels: a pin the program drives itself reads as low.)
//
// --send sends text to UART0's or UART1's RX pin, as a terminal or another chip would, e.g. --send "0=led on\r@100ms":
// from that time (or the start), byte after byte at the port's speed (10 bits a byte, 8N1), its UTF-8 bytes; \r, \n,
// \t, \\ and \xHH stand for those bytes. Sends to one port follow each other. --adc sets the voltage an analog input
// reads (GPIO 26-29, 0 to 3.3 V: 1.65V reads 2048 of 4095), or the chip's temperature (temp=30C; 27 C unless given),
// from the start or from a time on.
//
// --i2c and --spi put simulated devices on the I2C and SPI buses (devices/buses.mjs): --i2c 0:0x68=mpu6050 an
// MPU-6050 at address 0x68 on I2C0, --i2c 0:0x76=bmp280 a BMP280, --spi 0=74hc595@17 a 74HC595 shift register on
// SPI0 with its latch on GPIO 17, --spi 0=loopback RX wired to TX, --i2c 1:0x27=lcd1602 a 16x2 character LCD on a
// PCF8574 backpack at 0x27 on I2C1 (lcd2004: 20x4), --i2c 1:0x68=ds1307 a DS1307 real-time clock that keeps the PC's
// time (ds1307@2026-11-27T18:00:00 from a date, ds1307@halted a new one), --i2c 0:0x36=as5600@1024 an AS5600 angle
// sensor with its magnet at a raw angle (or @none, @weak, @strong), --spi 0=w25q32@17=flash.bin a W25Q32 flash with
// its chip select on GPIO 17, its bytes from the file and back to it at the end (w25q16 to w25q128; the file is
// optional), --spi 0=23lc1024@17 a memory chip with its chip select on GPIO 17 (devices/spi-memory.mjs lists them),
// --i2c 0:0x50=mb85rc256 an I2C FRAM (devices/mb85rc.mjs), --i2c 0:0x48=ads1115 an ADS1115 analog-to-digital converter
// whose inputs' voltages --adc gives by its address (--adc 0x48:A0=1.25V, or @100ms from a time on; devices/ads1115.mjs),
// --spi 0=mcp4822@17 an MCP4822 DAC with its chip select on GPIO 17, each write a line (devices/mcp4822.mjs). An I2C
// address without a device does not answer.
//
// --padauk puts a Padauk chip in a programmer's socket, in programming mode (devices/padauk-socket.mjs says what it
// does and prints): --padauk pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,boost=7,vdd-sense=26/6,vpp-sense=27/6 a
// PFS154 on GPIO 10 (its PA3), 11 (PA6) and 12 (PA4), its VDD from GPIO 3's PWM through two RC filters into a stage of
// gain 2 and its VPP from GPIO 2's into one of 3.94, both on while GPIO 7 is high (the +15 V switch), measured a sixth of
// each on the ADC's GPIO 26 and 27 (or an ADS1115's input: vdd-sense=0x48:A0/6). The chips: pfs154, pfs173, pfs172,
// pfs122, pms150c, pms150g, pms154c, pms171b, pms152, pms133, or empty; file=<file> keeps its program memory.
//
// --pin puts a simulated device on a pin, which watches the pin's edges with their times: --pin 16=ws2812 a chain of
// WS2812B LEDs whose DIN is GPIO 16 (ws2812-classic: earlier WS2812Bs; sk6812rgbw: RGBW ones), which a program drives
// with ChipSharp.Hardware's Bitstream on PIO (devices/ws2812-pin.mjs: the colours of each frame, and any bit outside
// the datasheets' times). The pin's highs and lows go to the device instead of being printed.
//
// --lcd puts a character LCD (an HD44780) on pins of its own, with no I2C backpack: --lcd 12,11,5,4,3,2=lcd1602 has RS
// on GPIO 12, E on GPIO 11 and D4 to D7 on GPIO 5 to 2, RW on GND (a seventh pin lights the backlight; lcd2004: 20x4).
// It prints what it shows, and any pulse of E shorter than the datasheet's times (devices/lcd-pins.mjs).
// --tm1638 puts a TM1638 LED and key board (the LED&KEY board) on three pins: --tm1638 10,11,12 has STB on GPIO 10, CLK on
// GPIO 11 and DIO on GPIO 12, and =0,1@500ms,0@600ms presses S1 (bit 0; S8 is bit 7) from 500 ms to 600 ms. It prints its
// digits, LEDs and brightness when they change, and each key read that finds a key (devices/tm1638.mjs); the three pins'
// edges are the board's, not printed.
// --i2s puts an I2S part on three pins, which a program drives with ChipSharp.Hardware's I2s on PIO: mic@14,15,16=440 an
// INMP441 sending a 440 Hz sine in the left slot (mic-right: the right; =<file>: a raw 16-bit mono file's samples),
// speaker@26,27,15 a MAX98357A that prints what it heard every 10 ms (=<file>: and keeps it, raw 16-bit stereo); their
// pins' edges are the devices' (devices/i2s.mjs).
//
// --wave 16=286000 drives a square wave on a pin, half high and half low, from the start (or @10ms, from a time on); 0
// stops it, the pin low. --loop 16,17=2000000 runs a part on two pins as a Padauk chip runs its calibration loop on a
// 2 MHz clock: each pass of 7 cycles drives GPIO 16 high for 4 and low for 3, and reads GPIO 17 2 cycles after the
// rising edge; each run of passes that saw it high is printed once it ends ("loop: GPIO17 high in 16 passes"). They
// are what a program's pulse counters count (ChipSharp.Hardware.PulseCounter; devices/pin-waves.mjs), and their edges
// are not printed.
//
// PIO: rp2040js runs PIO's state machines outside the simulated time and without their clock dividers; this script runs
// them itself, cycle by cycle of clk_sys, on rp2040js's own state machines (pio.mjs says how).
//
// --send-file is --send with the bytes of a file, e.g. --send-file 0=upload.bin@100ms: binary, as the live loader's
// frames are (chipsharp run --live's upload), which a command line could not hold. --flash-file keeps the flash in a
// file: read from it (when it is there) before the image is loaded over it, and written to it after the run, so a second
// run with the same file starts with what the first left in flash (a program the live loader stored), as a board does
// after a reset.
//
// A serial port's line control (Uart's frame formats, breaks, WaitSent, the driver-enable pin): uart-line.mjs prints a
// frame format other than 8N1 when the program sets one ("UART1 format 8E1") and each break it sends ("UART1 break",
// then "UART1 break ended, 176.000 us low"); --uart-timing times the bytes sent as the PL011 would, with FR's BUSY, and
// prints each run of them once its last stop bit has gone ("UART1 sent 8 bytes: 01 03 ..., the last stop bit at 5.120
// ms"), so a driver-enable pin's fall (its GPIO line) can be set against it; --break 1@10ms puts a break in UART1's
// receiver then. rp2040js has no parity or stop bits on the way in, nor a break's length.
//
// The USB port (a program whose console is the chip's own USB port: the board "pico-usb"): a USB host on the USB
// controller (usb-host.mjs says what it does and checks) enumerates the device, opens its CDC serial port (115200 baud,
// DTR on) and prints what the console writes; tools/avr-sim's options for the ATmega32U4's:
//
//     [--usb-send <text>[@<ms>ms]]...      text typed into the USB console (as --send's: \r, \n, \t, \\, \xHH)
//     [--usb-file <file>]                  the console's bytes, read from its bulk IN endpoint
//     [--usb-open <ms>]                    the port opened at that time, not once the device is configured
//     [--usb-port <baud>:<on|off>@<ms>ms]  SET_LINE_CODING and SET_CONTROL_LINE_STATE (DTR and RTS) at a time
//     [--usb-pause <ms>[-<ms>]]            the PC reads nothing from that time (to the second), with the port open
//     [--usb-touch <ms>]                   the 1200-baud touch at a time: the port at 1200 baud with DTR on, then off
//     [--usb-lights, --usb-midi, --usb-scsi, --usb-disk-read, --usb-disk-raw, --usb-disk-reset, --usb-control]
//                                          what the host does with the USB classes (usb-classes.mjs says each)
//     [--no-usb-host]                      no host on the USB port
//
// The touch reboots the chip into BOOTSEL through the boot ROM's reset_usb_boot ('UB'), which the stand-in ROM has
// too: the run stops there, as the chip would restart as the drive RPI-RP2.
//
// --profile writes where the cycles went to a file when the run stops (profile.mjs says how): the cycles of each
// instruction address from the first time the program reaches --profile-from's address, those of the waits
// --profile-waits lists apart, for the tests' measurements.
//
// Booting: the RP2040's boot ROM checks the CRC-32 of the first 256 bytes of flash (the second-stage
// bootloader, boot2), copies them to the top of RAM (0x20041f00) and runs them with lr = 0; boot2 sets up the
// flash and jumps through the vector table at 0x10000100. rp2040js does not include the boot ROM, so this script
// does the ROM's part itself: it checks the CRC the same way (and refuses an image the ROM would refuse), copies
// boot2 and starts the core there, with the stack where the ROM leaves it.
//
// The ROM's flash functions (datasheet 2.8.3.1.3), which the live loader writes flash with, are a stand-in ROM's: its
// magic and table pointers at 0x10-0x19 and rom_table_lookup (Thumb code, the ROM's search of its table) as the real
// ROM has them, each function a bkpt this script does in JavaScript: connect_internal_flash ('IF') and flash_exit_xip
// ('EX') turn XIP off, flash_range_erase ('RE': offset and count multiples of 4096, 30 ms a sector) erases, and
// flash_range_program ('RP': multiples of 256, 0.5 ms a page, the bytes from RAM) programs (a NOR flash's: it only
// clears bits); flash_flush_cache ('FC') and flash_enter_cmd_xip ('CX') turn XIP on again. Each prints a line:
//
//     [   12.345 ms] flash: erased 4096 bytes at 0x10021000
//     [   12.900 ms] flash: programmed 256 bytes at 0x10021100
//
// A run stops as a failure (exit code 3) when the core runs an instruction in flash while XIP is off (the chip would
// read garbage there: the code that writes flash must run from RAM, with interrupts off), or a flash function is
// given an offset or a count it does not take.
//
// The run stops after the simulated time, or earlier when the program has finished: when the core sleeps (WFI or
// WFE) and nothing is scheduled to wake it. Output lines:
//
//     [    0.123 ms] GPIO25 low                  a pin changed: low or high when driven, else input, input
//                                                pull-up, input pull-down or input bus-keeper
//     [    0.200 ms] UART0 baud 115200           the program set UART0's baud rate
//     [    1.234 ms] UART0: Hello                a line written to UART0 (without its line ending)
//     [  100.000 ms] input: GPIO15 high          an --input with a time changed the pin from outside
//     [    2.000 ms] UART1: Hello                the same as UART0's for UART1 (and "UART1 baud 9600")
//     [  100.000 ms] input: UART0 "led on\r"     a --send starts sending
//     [  100.000 ms] input: GPIO26 1.650 V (2048)  an --adc with a time changed an analog input
//     [   12.000 ms] GPIO25 PWM 1000.00 Hz, duty 25.00% (250.00 us high)
//                                                a PWM output, measured from its edges (rising to rising, rising
//                                                to falling): printed when a period differs from the one before,
//                                                instead of every edge
//     [   15.000 ms] GPIO25 PWM steady low       a PWM output with no edge for 2.5 periods (duty 0, or 1: high)
//     [    2.000 ms] I2C0 0x68 write 75, read 68 a transfer on an I2C bus (devices/buses.mjs lists them all)
//     [    3.000 ms] SPI0 74HC595 Q3 high        an output of a device on an SPI bus changed
//     [   58.230 ms] LCD 0x27: |count 12        |  a row of an LCD (each row a line), when what it shows changes and
//                                                settles; also "LCD 0x27 backlight on" (devices/lcd1602.mjs)
//     [    0.420 ms] WS2812 GPIO16 ff0000 0000ff  the LEDs of a --pin chain, after a frame (devices/ws2812-pin.mjs)
//     [   10.020 ms] I2S speaker GPIO26/27/15: 160 frames, 16000 Hz, 32-bit slots; left peak 8000, 500 Hz; right silent
//                                                what an --i2s speaker heard in 10 ms (devices/i2s.mjs)
//     [    0.400 ms] USB attached, full speed    the program's pull-up on D+; then the enumeration's steps ("USB bus
//                                                reset", "USB SET_ADDRESS 5", "USB device 1209:0001, ...", "USB
//                                                configuration: ...", "USB strings: ...", "USB SET_CONFIGURATION 1"),
//                                                and "USB port opened: 115200 baud, DTR on"
//     [  200.000 ms] USB: count 3                a line the USB console wrote, read over the bulk IN endpoint
//     [  300.000 ms] input: USB "on\r"           a --usb-send starts going out over the bulk OUT endpoint
//     [  400.000 ms] USB error: ...              what the host sees go wrong (usb-host.mjs): exit code 3
//     [  500.000 ms] reboot: reset_usb_boot(...) the program called the boot ROM's reboot into BOOTSEL: the run stops
//     [ 1000.000 ms] stopped: <why>              the last line
//
// Exit code: 0 when the program ran (to its end or for the whole time), 1 when the image is not valid, 2 for
// wrong arguments, 3 when the program went wrong: it hit a breakpoint (the runtime's division by zero), got stuck
// in an exception handler (e.g. HardFault), or did something the simulator stops on (e.g. an unaligned access).

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { ConsoleLogger, GPIOPinState, LogLevel, RP2040 } from 'rp2040js';
import { attachBuses, parseBusOption, USAGE as BUS_USAGE } from './devices/buses.mjs';
import { LCD_USAGE, LcdOnPins, parseLcdOption } from './devices/lcd-pins.mjs';
import { parseTm1638Option, Tm1638OnPins, TM1638_USAGE } from './devices/tm1638.mjs';
import { parsePinOption, PIN_USAGE, Ws2812PinChain } from './devices/ws2812-pin.mjs';
import { createI2sDevice, I2S_USAGE, parseI2sOption } from './devices/i2s.mjs';
import { onlySignals, parseLoopOption, parseWaveOption, startWaves, WAVE_USAGE } from './devices/pin-waves.mjs';
import { parseDeviceAnalog, quietPins } from './devices/catalog.mjs';
import { attachPadaukRp2, PADAUK_USAGE, parsePadaukOption } from './devices/padauk-socket.mjs';
import { parseSerialOption, SERIAL_USAGE, startSerialDevices } from './devices/serial-devices.mjs';
import { createPio } from './pio.mjs';
import { createProfile, parseProfileOption, PROFILE_OPTIONS } from './profile.mjs';
import { parseUsbOption, UsbHost, USB_OPTIONS, USB_USAGE, usbOptions } from './usb-host.mjs';
import { attachUartLine, parseUartLineOption, UART_LINE_OPTIONS, UART_LINE_USAGE, uartLineOptions } from './uart-line.mjs';

const UF2_MAGIC_START0 = 0x0a324655;
const UF2_MAGIC_START1 = 0x9e5d5157;
const UF2_MAGIC_END = 0x0ab16f30;
const UF2_FLAG_FAMILY_ID = 0x00002000;
const RP2040_FAMILY_ID = 0xe48bff56;
const FLASH_START = 0x10000000;
const BOOT2_SIZE = 256;
const BOOT2_RAM_ADDRESS = 0x20041f00;
const ROM_STACK_TOP = BOOT2_RAM_ADDRESS; // the ROM's stack ends just below the copy of boot2
const PIN_STATES = {
  [GPIOPinState.Low]: 'low',
  [GPIOPinState.High]: 'high',
  [GPIOPinState.Input]: 'input',
  [GPIOPinState.InputPullUp]: 'input pull-up',
  [GPIOPinState.InputPullDown]: 'input pull-down',
  [GPIOPinState.InputBusKeeper]: 'input bus-keeper',
};

function usage(message) {
  console.error(`run.mjs: ${message}`);
  console.error('Usage: node run.mjs <image.uf2> [--ms <simulated milliseconds>] [--uart0 <output file>] ' +
    `[--input <pin>=<high|low>[@<milliseconds>ms]]... ${BUS_USAGE} ${PIN_USAGE} ${LCD_USAGE} ${TM1638_USAGE} ${I2S_USAGE} ${WAVE_USAGE} ${PADAUK_USAGE} ` +
    `${SERIAL_USAGE} ` +
    '[--send <uart>=<text>[@<milliseconds>ms]]... [--send-file <uart>=<file>[@<milliseconds>ms]]... [--flash-file <file>] [--adc <pin|temp|<address>:A<n>>=<volts>V|<celsius>C|<reading>[@<milliseconds>ms]]... ' +
    `${USB_USAGE} ${UART_LINE_USAGE}`);
  process.exit(2);
}

function fail(message) {
  console.error(`run.mjs: ${message}`);
  process.exit(1);
}

function parseArguments(args) {
  const options = {
    image: null, ms: 1000, uart0: null, flashFile: null, inputs: [], buses: [], sends: [], adc: [], pins: [], i2s: [], waves: [],
    loops: [], profile: null, padauk: null, serial: [],
    profileFrom: null, profileWaits: null, usb: usbOptions(), uartLine: uartLineOptions(),
  };
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    if (PROFILE_OPTIONS.has(arg)) {
      const error = parseProfileOption(arg, args[++i], options);
      if (error !== null) {
        usage(error);
      }
    } else if (SERIAL_ANALOG_OPTIONS.has(arg)) {
      parseSerialAnalogOption(arg, args[++i], options);
    } else if (UART_LINE_OPTIONS.has(arg)) {
      // the UARTs' frame formats, breaks and sending times (uart-line.mjs)
      const error = parseUartLineOption(arg, arg === '--uart-timing' ? undefined : args[++i], options);
      if (error !== null) {
        usage(error);
      }
    } else if (USB_OPTIONS.has(arg)) {
      const error = parseUsbOption(arg, arg === '--no-usb-host' ? undefined : args[++i], options, unescape, escaped);
      if (error !== null) {
        usage(error);
      }
    } else if (arg === '--ms' || arg === '--uart0' || arg === '--input' || arg === '--flash-file') {
      const value = args[++i];
      if (value === undefined) {
        usage(`${arg} needs a value.`);
      }

      if (arg === '--ms') {
        options.ms = Number(value);
        if (!Number.isFinite(options.ms) || options.ms <= 0) {
          usage(`--ms must be a positive number of milliseconds, not '${value}'.`);
        }
      } else if (arg === '--input') {
        const match = /^(\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value);
        if (match === null || Number(match[1]) > 29) {
          usage(`--input takes a pin from 0 to 29, a level and maybe a time, e.g. 3=high or 3=high@100ms, ` +
            `not '${value}'.`);
        }

        const at = match[3] === undefined ? null : Number(match[3]);
        options.inputs.push({ pin: Number(match[1]), high: match[2] === 'high', at });
      } else if (arg === '--flash-file') {
        options.flashFile = value;
      } else {
        options.uart0 = value;
      }
    } else if (arg === '--i2c' || arg === '--spi') {
      // a simulated device on a bus (devices/buses.mjs)
      const device = parseBusOption(arg, args[++i] ?? '');
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.buses.push(device);
    } else if (arg === '--serial') {
      // a simulated device on a UART (devices/serial-devices.mjs)
      const device = parseSerialOption(args[++i]);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.serial.push(device);
    } else if (arg === '--pin') {
      // a simulated device on a pin (devices/ws2812-pin.mjs)
      const device = parsePinOption(args[++i], 30);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.pins.push(device);
    } else if (arg === '--lcd') {
      // a character LCD on pins of its own (devices/lcd-pins.mjs)
      const lcd = parseLcdOption(args[++i], (text) => (/^\d+$/.test(text) && Number(text) < 30 ? Number(text) : null));
      if (lcd.error !== undefined) {
        usage(lcd.error);
      }

      options.lcd = lcd;
    } else if (arg === '--tm1638') {
      // a TM1638 LED and key board on three pins (devices/tm1638.mjs)
      const board = parseTm1638Option(args[++i], (text) => (/^\d+$/.test(text) && Number(text) < 30 ? Number(text) : null));
      if (board.error !== undefined) {
        usage(board.error);
      }

      options.tm1638 = board;
    } else if (arg === '--i2s') {
      // an I2S part on three pins (devices/i2s.mjs)
      const device = parseI2sOption(args[++i], 30);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.i2s.push(device);
    } else if (arg === '--padauk') {
      // a Padauk chip in a programmer's socket (devices/padauk-socket.mjs)
      const socket = parsePadaukOption(args[++i], (text) => (/^\d+$/.test(text) && Number(text) <= 29 ? Number(text) : null),
        (text) => (/^(26|27|28|29)$/.test(text) ? Number(text) - 26 : null));
      if (socket.error !== undefined) {
        usage(socket.error);
      }

      options.padauk = socket;
    } else if (arg === '--wave' || arg === '--loop') {
      // a signal driven on pins (devices/pin-waves.mjs)
      const signal = arg === '--wave' ? parseWaveOption(args[++i], 30) : parseLoopOption(args[++i], 30);
      if (signal.error !== undefined) {
        usage(signal.error);
      }

      (arg === '--wave' ? options.waves : options.loops).push(signal);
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

// Writes every block's payload into flash; returns how many blocks there were.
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

    const flags = word(8);
    const address = word(12);
    const size = word(16);
    if (flags & UF2_FLAG_FAMILY_ID && word(28) !== RP2040_FAMILY_ID) {
      fail(`block ${block} is for family 0x${word(28).toString(16)}, not the RP2040 (0x${RP2040_FAMILY_ID.toString(16)}).`);
    }

    if (size > 476 || address < FLASH_START || address + size > FLASH_START + flash.length) {
      fail(`block ${block} writes ${size} bytes at 0x${address.toString(16)}, which is not in flash.`);
    }

    flash.set(data.subarray(at + 32, at + 32 + size), address - FLASH_START);
  }

  return blocks;
}

// CRC-32/MPEG-2 (polynomial 0x04c11db7, not reflected, starting at 0xffffffff, not inverted): the boot ROM's.
function bootRomCrc(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) {
    crc ^= byte << 24;
    for (let bit = 0; bit < 8; bit++) {
      crc = crc & 0x80000000 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
    }
  }

  return crc >>> 0;
}

function milliseconds(nanos) {
  return `[${(nanos / 1e6).toFixed(3).padStart(10)} ms]`;
}

function hex(value) {
  return `0x${(value >>> 0).toString(16).padStart(8, '0')}`;
}

function exceptionName(number) {
  const names = { 2: 'NMI', 3: 'HardFault', 11: 'SVCall', 14: 'PendSV', 15: 'SysTick' };
  return names[number] ?? (number >= 16 ? `IRQ ${number - 16}` : `exception ${number}`);
}

// ---- Serial input, analog inputs and PWM outputs (--send, --adc, UART1's output, PWM measured) -------------------

const SERIAL_ANALOG_OPTIONS = new Set(['--send', '--send-file', '--adc']);
const FUNCTION_PWM = 4; // a GPIO's function select (IO_BANK0 GPIOn_CTRL) when its PWM slice drives it
const ADC_REFERENCE = 3.3; // the Pico's: ADC_VREF is its 3.3 V supply
const ADC_TEMPERATURE = 4; // the ADC input of the temperature sensor: 0.706 V at 27 C, 1.721 mV less per degree

// Parses one --send or --adc into options.sends or options.adc.
function parseSerialAnalogOption(arg, value, options) {
  if (value === undefined) {
    usage(`${arg} needs a value.`);
  }

  if (arg === '--send') {
    const match = /^([01])=(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
    if (match === null) {
      usage(`--send takes a UART (0 or 1), text and maybe a time, e.g. "0=led on\\r" or "1=hello\\n@100ms", ` +
        `not '${value}'.`);
    }

    options.sends.push({ port: Number(match[1]), bytes: unescape(match[2]), at: timeOf(match[3]) });
    return;
  }

  if (arg === '--send-file') {
    const match = /^([01])=(.+?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
    if (match === null) {
      usage(`--send-file takes a UART (0 or 1), a file and maybe a time, e.g. "0=upload.bin@100ms", not '${value}'.`);
    }

    let bytes;
    try {
      bytes = [...readFileSync(match[2])];
    } catch (e) {
      usage(`--send-file: cannot read '${match[2]}': ${e.message}`);
    }

    options.sends.push({ port: Number(match[1]), bytes, at: timeOf(match[3]), label: `${bytes.length} bytes of ${match[2]}` });
    return;
  }

  // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options
  const device = parseDeviceAnalog(value);
  if (device !== null) {
    if (device.error !== undefined) {
      usage(device.error);
    }

    options.buses.push(device);
    return;
  }

  const match = /^(26|27|28|29|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value);
  if (match === null || (match[1] === 'temp') !== (match[3] === 'C')) {
    usage(`--adc takes an analog pin (26 to 29) and volts or a reading (0 to 4095), or temp and degrees Celsius, and ` +
      `maybe a time, e.g. 26=1.65V, 27=2048, temp=30C or 26=0.5V@100ms, not '${value}'.`);
  }

  const number = Number(match[2]);
  const volts = match[1] === 'temp' ? 0.706 - (number - 27) * 0.001721 : match[3] === 'V' ? number : null;
  const reading = volts === null ? number : Math.round((volts / ADC_REFERENCE) * 4096);
  if (!Number.isInteger(reading) || reading < 0 || reading > 4096) {
    usage(`--adc: '${value}' is outside what the ADC reads: 0 to 3.3 V, 0 to 4095.`);
  }

  const shown = volts ?? (reading * ADC_REFERENCE) / 4096;
  options.adc.push({
    input: match[1] === 'temp' ? ADC_TEMPERATURE : Number(match[1]) - 26,
    what: match[1] === 'temp' ? `temperature ${number} C` : `GPIO${match[1]} ${shown.toFixed(3)} V`,
    reading: Math.min(reading, 4095),
    at: timeOf(match[4]),
  });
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

// The bytes as --send takes them: printable ASCII as it is, the rest escaped.
function escaped(bytes) {
  const named = { 0x0d: '\\r', 0x0a: '\\n', 0x09: '\\t', 0x5c: '\\\\' };
  return bytes.map((byte) => named[byte] ??
    (byte >= 0x20 && byte < 0x7f ? String.fromCharCode(byte) : `\\x${byte.toString(16).padStart(2, '0')}`)).join('');
}

// UART1's output, as UART0's; the sends, byte after byte at the port's speed; the analog inputs' voltages.
function startSerialAnalog(options) {
  let uart1Line = [];
  mcu.uart[1].onByte = (value) => {
    if (value === 0x0a) {
      console.log(`${milliseconds(clock.nanos)} UART1: ${Buffer.from(uart1Line).toString('latin1').replace(/\r$/, '')}`);
      uart1Line = [];
    } else {
      uart1Line.push(value);
    }
  };
  mcu.uart[1].onBaudRateChange = (baud) => console.log(`${milliseconds(clock.nanos)} UART1 baud ${baud}`);

  for (const port of [0, 1]) {
    const queue = options.sends.filter((send) => send.port === port);
    if (queue.length === 0) {
      continue;
    }

    // one send after the other, in the order given, each from its time (or once the one before is done)
    const uart = mcu.uart[port];
    let send = null;
    let next = 0;
    const alarm = clock.createAlarm(() => {
      if (send === null) {
        send = queue.shift();
        next = 0;
        console.log(`${milliseconds(clock.nanos)} input: UART${port} ${send.label ?? `"${escaped(send.bytes)}"`}`);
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
    });
    alarm.schedule((queue[0].at ?? 0) * 1e6);
  }

  // the temperature sensor reads 27 C unless an --adc says otherwise (rp2040js starts every input at 0 V)
  mcu.adc.channelValues[ADC_TEMPERATURE] = Math.round((0.706 / ADC_REFERENCE) * 4096);
  for (const { input, what, reading, at } of options.adc) {
    if (at === null) {
      mcu.adc.channelValues[input] = reading;
    } else {
      clock.createAlarm(() => {
        console.log(`${milliseconds(clock.nanos)} input: ${what} (${reading})`);
        mcu.adc.channelValues[input] = reading;
      }).schedule(at * 1e6);
    }
  }
}

// ---- The stand-in boot ROM's flash functions -------------------------------------------------------------------

// The functions, by their ROM codes, in the order of their bkpts (ROM_BKPT + their index).
const ROM_FUNCTIONS = ['IF', 'EX', 'RE', 'RP', 'FC', 'CX', 'UB'];
const ROM_FUNCTION_TABLE = 0x100;
const ROM_DATA_TABLE = 0x140;
const ROM_LOOKUP = 0x200;
const ROM_CODE = 0x300;
const ROM_BKPT = 0xc0;
const SECTOR = 4096;
const PAGE = 256;
const ERASE_NANOS = 30e6;
const PROGRAM_NANOS = 0.5e6;

// The ROM's start as the real one has it (datasheet 2.8.3): 'M', 'u', its version at 0x10; the 16-bit pointers to its
// function table, its data table (empty here) and rom_table_lookup (with the Thumb bit) at 0x14, 0x16 and 0x18; the
// function table's (code, function) pairs ending with a 0; each function a bkpt and a bx lr.
function installRom() {
  const rom = new Uint8Array(mcu.bootrom.buffer, mcu.bootrom.byteOffset, mcu.bootrom.byteLength);
  const half = (at, value) => {
    rom[at] = value & 0xff;
    rom[at + 1] = (value >> 8) & 0xff;
  };
  rom.set([0x4d, 0x75, 0x01], 0x10);
  half(0x14, ROM_FUNCTION_TABLE);
  half(0x16, ROM_DATA_TABLE);
  half(0x18, ROM_LOOKUP | 1);
  ROM_FUNCTIONS.forEach((code, i) => {
    half(ROM_FUNCTION_TABLE + 4 * i, code.charCodeAt(0) | (code.charCodeAt(1) << 8));
    half(ROM_FUNCTION_TABLE + 4 * i + 2, (ROM_CODE + 4 * i) | 1);
    half(ROM_CODE + 4 * i, 0xbe00 | (ROM_BKPT + i));
    half(ROM_CODE + 4 * i + 2, 0x4770);
  });
  half(ROM_FUNCTION_TABLE + 4 * ROM_FUNCTIONS.length, 0);
  // rom_table_lookup(table, code): ldrh r2,[r0]; cmp r2,#0; beq none; cmp r2,r1; beq found; adds r0,#4; b loop;
  // found: ldrh r0,[r0,#2]; bx lr; none: movs r0,#0; bx lr
  [0x8802, 0x2a00, 0xd005, 0x428a, 0xd001, 0x3004, 0xe7f8, 0x8840, 0x4770, 0x2000, 0x4770]
    .forEach((op, i) => half(ROM_LOOKUP + 2 * i, op));
}

// reset_usb_boot ('UB') was called: its arguments (the activity LED's pins, the interfaces left out), and the run stops.
let bootsel = null;

// XIP is off from connect_internal_flash or flash_exit_xip until flash_flush_cache or flash_enter_cmd_xip (the
// boot2 run after them, from RAM, sets up the fast mode again).
let xipOff = false;

// Runs the stand-in ROM function with that index on the core's registers; null, or why the run stops.
function romFunction(index) {
  const [r0, r1, r2] = [core.registers[0] >>> 0, core.registers[1] >>> 0, core.registers[2] >>> 0];
  switch (ROM_FUNCTIONS[index]) {
    case 'IF':
    case 'EX':
      xipOff = true;
      return null;
    case 'FC':
    case 'CX':
      xipOff = false;
      return null;
    case 'UB':
      bootsel = { pins: r0, interfaces: r1 };
      console.log(`${milliseconds(clock.nanos)} reboot: reset_usb_boot(${hex(r0)}, ${hex(r1)}): the chip restarts in ` +
        'BOOTSEL mode, as the drive RPI-RP2');
      return null;
    case 'RE':
      if (r0 % SECTOR !== 0 || r1 % SECTOR !== 0 || r0 + r1 > mcu.flash.length) {
        return `flash_range_erase(0x${r0.toString(16)}, ${r1}) was given an offset or count that is not a multiple of ` +
          `4096 bytes in the flash`;
      }

      mcu.flash.fill(0xff, r0, r0 + r1);
      console.log(`${milliseconds(clock.nanos)} flash: erased ${r1} bytes at ${hex(FLASH_START + r0)}`);
      clock.tick((r1 / SECTOR) * ERASE_NANOS);
      return null;
    case 'RP':
      if (r0 % PAGE !== 0 || r2 % PAGE !== 0 || r0 + r2 > mcu.flash.length) {
        return `flash_range_program(0x${r0.toString(16)}, ${r2}) was given an offset or count that is not a multiple ` +
          `of 256 bytes in the flash`;
      }

      if (r1 >= FLASH_START && r1 < 0x20000000) {
        return `flash_range_program was given bytes in flash (0x${r1.toString(16)}), which cannot be read with XIP off`;
      }

      for (let i = 0; i < r2; i++) {
        mcu.flash[r0 + i] &= mcu.readUint8(r1 + i);
      }

      console.log(`${milliseconds(clock.nanos)} flash: programmed ${r2} bytes at ${hex(FLASH_START + r0)}`);
      clock.tick((r2 / PAGE) * PROGRAM_NANOS);
      return null;
    default:
      return null;
  }
}

// What each PWM output did last: its last rising and falling edges, the last line printed, and the alarm that says it
// is steady when no edge comes.
const pwmOutputs = new Map();

// Called for every change of a GPIO's level: true when the pin is a PWM output, whose edges are measured rather than
// printed. A whole period (rising edge to rising edge, high until the falling edge between) is printed when it
// differs from the one before; no edge for 2.5 of the slice's periods is printed as steady low or high.
function pwmEdge(index, state) {
  const pin = mcu.gpio[index];
  let output = pwmOutputs.get(index);
  if (pin.functionSelect !== FUNCTION_PWM) {
    output?.steady.cancel();
    pwmOutputs.delete(index);
    return false;
  }

  const print = (text) => {
    if (text !== output.printed) {
      console.log(`${milliseconds(clock.nanos)} GPIO${index} PWM ${text}`);
      output.printed = text;
    }
  };
  if (output === undefined) {
    output = { rise: null, fall: null, printed: null };
    output.steady = clock.createAlarm(() => {
      print(`steady ${pin.outputValue ? 'high' : 'low'}`);
      output.rise = null; // the next period starts with the next rising edge
      output.fall = null;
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

  // the slice's period: its counter's wraps, through its divider
  const slice = mcu.pwm.channels[(index >> 1) & 7];
  output.steady.schedule((2.5 * (slice.timer.top + 1) * slice.timer.prescaler * 1e9) / mcu.clkSys);
  return true;
}

const options = parseArguments(process.argv.slice(2));
const mcu = new RP2040();
// errors only (the peripherals rp2040js does not model warn on every access); an error stops the run
mcu.logger = new ConsoleLogger(LogLevel.Error, true);
if (options.flashFile !== null && existsSync(options.flashFile)) {
  mcu.flash.set(readFileSync(options.flashFile).subarray(0, mcu.flash.length));
}

const blocks = loadUf2(options.image, mcu.flash);
// the PIOs, run in simulated time (pio.mjs)
const pio = createPio(mcu);

const boot2 = mcu.flash.subarray(0, BOOT2_SIZE);
const expected = new DataView(boot2.buffer, boot2.byteOffset + 252, 4).getUint32(0, true);
const actual = bootRomCrc(boot2.subarray(0, 252));
if (actual !== expected) {
  fail(`the boot ROM would not start this image: the CRC of boot2 (the first 252 bytes of flash) is ` +
    `0x${actual.toString(16)}, but bytes 252-255 say 0x${expected.toString(16)}.`);
}

console.log(`booting ${options.image} (${blocks} UF2 blocks), running ${options.ms} ms of simulated time`);

const { clock, core } = mcu;

// rp2040js starts a handler at its vector's address with bit 0 still set, which the core drops (Armv6-M Architecture
// Reference Manual, ExceptionTaken: the bit is the Thumb state); a jump table there, whose base is the PC, read a byte off
const exceptionEntry = core.exceptionEntry.bind(core);
core.exceptionEntry = (number) => {
  exceptionEntry(number);
  core.PC &= ~1;
};
// the devices on pins (--pin): each takes its pin's highs and lows, which are not printed
const pinDevices = new Map(options.pins.map(({ pin, device }) =>
  [pin, new Ws2812PinChain(device, pin, clock, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`))]));
if (options.lcd !== undefined) {
  // a character LCD's pins (--lcd): their edges are the display's, not printed
  const lcd = new LcdOnPins(options.lcd, clock, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));
  lcd.parts.forEach((part) => pinDevices.set(part.pin, part));
}

// the pins an --input drives (from its time on): the others follow their pad's pull, as the chip's pads do (a pin with
// a pull-up and nothing attached reads high, with a pull-down or none low; rp2040js leaves an undriven input low)
const driven = new Set();
// the I2S parts (--i2s): each takes its pins' highs and lows, which are not printed; a microphone drives its data pin
const i2sDevices = options.i2s.map((option) => createI2sDevice(option, clock,
  (text) => console.log(`${milliseconds(clock.nanos)} ${text}`), (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  }));
const i2sPins = new Map();
options.i2s.forEach((option, n) => option.pins.forEach((pin) => i2sPins.set(pin, [...(i2sPins.get(pin) ?? []), i2sDevices[n]])));
// a TM1638 board (--tm1638): its three pins' states are the board's, not printed; it drives DIO's level from outside
const tm1638 = options.tm1638 === undefined ? null : new Tm1638OnPins(options.tm1638, clock,
  (text) => console.log(`${milliseconds(clock.nanos)} ${text}`), (high) => {
    driven.add(options.tm1638.pins[2]);
    mcu.gpio[options.tm1638.pins[2]].setInputValue(high);
  });
const TM1638_STATES = {
  [GPIOPinState.Low]: 'low', [GPIOPinState.High]: 'high', [GPIOPinState.InputPullUp]: 'pull-up',
  [GPIOPinState.Input]: 'input', [GPIOPinState.InputPullDown]: 'pull-down', [GPIOPinState.InputBusKeeper]: 'input',
};
const quiet = new Set(quietPins(options.buses)); // (chip selects that would drown the rest)
mcu.gpio.forEach((pin, index) => {
  pin.addListener((state) => {
    if (tm1638 !== null && options.tm1638.pins.includes(index)) {
      tm1638.pin(index, TM1638_STATES[state] ?? 'input');
      return; // a TM1638 board's pin: its states are the board's
    }

    if (!driven.has(index) && (state === GPIOPinState.Input || state === GPIOPinState.InputPullUp
      || state === GPIOPinState.InputPullDown)) {
      pin.setInputValue(state === GPIOPinState.InputPullUp);
    }

    if (pwmEdge(index, state)) {
      return; // a PWM output: measured below, not printed edge by edge
    }

    if (i2sPins.has(index) && (state === GPIOPinState.High || state === GPIOPinState.Low)) {
      i2sPins.get(index).forEach((device) => device.level(index, state === GPIOPinState.High));
      return; // an I2S part's pin: its edges are the part's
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
let uartLine = [];
mcu.uart[0].onByte = (value) => {
  uartBytes.push(value);
  if (value === 0x0a) {
    const text = Buffer.from(uartLine).toString('latin1').replace(/\r$/, '');
    console.log(`${milliseconds(clock.nanos)} UART0: ${text}`);
    uartLine = [];
  } else {
    uartLine.push(value);
  }
};
mcu.uart[0].onBaudRateChange = (baud) => console.log(`${milliseconds(clock.nanos)} UART0 baud ${baud}`);

// the USB host on the USB controller (usb-host.mjs): a program whose console is the USB port meets it once its pull-up is
// on; any other never does
const usbHost = new UsbHost({
  usb: mcu.usbCtrl,
  dpram: mcu.usbDPRAMView,
  now: () => clock.nanos,
  alarm: (callback) => clock.createAlarm(callback),
  deliver: (endpoint, bytes) => mcu.usbCtrl.endpointReadDone(endpoint, Uint8Array.from(bytes)),
  print: (text) => console.log(`${milliseconds(clock.nanos)} ${text}`),
}, options.usb);

// a Padauk chip in a programmer's socket (--padauk): the pins it drives are driven as an --input drives them; its
// supplies' measurements on an ADS1115 go to the device with the bus options
const padauk = options.padauk === null ? null : attachPadaukRp2(mcu, options.padauk, GPIOPinState, clock, (pin, high) => {
  driven.add(pin);
  mcu.gpio[pin].setInputValue(high);
}, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));

// the simulated devices on the I2C and SPI buses (--i2c, --spi), and what the buses do
const finishBuses = attachBuses(mcu, padauk === null ? options.buses : [...options.buses, ...padauk.sources],
  (text) => console.log(`${milliseconds(clock.nanos)} ${text}`), (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  });

// the levels from the start, then the changes at their times, as alarms of the simulated clock: a core asleep until
// one of them wakes up for it, as the chip would
for (const { pin, high, at } of options.inputs) {
  if (at === null) {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  } else {
    clock.createAlarm(() => {
      console.log(`${milliseconds(clock.nanos)} input: GPIO${pin} ${high ? 'high' : 'low'}`);
      driven.add(pin);
      mcu.gpio[pin].setInputValue(high);
    }).schedule(at * 1e6);
  }
}

startSerialAnalog(options);
attachUartLine(mcu.uart, clock, options.uartLine, (nanos, text) => console.log(`${milliseconds(nanos)} ${text}`));
startSerialDevices(options.serial, mcu, clock, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`), {
  // a device's own pin (the HC-12's SET): low when driven low; let go, the module's pull-up holds it high
  low: (pin) => mcu.gpio[pin].value === GPIOPinState.Low,
  watch: (pin, changed) => mcu.gpio[pin].addListener((state, previous) => {
    if ((state === GPIOPinState.Low) !== (previous === GPIOPinState.Low)) {
      changed(state === GPIOPinState.Low);
    }
  }),
});

// the waves and loops on pins (--wave, --loop): their pins driven as an --input drives them, their edges not printed
startWaves({ now: () => clock.nanos, alarm: (callback) => clock.createAlarm(callback) }, options.waves, options.loops,
  (pin, high) => {
    driven.add(pin);
    mcu.gpio[pin].setInputValue(high);
  }, (pin) => mcu.gpio[pin].value === GPIOPinState.High, (text) => console.log(`${milliseconds(clock.nanos)} ${text}`));

// the boot ROM's part: boot2 copied to the top of RAM and run from there, as if called with lr = 0
mcu.sram.set(boot2, BOOT2_RAM_ADDRESS - 0x20000000);
core.SP = ROM_STACK_TOP;
core.LR = 0;
core.PC = BOOT2_RAM_ADDRESS;

installRom();

let breakpoint = null;
let romFailure = null;
mcu.onBreak = (code) => {
  // a stand-in ROM function's bkpt (the core is past it, at its bx lr), or the program's own
  const at = (core.PC - 2) >>> 0;
  if (at >= ROM_CODE && at < ROM_CODE + 4 * ROM_FUNCTIONS.length && code === ROM_BKPT + (at - ROM_CODE) / 4) {
    romFailure = romFunction(code - ROM_BKPT);
    return;
  }

  breakpoint = code;
};

// --profile: the cycles of each instruction (profile.mjs)
const profile = options.profile === null ? null : createProfile(options.profileFrom, options.profileWaits ?? []);

const end = options.ms * 1e6;
let reason = `${options.ms} ms of simulated time have passed`;
let exitCode = 0;
const cycleNanos = 1e9 / mcu.clkSys;
while (clock.nanos < end) {
  if (core.waiting && pio.busy()) {
    // asleep while a PIO has bits to send: its cycles until the next alarm (or the end), or until it rests
    const until = Math.min(clock.nextAlarm === null ? end : clock.nanos + clock.nanosToNextAlarm, end);
    do {
      pio.cycle();
      clock.tick(cycleNanos);
    } while (clock.nanos < until && core.waiting && pio.busy());
  } else if (core.waiting) {
    if (clock.nextAlarm === null || onlySignals(clock)) {
      if (core.IPSR === 0) {
        reason = 'the program has finished: the core sleeps and nothing is scheduled to wake it';
      } else {
        reason = `the program is stuck in the ${exceptionName(core.IPSR)} handler: the core sleeps there and ` +
          'nothing is scheduled to wake it';
        exitCode = 3;
      }

      break;
    }

    const nanos = Math.min(clock.nanosToNextAlarm, end - clock.nanos);
    profile?.slept(nanos);
    clock.tick(nanos);
  } else {
    const pc = core.PC;
    try {
      const nanos = clock.nanos;
      const entered = profile === null ? 0 : core.SP;
      const cycles = core.executeInstruction();
      profile?.executed(pc, cycles, core.SP, nanos, entered);
      if (pio.busy()) {
        // a PIO with bits to send: cycle by cycle, so each edge has its cycle's time
        for (let cycle = 0; cycle < cycles; cycle++) {
          pio.cycle();
          clock.tick(cycleNanos);
        }
      } else {
        clock.tick((cycles * 1e9) / mcu.clkSys);
      }
    } catch (e) {
      reason = `the simulator stopped at pc ${hex(pc)}: ${e.message}`;
      exitCode = 3;
      break;
    }

    if (breakpoint !== null) {
      // the runtime stops this way on a division by zero
      reason = `the program hit a breakpoint (bkpt #${breakpoint}) at pc ${hex(pc)}, e.g. a division by zero`;
      exitCode = 3;
      break;
    }

    if (romFailure !== null) {
      reason = `the program called the ROM wrongly (from ${hex(core.LR & ~1)}): ${romFailure}`;
      exitCode = 3;
      break;
    }

    if (bootsel !== null) {
      reason = 'the program rebooted the chip into BOOTSEL (the boot ROM\'s reset_usb_boot), as the 1200-baud touch asks';
      break;
    }

    if (xipOff && core.PC >= FLASH_START && core.PC < 0x20000000) {
      reason = `the program ran code in flash (pc ${hex(core.PC)}, after ${hex(pc)}) while XIP was off: the code that ` +
        'writes flash must run from RAM, with interrupts off';
      exitCode = 3;
      break;
    }
  }
}

// what the USB controller had already sent when the run stopped (the model hands an IN packet to the host 10
// microseconds after the program makes it AVAILABLE), for a program whose USB port is attached
if (usbHost.attached) {
  const settled = clock.nanos + 100e3;
  while (clock.nextAlarm !== null && clock.nanos + clock.nanosToNextAlarm <= settled) {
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

// what the devices have not printed yet (an LCD that has not settled, a frame of LEDs)
finishBuses();
pinDevices.forEach((device) => device.finish());
tm1638?.finish();
i2sDevices.forEach((device) => device.finish());
padauk?.socket.finish();

if (uartLine.length > 0) {
  console.log(`${milliseconds(clock.nanos)} UART0: ${Buffer.from(uartLine).toString('latin1')} (no line ending)`);
}

if (options.flashFile !== null) {
  writeFileSync(options.flashFile, mcu.flash);
}

if (options.uart0 !== null) {
  writeFileSync(options.uart0, Buffer.from(uartBytes));
}

profile?.write(options.profile, clock.nanos);

console.log(`${milliseconds(clock.nanos)} stopped: ${reason}`);
process.exitCode = exitCode;
