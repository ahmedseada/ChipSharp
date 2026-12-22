// The simulated devices of the I2C and SPI buses as both simulators put them on their chip's buses (buses.mjs here, for
// rp2040js; tools/avr-sim/run.mjs, for avr8js): the devices an --i2c or --spi option names, the options themselves, and
// what an I2C bus prints of each transfer. Plain JavaScript, with no simulator's package, so that tools/avr-sim imports
// it from here as it is.
//
//     --i2c <bus>:<address>=<device>     a device at an address (0x68 or 104) on an I2C bus:
//                                          mpu6050   accelerometer and gyroscope (mpu6050.mjs)
//                                          bmp280    pressure and temperature (bmp280.mjs)
//                                          lcd1602   a 16x2 character LCD on a PCF8574 backpack (lcd1602.mjs)
//                                          lcd2004   the same, 20x4
//                                          stuck     a device that holds the clock low for ever once addressed
//                                          ds1307[@<date>]  a real-time clock (ds1307.mjs), from the PC's time, or
//                                                    from a date (2026-11-27T18:00:00), or halted (@halted)
//                                          as5600[@<raw angle>|@none|@weak|@strong]  a magnetic angle sensor
//                                                    (as5600.mjs): its magnet still at a raw angle (0 to 4095), or
//                                                    missing, too weak, too strong
//                                          mb85rc04|mb85rc16|mb85rc64|mb85rc256|mb85rc512|mb85rc1m  an I2C FRAM
//                                                    (mb85rc.mjs), at its base address
//                                          ads1115   a 16-bit analog-to-digital converter (ads1115.mjs), its inputs'
//                                                    voltages from --adc <address>:A<n>=<volts>V[@<ms>ms]
//                                          qmc5883l[@overflow], hmc5883l[@overflow]  compasses (compasses.mjs)
//                                          adxl345   an accelerometer; ina226[@overflow]  a power monitor;
//                                                    max17048  a LiPo fuel gauge (motion-power.mjs)
//                                          mcp9808, lm75[@half], sht4x, bmp180  temperature (humidity, pressure)
//                                                    sensors (temperature.mjs)
//                                          tcs34725, apds9960[@up|@down|@left|@right]  colour (and proximity,
//                                                    gesture) sensors;
//                                                    max30102[@<beats a minute>]  a pulse sensor;
//                                                    vl53l0x[@<mm>|@none]  a distance sensor (optical.mjs)
//                                          pcf8563[@<date>|@halted]  a real-time clock; mcp4725  a 12-bit DAC;
//                                                    mpr121[@<touched electrodes>|@overcurrent]  a touch controller;
//                                                    pcf8575[@<pins held low>]  a 16-bit I/O expander (io-parts.mjs)
//                                          scd4x[@fast|@badcrc], sgp30[@badcrc], ens160[@warm|@new|@invalid|@nomisr|@noise]
//                                                    air sensors (air.mjs)
//                                          mlx90614[@badpec|@flag]  an infrared thermometer; veml7700[@<lux>],
//                                                    ltr390[@<lux>:<UV index x 100>]  light sensors (light-heat.mjs)
//                                          mpu9250[@6500|@overflow], bno055[@running|@failed|@reset]  motion sensors
//                                                    (motion-fusion.mjs)
//                                          pn532[@<a card>]  an NFC reader and what it is held to (pn532.mjs)
//                                          ht16k33[@<rows|matrix|digits>[-k<line>:<key>]...]  an LED driver with key
//                                                    scan (ht16k33.mjs): its memory as COM lines, an 8x8 matrix
//                                                    backpack or a 4-digit backpack, and keys held from the start
//                                          ssd1309[=<file.png>], ssd1327[=<file.png>]  a 128x64 OLED and a 128x128
//                                                    greyscale one (oleds.mjs): their state and rows of text, and a file
//                                                    for the picture at the end of the run
//     --spi <bus>=<device>[@<pin>]       a device on an SPI bus:
//                                          74hc595@<latch pin>   a shift register (shift-register.mjs)
//                                          loopback[@<chip select pin>]   RX wired to TX; with a pin, only while
//                                          the program holds that pin low
//                                          w25q16|w25q32|w25q64|w25q128@<chip select pin>[=<file>]   a serial NOR
//                                          flash (w25q.mjs), its bytes from the file and back to it at the end
//                                          ws2812|sk6812rgbw   a chain of RGB (RGBW) LEDs on TX (ws2812.mjs): the
//                                          colours of each frame, from the bus's bits
//                                          apa102   a chain of APA102 or SK9822 LEDs on the clock and TX (apa102.mjs):
//                                          the colours and brightness of each frame
//                                          <memory>@<chip select pin>[=<file>]   a memory chip (spi-memory.mjs lists
//                                          them), its bytes from the file and back to it at the end
//                                          mcp4822@<chip select pin>   a two-channel 12-bit DAC (mcp4822.mjs): each
//                                          write a line
//                                          <part>@<pins>[=<values>]   a part with more pins or values that change with
//                                          time (spi-parts.mjs lists them)
//                                          sdcard@<chip select pin>=<disk image>   an SD card (sd-card.mjs), its blocks
//                                          the file's, what the program writes back in it at the end
//                                          mcp2515@<chip select pin>=<crystal's MHz>,<bitrate>[,alone|,short]   a CAN
//                                          controller and a second node on its bus (mcp2515.mjs): each frame a line
//                                          sx1276@<chip select pin>=<hertz>[,<spreading factor>,<kHz>]   a LoRa radio
//                                          and a second one in the air (sx1276.mjs): each packet a line
//
// Every I2C address without a device leaves the controller without an answer (a NACK), as an empty bus does. A device
// is made with the simulation's clock ({ nanos, createAlarm(callback) }, whose alarms schedule(nanos) and cancel(), as
// rp2040js's clock has them) and the log, which prints a line with the simulated time.

