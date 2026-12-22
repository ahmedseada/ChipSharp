// Runs an Arduino Uno (ATmega328P at 16 MHz) .hex image in the avr8js simulator (the one Wokwi is built on) and prints
// what the program does: every change of a pin, named as on the Uno's headers (D0-D13, A0-A5), every line written to
// USART0 (the Uno's serial port, D0 and D1), the PWM outputs, as measured, and what the I2C and SPI buses do with the
// simulated devices on them, each with the simulated time it happened at. An Arduino Nano's runs the same: its chip and
// clock are the Uno's, its pins the same, with two more analog inputs (A6 and A7, below). So do the ATmega328P on its
// own's (atmega328p-bare-16mhz, and atmega328p-bare with --clock 8000000).
//
// One-time setup (needs Node.js 18 or later):
//
//     cd tools/avr-sim
//     npm ci
//
// Usage:
//
//     node tools/avr-sim/run.mjs <image.hex> [--ms <simulated milliseconds, default 1000>]
//                                            [--usart0 <file to write USART0's bytes to>]
//                                            [--input <pin>=<high|low>[@<simulated milliseconds>ms]]...
//                                            [--send <text>[@<simulated milliseconds>ms]]...
//                                            [--send-file <file>[@<simulated milliseconds>ms]]...
//                                            [--eeprom-file <file to keep the EEPROM in>]
//                                            [--adc <A0-A7|temp>=<volts>V|<reading>|<celsius>C[@<...>ms]]...
//                                            [--i2c 0:<address>=<device>]... [--spi 0=<device>[@<pin>]]...
//                                            [--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]...
//                                            [--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]
//                                            [--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]
//                                            [--serial 0=<device>[@<option>]]
//                                            [--profile <file> [--profile-from <address>] [--profile-waits <file>]]
//                                            [--clock <hertz, default 16000000>]
//                                            [--chip atmega32u4 [its USB options, at the end]]
//
// --clock runs the ATmega328P at another clock than the Uno's 16 MHz: 8000000 for atmega328p-bare, the chip on its own
// at 8 MHz from its internal oscillator (targets/board/atmega328p-bare.json), whose runtime sets the clock prescaler to
// 1 at start-up. The same model, timed by the clock given: avr8js's timers, USART, TWI and SPI count its cycles, and
// the times printed are its. The chip starts at that clock (not a new chip's 1 MHz: the prescaler's write changes
// nothing here), and with no error of its own, as an RC oscillator has.
//
// --profile writes where the cycles went to a file when the run stops (tools/rp2040-sim/profile.mjs says how): the
// cycles of each instruction address (in bytes) from the first time the program reaches --profile-from's address (in
// bytes, as the .elf has it), those of the waits --profile-waits lists apart, for the tests' measurements.
//
// --input drives a pin from outside, as a button or another chip would, e.g. --input D2=high, or --input A0=low@100ms
// (the pin changes then, as a button pressed after 100 ms, and the change is printed). Give a pin several times to
// change it several times. A pin no --input drives reads high when the program turns its pull-up on, else low.
//
// --send sends text to USART0's receiver (RX, D0), as the Arduino IDE's serial monitor would, e.g. --send "on\n@100ms":
// from that time (or the start), byte after byte at the port's speed (10 bits a byte, 8N1), its UTF-8 bytes; \r, \n,
// \t, \\ and \xHH stand for those bytes. Sends follow each other. A byte that arrives while the receiver is off is
// lost, as on the chip. --send-file sends the bytes of a file the same way: binary, as the live loader's frames are
// (chipsharp run --live's upload), which a command line could not hold.
//
// A serial port's line control (Uart's frame formats, breaks, WaitSent, the driver-enable pin), as in rp2040-sim
// (tools/rp2040-sim/uart-line.mjs): a frame format other than 8N1 is printed when the program sets one ("USART0 format
// 8E1"); avr8js times each byte by its format's bits (start, data, parity, stop), and --uart-timing prints each run of
// bytes once its last stop bit has gone ("USART0 sent 8 bytes: 01 03 ..., the last stop bit at 5.120 ms"), so a
// driver-enable pin's fall (its pin line) can be set against it. A break the program sends is D1's own lines (the
// transmitter off, the pin low, then high: "D1 low", "D1 high"); --break [@<ms>ms] puts one in the receiver: a 0 with
// FE set (no stop bit), FE cleared when UDR is read. avr8js has no parity or stop bits on the way in.
//
// The EEPROM (1 KB, avr8js's, erase and write 1.8 ms each) starts erased, or with what --eeprom-file holds (when the file is
// there), and goes into it after the run: a second run with the same file starts with what the first left there (a
// program the live loader stored), as a board does after a reset.
//
// --adc sets the voltage an analog input reads (A0-A5, 0 to 5 V against AVcc: 2.5V reads 512 of 1023; or 512, a
// reading), or the chip's temperature (temp=30C; 25 C unless given, which reads 352 against the 1.1 V reference, 1.28
// more a degree, as the runtime's formula has it), from the start or from a time on, e.g. --adc A0=2.5V@100ms. A6 and A7
// are the ADC's inputs 6 and 7 (ADC6, ADC7), which the 32-pin TQFP of the Nano brings out and the Uno's DIP does not:
// analog inputs only, in no port, so no --input drives them and no pin change of theirs is printed.
//
// --i2c and --spi put the Pico simulator's devices (tools/rp2040-sim/devices: catalog.mjs lists them) on the Uno's
// buses, I2C0 (the TWI, A4 and A5) and SPI0 (D13, D11, D12): --i2c 0:0x27=lcd1602 a 16x2 LCD on a PCF8574 backpack at
// 0x27, --i2c 0:0x68=ds1307 a DS1307 real-time clock (ds1307@2026-11-27T18:00:00 from a date, ds1307@halted a new one),
// --i2c 0:0x68=mpu6050, 0:0x76=bmp280, 0:0x50=stuck (holds the clock low), 0:0x36=as5600@1024 an AS5600 angle sensor
// (its magnet at a raw angle, or @none, @weak, @strong), --spi 0=74hc595@D10 a 74HC595 shift register with its latch on
// D10 (or 10: a pin by its name or number), --spi 0=loopback RX wired to TX (@<pin>: only while that pin is low),
// --spi 0=w25q32@D10=flash.bin a W25Q32 flash with its chip select on D10, its bytes from the file and back to it at
// the end (w25q16 to w25q128; the file is optional), --spi 0=ws2812 a chain of WS2812B LEDs on D11 (sk6812rgbw: RGBW
// ones), which prints each frame's colours and says when the bus's clock makes pulses outside the datasheet's times,
// --spi 0=23lc1024@D10 a memory chip (spi-memory.mjs lists them), --i2c 0:0x50=mb85rc256 an I2C FRAM.
// An I2C address without a device does not answer.
//
// --pin puts a chain of LEDs on a pin a program times itself (ChipSharp.Hardware's Bitstream, the runtime's loop counted
// in cycles: ChipSharp.Components' Ws2812Pin), tools/rp2040-sim/devices/ws2812-pin.mjs: --pin D6=ws2812 (or 6=ws2812) a
// chain of WS2812B LEDs held to the WS2812B-V5's and the SK6812's tables, ws2812-classic to the earlier WS2812B's,
// sk6812rgbw RGBW ones. It watches the pin's edges at the simulated cycle they happen at, prints each frame's colours,
// the bits' highs and lows, and says when one is outside a table; the pin's own changes are not printed then.
//
// --lcd puts a character LCD (an HD44780) on pins of its own, with no backpack: --lcd D12,D11,D5,D4,D3,D2=lcd1602 has
// RS on D12, E on D11 and D4 to D7 on D5 to D2, RW on GND (a seventh pin lights the backlight; lcd2004: 20x4). It prints
// what it shows, and any pulse of E shorter than the datasheet's times (tools/rp2040-sim/devices/lcd-pins.mjs).
//
// --tm1638 puts a TM1638 LED and key board on three pins, as in tools/rp2040-sim (devices/tm1638.mjs): --tm1638 D2,D3,D4
// has STB on D2, CLK on D3 and DIO on D4, and =0,1@500ms,0@600ms presses S1 from 500 ms to 600 ms. It prints its digits,
// LEDs and brightness, and each key read that finds a key; the three pins' changes are not printed.
//
// --serial puts one of the Pico simulator's serial devices (tools/rp2040-sim/devices/serial-devices.mjs lists them) on
// USART0's two wires, D1 (TX) and D0 (RX): --serial 0=espat an ESP-AT Wi-Fi modem whose connections are the PC's own
// sockets (espat.mjs has its options), --serial 0=dfplayer@boot a DFPlayer Mini. Each byte takes its time at the port's
// speed, both ways. The Uno has the one port, so the device gets the console's text too, as it does on the board, and
// what the program sends it is printed as USART0's lines. A byte that comes before the program has read the one before
// it is lost (the chip holds two).
//
// The ATmega328P has the Uno's 32 KB of flash, 2 KB of RAM (data addresses 0x100-0x8ff), ports B, C and D, the
// timers 0, 1 and 2, USART0, the TWI (I2C), the SPI controller and the ADC. The image is loaded at address 0 (no
// bootloader) and the CPU starts there, at the reset vector, as after a reset with the fuses Wokwi uses.
//
// The run stops after the simulated time, or earlier:
//  - when the program has finished: it runs SLEEP with interrupts off (cli; sleep), so that nothing can wake the CPU
//    (ChipSharp's AVR runtime ends a program this way);
//  - when the program runs BREAK (the runtime's stop for a fatal error, such as a division by zero);
//  - when the CPU runs into flash the image does not fill (e.g. a jump to a wrong address).
//
// Output lines:
//
//     [    0.123 ms] D13 high                   a pin changed: low or high when driven, else input or input pull-up
//                                                (pins without an Uno header: PB6, PB7, PC6)
//     [    0.200 ms] USART0 baud 115200          the program set USART0's speed (from UBRR0 and U2X0)
//     [    1.234 ms] USART0: Hello               a line written to USART0 (without its line ending)
//     [  100.000 ms] input: D2 high              an --input with a time changed the pin from outside
//     [  100.000 ms] input: USART0 "on\n"        a --send starts sending
//     [  100.000 ms] input: A0 2.500 V (512)      an --adc with a time changed an analog input
//     [   12.000 ms] D9 PWM 50.00 Hz, duty 7.50% (1500.00 us high)
//                                                a PWM output (its timer's compare output on), measured from its edges
//                                                (rising to rising, rising to falling): printed when a period differs
//                                                from the one before, instead of every edge
//     [   15.000 ms] D9 PWM steady low           a PWM output with no edge for 2.5 periods
//     [    2.000 ms] I2C0 0x68 write 00, read 30 a transfer on the I2C bus (catalog.mjs lists the lines)
//     [    3.000 ms] SPI0 mode 0, 1000000 Hz     the SPI bus's mode and clock, when a transfer first uses them
//     [    3.000 ms] SPI0 74HC595 Q3 high        an output of a device on the SPI bus changed
//     [    3.300 ms] SPI0 WS2812 ff0000 0000ff   the LEDs' colours after a frame (ws2812.mjs lists its lines)
//     [    0.700 ms] WS2812 D6 bits: 0 is 313/938 ns, 1 is 625/625 ns   a --pin chain's bits, then its colours,
//     [    0.700 ms] WS2812 D6 ff0000 000005       as ws2812-pin.mjs lists its lines
//     [   58.230 ms] LCD 0x27: |count 12        |  a row of an LCD, when what it shows changes and settles
//     [ 1000.000 ms] stopped: <why>              the last line
//
// Exit code: 0 when the program ran (to its end or for the whole time), 1 when the image is not valid, 2 for wrong
// arguments, 3 when the program went wrong: it hit BREAK, or ran into flash the image does not fill.
//
// --chip atmega32u4 runs an ATmega32U4's image instead, a Pro Micro's (5 V, 16 MHz), as `chipsharp build -t promicro`
// writes it. Not yet tried against a real board: the chip is modelled from its datasheet (ATmega16U4/32U4,
// Atmel-7766J 04/2016) on avr8js's peripherals:
//
//   memory      32 KB of flash, 2.5 KB of SRAM (data addresses 0x100-0xaff), 1 KB of EEPROM
//   pins        ports B, C, D, E and F, named by the Leonardo's (and the Pro Micro's) numbers: D0 PD2, D1 PD3, D2 PD1,
//               D3 PD0, D4 PD4, D5 PC6, D6 PD7, D7 PE6, D8-D11 PB4-PB7, D12 PD6, D13 PC7, D14 PB3, D15 PB1, D16 PB2,
//               D17 PB0 (the RX LED, lit when low), A0-A3 PF7-PF4, A4 PF1, A5 PF0, D30 PD5 (the TX LED); --input
//               takes these names; INT0-INT3 on PD0-PD3, INT6 on PE6, PCINT0 on port B
//   USART1      on D1 (TX) and D0 (RX): its lines print as "USART1: ...", --send sends to it, --usart1 (or --usart0)
//               keeps its bytes
//   timers      0, 1 and 3 (avr8js's 8- and 16-bit timers on this chip's addresses and vectors); not timer 4
//   the TWI, SPI and the ADC on this chip's vectors; the ADC's MUX5 is ADCSRB's bit 5 here (avr8js reads the
//               ATmega2560's bit 3), so the input is found here: --adc takes A0-A5 and D4, D6, D8, D9, D10, D12
//               (ADC8-ADC13)
//   the watchdog (avr8js's) and the clock prescaler; a watchdog reset stops the run, printing the bootloader's key
//               at 0x0800 and at RAMEND - 1 (0x0afe), as Caterina would read it
//   the USB device controller and a USB host (tools/avr-sim/usb32u4.mjs says what it models and leaves out): the host
//               enumerates the device, opens its CDC serial port (115200 baud, DTR on) and prints what the console
//               writes; options:
//
//     [--usb-send <text>[@<ms>ms]]...      text typed into the USB console (as --send's: \r, \n, \t, \\, \xHH)
//     [--usb-file <file>]                  the console's bytes, read from its bulk IN endpoint
//     [--usb-open <ms>]                    the port opened at that time, not once the device is configured
//     [--usb-port <baud>:<on|off>@<ms>ms]  SET_LINE_CODING and SET_CONTROL_LINE_STATE (DTR and RTS) at a time
//     [--usb-touch <ms>]                   the 1200-baud touch at a time: the port at 1200 baud with DTR on, then off
//     [--bootloader lufa]                  0xDCFB at FLASHEND - 1 (a newer LUFA bootloader's signature; else 0xFFFF)
//     [--no-usb-host]                      no host on the USB port
//
//     [    5.000 ms] USB attached, full speed          the device's pull-up on D+
//     [  105.000 ms] USB bus reset                     ... and the enumeration's steps, "USB SET_ADDRESS 5", "USB device
//                                                      1209:0001, ...", "USB configuration: ...", "USB strings: ...",
//                                                      "USB SET_CONFIGURATION 1", "USB port opened: 115200 baud, DTR on"
//     [  200.000 ms] USB: count 3                      a line the console wrote, read over the bulk IN endpoint
//     [  300.000 ms] input: USB "on\r\n"               a --usb-send starts going out over the bulk OUT endpoint
//     [  400.000 ms] USB error: ...                    what the model sees go wrong (a register used as the datasheet
//                                                      forbids, a transfer that fails): exit code 3
//     [  520.000 ms] watchdog reset: ...               the watchdog reset the chip (the key's two places, MCUSR)
//
// --chip attiny85 runs an ATtiny85's image instead, the chip on its own's (8 MHz) or a Digispark's (16.5 MHz, --board
// digispark), as `chipsharp build -t attiny85` or `-t digispark` writes it: tools/avr-sim/attiny85.mjs, with its own
// options (it says which), its pins PB0-PB5 and the console's text, sent bit by bit on a pin, as "CONSOLE: ..." lines.

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import {
  ADCMuxInputType, AVRADC, AVRClock, AVREEPROM, AVRIOPort, AVRSPI, AVRTimer, AVRTWI, AVRUSART, AVRWatchdog, CPU,
  EEPROMMemoryBackend, INT0, PCINT0, PinState, adcConfig, avrInstruction, avrInterrupt, clockConfig, eepromConfig, portBConfig,
  portCConfig, portDConfig, portEConfig, portFConfig, spiConfig, timer0Config, timer1Config, timer2Config, twiConfig,
  usart0Config, watchdogConfig,
} from 'file:///<REPO>/tools/avr-sim/node_modules/avr8js/dist/cjs/index.js';
import { Usb32u4 } from 'file:///<REPO>/tools/avr-sim/usb32u4.mjs';
import {
  busUsage, I2cBus, makeI2cDevices, makeSpiDevices, parseDeviceAnalog, parseI2cOption, parseSpiOption,
  quietPins,
} from 'file:///<REPO>/tools/rp2040-sim/devices/catalog.mjs';
import { createProfile, parseProfileOption, PROFILE_OPTIONS } from 'file:///<REPO>/tools/rp2040-sim/profile.mjs';
import { LCD_USAGE, LcdOnPins, parseLcdOption } from 'file:///<REPO>/tools/rp2040-sim/devices/lcd-pins.mjs';
import { parseTm1638Option, Tm1638OnPins, TM1638_USAGE } from 'file:///<REPO>/tools/rp2040-sim/devices/tm1638.mjs';
import { PIN_DEVICES, Ws2812PinChain } from 'file:///<REPO>/tools/rp2040-sim/devices/ws2812-pin.mjs';
import { parseSerialOption, SERIAL_USAGE, startSerialDevices } from 'file:///<REPO>/tools/rp2040-sim/devices/serial-devices.mjs';

