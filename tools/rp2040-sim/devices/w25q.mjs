// A Winbond W25Q serial NOR flash on an SPI bus, the W25Q16JV to the W25Q128JV (2 to 16 MB, 3-byte addresses), as their
// datasheets describe it (W25Q16JV rev. H, W25Q32JV rev. G, W25Q64JV rev. J, W25Q128JV rev. F; the sections are the
// W25Q128JV's). Each instruction is the bytes sent while its chip select is low, and is carried out when chip select
// goes high (deselect), as the chip runs a program, an erase or a status write only then (8.2.13 to 8.2.18):
//
//     9Fh JEDEC ID        EFh, 40h, then the capacity: 15h (W25Q16) to 18h (W25Q128) (8.1.1)
//     03h Read Data       three address bytes, then the bytes from there on (8.2.6)
//     0Bh Fast Read       three address bytes, a dummy byte, then the bytes (8.2.7)
//     02h Page Program    three address bytes and 1 to 256 bytes: bits from 1 to 0 only, the address wrapping to the
//                         page's start past its end, and past 256 bytes the last 256 sent (8.2.13)
//     20h, 52h, D8h       Sector (4 KB), Block (32 KB), Block (64 KB) Erase of the one that holds the address: to FFh
//     C7h, 60h            Chip Erase
//     06h, 04h            Write Enable, Write Disable: WEL (Status Register-1 bit 1)
//     05h, 35h, 15h       Read Status Register-1, -2, -3, repeated for as long as chip select stays low
//     01h, 31h, 11h       Write Status Register-1 (and -2, with a second byte), -2, -3: non-volatile
//     B9h, ABh            Power-down (then all but ABh ignored), Release Power-down (with 3 dummy bytes, the ID:
//                         14h to 17h)
//
// A program, an erase and a status write need WEL; each then runs for the datasheet's typical time (9.6: tPP 0.4 ms,
// tSE 45 ms, tBE1 120 ms, tBE2 150 ms, tW 10 ms, tCE 5 s for each 2 MB) on the simulation's clock, with BUSY (bit 0)
// set and every instruction but a status read ignored, then clears WEL. Status Register-1 holds SRP, SEC, TB and
// BP2-BP0; -2 SUS, CMP, LB3-LB1 (one-time: set, they stay set), QE (fixed at 1, as on the IQ and JQ parts) and SRL;
// -3 DRV1, DRV0 (25 % from the start) and WPS. /WP is high (the modules pull it up), so SRP locks nothing; SRL does.
// Protection: BP2-BP0 111 with CMP 0, or 000 with CMP 1, protect all the array, 000 with CMP 0 or 111 with CMP 1 none of
// it (the protection tables); a program or erase of a protected area is not carried out and leaves WEL set (the
// datasheets do not say what WEL does then: the model's choice). Another BP setting is said once and taken as none.
//
// What it does is printed with the bus's name before it:
//
//     SPI0 W25Q32 erase sector 0x001000          an erase (sector, block32, block64, chip) carried out
//     SPI0 W25Q32 program 0x001000, 256 bytes    a page program carried out
//     SPI0 W25Q32 status 1 = 1c                  a status register written
//     SPI0 W25Q32 program 0x000100 refused: protected   a program or erase the protection refused
//     SPI0 W25Q32 power-down, SPI0 W25Q32 released     power-down and its release
//
// With a file (--spi 0=w25q32@17=flash.bin), the array starts with the file's bytes (the rest FFh) and is written back
// to it when the run ends, so that a test can put a volume on it and read it after.

import { existsSync, readFileSync, writeFileSync } from 'node:fs';

const NAMES = { 0x15: 'W25Q16', 0x16: 'W25Q32', 0x17: 'W25Q64', 0x18: 'W25Q128' };

// The capacity byte of a device the option names: w25q16 to w25q128.
export const W25Q_DEVICES = { w25q16: 0x15, w25q32: 0x16, w25q64: 0x17, w25q128: 0x18 };

// the typical times, in nanoseconds
const MS = 1e6;
const PROGRAM_NS = 0.4 * MS;
const STATUS_NS = 10 * MS;
const ERASES = { 0x20: [4096, 45 * MS, 'sector'], 0x52: [32768, 120 * MS, 'block32'], 0xd8: [65536, 150 * MS, 'block64'] };

function hex(value, digits = 2) {
  return value.toString(16).padStart(digits, '0');
}

export class W25q {
  constructor(capacity, file, clock, report) {
    this.name = NAMES[capacity];
    this.capacity = capacity;
    this.size = 1 << capacity;
    this.file = file;
    this.clock = clock;
    this.report = report;
    this.memory = new Uint8Array(this.size).fill(0xff);
    if (file && existsSync(file)) {
      const bytes = readFileSync(file);
      this.memory.set(bytes.subarray(0, this.size));
    }

    this.bytes = []; // what was sent since chip select went low
    this.status1 = 0; // SRP, SEC, TB, BP2-BP0
    this.status2 = 0x02; // QE
    this.status3 = 0x60; // DRV1, DRV0: 25 %
    this.wel = false;
    this.busyUntil = 0; // when the program, erase or status write that runs ends (nanoseconds); 0: none runs
    this.poweredDown = false;
    this.warned = false;
  }