import { Ads1115, parseDeviceAnalog } from './ads1115.mjs';
import { As5600, parseMagnet } from './as5600.mjs';
import { Bmp280 } from './bmp280.mjs';
import { Ds1307, parseStart } from './ds1307.mjs';
import { Lcd } from './lcd1602.mjs';
import { Mpu6050 } from './mpu6050.mjs';
import { Mb85rc, MB85RC_SIZES } from './mb85rc.mjs';
import { Mcp4822 } from './mcp4822.mjs';
import { Mcp2515, parseMcp2515 } from './mcp2515.mjs';
import { SdCard, sdCardImageError } from './sd-card.mjs';
import { Loopback, ShiftRegister } from './shift-register.mjs';
import { SPI_MEMORIES } from './spi-memory.mjs';
import { isQuietSpiPart, isSpiPart, makeSpiPart, parseSpiPart, SPI_PARTS_USAGE } from './spi-parts.mjs';
import { parseSx1276, Sx1276 } from './sx1276.mjs';
import { W25q, W25Q_DEVICES } from './w25q.mjs';
import { Ws2812 } from './ws2812.mjs';
import { Hmc5883l, Qmc5883l, parseCompass } from './compasses.mjs';
import { Adxl345, Ina226, Max17048 } from './motion-power.mjs';
import { Bmp180, Lm75, Mcp9808, Sht4x } from './temperature.mjs';
import { Apds9960, Max30102, Tcs34725, Vl53l0x, parseRange, parseRate, parseSwipe } from './optical.mjs';
import { Mcp4725, Mpr121, Pcf8563, Pcf8575, parsePins, parseTouched } from './io-parts.mjs';
import { AIR_OPTIONS, Ens160, Scd4x, Sgp30 } from './air.mjs';
import { Ltr390, Mlx90614, parseLux, parseSun, Veml7700 } from './light-heat.mjs';
import { Bno055, FUSION_OPTIONS, Mpu9250 } from './motion-fusion.mjs';
import { Pn532OnI2c, PN532_OPTIONS } from './pn532.mjs';
import { Ht16k33, parseHt16k33 } from './ht16k33.mjs';
import { Ssd1309, Ssd1327 } from './oleds.mjs';
import { Apa102 } from './apa102.mjs';

// A device that answers its address, then never lets the clock go: every transfer on its bus waits for it from then on.
class Stuck {
  constructor() {
    this.name = 'stuck';
    this.holdsClock = true;
  }
}