// The clock: the Uno's 16 MHz, or --clock's (1 to 20 MHz, the ATmega328P's; parseArguments checks it).
const CLOCK_HZ = (() => {
  const at = process.argv.indexOf('--clock');
  return at < 0 ? 16e6 : Number(process.argv[at + 1]);
})();

// The chip: --chip atmega328p (the Uno's and the Nano's, by default) or atmega32u4 (the Pro Micro's).
const CHIP = (() => {
  const at = process.argv.indexOf('--chip');
  return at < 0 ? 'atmega328p' : process.argv[at + 1];
})();
// --chip attiny85: the ATtiny85's model (attiny85.mjs) runs the image, with its own options; nothing below is its
if (CHIP === 'attiny85') {
  const { runAttiny85 } = await import('./attiny85.mjs');
  const code = await runAttiny85(process.argv.slice(2));
  await new Promise((resolve) => process.stdout.write('', resolve)); // what it printed goes out first
  process.exit(code);
}

const U4 = CHIP === 'atmega32u4';
const CHIP_NAME = U4 ? 'ATmega32U4' : 'ATmega328P';
const FLASH_BYTES = 32 * 1024;
const SRAM_BYTES = U4 ? 2560 : 2 * 1024;
const EEPROM_BYTES = 1024;
const SLEEP = 0x9588; // the opcodes this script watches for (avr8js runs both as nothing)
const BREAK = 0x9598;
const SREG_I = 0x80; // the global interrupt enable flag
const PIN_STATES = {
  [PinState.Low]: 'low',
  [PinState.High]: 'high',
  [PinState.Input]: 'input',
  [PinState.InputPullUp]: 'input pull-up',
};

