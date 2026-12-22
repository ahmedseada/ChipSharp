// The simulated SPI parts whose --spi options take more than a chip select: values that change with time, or more pins
// (a display's DC, an e-paper's BUSY, a touch controller's PENIRQ). catalog.mjs hands an --spi value to parseSpiPart
// first and makes the device with makeSpiPart:
//
//     --spi <bus>=max6675@<cs>[=<temperature>]     a thermocouple converter (thermocouples.mjs): 25.75, or open
//     --spi <bus>=max31855@<cs>[=<temperature>]    the same: -0.25, or 100.75/25.0625 with the chip's own temperature
//                                                  after the /, or open, gnd or vcc for the thermocouple
//     --spi <bus>=xpt2046@<cs>[,<irq>][=<touch>]   a resistive touch screen (xpt2046.mjs): pressed at 1200/3000/400
//                                                  (x, y, the contact's ohms), or up
//     --spi <bus>=pcd8544@<cs>,<dc>[,<reset>][=<file.png>]   the Nokia 5110's 84x48 LCD (pcd8544.mjs), and a file for its
//                                                  picture at the end of the run
//     --spi <bus>=ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>]   an e-paper panel behind an SSD1680 (ssd1680.mjs), the
//                                                  2.13-inch one (ssd1680-290: the 2.9-inch one), and a file for what
//                                                  it shows, written at each refresh
//     --spi <bus>=gc9a01@<cs>,<dc>[,<reset>][=<file.png>]   a round 240x240 colour TFT (gc9a01.mjs), and a file for its
//                                                  picture at the end of the run
//     --spi <bus>=pn532@<ss>[=<card>]              an NFC reader (pn532.mjs), and what it is held to: ntag, none, classic, bank,
//                                                  long, blank, evil, records, badsum or mute
//     --spi <bus>=w5500@<cs>[,<reset>][=<word>,...]   an Ethernet chip whose sockets are sockets of the PC (w5500.mjs), with
//                                                  its words: 80:8080,lease:20,unplug@2000ms,...
//     --spi <bus>=ili9488@<cs>,<dc>[,<reset>][=<file.png>]   a 320x480 colour TFT (large-tft.mjs), three bytes a pixel, and a
//                                                  file for its picture at the end of the run (ili9488-ips: an IPS panel)
//     --spi <bus>=st7796@<cs>,<dc>[,<reset>][=<file.png>]   the same behind an ST7796S, two bytes a pixel (st7796-ips: an IPS
//                                                  panel; st7796-mirrored: one whose columns run the other way too)
//     --spi <bus>=ili9341@<cs>,<dc>[,<reset>][=<file.png>]   a smaller colour TFT (large-tft.mjs, whose PANELS has them all:
//                                                  ili9341, st7789 and st7735, and their other glasses)
//     --spi <bus>=ili9341-3wire@<cs>[,<reset>][=<file.png>]   the same by its 3-wire interface, with no D/C pin
//                                                  (three-wire.mjs): each of those panels, with -3wire after its name
//     --spi <bus>=sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<spreading factor>,<kHz>][,tcxo<millivolts>]   a LoRa radio
//                                                  and a second one in the air (sx1262.mjs): each packet a line
//
// A value is a list, each from its simulated time on: 25,open@500ms,30@1200ms. Each model is written from the part's
// datasheet, by the same hand as the driver it is for: it shows that the program and the driver work together on the
// chip's bus, not that the datasheet was read right. Only a real board shows that.

import { Max31855, Max6675, parseMax31855, parseMax6675 } from './thermocouples.mjs';
import { Gc9a01 } from './gc9a01.mjs';
import { LargeTft, PANELS } from './large-tft.mjs';
import { Pcd8544 } from './pcd8544.mjs';
import { Pn532OnSpi, PN532_OPTIONS } from './pn532.mjs';
import { parseTimeline } from './timeline.mjs';
import { Ssd1680 } from './ssd1680.mjs';
import { parseW5500, W5500 } from './w5500.mjs';
import { parseSx1262, Sx1262 } from './sx1262.mjs';
import { ThreeWire } from './three-wire.mjs';
import { parseTouch, Xpt2046 } from './xpt2046.mjs';

