// Memory chips on an SPI bus besides the W25Q flash (w25q.mjs): Microchip's 23-series serial SRAMs, as their
// datasheets describe them. Each instruction is the bytes sent while its chip select is low: a read answers byte by
// byte, and a write (and every other instruction) is carried out when chip select goes high (deselect):
//
//     23k640, 23k256, 23lc512, 23lc1024   SRAM, 8 KB to 128 KB (DS22100C, DS20005142C): READ 03h, WRITE 02h with a
//                         16-bit address (24-bit on the 23LC1024), RDSR/RDMR 05h, WRSR/WRMR 01h; the mode in bits 7-6:
//                         byte (00, how the 23K parts start: one byte a read or write), page (10, 32 bytes, wrapping),
//                         sequential (01, how the 23LC parts start: on through the array, rolling over at its end)
//
// What each does is printed with the bus's name before it:
//
//     SPI0 23LC1024 mode sequential           a mode written
//     SPI0 23LC1024 write 0x01ff00, 128 bytes a write
//     SPI0 23K256 byte mode: a read or write of more than a byte takes the first only
//     SPI0 ... instruction 9fh is not modelled
//
// A device is made with the simulation's clock ({ nanos }) and report, which prints a line of the bus's. The simulator
// hands each device each byte with the bus's mode and, where it says it, its clock in hertz.

function hex(value, digits = 2) {
  return value.toString(16).padStart(digits, '0');
}

// The address bytes of a memory of a size: one up to 512 bytes, two up to 64 KB, three above.
function addressBytes(size) {
  return size <= 512 ? 1 : size <= 65536 ? 2 : 3;
}

// The address a READ or WRITE names: its bytes after the instruction, with A8 from the instruction's bit 3 on the
// 512-byte parts, the bits above the array ignored.
function addressOf(bytes, size) {
  const count = addressBytes(size);
  let address = 0;
  for (let i = 1; i <= count; i++) {
    address = (address << 8) | bytes[i];
  }

  if (size === 512) {
    address |= (bytes[0] & 0x08) << 5;
  }

  return address & (size - 1);
}

class SpiMemory {
  constructor(name, size, clock, report) {
    this.name = name;
    this.size = size;
    this.clock = clock;
    this.report = report;
    this.memory = new Uint8Array(size);
    this.bytes = []; // what was sent since chip select went low
    this.said = new Set();
  }

  // A line said once.
  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`${this.name} ${text}`);
    }
  }

  // Chip select high: what was sent, and a new instruction from the next byte on.
  take() {
    const sent = this.bytes;
    this.bytes = [];
    return sent;
  }
}

// A 23-series serial SRAM.
class Sram23 extends SpiMemory {
  constructor(name, size, clock, report) {
    super(name, size, clock, report);
    this.header = 1 + addressBytes(size);
    this.hold = size <= 32768; // the 23K parts' HOLD bit (0)
    this.mode = size <= 32768 ? 0x00 : 0x40;
  }

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 20e6) {
      this.once(`clock ${hertz} Hz, above its 20 MHz`);
    }

    const index = this.bytes.length;
    this.bytes.push(value & 0xff);
    const instruction = this.bytes[0];
    if (instruction === 0x05 && index >= 1) {
      return this.mode;
    }

    if (instruction === 0x03 && index >= this.header) {
      const at = this.place(addressOf(this.bytes, this.size), index - this.header);
      return at === null ? 0xff : this.memory[at];
    }

    return 0xff;
  }

  deselect() {
    const sent = this.take();
    if (sent.length === 0) {
      return;
    }

    const instruction = sent[0];
    if (instruction === 0x01 && sent.length === 2) {
      this.mode = sent[1] & (this.hold ? 0xc1 : 0xc0);
      this.report(`${this.name} mode ${['byte', 'sequential', 'page', 'reserved'][this.mode >> 6]}`);
    } else if (instruction === 0x02 && sent.length > this.header) {
      const address = addressOf(sent, this.size);
      for (let index = this.header; index < sent.length; index++) {
        const at = this.place(address, index - this.header);
        if (at !== null) {
          this.memory[at] = sent[index];
        }
      }

      this.report(`${this.name} write 0x${hex(address, this.size > 65536 ? 6 : 4)}, ${sent.length - this.header} bytes`);
    } else if (instruction !== 0x03 && instruction !== 0x05) {
      this.report(`${this.name} instruction ${hex(instruction)}h is not modelled`);
    }

    if ((instruction === 0x02 || instruction === 0x03) && (this.mode & 0xc0) === 0 && sent.length > this.header + 1) {
      this.once('byte mode: a read or write of more than a byte takes the first only');
    }
  }

  // Where a read's or write's byte goes, by the mode: byte mode the first only, page mode within 32 bytes, sequential
  // mode on, rolling over at the end; null: nowhere.
  place(address, index) {
    switch (this.mode & 0xc0) {
      case 0x00:
        return index === 0 ? address : null;
      case 0x80:
        return (address & ~31) | ((address + index) & 31);
      default:
        return (address + index) % this.size;
    }
  }
}

// Each device an --spi option names: what makes it, with the simulation's clock and report.
const SRAMS = { '23k640': 8192, '23k256': 32768, '23lc512': 65536, '23lc1024': 131072 };

export const SPI_MEMORIES = {
  ...Object.fromEntries(Object.entries(SRAMS).map(([name, size]) =>
    [name, (clock, report) => new Sram23(name.toUpperCase(), size, clock, report)])),
};