// Each device made for its address, with the simulation's clock and the log (the LCDs print what they show), what the
// option says after '@' (the DS1307's date, the AS5600's magnet), and every option (the ADS1115's inputs).
const I2C_DEVICES = {
  mpu6050: () => new Mpu6050(),
  bmp280: () => new Bmp280(),
  lcd1602: (address, clock, log) => new Lcd(address, 16, 2, clock, log),
  lcd2004: (address, clock, log) => new Lcd(address, 20, 4, clock, log),
  stuck: () => new Stuck(),
  ds1307: (address, clock, log, at) => new Ds1307(address, clock, log, at),
  as5600: (address, clock, log, at) => new As5600(address, log, at),
  ...Object.fromEntries(Object.entries(MB85RC_SIZES).map(([name, size]) => [name, (address) => new Mb85rc(name, address, size)])),
  ads1115: (address, clock, log, at, options) => new Ads1115(address, clock, log, options),
  qmc5883l: (address, clock, log, at) => new Qmc5883l(address, clock, log, at),
  hmc5883l: (address, clock, log, at) => new Hmc5883l(address, clock, log, at),
  adxl345: (address, clock, log) => new Adxl345(address, clock, log),
  ina226: (address, clock, log, at) => new Ina226(address, clock, log, at),
  max17048: (address, clock, log) => new Max17048(address, log),
  mcp9808: (address, clock, log) => new Mcp9808(address, clock, log),
  lm75: (address, clock, log, at) => new Lm75(address, log, at),
  sht4x: (address, clock, log) => new Sht4x(address, clock, log),
  bmp180: (address, clock, log) => new Bmp180(address, clock, log),
  tcs34725: (address, clock, log) => new Tcs34725(address, clock, log),
  apds9960: (address, clock, log, at) => new Apds9960(address, clock, log, at),
  max30102: (address, clock, log, at) => new Max30102(address, clock, log, at),
  vl53l0x: (address, clock, log, at) => new Vl53l0x(address, clock, log, at),
  pcf8563: (address, clock, log, at) => new Pcf8563(address, clock, log, at),
  mcp4725: (address, clock, log) => new Mcp4725(address, clock, log),
  mpr121: (address, clock, log, at) => new Mpr121(address, clock, log, at),
  pcf8575: (address, clock, log, at) => new Pcf8575(address, log, at),
  scd4x: (address, clock, log, at) => new Scd4x(address, clock, log, at),
  sgp30: (address, clock, log, at) => new Sgp30(address, clock, log, at),
  ens160: (address, clock, log, at) => new Ens160(address, clock, log, at),
  mlx90614: (address, clock, log, at) => new Mlx90614(address, clock, at),
  veml7700: (address, clock, log, at) => new Veml7700(address, clock, log, at),
  ltr390: (address, clock, log, at) => new Ltr390(address, clock, log, at),
  mpu9250: (address, clock, log, at) => new Mpu9250(address, clock, log, at),
  bno055: (address, clock, log, at) => new Bno055(address, clock, log, at),
  pn532: (address, clock, log, at) => new Pn532OnI2c(clock, log, at),
  ht16k33: (address, clock, log, at) => new Ht16k33(address, clock, log, at),
  ssd1309: (address, clock, log, at, options, file) => new Ssd1309(address, clock, log, file),
  ssd1327: (address, clock, log, at, options, file) => new Ssd1327(address, clock, log, file),
};

// The devices that take a file after a second '=' (the picture at the end of the run).
const I2C_FILES = new Set(['ssd1309', 'ssd1327']);

// An --adc value for a device's input (an ADS1115's: 0x48:A0=1.25V), which each simulator's --adc hands on to the
// device with the bus options: { kind: 'analog', ... }; null for a pin's --adc, { error } when it is not valid.
export { parseDeviceAnalog };

