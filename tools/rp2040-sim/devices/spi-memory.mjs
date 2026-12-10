// Memory chips on an SPI bus besides the W25Q flash (w25q.mjs): Microchip's 23-series serial SRAMs, the APS6404L SPI
// PSRAM, SPI FRAMs (Fujitsu's MB85RS, Cypress's FM25) and 25-series EEPROMs (Microchip's 25LC), each as its datasheet
// describes it. Each instruction is the bytes sent while its chip select is low: a read answers byte by byte, and a
// write (and every other instruction) is carried out when chip select goes high (deselect):
//
//     23k640, 23k256, 23lc512, 23lc1024   SRAM, 8 KB to 128 KB (DS22100C, DS20005142C): READ 03h, WRITE 02h with a
//                         16-bit address (24-bit on the 23LC1024), RDSR/RDMR 05h, WRSR/WRMR 01h; the mode in bits 7-6:
//                         byte (00, how the 23K parts start: one byte a read or write), page (10, 32 bytes, wrapping),
//                         sequential (01, how the 23LC parts start: on through the array, rolling over at its end)
//     aps6404             PSRAM, 8 MB (APS6404L-3SQR rev. 2.3): Reset Enable 66h then Reset 99h, Read ID 9Fh (three
//                         address bytes, then 0Dh, KGD 5Dh, EID 40h), Read 03h (up to 33 MHz), Fast Read 0Bh (a dummy
//                         byte), Write 02h, 24-bit addresses; 1 KB pages, which a burst crosses (linear burst) but should
//                         not, and chip select low for at most tCEM, 8 us, or the chip cannot refresh
//     fm25l04, mb85rs16, mb85rs64, mb85rs256, mb85rs512, mb85rs1m, mb85rs2m, mb85rs4m   FRAM, 512 bytes to 512 KB
//                         (MB85RS64, DS501-00012-7v2-E): WREN 06h, WRDI 04h, RDSR 05h, WRSR 01h, READ 03h, WRITE 02h;
//                         the address in one byte with A8 in the op-code's bit 3 (512 bytes), two (to 64 KB) or three; a
//                         WRITE needs WEL, is stored at once, and clears WEL; BP1-BP0 protect the upper quarter, half
//                         or all of the array
//     25lc010, 25lc040, 25lc160, 25lc256, 25lc512, 25lc1024   EEPROM, 128 bytes to 128 KB (DS20002131D), pages of
//                         16, 16, 16, 64, 128 and 256 bytes: the FRAM's instructions, and RDSR's WIP (bit 0); a WRITE
//                         needs WEL, stores its bytes within the address's page (wrapping past its end), then runs for
//                         5 ms (tWC; the datasheet's most is 5 or 6), WIP set and every instruction but RDSR ignored,
//                         then clears WEL and WIP; a write the protection refuses leaves WEL set (the model's choice)
//
// What each does is printed with the bus's name before it:
//
//     SPI0 23LC1024 mode sequential           a mode written
//     SPI0 23LC1024 write 0x01ff00, 128 bytes a write
//     SPI0 23K256 byte mode: a read or write of more than a byte takes the first only
//     SPI0 APS6404L reset                     the reset (66h then 99h)
//     SPI0 APS6404L read crossed a 1 KB page at 0x000400   (write too) a burst across a page
//     SPI0 APS6404L chip select low 9.6 us (40 bytes at 33333333 Hz): longer than tCEM, 8 us
//     SPI0 APS6404L read before the reset    a read or write before the power-up's reset
//     SPI0 APS6404L 12 writes, 14 reads, chip select low 5.8 us at most   at the end of the run
//     SPI0 MB85RS64 write 0x0100, 20 bytes    a write stored (refused: WEL clear, refused: protected)
//     SPI0 25LC256 write 0x0100, 64 bytes     a write stored (wrapped within its page; refused: protected)
//     SPI0 25LC256 status = 08                a status register written
//     SPI0 ... instruction 9fh is not modelled, SPI0 ... ignored: write in progress
//
// A device is made with the simulation's clock ({ nanos }) and report, which prints a line of the bus's. The simulator
// hands each device each byte with the bus's mode and, where it says it, its clock in hertz. With a file (--spi
// 0=mb85rs256@17=fram.bin), a memory starts with the file's bytes (the rest zeros) and they are written back to it when
// the run ends, so that a test can put a volume on it, or read the one the program made, after.