const TFT_NAMES = `<${Object.keys(PANELS).join('|')}>`;

// Each part: its pins after '@' in order (one that ends with '?' may be left out), what its value may be (parse gives
// null for one that is not valid; none: a file's name, or words of the part's own that valid takes), how the usage shows it,
// and what makes it: with the option's pins by name, the value's changes [{ at (ns), value }], the simulation ({ clock,
// report, watchLatch, pins }), and the file or the words (null for none).
const PARTS = {
  max6675: {
    pins: ['cs'], parse: parseMax6675, initial: '25', usage: 'max6675@<cs>[=<celsius|open>[@<ms>ms],...]',
    make: ({ cs }, changes, sim) => selected(sim, cs, new Max6675(changes, sim.clock, sim.report)),
  },
  max31855: {
    pins: ['cs'], parse: parseMax31855, initial: '25', usage: 'max31855@<cs>[=<celsius|open|gnd|vcc>[/<chip celsius>][@<ms>ms],...]',
    make: ({ cs }, changes, sim) => selected(sim, cs, new Max31855(changes, sim.clock, sim.report)),
  },
  xpt2046: {
    pins: ['cs', 'irq?'], parse: parseTouch, initial: 'up', usage: 'xpt2046@<cs>[,<irq>][=<x>/<y>/<ohms>|up[@<ms>ms],...]',
    make: ({ cs, irq }, changes, sim) => selected(sim, cs, new Xpt2046(changes, irq, sim.clock, sim.report, sim.pins)),
  },
  pcd8544: {
    pins: ['cs', 'dc', 'reset?'], usage: 'pcd8544@<cs>,<dc>[,<reset>][=<file.png>]',
    make: (pins, changes, sim, file) => selected(sim, pins.cs, new Pcd8544(pins, file, sim.report, sim)),
  },
  gc9a01: {
    pins: ['cs', 'dc', 'reset?'], usage: 'gc9a01@<cs>,<dc>[,<reset>][=<file.png>]',
    make: (pins, changes, sim, file) => selected(sim, pins.cs, new Gc9a01(pins, file, sim.report, sim)),
  },
  pn532: {
    pins: ['ss'], parse: (text) => (text === 'ntag' || PN532_OPTIONS.includes(text) ? text : null), initial: 'ntag',
    usage: `pn532@<ss>[=<ntag|${PN532_OPTIONS.join('|')}>]`,
    make: ({ ss }, changes, sim) => selected(sim, ss, new Pn532OnSpi(sim.clock, sim.report, changes[0].value)),
  },
  w5500: {
    pins: ['cs', 'reset?'], quiet: true, valid: (words) => parseW5500(words) !== null,
    usage: 'w5500@<cs>[,<reset>][=<port>:<PC port>|lease:<s>|nodhcp|dhcp|taken|unplug|plug|restart|any[@<ms>ms],...]',
    make: (pins, changes, sim, words) => selected(sim, pins.cs, new W5500(parseW5500(words), pins, sim.clock, sim.report, sim)),
  },
  ...Object.fromEntries([['ili9488', 'ILI9488', {}], ['ili9488-ips', 'ILI9488', { inverted: true }], ['st7796', 'ST7796', {}],
    ['st7796-ips', 'ST7796', { inverted: true }], ['st7796-mirrored', 'ST7796', { inverted: true, mirrored: true }]].map(([name, chip, glass]) => [name, {
    pins: ['cs', 'dc', 'reset?'], usage: `${name}@<cs>,<dc>[,<reset>][=<file.png>]`,
    make: (pins, changes, sim, file) => selected(sim, pins.cs,
      new LargeTft(chip, glass, pins, file, sim.clock, sim.report, sim)),
  }])),
  ...Object.fromEntries(Object.entries(PANELS).flatMap(([name, [chip, glass]]) => {
    const make = (pins, sim, file) => new LargeTft(chip, glass, pins, file, sim.clock, sim.report, sim);
    return [
      [name, {
        pins: ['cs', 'dc', 'reset?'], usage: `${TFT_NAMES}@<cs>,<dc>[,<reset>][=<file.png>]`,
        make: (pins, changes, sim, file) => selected(sim, pins.cs, make(pins, sim, file)),
      }],
      [`${name}-3wire`, {
        pins: ['cs', 'reset?'], usage: `${TFT_NAMES}-3wire@<cs>[,<reset>][=<file.png>]`,
        make: (pins, changes, sim, file) => selected(sim, pins.cs, new ThreeWire((p, s) => make(p, s, file), pins, sim)),
      }],
    ];
  })),
  sx1262: {
    pins: ['cs', 'busy', 'reset?', 'dio1?'], valid: (words) => parseSx1262(words) !== null,
    usage: 'sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<factor>,<kHz>][,tcxo<millivolts>]',
    make: (pins, changes, sim, words) => selected(sim, pins.cs, new Sx1262(pins, parseSx1262(words), sim.clock, sim.report, sim)),
  },
  ...Object.fromEntries([['ssd1680-213', [122, 250]], ['ssd1680-290', [128, 296]]].map(([name, size]) => [name, {
    pins: ['cs', 'dc', 'reset', 'busy'], usage: `${name}@<cs>,<dc>,<reset>,<busy>[=<file.png>]`,
    make: (pins, changes, sim, file) => selected(sim, pins.cs, new Ssd1680(size, pins, file, sim.clock, sim.report, sim)),
  }])),
};