// What may follow '@' for each device that takes it: true when the text is one of them.
const I2C_AT = {
  ds1307: (text) => parseStart(text) !== null,
  as5600: (text) => parseMagnet(text) !== null,
  qmc5883l: (text) => parseCompass(text) !== null,
  hmc5883l: (text) => parseCompass(text) !== null,
  ina226: (text) => text === 'overflow',
  lm75: (text) => text === 'half',
  apds9960: (text) => parseSwipe(text) !== null,
  max30102: (text) => parseRate(text) !== null,
  vl53l0x: (text) => parseRange(text) !== null,
  pcf8563: (text) => parseStart(text) !== null,
  mpr121: (text) => parseTouched(text) !== null,
  pcf8575: (text) => parsePins(text) !== null,
  scd4x: (text) => AIR_OPTIONS.scd4x.includes(text),
  sgp30: (text) => AIR_OPTIONS.sgp30.includes(text),
  ens160: (text) => AIR_OPTIONS.ens160.includes(text),
  mlx90614: (text) => ['badpec', 'flag'].includes(text),
  veml7700: (text) => parseLux(text) !== null,
  ltr390: (text) => parseSun(text) !== null,
  mpu9250: (text) => FUSION_OPTIONS.mpu9250.includes(text),
  bno055: (text) => FUSION_OPTIONS.bno055.includes(text),
  pn532: (text) => PN532_OPTIONS.includes(text),
  ht16k33: (text) => parseHt16k33(text) !== null,
};

// What the devices above take after '@', besides the DS1307 and the AS5600, for the message of one that is not valid.
const I2C_AT_TAKES = {
  qmc5883l: 'overflow',
  hmc5883l: 'overflow',
  ina226: 'overflow',
  lm75: 'half',
  apds9960: 'up, down, left or right',
  max30102: 'a pulse in beats a minute (30 to 240)',
  vl53l0x: 'a distance in millimetres (0 to 2000) or none',
  pcf8563: 'a date from 2000 to 2099 (2026-12-22T18:00:00) or halted',
  mpr121: 'the touched electrodes as a number (0 to 4095: 5 for electrodes 0 and 2) or overcurrent',
  pcf8575: 'the pins held low as a number (0 to 65535: 32768 for P17)',
  scd4x: 'fast or badcrc',
  sgp30: 'badcrc',
  ens160: 'warm, new, invalid, nomisr or noise',
  mlx90614: 'badpec or flag',
  veml7700: 'a light in lux (0 to 140000)',
  ltr390: 'a light in lux and a UV index in hundredths (200:550)',
  mpu9250: '6500 or overflow',
  bno055: 'running, failed or reset',
  pn532: `a card (${PN532_OPTIONS.join(', ')})`,
  ht16k33: 'rows, matrix or digits and keys held as k<line>:<key> (k0:1), joined by - (digits-k0:1)',
};

// The usage of the two options, for a chip with the buses given (e.g. [0, 1]).
export function busUsage(buses) {
  const bus = buses.length === 1 ? `${buses[0]}` : '<bus>';
  return `[--i2c ${bus}:<address>=<mpu6050|bmp280|lcd1602|lcd2004|stuck|ds1307[@<date>]|as5600[@<angle>]|mb85rc04..mb85rc1m|ads1115|${I2C_MORE}>]... ` +
    `[--spi ${bus}=<74hc595@<pin>|loopback[@<pin>]|w25q16..w25q128@<pin>[=<file>]|ws2812|sk6812rgbw|apa102|<memory>@<pin>[=<file>]|mcp4822@<pin>|sdcard@<pin>=<image>|mcp2515@<pin>=<MHz>,<bitrate>[,alone|,short]|sx1276@<pin>=<hertz>[,<factor>,<kHz>]>]...` +
    `[--spi ${bus}=<${SPI_PARTS_USAGE}>]...`;
}

// The devices from compasses.mjs, motion-power.mjs, temperature.mjs, optical.mjs and io-parts.mjs, and from air.mjs,
// light-heat.mjs, motion-fusion.mjs and pn532.mjs, for the usage.
const I2C_MORE = 'qmc5883l|hmc5883l|adxl345|ina226|max17048|mcp9808|lm75|sht4x|bmp180|tcs34725|apds9960|max30102|vl53l0x|' +
  'pcf8563|mcp4725|mpr121|pcf8575|scd4x|sgp30|ens160|mlx90614|veml7700|ltr390|mpu9250|bno055|pn532|' +
  'ht16k33[@<rows|matrix|digits>[-k<line>:<key>]]|ssd1309[=<file.png>]|ssd1327[=<file.png>]';