  // One byte from the bus while chip select is low; the byte the chip sends back meanwhile.
  transfer(value) {
    this.settle();
    const index = this.bytes.length;
    this.bytes.push(value & 0xff);
    if (index === 0 || this.poweredDown) {
      return 0xff;
    }

    const instruction = this.bytes[0];
    if (this.busy() && ![0x05, 0x35, 0x15].includes(instruction)) {
      return 0xff;
    }

    switch (instruction) {
      case 0x9f:
        return index <= 3 ? [0xef, 0x40, this.capacity][index - 1] : 0xff;
      case 0x05:
        return this.status1 | (this.wel ? 0x02 : 0) | (this.busy() ? 0x01 : 0);
      case 0x35:
        return this.status2;
      case 0x15:
        return this.status3;
      case 0x03:
        return index >= 4 ? this.memory[(this.address() + index - 4) % this.size] : 0xff;
      case 0x0b:
        return index >= 5 ? this.memory[(this.address() + index - 5) % this.size] : 0xff;
      case 0xab:
        return index >= 4 ? this.capacity - 1 : 0xff;
      default:
        return 0xff;
    }
  }

  // Chip select high: the instruction sent is carried out.
  deselect() {
    const sent = this.bytes;
    this.bytes = [];
    this.settle();
    if (sent.length === 0) {
      return;
    }

    const instruction = sent[0];
    if (this.poweredDown) {
      if (instruction === 0xab) {
        this.poweredDown = false;
        this.report(`${this.name} released`);
      }

      return;
    }

    if (this.busy()) {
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
      case 0x31:
      case 0x11:
        this.writeStatus(instruction, sent);
        break;
      case 0x02:
        this.program(sent);
        break;
      case 0x20:
      case 0x52:
      case 0xd8:
        if (sent.length === 4 && this.wel) {
          const [size, nanos, kind] = ERASES[instruction];
          const start = this.address(sent) & ~(size - 1);
          this.erase(start, size, nanos, `erase ${kind} 0x${hex(start, 6)}`);
        }

        break;
      case 0xc7:
      case 0x60:
        if (sent.length === 1 && this.wel) {
          this.erase(0, this.size, 5000 * MS * (this.size >> 21), 'erase chip');
        }

        break;
      case 0xb9:
        if (sent.length === 1) {
          this.poweredDown = true;
          this.report(`${this.name} power-down`);
        }

        break;
      case 0x9f:
      case 0x05:
      case 0x35:
      case 0x15:
      case 0x03:
      case 0x0b:
      case 0xab:
        break;
      default:
        this.report(`${this.name} instruction ${hex(instruction)}h is not modelled`);
    }
  }

  // The run ends: the array back to its file, if it has one.
  finish() {
    if (this.file) {
      writeFileSync(this.file, this.memory);
    }
  }

  busy() {
    return this.busyUntil !== 0;
  }

  // A program, erase or status write whose time has passed is over: BUSY and WEL clear.
  settle() {
    if (this.busyUntil !== 0 && this.clock.nanos >= this.busyUntil) {
      this.busyUntil = 0;
      this.wel = false;
    }
  }

  run(nanos) {
    this.busyUntil = this.clock.nanos + nanos;
  }

  address(sent = this.bytes) {
    return (sent[1] << 16) | (sent[2] << 8) | sent[3];
  }

  // Whether the whole array is protected (BP2-BP0 and CMP); the settings between, which the model does not have, are
  // said once and taken as none.
  protected() {
    const bp = (this.status1 >> 2) & 7;
    const cmp = (this.status2 & 0x40) !== 0;
    if (bp !== 0 && bp !== 7) {
      if (!this.warned) {
        this.report(`${this.name} protection BP ${bp.toString(2).padStart(3, '0')} is not modelled: taken as none`);
        this.warned = true;
      }

      return false;
    }

    return (bp === 7) !== cmp;
  }

  refused(what) {
    if (!this.protected()) {
      return false;
    }

    this.report(`${this.name} ${what} refused: protected`);
    return true;
  }

  program(sent) {
    if (sent.length < 5 || !this.wel) {
      return;
    }

    const address = this.address(sent);
    if (this.refused(`program 0x${hex(address, 6)}`)) {
      return;
    }

    // the page's buffer: each byte at its place in the page, wrapping, the last sent at a place kept
    const page = address & ~0xff;
    const data = new Map();
    for (let index = 4; index < sent.length; index++) {
      data.set((address + index - 4) & 0xff, sent[index]);
    }

    for (const [offset, value] of data) {
      this.memory[page + offset] &= value;
    }

    this.report(`${this.name} program 0x${hex(address, 6)}, ${sent.length - 4} bytes`);
    this.run(PROGRAM_NS);
  }

  erase(start, size, nanos, what) {
    if (this.refused(what)) {
      return;
    }

    this.memory.fill(0xff, start, start + size);
    this.report(`${this.name} ${what}`);
    this.run(nanos);
  }

  writeStatus(instruction, sent) {
    if (sent.length < 2 || sent.length > (instruction === 0x01 ? 3 : 2) || !this.wel || (this.status2 & 0x01) !== 0) {
      return;
    }

    if (instruction === 0x01) {
      this.status1 = sent[1] & 0xfc;
      this.report(`${this.name} status 1 = ${hex(this.status1)}`);
    }

    // Status Register-2: 31h's byte, or 01h's second; CMP and SRL as written, LB3-LB1 set for good, QE fixed at 1
    const two = instruction === 0x31 ? sent[1] : instruction === 0x01 && sent.length === 3 ? sent[2] : null;
    if (two !== null) {
      const locks = two & ~this.status2 & 0x39;
      this.status2 = (this.status2 & 0x38) | (two & 0x79) | 0x02;
      this.report(`${this.name} status 2 = ${hex(this.status2)}` +
        (locks !== 0 ? ` (set for good: ${hex(locks)})` : ''));
    }

    if (instruction === 0x11) {
      this.status3 = sent[1] & 0x64;
      this.report(`${this.name} status 3 = ${hex(this.status3)}`);
    }

    this.run(STATUS_NS);
  }
}