export const SPI_PARTS_USAGE = [...new Set(Object.values(PARTS).map((part) => part.usage))].join('|');

// The device and the pin that selects it, told when its chip select goes high.
function selected(sim, cs, device) {
  sim.watchLatch(cs, () => device.deselect());
  return { device, select: cs };
}

// What an --spi value names when it is one of these parts, as catalog.mjs's parseSpiOption returns it; { error } when
// it is one of them and not valid; null when it is another device's.
export function parseSpiPart(value, buses, pinOf) {
  const match = /^(\d+)=([a-z0-9-]+)(?:@([A-Za-z0-9,]+))?(?:=(.+))?$/.exec(value);
  const part = match === null ? undefined : PARTS[match[2]];
  if (part === undefined) {
    return null;
  }

  const pins = (match[3] ?? '').split(',').map((text) => (/^[A-Za-z]*\d+$/.test(text) ? pinOf(text) : null));
  const needed = part.pins.filter((name) => !name.endsWith('?')).length;
  const changes = part.parse === undefined ? [] : parseTimeline(match[4] ?? part.initial, part.parse);
  if (!buses.includes(Number(match[1])) || pins.length < needed || pins.length > part.pins.length || pins.includes(null) ||
      changes === null || (part.valid !== undefined && !part.valid(match[4]))) {
    return { error: `--spi takes for a ${match[2]} <bus>=${part.usage}, not '${value}'.` };
  }

  return {
    kind: 'spi', bus: Number(match[1]), device: match[2], pin: pins[0], changes,
    file: part.parse === undefined ? match[4] ?? null : null,
    pins: Object.fromEntries(part.pins.map((name, i) => [name.replace('?', ''), pins[i] ?? null])),
  };
}

// Whether the part's chip select goes unprinted: a part that a program asks many thousand times a second would leave
// nothing else to see.
export function isQuietSpiPart(device) {
  return PARTS[device]?.quiet === true;
}

export function isSpiPart(device) {
  return device in PARTS;
}

// The device of an option of parseSpiPart's, and its select pin. sim.pins is how the simulator lets a part reach other
// pins of the chip: level(pin), whether the program drives it high, and drive(pin, high), as an --input does.
export function makeSpiPart(option, sim) {
  return PARTS[option.device].make(option.pins, option.changes, sim, option.file);
}