// "0 or 1", or "0".
function busList(buses) {
  return buses.length === 1 ? `${buses[0]}` : `${buses.slice(0, -1).join(', ')} or ${buses.at(-1)}`;
}

// The device an --i2c value names, e.g. "0:0x68=mpu6050", for a chip with the I2C buses given; { error } when it is not
// valid.
export function parseI2cOption(value, buses) {
  const match = /^(\d+):(0x[0-9a-fA-F]+|\d+)=([a-z0-9]+)(?:@([0-9a-zA-Z:-]+))?(?:=(.+))?$/.exec(value);
  const address = match === null ? NaN : Number(match[2]);
  if (match === null || !buses.includes(Number(match[1])) || !(address >= 0 && address <= 0x7f) ||
      !(match[3] in I2C_DEVICES)) {
    return { error: `--i2c takes a bus (${busList(buses)}), an address from 0 to 0x7f and a device ` +
      `(${Object.keys(I2C_DEVICES).join(', ')}), e.g. ${buses[0]}:0x68=mpu6050, not '${value}'.` };
  }

  if (match[5] !== undefined && !I2C_FILES.has(match[3])) {
    return { error: `--i2c takes a file after a second '=' only for ${[...I2C_FILES].join(' and ')}, not '${value}'.` };
  }

  if (match[4] !== undefined && match[3] in I2C_AT_TAKES && !I2C_AT[match[3]](match[4])) {
    return { error: `--i2c takes after '@' for a ${match[3]} ${I2C_AT_TAKES[match[3]]}, not '${value}'.` };
  }

  if (match[4] !== undefined && !(I2C_AT[match[3]]?.(match[4]) ?? false)) {
    return { error: `--i2c takes after '@' a date for a ds1307, from 2000 to 2099 (2026-11-27T18:00:00, or halted), ` +
      `or a magnet for an as5600 (a raw angle from 0 to 4095, none, weak or strong), not '${value}'.` };
  }

  return { kind: 'i2c', bus: Number(match[1]), address, device: match[3], at: match[4] ?? null, file: match[5] ?? null };
}

// The device an --spi value names, e.g. "0=74hc595@17" or "0=w25q32@17=flash.bin", for a chip with the SPI buses
// given; pinOf(text) is the chip's pin a name or number stands for (null when it has none), example a pin as the chip
// names it. { error } when the value is not valid.
export function parseSpiOption(value, buses, pinOf, example) {
  const part = parseSpiPart(value, buses, pinOf);
  if (part !== null) {
    return part;
  }

  const names = ['74hc595', 'loopback', 'w25q16', 'w25q32', 'w25q64', 'w25q128', 'ws2812', 'sk6812rgbw', 'apa102', 'mcp4822', 'sdcard', 'mcp2515', 'sx1276',
    ...Object.keys(SPI_MEMORIES)];
  const match = new RegExp(`^(\\d+)=(${names.join('|')})(?:@([A-Za-z]*\\d+))?(?:=(.+))?$`).exec(value);
  const pin = match === null || match[3] === undefined ? null : pinOf(match[3]);
  const flash = match !== null && match[2] in W25Q_DEVICES;
  const memory = match !== null && match[2] in SPI_MEMORIES;
  const leds = match !== null && (match[2] === 'ws2812' || match[2] === 'sk6812rgbw' || match[2] === 'apa102');
  const card = match !== null && match[2] === 'sdcard';
  const controller = match !== null && (match[2] === 'mcp2515' || match[2] === 'sx1276');
  if (match === null || !buses.includes(Number(match[1])) || (match[3] !== undefined && pin === null) ||
      ((match[2] === '74hc595' || match[2] === 'mcp4822' || flash || memory || card || controller) && pin === null) ||
      (match[4] !== undefined && !flash && !memory && !card && !controller) || (card && match[4] === undefined) ||
      (controller && (match[2] === 'mcp2515' ? parseMcp2515 : parseSx1276)(match[4]) === null) ||
      (leds && match[3] !== undefined)) {
    return { error: `--spi takes a bus (${busList(buses)}) and a device: 74hc595@<its latch pin>, loopback, maybe ` +
      `@<its chip select pin>, w25q16, w25q32, w25q64 or w25q128@<its chip select pin>, maybe =<a file of its ` +
      `bytes>, a memory@<its chip select pin> (${Object.keys(SPI_MEMORIES).join(', ')}), maybe =<a file of its bytes>, ` +
      `mcp4822@<its chip select pin>, sdcard@<its chip select pin>=<a disk image>, mcp2515@<its chip select pin>=<its crystal, 8 or 16>,` +
      `<the bus's bitrate>, maybe ,alone or ,short, sx1276@<its chip select pin>=<the other radio's hertz>, maybe ` +
      `,<spreading factor>,<kHz>, or ws2812, sk6812rgbw or apa102 ` +
      `(no pin: the LEDs take every byte), e.g. ${buses[0]}=74hc595@${example}, not '${value}'.` };
  }

  const unusable = card ? sdCardImageError(match[4]) : null;
  if (unusable !== null) {
    return { error: `--spi sdcard takes a disk image, and '${match[4]}' ${unusable}.` };
  }

  return { kind: 'spi', bus: Number(match[1]), device: match[2], pin, file: match[4] ?? null };
}