import { existsSync, readFileSync, writeFileSync } from 'node:fs';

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
  constructor(name, size, clock, report, file = null) {
    this.name = name;
    this.size = size;
    this.clock = clock;
    this.report = report;
    this.file = file;
    this.memory = new Uint8Array(size);
    if (file && existsSync(file)) {
      this.memory.set(readFileSync(file).subarray(0, size));
    }

    this.bytes = []; // what was sent since chip select went low
    this.said = new Set();
  }

  // The run ends: the array back to its file, if it has one.
  finish() {
    if (this.file) {
      writeFileSync(this.file, this.memory);
    }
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
  constructor(name, size, clock, report, file) {
    super(name, size, clock, report, file);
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

// The APS6404L (ESP-PSRAM64H, LY68L6400) in SPI mode.
const TCEM_NS = 8000;
const PAGE = 1024;

class Aps6404 extends SpiMemory {
  constructor(clock, report, file) {
    super('APS6404L', 8 << 20, clock, report, file);
    this.resetEnabled = false;
    this.ready = false; // the power-up's reset done
    this.started = 0; // when this instruction's first byte came
    this.hertz = 0;
    this.writes = 0;
    this.reads = 0;
    this.longest = 0; // the longest chip select low, nanoseconds
  }

  transfer(value, mode, hertz) {
    const index = this.bytes.length;
    if (index === 0) {
      this.started = this.clock.nanos;
    }

    if (mode !== 0) {
      this.once(`SPI mode ${mode}: the chip takes mode 0`);
    }

    this.hertz = hertz ?? 0;
    this.bytes.push(value & 0xff);
    const instruction = this.bytes[0];
    switch (instruction) {
      case 0x9f:
        return [0x0d, 0x5d, 0x40][index - 4] ?? (index >= 7 ? 0x00 : 0xff);
      case 0x03:
        if (this.hertz > 33e6) {
          this.once(`Read (03h) at ${this.hertz} Hz, above its 33 MHz`);
        }

        return index >= 4 ? this.memory[(this.address() + index - 4) % this.size] : 0xff;
      case 0x0b:
        return index >= 5 ? this.memory[(this.address() + index - 5) % this.size] : 0xff;
      default:
        return 0xff;
    }
  }

  deselect() {
    const sent = this.take();
    if (sent.length === 0) {
      return;
    }

    // chip select's time low: what the simulation took, or the bits at the bus's clock, whichever is longer
    const bus = this.hertz > 0 ? (sent.length * 8 * 1e9) / this.hertz : 0;
    const low = Math.max(this.clock.nanos - this.started, bus);
    this.longest = Math.max(this.longest, low);
    if (low > TCEM_NS) {
      this.report(`${this.name} chip select low ${(low / 1000).toFixed(1)} us (${sent.length} bytes at ${this.hertz} ` +
        `Hz): longer than tCEM, 8 us`);
    }

    const instruction = sent[0];
    const resetEnabled = this.resetEnabled;
    this.resetEnabled = false;
    switch (instruction) {
      case 0x66:
        this.resetEnabled = sent.length === 1;
        break;
      case 0x99:
        if (sent.length === 1 && resetEnabled) {
          this.ready = true;
          this.report(`${this.name} reset`);
        }

        break;
      case 0x9f:
        break;
      case 0x03:
      case 0x0b: {
        const header = instruction === 0x03 ? 4 : 5;
        if (sent.length > header) {
          this.reads++;
          this.check('read', sent, header);
        }

        break;
      }

      case 0x02:
        if (sent.length > 4) {
          this.writes++;
          this.check('write', sent, 4);
          const address = this.address(sent);
          for (let index = 4; index < sent.length; index++) {
            this.memory[(address + index - 4) % this.size] = sent[index];
          }
        }

        break;
      default:
        this.report(`${this.name} instruction ${hex(instruction)}h is not modelled`);
    }
  }

  // A read or write before the reset, or across a page.
  check(what, sent, header) {
    if (!this.ready) {
      this.once(`${what} before the reset`);
    }

    const first = this.address(sent);
    const last = first + sent.length - header - 1;
    if (Math.floor(first / PAGE) !== Math.floor(last / PAGE)) {
      this.report(`${this.name} ${what} crossed a 1 KB page at 0x${hex((Math.floor(first / PAGE) + 1) * PAGE, 6)}`);
    }
  }

  address(sent = this.bytes) {
    return (sent[1] << 16) | (sent[2] << 8) | sent[3];
  }

  finish() {
    super.finish();
    if (this.writes + this.reads > 0) {
      this.report(`${this.name} ${this.writes} writes, ${this.reads} reads, chip select low ` +
        `${(this.longest / 1000).toFixed(1)} us at most`);
    }
  }
}

// What the FRAMs and the EEPROMs share: WREN, WRDI, RDSR, READ, the status register's WPEN and BP1-BP0, WEL.
class Serial25 extends SpiMemory {
  constructor(name, size, clock, report, file) {
    super(name, size, clock, report, file);
    this.header = 1 + addressBytes(size);
    this.status = 0; // WPEN, BP1, BP0
    this.wel = false;
  }

  // The instruction with the 512-byte parts' A8 (bit 3) taken out.
  instruction(sent = this.bytes) {
    return this.size === 512 && (sent[0] & 0xf7) <= 0x03 ? sent[0] & 0xf7 : sent[0];
  }

  read(index) {
    return index >= this.header ? this.memory[(addressOf(this.bytes, this.size) + index - this.header) % this.size] : 0xff;
  }

  // Whether BP1-BP0 protect the address: 01 the upper quarter, 10 the upper half, 11 all.
  protects(address) {
    const bp = (this.status >> 2) & 3;
    return bp === 3 || (bp === 2 && address >= this.size / 2) || (bp === 1 && address >= (this.size / 4) * 3);
  }

  where(address) {
    return `0x${hex(address, this.size > 65536 ? 6 : 4)}`;
  }
}

// An SPI FRAM: a WRITE is stored as it comes, and clears WEL.
class Fram extends Serial25 {
  transfer(value) {
    const index = this.bytes.length;
    this.bytes.push(value & 0xff);
    if (index === 0) {
      return 0xff;
    }

    switch (this.instruction()) {
      case 0x05:
        return this.status | (this.wel ? 0x02 : 0);
      case 0x03:
        return this.read(index);
      default:
        return 0xff;
    }
  }

  deselect() {
    const sent = this.take();
    if (sent.length === 0) {
      return;
    }

    const instruction = this.instruction(sent);
    switch (instruction) {
      case 0x06:
        this.wel = sent.length === 1 || this.wel;
        break;
      case 0x04:
        this.wel = sent.length === 1 ? false : this.wel;
        break;
      case 0x01:
        if (sent.length === 2 && this.wel) {
          this.status = sent[1] & 0xfc;
          this.report(`${this.name} status = ${hex(this.status)}`);
        }

        this.wel = false;
        break;
      case 0x02: {
        if (sent.length <= this.header) {
          break;
        }

        const address = addressOf(sent, this.size);
        if (!this.wel) {
          this.report(`${this.name} write ${this.where(address)} refused: WEL clear`);
        } else if (this.protects(address)) {
          this.report(`${this.name} write ${this.where(address)} refused: protected`);
        } else {
          for (let index = this.header; index < sent.length; index++) {
            this.memory[(address + index - this.header) % this.size] = sent[index];
          }

          this.report(`${this.name} write ${this.where(address)}, ${sent.length - this.header} bytes`);
        }

        this.wel = false; // at chip select's rise after a WRITE, stored or not
        break;
      }

      case 0x03:
      case 0x05:
        break;
      default:
        this.report(`${this.name} instruction ${hex(sent[0])}h is not modelled`);
    }
  }
}

// A 25-series EEPROM: a WRITE within its page, then the write cycle.
const TWC_NS = 5e6;

class Eeprom25 extends Serial25 {
  constructor(name, size, page, clock, report, file) {
    super(name, size, clock, report, file);
    this.page = page;
    this.busyUntil = 0; // when the write cycle ends (nanoseconds); 0: none runs
  }

  busy() {
    if (this.busyUntil !== 0 && this.clock.nanos >= this.busyUntil) {
      this.busyUntil = 0;
      this.wel = false;
    }

    return this.busyUntil !== 0;
  }

  transfer(value) {
    const index = this.bytes.length;
    this.bytes.push(value & 0xff);
    if (index === 0) {
      return 0xff;
    }

    const instruction = this.instruction();
    if (instruction === 0x05) {
      const busy = this.busy(); // first: a write cycle that has ended clears WEL
      return this.status | (this.wel ? 0x02 : 0) | (busy ? 0x01 : 0);
    }

    return instruction === 0x03 && !this.busy() ? this.read(index) : 0xff;
  }

  deselect() {
    const sent = this.take();
    if (sent.length === 0) {
      return;
    }

    const instruction = this.instruction(sent);
    if (this.busy()) {
      if (instruction !== 0x05) {
        this.report(`${this.name} instruction ${hex(sent[0])}h ignored: write in progress`);
      }

      return;
    }

    switch (instruction) {
      case 0x06:
        this.wel = sent.length === 1 || this.wel;
        break;
      case 0x04:
        this.wel = sent.length === 1 ? false : this.wel;
        break;
      case 0x01:
        if (sent.length === 2 && this.wel) {
          this.status = sent[1] & 0x8c;
          this.report(`${this.name} status = ${hex(this.status)}`);
          this.busyUntil = this.clock.nanos + TWC_NS;
        }

        break;
      case 0x02: {
        if (sent.length <= this.header || !this.wel) {
          break;
        }

        const address = addressOf(sent, this.size);
        if (this.protects(address)) {
          this.report(`${this.name} write ${this.where(address)} refused: protected`);
          break;
        }

        // within the page: past its end the address wraps to the page's start
        const start = address & ~(this.page - 1);
        const count = sent.length - this.header;
        for (let index = 0; index < count; index++) {
          this.memory[start + ((address + index) & (this.page - 1))] = sent[this.header + index];
        }

        const wrapped = (address & (this.page - 1)) + count > this.page ? ' (wrapped within its page)' : '';
        this.report(`${this.name} write ${this.where(address)}, ${count} bytes${wrapped}`);
        this.busyUntil = this.clock.nanos + TWC_NS;
        break;
      }

      case 0x03:
      case 0x05:
        break;
      default:
        this.report(`${this.name} instruction ${hex(sent[0])}h is not modelled`);
    }
  }
}

// Each device an --spi option names: what makes it, with the simulation's clock and report, and the file of its bytes
// (null for none).
const SRAMS = { '23k640': 8192, '23k256': 32768, '23lc512': 65536, '23lc1024': 131072 };
const FRAMS = {
  fm25l04: 512, mb85rs16: 2048, mb85rs64: 8192, mb85rs256: 32768, mb85rs512: 65536, mb85rs1m: 131072,
  mb85rs2m: 262144, mb85rs4m: 524288,
};
const EEPROMS = {
  '25lc010': [128, 16], '25lc040': [512, 16], '25lc160': [2048, 16], '25lc256': [32768, 64], '25lc512': [65536, 128],
  '25lc1024': [131072, 256],
};

export const SPI_MEMORIES = {
  ...Object.fromEntries(Object.entries(SRAMS).map(([name, size]) =>
    [name, (clock, report, file) => new Sram23(name.toUpperCase(), size, clock, report, file)])),
  aps6404: (clock, report, file) => new Aps6404(clock, report, file),
  ...Object.fromEntries(Object.entries(FRAMS).map(([name, size]) =>
    [name, (clock, report, file) => new Fram(name.toUpperCase(), size, clock, report, file)])),
  ...Object.fromEntries(Object.entries(EEPROMS).map(([name, [size, page]]) =>
    [name, (clock, report, file) => new Eeprom25(name.toUpperCase(), size, page, clock, report, file)])),
};