// The ATmega32U4's interrupts (DS Table 9-1, avr-libc's __vector_<n> at word address 2n): INT0-INT3 and INT6, PCINT0 on
// port B; avr8js's configurations, with this chip's vectors and EICRB for INT6.
const external = (index, iscOffset, EICR = INT0.EICR) => ({ ...INT0, EICR, index, iscOffset, interrupt: 2 * (index + 1) });
const U4_PORTS = {
  B: { ...portBConfig, pinChange: { ...PCINT0, pinChangeInterrupt: 0x12 }, externalInterrupts: [] },
  C: { ...portCConfig, pinChange: undefined, externalInterrupts: [] },
  D: { ...portDConfig, pinChange: undefined, externalInterrupts: [external(0, 0), external(1, 2), external(2, 4), external(3, 6)] },
  E: { ...portEConfig, externalInterrupts: [null, null, null, null, null, null, external(6, 4, 0x6a)] },
  F: { ...portFConfig, externalInterrupts: [] },
};

// The names of the pins of the ports: the Uno's (D8-D13 and A0-A5, D0-D7; the crystal's and the reset pin by port), or
// the Leonardo's on the ATmega32U4 (pins_arduino.h); the pins no board has, by port.
const PORTS = U4 ? [
  { name: 'B', config: U4_PORTS.B, pins: ['D17', 'D15', 'D16', 'D14', 'D8', 'D9', 'D10', 'D11'] },
  { name: 'C', config: U4_PORTS.C, pins: [null, null, null, null, null, null, 'D5', 'D13'] },
  { name: 'D', config: U4_PORTS.D, pins: ['D3', 'D2', 'D0', 'D1', 'D4', 'D30', 'D12', 'D6'] },
  { name: 'E', config: U4_PORTS.E, pins: [null, null, 'PE2', null, null, null, 'D7', null] },
  { name: 'F', config: U4_PORTS.F, pins: ['A5', 'A4', null, null, 'A3', 'A2', 'A1', 'A0'] },
] : [
  { name: 'B', config: portBConfig, pins: ['D8', 'D9', 'D10', 'D11', 'D12', 'D13', 'PB6', 'PB7'] },
  { name: 'C', config: portCConfig, pins: ['A0', 'A1', 'A2', 'A3', 'A4', 'A5', 'PC6', null] },
  { name: 'D', config: portDConfig, pins: ['D0', 'D1', 'D2', 'D3', 'D4', 'D5', 'D6', 'D7'] },
];

function usage(message) {
  console.error(`run.mjs: ${message}`);
  console.error('Usage: node run.mjs <image.hex> [--ms <simulated milliseconds>] [--usart0 <output file>] ' +
    '[--input <pin>=<high|low>[@<milliseconds>ms]]... [--send <text>[@<milliseconds>ms]]... ' +
    '[--send-file <file>[@<milliseconds>ms]]... [--eeprom-file <file>] ' +
    `[--adc <A0-A7|temp|<address>:A<n>>=<volts>V|<reading>|<celsius>C[@<milliseconds>ms]]... ${busUsage(BUSES)} ` +
    `[--pin <pin>=<${Object.keys(PIN_DEVICES).join('|')}>]... ${LCD_USAGE} ${TM1638_USAGE} ${SERIAL_USAGE} ` +
    '[--chip atmega32u4 [--usb-send <text>[@<milliseconds>ms]]... [--usb-file <file>] [--usb-open <milliseconds>] ' +
    '[--usb-port <baud>:<on|off>@<milliseconds>ms]... [--usb-touch <milliseconds>] [--bootloader lufa] [--no-usb-host]] ' +
    '[--uart-timing] [--break [@<milliseconds>ms]]...');
  process.exit(2);
}

function fail(message) {
  console.error(`run.mjs: ${message}`);
  process.exit(1);
}

// The port and bit of a pin name (the Uno's D0-D13, A0-A5; the ATmega32U4's D0-D17, D30, A0-A5), or null.
function pinByName(name) {
  for (const [port, { pins }] of PORTS.entries()) {
    const bit = pins.indexOf(name.toUpperCase());
    if (bit >= 0 && /^[DA]\d+$/i.test(name)) {
      return { port, bit, name: pins[bit] };
    }
  }

  return null;
}

// A pin's number, the one programs give: Dn is n, An is 14 + n on the Uno and 18 + n on the ATmega32U4.
function numberOf(name) {
  return name[0] === 'D' ? Number(name.slice(1)) : (U4 ? 18 : 14) + Number(name.slice(1));
}

// The Uno's buses: I2C0 and SPI0.
const BUSES = [0];

// An Uno pin by its name (D10, A4) or its number (10, 18: the numbers programs give, 0-13 D0-D13 and 14-19 A0-A5), as
// that number; null for none.
function unoPin(text) {
  const pin = /^\d+$/.test(text) ? Number(text) : pinByName(text) === null ? NaN : numberOf(pinByName(text).name);
  return placeOf(pin) !== null ? pin : null;
}

// The port (an index of PORTS) and the bit of a pin number; null for a number no pin has.
function placeOf(pin) {
  if (!U4) {
    return !(pin >= 0 && pin < 20) ? null
      : pin < 8 ? { port: 2, bit: pin } : pin < 14 ? { port: 0, bit: pin - 8 } : { port: 1, bit: pin - 14 };
  }

  for (const [port, { pins }] of PORTS.entries()) {
    const bit = pins.findIndex((name) => name !== null && /^[DA]\d+$/.test(name) && numberOf(name) === pin);
    if (bit >= 0) {
      return { port, bit };
    }
  }

  return null;
}