// The I2C devices the options put on the bus, by address.
export function makeI2cDevices(options, bus, clock, log) {
  const devices = new Map();
  for (const option of options.filter((o) => o.kind === 'i2c' && o.bus === bus)) {
    // a device that answers several addresses (an I2C FRAM's upper address bits) gives a view for each
    const device = I2C_DEVICES[option.device](option.address, clock, log, option.at, options, option.file ?? null);
    for (const [address, view] of device.views ?? [[option.address, device]]) {
      devices.set(address, view);
    }
  }

  return devices;
}

// The SPI devices the options put on the bus: { device, select }, select the pin that must be low for the device to
// answer (null: always). A shift register's latch, and a flash's chip select, are watched with watchLatch(pin,
// latched), which calls latched when the pin goes high; report prints a line of the bus's (the shift register's
// outputs, what the flash does, the LEDs' colours); clock is the simulation's (the flash's busy times, the LEDs'
// reset). The simulator hands each device each byte with the bus's mode and, where it says it, its clock in hertz.
// pins is how a part reaches other pins of the chip (spi-parts.mjs: a display's DC, a busy or interrupt line).
export function makeSpiDevices(options, bus, report, watchLatch, clock, pins = null) {
  const devices = [];
  for (const option of options.filter((o) => o.kind === 'spi' && o.bus === bus)) {
    if (isSpiPart(option.device)) {
      devices.push(makeSpiPart(option, { clock, report, watchLatch, pins }));
    } else if (option.device === 'loopback') {
      devices.push({ device: new Loopback(), select: option.pin });
    } else if (option.device === 'apa102') {
      // the LEDs take every byte on TX, a frame at a time
      devices.push({ device: new Apa102(clock, report), select: null });
    } else if (option.device === 'ws2812' || option.device === 'sk6812rgbw') {
      // the LEDs take every byte on TX, and show a frame once the line has been low for the reset time
      devices.push({ device: new Ws2812(option.device === 'sk6812rgbw', clock, report), select: null });
    } else if (option.device === 'mcp4822') {
      // the DAC takes the bits sent while its chip select is low and carries a write out when it goes high
      const dac = new Mcp4822(report);
      watchLatch(option.pin, () => dac.deselect());
      devices.push({ device: dac, select: option.pin });
    } else if (option.device === 'sdcard') {
      // the card takes a command, and what follows it, while its chip select is low
      const card = new SdCard(option.file, clock, report);
      watchLatch(option.pin, () => card.deselect());
      devices.push({ device: card, select: option.pin });
    } else if (option.device === 'mcp2515') {
      // the CAN controller takes an instruction, and what follows it, while its chip select is low
      const can = new Mcp2515(parseMcp2515(option.file), clock, report);
      watchLatch(option.pin, () => can.deselect());
      devices.push({ device: can, select: option.pin });
    } else if (option.device === 'sx1276') {
      // the radio takes an address, and what follows it, while its chip select is low
      const radio = new Sx1276(parseSx1276(option.file), clock, report);
      watchLatch(option.pin, () => radio.deselect());
      devices.push({ device: radio, select: option.pin });
    } else if (option.device in SPI_MEMORIES) {
      // a memory takes the bytes sent while its chip select is low and carries out a write when it goes high
      const memory = SPI_MEMORIES[option.device](clock, report, option.file);
      watchLatch(option.pin, () => memory.deselect());
      devices.push({ device: memory, select: option.pin });
    } else if (option.device in W25Q_DEVICES) {
      // the flash takes the bytes sent while its chip select is low and carries the instruction out when it goes high
      const flash = new W25q(W25Q_DEVICES[option.device], option.file, clock, report);
      watchLatch(option.pin, () => flash.deselect());
      devices.push({ device: flash, select: option.pin });
    } else {
      // the shift register takes every byte; its latch pin shows them
      const register = new ShiftRegister(option.pin, report);
      watchLatch(option.pin, () => register.latched());
      devices.push({ device: register, select: null });
    }
  }

  return devices;
}

// The chip selects whose highs and lows a simulator does not print (spi-parts.mjs says of which parts), as pinOf gave them.
export function quietPins(options) {
  return options.filter((option) => option.kind === 'spi' && isQuietSpiPart(option.device)).map((option) => option.pin);
}

function hex(value) {
  return value.toString(16).padStart(2, '0');
}

// An I2C bus with its devices, as the chip's controller drives it, which prints what happens on it:
//
//     I2C0 100000 Hz                     the clock the program set, when a transfer first uses it
//     I2C0 0x68 write 75, read 68        a transfer, from its start to its stop: the bytes each way, in hex, each
//                                        part after a repeated start after a comma
//     I2C0 0x23 write: no answer         nothing answered the address
//     I2C0 0x68 write 6b 00 (refused)    the device refused a byte
//     I2C0 0x50 write: the stuck device holds the clock low
//
// The simulator calls start at a start or repeated start, connect with the address, write and read for each byte, and
// stop at the stop.
export class I2cBus {
  constructor(name, devices, log) {
    this.name = name;
    this.devices = devices;
    this.log = log;
    this.parts = null; // the transfer so far: each part from a (repeated) start
    this.address = 0;
    this.device = null;
    this.frequency = null;
  }

  start() {
    this.parts ??= [];
  }

  // The device at address answers (true) or not (false), for a read or a write, at the bus's clock (hertz); null when
  // it holds the clock low, and the controller never hears from it.
  connect(address, read, hertz) {
    if (hertz !== this.frequency) {
      this.log(`${this.name} ${hertz} Hz`);
      this.frequency = hertz;
    }

    this.parts ??= [];
    this.address = address;
    this.device = this.devices.get(address) ?? null;
    if (this.device?.holdsClock) {
      this.log(`${this.name} 0x${hex(address)} ${read ? 'read' : 'write'}: the ${this.device.name} device holds the ` +
        'clock low');
      return null;
    }

    const answered = this.device !== null && this.device.start(read);
    this.parts.push({ read, answered, bytes: [], refused: false });
    return answered;
  }

  // A byte the controller writes: true when the device took it.
  write(value) {
    const part = this.parts.at(-1);
    const taken = this.device.write(value);
    part.bytes.push(value);
    part.refused = !taken;
    return taken;
  }

  // The byte the device sends.
  read() {
    const value = this.device.read() & 0xff;
    this.parts.at(-1).bytes.push(value);
    return value;
  }

  stop() {
    this.device?.stop?.();
    if (this.parts !== null && this.parts.length > 0) {
      const text = this.parts.map((part) => (part.read ? 'read' : 'write') + (!part.answered ? ': no answer'
        : part.bytes.map((value) => ' ' + hex(value)).join('') + (part.refused ? ' (refused)' : '')));
      this.log(`${this.name} 0x${hex(this.address)} ${text.join(', ')}`);
    }

    this.parts = null;
    this.device = null;
  }
}