// ---- The analog inputs (--adc) -----------------------------------------------------------------------------------

const AVCC = 5; // the reference of A0-A5: the Uno's 5 V
const INTERNAL_REFERENCE = 1.1;
const TEMPERATURE = 25; // degrees Celsius, unless an --adc says otherwise

// The temperature sensor's voltage at a temperature: what reads, against the 1.1 V reference, as the runtime's formula
// (atmega328p_adc.c) turns into those degrees: 352 at 25 C, 1.28 more a degree.
function sensorVolts(celsius) {
  return ((Math.round(352 + (celsius - 25) * 1.28) + 0.5) * INTERNAL_REFERENCE) / 1024;
}

// The ATmega32U4's single-ended ADC inputs by pin name (DS Table 24-4; pins_arduino.h's analog_pin_to_channel_PGM).
const U4_ADC = { A0: 7, A1: 6, A2: 5, A3: 4, A4: 1, A5: 0, D4: 8, D12: 9, D6: 10, D8: 11, D9: 12, D10: 13 };

// One --adc: { channel (0-7, or 'temp'; the ATmega32U4's 0-13), volts, what, reading, at }.
function parseAdc(value) {
  const match = value === undefined ? null
    : (U4 ? /^([Aa][0-5]|[Dd](?:4|6|8|9|10|12)|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/
      : /^([Aa][0-7]|temp)=(-?\d+(?:\.\d+)?)(V|C)?(?:@(\d+(?:\.\d+)?)ms)?$/).exec(value);
  if (match === null || (match[1] === 'temp') !== (match[3] === 'C')) {
    usage(`--adc takes an analog pin (${U4 ? 'A0 to A5, D4, D6, D8, D9, D10, D12' : 'A0 to A7'}) and volts or a reading ` +
      `(0 to 1023), or temp and degrees Celsius, and maybe a time, e.g. A0=2.5V, A1=512, temp=30C or A0=1V@100ms, not ` +
      `'${value}'.`);
  }

  const number = Number(match[2]);
  if (match[1] === 'temp') {
    const volts = sensorVolts(number);
    const reading = Math.floor((volts / INTERNAL_REFERENCE) * 1024);
    return { channel: 'temp', volts, what: `temperature ${number} C`, reading, at: timeOf(match[4]) };
  }

  const volts = match[3] === 'V' ? number : ((number + 0.5) * AVCC) / 1024;
  const reading = Math.min(Math.floor((volts / AVCC) * 1024), 1023);
  if (match[3] === 'V' ? !(volts >= 0 && volts <= AVCC) : !(Number.isInteger(number) && number >= 0 && number <= 1023)) {
    usage(`--adc: '${value}' is outside what the ADC reads: 0 to 5 V, 0 to 1023.`);
  }

  const name = match[1].toUpperCase();
  return { channel: U4 ? U4_ADC[name] : Number(name[1]), volts, what: `${name} ${(match[3] === 'V' ? volts : (reading * AVCC) / 1024).toFixed(3)} V`,
    reading, at: timeOf(match[4]) };
}

function parseArguments(args) {
  const options = {
    image: null, ms: 1000, usart0: null, eepromFile: null, inputs: [], sends: [], adc: [], buses: [], pins: [], profile: null,
    profileFrom: null, profileWaits: null, usbSends: [], usbFile: null, usbOpen: null, usbPorts: [], usbHost: true,
    bootloader: null, uartTiming: false, breaks: [], serial: [],
  };
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    if (PROFILE_OPTIONS.has(arg)) {
      const error = parseProfileOption(arg, args[++i], options);
      if (error !== null) {
        usage(error);
      }
    } else if (arg === '--i2c' || arg === '--spi') {
      // a simulated device on a bus (tools/rp2040-sim/devices/catalog.mjs)
      const value = args[++i] ?? '';
      const device = arg === '--i2c' ? parseI2cOption(value, BUSES) : parseSpiOption(value, BUSES, unoPin, 'D10');
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.buses.push(device);
    } else if (arg === '--adc') {
      // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options; a pin's to the ADC
      const value = args[++i];
      const device = parseDeviceAnalog(value);
      if (device?.error !== undefined) {
        usage(device.error);
      }

      if (device !== null) {
        options.buses.push(device);
      } else {
        options.adc.push(parseAdc(value));
      }
    } else if (arg === '--pin') {
      // a chain of LEDs on a pin the program times itself (tools/rp2040-sim/devices/ws2812-pin.mjs)
      const value = args[++i] ?? '';
      const match = /^([^=]+)=([a-z0-9-]+)$/.exec(value);
      const pin = match === null ? null : unoPin(match[1]);
      if (pin === null || !(match[2] in PIN_DEVICES)) {
        usage(`--pin takes a pin (${U4 ? 'D0 to D17, D30, A0 to A5' : 'D0 to D13, A0 to A5'}, or its number) and a device ` +
          `on it (${Object.keys(PIN_DEVICES).join(', ')}), e.g. D6=ws2812, not '${value}'.`);
      }

      options.pins.push({ pin, device: match[2] });
    } else if (arg === '--lcd') {
      // a character LCD on pins of its own (tools/rp2040-sim/devices/lcd-pins.mjs)
      const lcd = parseLcdOption(args[++i], unoPin);
      if (lcd.error !== undefined) {
        usage(lcd.error);
      }

      options.lcd = lcd;
    } else if (arg === '--tm1638') {
      // a TM1638 LED and key board on three pins (tools/rp2040-sim/devices/tm1638.mjs)
      const board = parseTm1638Option(args[++i], unoPin);
      if (board.error !== undefined) {
        usage(board.error);
      }

      options.tm1638 = board;
    } else if (arg === '--serial') {
      // a device on the serial port (tools/rp2040-sim/devices/serial-devices.mjs)
      const device = parseSerialOption(args[++i], [0]);
      if (device.error !== undefined) {
        usage(device.error);
      }

      options.serial.push(device);
    } else if (arg === '--chip') {
      const value = args[++i];
      if (value !== 'atmega328p' && value !== 'atmega32u4') {
        usage(`--chip takes atmega328p (the Uno's and the Nano's) or atmega32u4 (the Pro Micro's), not '${value}'.`);
      }
    } else if (arg === '--clock') {
      const value = args[++i];
      if (U4) {
        usage('--clock is for the ATmega328P: the Pro Micro\'s ATmega32U4 runs at its 16 MHz.');
      }

      if (!(Number(value) >= 1e6 && Number(value) <= 20e6)) {
        usage(`--clock takes the ATmega328P's clock in hertz, 1000000 to 20000000 (8000000 for atmega328p-bare), not '${value}'.`);
      }
    } else if (U4 && (arg === '--usb-send' || arg === '--usb-file' || arg === '--usb-open' || arg === '--usb-port'
      || arg === '--usb-touch' || arg === '--bootloader')) {
      const value = args[++i];
      if (value === undefined) {
        usage(`${arg} needs a value.`);
      }

      if (arg === '--usb-send') {
        const match = /^(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
        const bytes = unescape(match[1]);
        options.usbSends.push({ bytes, at: timeOf(match[2]) ?? 0, label: `"${escaped(bytes)}"` });
      } else if (arg === '--usb-file') {
        options.usbFile = value;
      } else if (arg === '--usb-open') {
        options.usbOpen = Number(value.replace(/ms$/, ''));
        if (!Number.isFinite(options.usbOpen) || options.usbOpen < 0) {
          usage(`--usb-open takes a time in milliseconds, not '${value}'.`);
        }
      } else if (arg === '--usb-port') {
        const match = /^(\d+):(on|off)@(\d+(?:\.\d+)?)ms$/.exec(value);
        if (match === null) {
          usage(`--usb-port takes a speed, DTR on or off and a time, e.g. 1200:off@500ms, not '${value}'.`);
        }

        options.usbPorts.push({ baud: Number(match[1]), dtr: match[2] === 'on', at: Number(match[3]) });
      } else if (arg === '--usb-touch') {
        const at = Number(value.replace(/ms$/, ''));
        if (!Number.isFinite(at) || at < 0) {
          usage(`--usb-touch takes a time in milliseconds, not '${value}'.`);
        }

        options.usbPorts.push({ baud: 1200, dtr: true, at }, { baud: 1200, dtr: false, at: at + 1 });
      } else if (value !== 'lufa') {
        usage(`--bootloader takes lufa (0xDCFB at FLASHEND - 1), not '${value}'.`);
      } else {
        options.bootloader = value;
      }
    } else if (U4 && arg === '--no-usb-host') {
      options.usbHost = false;
    } else if (arg === '--uart-timing') {
      options.uartTiming = true;
    } else if (arg === '--break') {
      // a break in the receiver, from the start or at a time (the value is optional: "@10ms")
      const match = /^@(\d+(?:\.\d+)?)ms$/.exec(args[i + 1] ?? '');
      options.breaks.push(match === null ? 0 : Number(match[1]));
      if (match !== null) {
        i++;
      }
    } else if (arg === '--ms' || arg === '--usart0' || arg === '--input' || arg === '--send' || arg === '--send-file' ||
      arg === '--eeprom-file' || (U4 && arg === '--usart1')) {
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
        const match = /^([DA]\d+)=(high|low)(?:@(\d+(?:\.\d+)?)ms)?$/i.exec(value);
        const pin = match === null ? null : pinByName(match[1]);
        if (pin === null) {
          usage(`--input takes ${U4 ? 'an ATmega32U4 pin (D0 to D17, D30, A0 to A5)' : 'an Uno pin (D0 to D13, A0 to A5)'}, ` +
            `a level and maybe a time, e.g. D2=high or A0=low@100ms, not '${value}'.`);
        }

        options.inputs.push({ ...pin, high: match[2].toLowerCase() === 'high', at: timeOf(match[3]) });
      } else if (arg === '--send') {
        const match = /^(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
        options.sends.push({ bytes: unescape(match[1]), at: timeOf(match[2]) });
      } else if (arg === '--send-file') {
        const match = /^(.+?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
        let bytes;
        try {
          bytes = [...readFileSync(match[1])];
        } catch (e) {
          usage(`--send-file: cannot read '${match[1]}': ${e.message}`);
        }

        options.sends.push({ bytes, at: timeOf(match[2]), label: `${bytes.length} bytes of ${match[1]}` });
      } else if (arg === '--eeprom-file') {
        options.eepromFile = value;
      } else {
        options.usart0 = value;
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
    usage('which .hex image?');
  }

  return options;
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

// Reads an Intel HEX file into flash: data records (00) at their addresses, with the extended segment (02) and linear
// (04) address records; start address records (03, 05) are allowed and not needed (the CPU starts at the reset vector).
// Every record's checksum is checked. Returns how many bytes were loaded; marks each word loaded in `loaded`.
function loadHex(path, flash, loaded) {
  let text;
  try {
    text = readFileSync(path, 'latin1');
  } catch (e) {
    fail(`cannot read '${path}': ${e.message}`);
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
    if (ended) {
      fail(`${where} comes after the end-of-file record.`);
    }

    if (!/^:([0-9A-Fa-f]{2})+$/.test(line) || line.length < 11) {
      fail(`${where} is not an Intel HEX record (':' and pairs of hex digits): '${line}'.`);
    }

    const record = Buffer.from(line.slice(1), 'hex');
    const [length, addressHigh, addressLow, type] = record;
    if (record.length !== length + 5) {
      fail(`${where} says it has ${length} data bytes but has ${record.length - 5}.`);
    }

    if (record.reduce((sum, byte) => sum + byte, 0) & 0xff) {
      fail(`${where} has a wrong checksum.`);
    }

    const data = record.subarray(4, 4 + length);
    if (type === 0x00) {
      const address = base + ((addressHigh << 8) | addressLow);
      if (address + length > FLASH_BYTES) {
        fail(`${where} writes ${length} bytes at 0x${address.toString(16)}, past the ${CHIP_NAME}'s ` +
          `${FLASH_BYTES / 1024} KB of flash.`);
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
      fail(`${where} is a record of type ${type} with ${length} bytes, which is not one Intel HEX has.`);
    }
  }

  if (!ended) {
    fail(`'${path}' has no end-of-file record (:00000001FF); is it cut short?`);
  }

  if (bytes === 0) {
    fail(`'${path}' has no data to load.`);
  }

  return bytes;
}

function milliseconds(cycles) {
  return `[${((cycles * 1000) / CLOCK_HZ).toFixed(3).padStart(10)} ms]`;
}

// A flash address as the .elf and its disassembly give it: in bytes (the CPU counts words).
function hex(wordAddress) {
  return `0x${(wordAddress * 2).toString(16).padStart(4, '0')}`;
}

const options = parseArguments(process.argv.slice(2));
const program = new Uint16Array(FLASH_BYTES / 2);
const loaded = new Uint8Array(FLASH_BYTES / 2);
const bytes = loadHex(options.image, new Uint8Array(program.buffer), loaded);
if (U4) {
  // FLASHEND - 1 (0x7ffe): Caterina's last word here, or a newer LUFA bootloader's signature 0xDCFB (--bootloader lufa),
  // which Arduino's CDC.cpp (and the runtime) read to place the bootloader's key; read only, never run
  program[0x7ffe / 2] = options.bootloader === 'lufa' ? 0xdcfb : 0xffff;
}

const cpu = new CPU(program, SRAM_BYTES);

// the EEPROM (1 KB, erased: 0xFF), kept in --eeprom-file from one run to the next; the ATmega32U4's EE_READY is vector
// 31 (word address 0x3c)
const eeprom = new EEPROMMemoryBackend(EEPROM_BYTES);
if (options.eepromFile !== null && existsSync(options.eepromFile)) {
  eeprom.memory.set(readFileSync(options.eepromFile).subarray(0, EEPROM_BYTES));
}

new AVREEPROM(cpu, eeprom, U4 ? { ...eepromConfig, eepromReadyInterrupt: 0x3c } : eepromConfig);

const print = (text) => console.log(`${milliseconds(cpu.cycles)} ${text}`);

console.log(`booting ${options.image} (${bytes} bytes of flash), running ${options.ms} ms of simulated time`);

// The ATmega32U4's timers 0, 1 and 3: avr8js's, on this chip's vectors (DS Table 9-1: TIMER1 CAPT 17 ... TIMER0 OVF 24,
// TIMER3 CAPT 32 ... OVF 36; word address 2 * (vector - 1)), registers (Timer3: TCCR3A 0x90 ... OCR3C 0x9c, TIFR3 0x38,
// TIMSK3 0x71) and compare pins (OC0A PB7, OC0B PD0, OC1A PB5, OC1B PB6, OC1C PB7, OC3A PC6); compare C's bits are bit 3
// of TIFRn and TIMSKn.
const PORTB = portBConfig.PORT;
const PORTC = portCConfig.PORT;
const PORTD = portDConfig.PORT;
const U4_TIMERS = [
  { ...timer0Config, compAInterrupt: 0x2a, compBInterrupt: 0x2c, ovfInterrupt: 0x2e, compPortA: PORTB, compPinA: 7,
    compPortB: PORTD, compPinB: 0, externalClockPort: PORTD, externalClockPin: 7 },
  { ...timer1Config, captureInterrupt: 0x20, compAInterrupt: 0x22, compBInterrupt: 0x24, compCInterrupt: 0x26,
    ovfInterrupt: 0x28, OCRC: 0x8c, OCFC: 0x08, OCIEC: 0x08, compPortA: PORTB, compPinA: 5, compPortB: PORTB, compPinB: 6,
    compPortC: PORTB, compPinC: 7, externalClockPort: PORTD, externalClockPin: 6 },
  { ...timer1Config, captureInterrupt: 0x3e, compAInterrupt: 0x40, compBInterrupt: 0x42, compCInterrupt: 0x44,
    ovfInterrupt: 0x46, TIFR: 0x38, OCRA: 0x98, OCRB: 0x9a, OCRC: 0x9c, ICR: 0x96, TCNT: 0x94, TCCRA: 0x90, TCCRB: 0x91,
    TCCRC: 0x92, TIMSK: 0x71, OCFC: 0x08, OCIEC: 0x08, compPortA: PORTC, compPinA: 6, compPortB: 0, compPinB: 0,
    compPortC: 0, compPinC: 0, externalClockPort: 0, externalClockPin: 0 },
];

// the timers (delays, PWM), with the ports they drive
for (const config of U4 ? U4_TIMERS : [timer0Config, timer1Config, timer2Config]) {
  new AVRTimer(cpu, config);
}

// the ATmega32U4's clock prescaler (CLKPR, which its runtime writes) and watchdog (WDT: vector 13, word address 0x18),
// whose reset ends the run (below)
const MCUSR = 0x54;
const WDRF = 0x08;
if (U4) {
  new AVRWatchdog(cpu, { ...watchdogConfig, watchdogInterrupt: 0x18 }, new AVRClock(cpu, CLOCK_HZ, clockConfig));
}

// the simulation's clock, as the devices of tools/rp2040-sim take it (rp2040js's): its time in nanoseconds, and alarms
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

// ---- PWM outputs, measured -----------------------------------------------------------------------------------------

// The pins a timer's compare output drives: its TCCRnA, the compare output mode's bits there, and the timer. A pin is
// a PWM output while those bits are not 0; its edges are measured then rather than printed.
const PWM_PINS = U4 ? {
  D11: { tccra: 0x44, mask: 0xc0, timer: 0 }, // OC0A
  D3: { tccra: 0x44, mask: 0x30, timer: 0 }, // OC0B
  D9: { tccra: 0x80, mask: 0xc0, timer: 1 }, // OC1A
  D10: { tccra: 0x80, mask: 0x30, timer: 1 }, // OC1B
  D5: { tccra: 0x90, mask: 0xc0, timer: 3 }, // OC3A
} : {
  D6: { tccra: 0x44, mask: 0xc0, timer: 0 }, // OC0A
  D5: { tccra: 0x44, mask: 0x30, timer: 0 }, // OC0B
  D9: { tccra: 0x80, mask: 0xc0, timer: 1 }, // OC1A
  D10: { tccra: 0x80, mask: 0x30, timer: 1 }, // OC1B
  D11: { tccra: 0xb0, mask: 0xc0, timer: 2 }, // OC2A
  D3: { tccra: 0xb0, mask: 0x30, timer: 2 }, // OC2B
};

// A PWM output's period in clock cycles until one is measured, from its timer's registers: TOP + 1 counts (510 phase
// correct, up and down) of Timer0's or Timer2's divider. Timer1 runs in normal mode as the runtime's clock, and its
// compare A times D9's edges itself, at any frequency from 1 Hz: a second.
function timerCycles(timer) {
  if (timer === 1) {
    return CLOCK_HZ;
  }

  // Timer3 in its 8-bit modes (1 phase correct, 5 fast), as the ATmega32U4's runtime runs it: WGM30 in TCCR3A, WGM32
  // in TCCR3B
  const [tccra, tccrb, dividers] = timer === 0 ? [0x44, 0x45, [0, 1, 8, 64, 256, 1024]]
    : timer === 3 ? [0x90, 0x91, [0, 1, 8, 64, 256, 1024]]
      : [0xb0, 0xb1, [0, 1, 8, 32, 64, 128, 256, 1024]];
  const phase = timer === 3 ? (cpu.data[tccrb] & 0x08) === 0 : (cpu.data[tccra] & 0x03) === 1;
  return (phase ? 510 : 256) * (dividers[cpu.data[tccrb] & 0x07] ?? 0) || CLOCK_HZ;
}

// What each PWM output did last: its last rising and falling edges, its period, the last line printed, and the alarm
// that says it is steady when no edge comes.
const pwmOutputs = new Map();

// A PWM output's edge: a whole period (rising edge to rising edge, high until the falling edge between) is printed when
// it differs from the one before; no edge for 2.5 periods is printed as steady low or high.
function pwmEdge(name, high, level) {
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
      say(`steady ${level() ? 'high' : 'low'}`);
      output.rise = null; // the next period starts with the next rising edge
      output.fall = null;
    });
    pwmOutputs.set(name, output);
  }

  const now = clock.nanos;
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

  const timer = PWM_PINS[name].timer;
  output.steady.schedule(2.5 * (output.period ?? (timerCycles(timer) * 1e9) / CLOCK_HZ));
}

// the pins: every change printed (a PWM output's measured instead, a --pin chain's decoded); an input no --input drives
// reads its pull-up; the pins a shift register's latch is on are watched for their rising edges
const driven = new Set(); // the pins an --input drives, from its time on
const latches = new Map(); // port * 8 + bit: what to call when the pin goes high
const chains = new Map(); // port * 8 + bit: the --pin chain of LEDs on the pin
const boards = new Map(); // port * 8 + bit: the --tm1638 board on the pin, and the pin's number
const BOARD_STATES = { [PinState.Low]: 'low', [PinState.High]: 'high', [PinState.InputPullUp]: 'pull-up', [PinState.Input]: 'input' };
const quiet = new Set(quietPins(options.buses).map(placeOf).map(({ port, bit }) => port * 8 + bit)); // chip selects not printed
const ports = PORTS.map(({ config, pins }, index) => {
  const port = new AVRIOPort(cpu, config);
  const states = pins.map(() => PinState.Input);
  port.addListener(() => {
    for (let bit = 0; bit < 8; bit++) {
      if (pins[bit] === null) {
        continue;
      }

      const state = port.pinState(bit);
      if (!driven.has(index * 8 + bit)) {
        port.setPin(bit, state === PinState.InputPullUp);
      }

      if (state === states[bit]) {
        continue;
      }

      const before = states[bit];
      states[bit] = state;
      const board = boards.get(index * 8 + bit);
      if (board !== undefined) {
        board.device.pin(board.pin, BOARD_STATES[state] ?? 'input'); // its states the board's, not printed
        continue;
      }

      const chain = chains.get(index * 8 + bit);
      if (chain !== undefined) {
        chain.level(state === PinState.High); // its bits decoded, not printed
        continue;
      }

      const pwm = PWM_PINS[pins[bit]];
      if (pwm !== undefined && (cpu.data[pwm.tccra] & pwm.mask) !== 0) {
        pwmEdge(pins[bit], state === PinState.High, () => port.pinState(bit) === PinState.High);
      } else {
        if (pwmOutputs.has(pins[bit])) {
          pwmOutputs.get(pins[bit]).steady.cancel();
          pwmOutputs.delete(pins[bit]);
        }

        if (!quiet.has(index * 8 + bit)) {
          print(`${pins[bit]} ${PIN_STATES[state] ?? `state ${state}`}`);
        }
      }

      if (state === PinState.High && before !== PinState.High) {
        latches.get(index * 8 + bit)?.forEach((latched) => latched());
      }
    }
  });
  return port;
});

// --pin: each chain on its pin, reading its edges at the simulated time they come
for (const { pin, device } of options.pins) {
  const { port, bit } = placeOf(pin);
  chains.set(port * 8 + bit, new Ws2812PinChain(device, pin, clock, print, PORTS[port].pins[bit]));
}

// --lcd: the display's pins, their edges its own
if (options.lcd !== undefined) {
  new LcdOnPins(options.lcd, clock, print).parts.forEach((part) => {
    const { port, bit } = placeOf(part.pin);
    chains.set(port * 8 + bit, part);
  });
}

// --tm1638: the board's three pins, their states its own; it drives DIO's level from outside (the chip's answer)
if (options.tm1638 !== undefined) {
  const dio = placeOf(options.tm1638.pins[2]);
  const device = new Tm1638OnPins(options.tm1638, clock, print, (high) => {
    driven.add(dio.port * 8 + dio.bit);
    ports[dio.port].setPin(dio.bit, high);
  });
  for (const pin of options.tm1638.pins) {
    const { port, bit } = placeOf(pin);
    boards.set(port * 8 + bit, { device, pin });
  }
}

// The state of a pin by its number.
function pinState(pin) {
  const { port, bit } = placeOf(pin);
  return ports[port].pinState(bit);
}

for (const { port, bit, name, high, at } of options.inputs) {
  if (at === null) {
    driven.add(port * 8 + bit);
    ports[port].setPin(bit, high);
  } else {
    cpu.addClockEvent(() => {
      print(`input: ${name} ${high ? 'high' : 'low'}`);
      driven.add(port * 8 + bit);
      ports[port].setPin(bit, high);
    }, Math.round((at * CLOCK_HZ) / 1000));
  }
}

// USART0 (the ATmega32U4's USART1: UCSR1A 0xc8 ... UDR1 0xce, vectors 26-28): what the program writes, a line at a
// time; its speed when it changes; what --send sends to it
const USART = U4 ? 'USART1' : 'USART0';
const usart = new AVRUSART(cpu, U4 ? {
  rxCompleteInterrupt: 0x32, dataRegisterEmptyInterrupt: 0x34, txCompleteInterrupt: 0x36,
  UCSRA: 0xc8, UCSRB: 0xc9, UCSRC: 0xca, UBRRL: 0xcc, UBRRH: 0xcd, UDR: 0xce,
} : usart0Config, CLOCK_HZ);
const usartBytes = [];
let usartLine = [];
usart.onByteTransmit = (value) => {
  usartBytes.push(value);
  if (value === 0x0a) {
    print(`${USART}: ${Buffer.from(usartLine).toString('latin1').replace(/\r$/, '')}`);
    usartLine = [];
  } else {
    usartLine.push(value);
  }
};
let baud = null;
let format = '8N1'; // the frame format last printed (8N1 is not)
usart.onConfigurationChange = () => {
  if (usart.baudRate !== baud && (usart.txEnable || usart.rxEnable)) {
    baud = usart.baudRate;
    print(`${USART} baud ${baud}`);
  }

  const now = `${usart.bitsPerChar}${usart.parityEnabled ? (usart.parityOdd ? 'O' : 'E') : 'N'}${usart.stopBits}`;
  if (now !== format && (usart.txEnable || usart.rxEnable)) {
    format = now;
    print(`${USART} format ${format}`);
  }
};

// --uart-timing: the transmit buffer (UDR) in front of the shift register, as the chip has it (ATmega328P datasheet
// 24.6.3 and 24.12.2): a byte written while the shift register is empty moves into it at once, UDRE set again; one written
// while it shifts waits in UDR, UDRE clear, until the shift register is free; TXC once it is empty with nothing in UDR
// (avr8js sets UDRE and TXC together a character after each write, so bytes went with a gap and a driver-enable pin
// dropped between them). Each run of bytes is printed once its last stop bit has gone.
if (options.uartTiming) {
  let run = [];
  let end = 0;
  const transmit = usart.onByteTransmit;
  let waiting = null; // the byte in UDR behind the shift register's
  const shifted = () => {
    if (cpu.cycles < end) {
      return;
    }

    if (waiting !== null) {
      const value = waiting;
      waiting = null;
      shift(value);
      cpu.setInterruptFlag(usart.UDRE);
    } else {
      cpu.setInterruptFlag(usart.TXC);
    }
  };
  const shift = (value) => {
    usart.onByteTransmit(value);
    cpu.addClockEvent(shifted, usart.cyclesPerChar);
  };
  cpu.writeHooks[usart.config.UDR] = (value) => {
    cpu.clearInterrupt(usart.TXC);
    if (cpu.cycles >= end && waiting === null) {
      shift(value);
      cpu.setInterruptFlag(usart.UDRE); // (avr8js's UCSRA write, just before, cleared it: UDRE is read-only on the chip)
    } else {
      waiting = value;
      cpu.clearInterrupt(usart.UDRE);
    }
  };
  const idle = () => {
    if (cpu.cycles < end || waiting !== null) {
      cpu.addClockEvent(idle, Math.max(1, end - cpu.cycles)); // (a byte waits to follow, or follows now)
      return;
    }

    const shown = run.slice(0, 16).map((value) => value.toString(16).padStart(2, '0')).join(' ');
    print(`${USART} sent ${run.length} byte${run.length === 1 ? '' : 's'}: ${shown}${run.length > 16 ? ` and ` +
      `${run.length - 16} more` : ''}, the last stop bit at ${((end * 1000) / CLOCK_HZ).toFixed(3)} ms`);
    run = [];
  };
  usart.onByteTransmit = (value) => {
    transmit(value);
    end = cpu.cycles + usart.cyclesPerChar;
    if (run.length === 0) {
      cpu.addClockEvent(idle, usart.cyclesPerChar);
    }

    run.push(value);
  };
}

// --break: a 0 with FE (no stop bit) in the receiver; FE cleared again when the program reads UDR
for (const at of options.breaks) {
  cpu.addClockEvent(() => {
    print(`input: ${USART} break`);
    usart.writeByte(0, true);
    cpu.data[usart.config.UCSRA] |= 0x10;
  }, Math.max(1, Math.round((at * CLOCK_HZ) / 1000)));
}
if (options.breaks.length > 0) {
  const read = cpu.readHooks[usart.config.UDR];
  cpu.readHooks[usart.config.UDR] = (address) => {
    cpu.data[usart.config.UCSRA] &= ~0x10;
    return read(address);
  };
}

// --serial: the device on the port's wires, which take the USART as rp2040js's UART: its speed, its frame (LCR_H's PEN
// and STP2) and its bytes both ways
startSerialDevices(options.serial, {
  uart: [{
    get baudRate() {
      return usart.baudRate;
    },
    get lineCtrlRegister() {
      return (usart.parityEnabled ? 2 : 0) | (usart.stopBits === 2 ? 8 : 0);
    },
    get onByte() {
      return usart.onByteTransmit;
    },
    set onByte(take) {
      usart.onByteTransmit = take;
    },
    feedByte: (value) => usart.writeByte(value, true),
  }],
}, clock, print);

if (options.sends.length > 0) {
  // one send after the other, in the order given, each from its time (or once the one before is done)
  const queue = [...options.sends];
  let send = null;
  let next = 0;
  const sendByte = () => {
    if (send === null) {
      send = queue.shift();
      next = 0;
      print(`input: ${USART} ${send.label ?? `"${escaped(send.bytes)}"`}`);
    }

    if (next < send.bytes.length) {
      usart.writeByte(send.bytes[next++], true);
    }

    const byteCycles = Math.round((10 * CLOCK_HZ) / (usart.baudRate || 9600));
    if (next < send.bytes.length) {
      cpu.addClockEvent(sendByte, byteCycles);
    } else if (queue.length > 0) {
      send = null;
      cpu.addClockEvent(sendByte, Math.max(byteCycles, Math.round(((queue[0].at ?? 0) * CLOCK_HZ) / 1000) - cpu.cycles));
    }
  };
  cpu.addClockEvent(sendByte, Math.round(((queue[0].at ?? 0) * CLOCK_HZ) / 1000));
}

// ---- The buses and their devices (--i2c, --spi) --------------------------------------------------------------------

// I2C0: the TWI, whose steps (start, address, byte, stop) avr8js hands to an event handler, which the devices answer
const i2cDevices = makeI2cDevices(options.buses, 0, clock, print);
const twi = new AVRTWI(cpu, U4 ? { ...twiConfig, twiInterrupt: 0x48 } : twiConfig, CLOCK_HZ);
const i2c = new I2cBus('I2C0', i2cDevices, print);
twi.eventHandler = {
  start() {
    i2c.start();
    twi.completeStart();
  },
  stop() {
    i2c.stop();
    twi.completeStop();
  },
  connectToSlave(address, write) {
    const answered = i2c.connect(address, !write, Math.round(twi.sclFrequency));
    if (answered !== null) {
      twi.completeConnect(answered); // else the device holds the clock low: the step never ends
    }
  },
  writeByte(value) {
    twi.completeWrite(i2c.write(value));
  },
  readByte() {
    twi.completeRead(i2c.read());
  },
};

// SPI0: each byte to the devices, and the selected one's answer back once the byte's time (8 bits of SCK) has passed
const spiDevices = makeSpiDevices(options.buses, 0, (text) => print(`SPI0 ${text}`), (pin, latched) => {
  const { port, bit } = placeOf(pin);
  const key = port * 8 + bit;
  latches.set(key, [...(latches.get(key) ?? []), latched]);
}, clock, {
  level: (pin) => pinState(pin) === PinState.High,
  drive: (pin, high) => {
    const { port, bit } = placeOf(pin);
    driven.add(port * 8 + bit);
    ports[port].setPin(bit, high);
  },
});
const spi = new AVRSPI(cpu, U4 ? { ...spiConfig, spiInterrupt: 0x30 } : spiConfig, CLOCK_HZ);
let spiSettings = null;
spi.onByte = (value) => {
  // SPCR: CPOL (bit 3), the clock's level when idle, and CPHA (bit 2), the edge data is read on
  const spcr = cpu.data[spiConfig.SPCR];
  const mode = (spcr & 0x08 ? 2 : 0) + (spcr & 0x04 ? 1 : 0);
  const hertz = Math.round(CLOCK_HZ / spi.clockDivider);
  const now = `mode ${mode}, ${hertz} Hz`;
  if (now !== spiSettings) {
    print(`SPI0 ${now}`);
    spiSettings = now;
  }

  let answer = 0;
  for (const { device, select } of spiDevices) {
    if (select === null || pinState(select) === PinState.Low) {
      answer = device.transfer(value, mode, hertz) ?? answer;
    }
  }

  cpu.addClockEvent(() => spi.completeTransfer(answer), spi.transferCycles);
};

// ---- The analog inputs (--adc) -------------------------------------------------------------------------------------

// each conversion reads the voltage of its input against the reference the program chose (avr8js: AVcc, AREF or the
// internal 1.1 V), as the chip's 10 bits, after the ADC's 13 (the first 25) clocks
const adc = new AVRADC(cpu, U4 ? { ...adcConfig, adcInterrupt: 0x3a, numChannels: 14, muxInputMask: 0x3f } : adcConfig);
const analogVolts = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
let temperatureVolts = sensorVolts(TEMPERATURE);

// The ATmega32U4's input from ADMUX's MUX4:0 and ADCSRB's MUX5, its bit 5 (DS 24.9.4, Table 24-4): ADC0, ADC1, ADC4-ADC7
// (000000-000111), the band gap (011110), 0 V (011111), ADC8-ADC13 (100000-100101), the temperature sensor (100111)
function u4Input() {
  const mux = (cpu.data[0x7c] & 0x1f) | (cpu.data[0x7b] & 0x20);
  return mux <= 7 && mux !== 2 && mux !== 3 ? { type: ADCMuxInputType.SingleEnded, channel: mux }
    : mux >= 0x20 && mux <= 0x25 ? { type: ADCMuxInputType.SingleEnded, channel: mux - 0x18 }
      : mux === 0x27 ? { type: ADCMuxInputType.Temperature }
        : mux === 0x1e ? { type: ADCMuxInputType.Constant, voltage: 1.1 }
          : { type: ADCMuxInputType.Constant, voltage: 0 };
}

adc.onADCRead = (decoded) => {
  const input = U4 ? u4Input() : decoded;
  const volts = input.type === ADCMuxInputType.SingleEnded ? analogVolts[input.channel] ?? 0
    : input.type === ADCMuxInputType.Temperature ? temperatureVolts
      : input.type === ADCMuxInputType.Constant ? input.voltage
        : 0;
  const reading = Math.min(Math.max(Math.floor((volts / adc.referenceVoltage) * 1024), 0), 1023);
  cpu.addClockEvent(() => adc.completeADCRead(reading), adc.sampleCycles);
};

for (const { channel, volts, what, reading, at } of options.adc) {
  const set = () => {
    if (channel === 'temp') {
      temperatureVolts = volts;
    } else {
      analogVolts[channel] = volts;
    }
  };
  if (at === null) {
    set();
  } else {
    cpu.addClockEvent(() => {
      print(`input: ${what} (${reading})`);
      set();
    }, Math.round((at * CLOCK_HZ) / 1000));
  }
}

// ---- The ATmega32U4's USB port (tools/avr-sim/usb32u4.mjs) -------------------------------------------------------

const usb = U4 ? new Usb32u4(cpu, CLOCK_HZ, print, {
  host: options.usbHost, open: options.usbOpen, sends: options.usbSends, ports: options.usbPorts,
}) : null;

// --profile: the cycles of each instruction, by its address in bytes (avr8js counts the pc in words)
const profile = options.profile === null ? null : createProfile(options.profileFrom, options.profileWaits ?? []);

// With a serial device: once interrupts are allowed again, the chip runs one more instruction before it takes one
// (ATmega328P datasheet, Atmel-7810D 01/2015, 6.7: "the instruction following SEI will be executed before any pending
// interrupts", and one more after an interrupt's return). avr8js takes it at once. Compiled code counts on the chip's way
// after an OUT to SREG too: a function writes SPH, SREG, then SPL, and an interrupt between them, with the stack across a
// 256-byte boundary, pushes over what is there. Bytes that come all the time hit that sooner or later. Without a serial
// device a run is timed as it always was.
const chipDelay = options.serial.length > 0;

const end = Math.round((options.ms * CLOCK_HZ) / 1000);
let reason = `${options.ms} ms of simulated time have passed`;
let exitCode = 0;
const MARK=parseInt(process.env.MARK,16), NEXT=parseInt(process.env.NEXT,16), STEPN=+(process.env.STEPN??1); let on=false, left=-1, fired=0, seen=0, late=0;
let lowestStack = 0xffff, lowestAt = 0;
while (cpu.cycles < end) {
  const pc = cpu.pc;
  const opcode = program[pc];
  if (!loaded[pc]) {
    reason = `the program ran into flash the image does not fill, at pc ${hex(pc)}`;
    exitCode = 3;
    break;
  }

  if (opcode === BREAK) {
    // the runtime stops this way on a fatal error
    reason = `the program hit a breakpoint (break) at pc ${hex(pc)}, e.g. a division by zero`;
    exitCode = 3;
    break;
  }

  if (opcode === SLEEP && !(cpu.SREG & SREG_I)) {
    reason = 'the program has finished: the CPU sleeps with interrupts off, so nothing can wake it';
    break;
  }

  const before = cpu.cycles;
  const entered = profile === null ? 0 : cpu.SP;
  const off = chipDelay && !(cpu.SREG & SREG_I);
  avrInstruction(cpu);
  { const m=cpu.data[MARK]|cpu.data[MARK+1]<<8|cpu.data[MARK+2]<<16|cpu.data[MARK+3]<<24; globalThis.cn = m===globalThis.lm ? globalThis.cn+1 : 0; globalThis.lm=m; if (on && m>=0 && m!==globalThis.onm) { left=m*STEPN; globalThis.onm=m; } if (m>=0 && !on && globalThis.cn===2) { on=true; globalThis.onm=m; left=m*STEPN; seen++; cpu.data[0x6f]&=~4; } else if (m<0) { if (on && left>0) late++; on=false; left=-1; } if (on && left>=0 && --left<0) { if (cpu.SREG & SREG_I) { for (let q=0;q<4;q++) cpu.data[NEXT+q]=0; avrInterrupt(cpu, 24); fired++; } else left=0; } }
  if (cpu.SP < lowestStack) { lowestStack = cpu.SP; lowestAt = cpu.pc * 2; }
  if (!off || !(cpu.SREG & SREG_I)) {
    cpu.tick();
  }

  profile?.executed(pc * 2, cpu.cycles - before, cpu.SP, (before * 1e9) / CLOCK_HZ, entered);
  if (U4 && (cpu.data[MCUSR] & WDRF)) {
    // the watchdog reset the chip (avr8js's AVRWatchdog: the CPU back at 0, WDRF set): what Caterina would find
    const word = (address) => `0x${(cpu.data[address] | (cpu.data[address + 1] << 8)).toString(16).padStart(4, '0')}`;
    print(`watchdog reset: MCUSR WDRF set, the bootloader's key ${word(0x800)} at 0x0800 and ${word(0xafe)} at 0x0afe ` +
      `(RAMEND - 1); Caterina stays in its bootloader when it finds 0x7777 where it looks`);
    reason = 'the watchdog reset the chip';
    break;
  }
}

usb?.finish();
if (usb !== null && options.usbFile !== null) {
  writeFileSync(options.usbFile, Buffer.from(usb.consoleBytes));
}

if (usb !== null && usb.errors > 0 && exitCode === 0) {
  exitCode = 3;
}

// what the devices have not printed yet (an LCD that has not settled)
i2cDevices.forEach((device) => device.finish?.());
spiDevices.forEach(({ device }) => device.finish?.());
chains.forEach((chain) => chain.finish());

if (usartLine.length > 0) {
  print(`${USART}: ${Buffer.from(usartLine).toString('latin1')} (no line ending)`);
}

if (options.usart0 !== null) {
  writeFileSync(options.usart0, Buffer.from(usartBytes));
}

if (options.eepromFile !== null) {
  writeFileSync(options.eepromFile, eeprom.memory);
}

profile?.write(options.profile, (cpu.cycles * 1e9) / CLOCK_HZ);

print(`stopped: ${reason}`);
if (process.env.SK_RAM) writeFileSync(process.env.SK_RAM, cpu.data);
console.log(`rounds ${seen}, handler fired by the harness ${fired}, rounds over before it ${late}`);
console.log(`LOWEST SP 0x${lowestStack.toString(16)} at pc 0x${lowestAt.toString(16)}`);
process.exitCode = exitCode;
