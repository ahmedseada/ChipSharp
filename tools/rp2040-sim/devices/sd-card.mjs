// An SD card of high capacity (SDHC, SDXC) on an SPI bus, in the cards' SPI mode, its blocks those of a disk image: the
// SD Association's Physical Layer Simplified Specification (version 9.10), chapter 7, as far as SdCard.cs (which cites
// it) and FAT need, one block a command:
//
//     CMD0   reset: SPI mode, in the idle state (R1 01h)      CMD8   the voltage and pattern, echoed (R7)
//     CMD55, ACMD41   start up: ready 5 ms after the first with HCS set, never without it
//     CMD58  the OCR: started up, high capacity (R3)          CMD59  the check of every CRC, on or off
//     CMD9   the CSD, version 2.0: (C_SIZE + 1) x 512 KB      CMD16  taken, and ignored: blocks are 512 bytes
//     CMD13  the status, no error (R2)
//     CMD17  a block: FEh, its 512 bytes and CRC16, 100 us after the command
//     CMD24  a block written: E5h once it is all there, then DO low for 250 us
//
// Every answer comes one byte after its command. Any other command, and any but the first two rows' (and CMD58, CMD59)
// before the card has started, is illegal (R1 bit 2); a block past the end is a parameter error (bit 6); a wrong CRC7 is
// bit 3, checked on CMD0 and CMD8, and on every command once CMD59 says so, as a written block's CRC16 is then. The
// times are the model's own, well within the specification's bounds. Chip select high ends a command. What it does not
// model: the 74 clocks a card wants before CMD0, its detachment of DO, standard capacity cards, erases and many blocks in
// one command. It is written from SdCard.cs's citations and the proven drivers' behaviour; no real card checked it.
//
// It prints, with the bus's name before it:
//
//     SPI0 SD card ready, 8192 KB                         it has started
//     SPI0 SD card write block 2048                       a block written
//     SPI0 SD card a clock of 4000000 Hz before it is ready: at most 400000        once
//     SPI0 SD card read 123 blocks, wrote 0               at the end of the run
//
// The image (--spi 0=sdcard@17=card.img) is an ordinary file, read a block at a time, so a big one costs nothing; the
// blocks past its last whole 512 KB are not on the card. What the program writes goes into the file when the run ends.

import { closeSync, fstatSync, openSync, readSync, writeSync } from 'node:fs';

const BLOCK = 512;
const UNIT = 1024; // blocks: what a version 2.0 CSD counts in
const START_NS = 5e6;
const READ_NS = 100e3;
const WRITE_NS = 250e3;

const IDLE = 0x01;
const ILLEGAL = 0x04;
const CRC_ERROR = 0x08;
const PARAMETER = 0x40;

// The CRC7 of a command or a CSD, sent as its seven bits and a 1.
function crc7(bytes) {
  let crc = 0;
  for (const byte of bytes) {
    for (let bit = 7; bit >= 0; bit--) {
      const out = ((crc >> 6) ^ (byte >> bit)) & 1;
      crc = ((crc << 1) & 0x7f) ^ (out ? 0x09 : 0);
    }
  }

  return (crc << 1) | 1;
}

// The CRC16 of a block, its two bytes.
function crc16(bytes) {
  let crc = 0;
  for (const byte of bytes) {
    crc ^= byte << 8;
    for (let bit = 0; bit < 8; bit++) {
      crc = ((crc << 1) ^ (crc & 0x8000 ? 0x1021 : 0)) & 0xffff;
    }
  }

  return [crc >> 8, crc & 0xff];
}

// Why a file cannot be a card's image: null when it can.
export function sdCardImageError(file) {
  try {
    const handle = openSync(file, 'r');
    const stat = fstatSync(handle);
    closeSync(handle);
    return !stat.isFile() ? 'is no ordinary file'
      : stat.size < UNIT * BLOCK ? 'is smaller than 512 KB, the least a card of this kind has' : null;
  } catch {
    return 'cannot be read';
  }
}

export class SdCard {
  constructor(file, clock, report) {
    this.file = file;
    this.clock = clock;
    this.report = report;
    this.handle = openSync(file, 'r');
    this.units = Math.min(Math.floor(fstatSync(this.handle).size / (UNIT * BLOCK)), 0x3fffff);
    this.written = new Map(); // the blocks the program wrote, until the end of the run
    this.reads = 0;
    this.writes = 0;
    this.spi = false; // it takes no command but CMD0 before that one
    this.reset();
    this.warned = false;
    this.deselect();
    this.busyUntil = 0;
  }

  reset() {
    this.ready = false;
    this.startsAt = null; // when it has started: some time after the first ACMD41 with HCS
    this.application = false; // the last command was CMD55
    this.checks = false;
  }

  // Chip select high: what was being sent, either way, is over.
  deselect() {
    this.command = [];
    this.answer = []; // the bytes it sends next: numbers, or { at, bytes } for a block that comes at a time
    this.writing = null; // { block, bytes }: a block being sent to it, its bytes from the start token on
  }

  // One byte from the bus while chip select is low; the byte the card sends back meanwhile.
  transfer(value, mode, hertz) {
    if (!this.ready && hertz > 400_000 && !this.warned) {
      this.warned = true;
      this.report(`SD card a clock of ${hertz} Hz before it is ready: at most 400000`);
    }

    const sent = this.next();
    if (this.writing !== null) {
      this.take(value);
    } else if (this.command.length > 0 || (value & 0xc0) === 0x40) {
      this.command.push(value);
      if (this.command.length === 6) {
        const command = this.command;
        this.command = [];
        this.run(command);
      }
    }

    return sent;
  }

  next() {
    if (this.answer.length === 0) {
      return this.clock.nanos < this.busyUntil ? 0x00 : 0xff;
    }

    const first = this.answer[0];
    if (typeof first === 'number') {
      return this.answer.shift();
    }

    if (this.clock.nanos < first.at) {
      return 0xff;
    }

    this.answer.splice(0, 1, ...first.bytes);
    return this.answer.shift();
  }

  // A command's six bytes: its answer, a byte after it.
  run(frame) {
    const index = frame[0] & 0x3f;
    const argument = ((frame[1] << 24) | (frame[2] << 16) | (frame[3] << 8) | frame[4]) >>> 0;
    if (!this.spi && index !== 0) {
      return;
    }

    const application = this.application;
    this.application = false;
    if ((this.checks || index === 0 || index === 8) && crc7(frame.slice(0, 5)) !== frame[5]) {
      if (this.spi) {
        this.say(CRC_ERROR);
      }

      return;
    }

    const block = () => ({ at: this.clock.nanos + READ_NS, bytes: this.token(this.block(argument)) });
    const past = argument >= this.units * UNIT;
    switch (application && index === 41 ? 'start' : index) {
      case 0:
        this.spi = true;
        this.reset();
        return this.say(0);
      case 8:
        return this.say(0, 0, 0, (argument >> 8) & 0x0f, argument & 0xff);
      case 55:
        this.application = true;
        return this.say(0);
      case 'start':
        if ((argument & 0x40000000) !== 0) {
          this.startsAt ??= this.clock.nanos + START_NS;
        }

        if (!this.ready && this.startsAt !== null && this.clock.nanos >= this.startsAt) {
          this.ready = true;
          this.report(`SD card ready, ${this.units * UNIT / 2} KB`);
        }

        return this.say(0);
      case 58:
        return this.say(0, this.ready ? 0xc0 : 0x00, 0xff, 0x80, 0x00);
      case 59:
        this.checks = (argument & 1) !== 0;
        return this.say(0);
      default:
        break;
    }

    if (!this.ready) {
      return this.say(ILLEGAL);
    }

    switch (index) {
      case 9:
        return this.say(0, 0xff, ...this.token(this.csd()));
      case 13:
        return this.say(0, 0x00);
      case 16:
        return this.say(0);
      case 17:
        if (past) {
          return this.say(PARAMETER);
        }

        this.reads++;
        return this.say(0, block());
      case 24:
        if (past) {
          return this.say(PARAMETER);
        }

        this.writing = { block: argument, bytes: null };
        return this.say(0);
      default:
        return this.say(ILLEGAL);
    }
  }

  // An answer: R1, with the idle bit while the card has not started, then the bytes after it.
  say(r1, ...after) {
    this.answer = [0xff, r1 | (this.ready ? 0 : IDLE), ...after];
  }

  // A block being written to it: nothing before its start token counts.
  take(value) {
    const writing = this.writing;
    if (writing.bytes === null) {
      writing.bytes = value === 0xfe ? [] : null;
      return;
    }

    writing.bytes.push(value);
    if (writing.bytes.length < BLOCK + 2) {
      return;
    }

    const data = Uint8Array.from(writing.bytes.slice(0, BLOCK));
    const crc = crc16(data);
    this.writing = null;
    if (this.checks && (crc[0] !== writing.bytes[BLOCK] || crc[1] !== writing.bytes[BLOCK + 1])) {
      this.answer = [0xeb];
      return;
    }

    this.written.set(writing.block, data);
    this.writes++;
    this.answer = [0xe5];
    this.busyUntil = this.clock.nanos + WRITE_NS;
    this.report(`SD card write block ${writing.block}`);
  }

  block(number) {
    const data = this.written.get(number) ?? new Uint8Array(BLOCK);
    if (!this.written.has(number)) {
      readSync(this.handle, data, 0, BLOCK, number * BLOCK);
    }

    return data;
  }

  // A block of data as the card sends it: the start token, the bytes, their CRC16.
  token(data) {
    return [0xfe, ...data, ...crc16(data)];
  }

  // The CSD of a card of high capacity, version 2.0: C_SIZE at bits 69 to 48, the rest what the version fixes.
  csd() {
    const size = this.units - 1;
    const bytes = [0x40, 0x0e, 0x00, 0x32, 0x5b, 0x59, 0x00, (size >> 16) & 0x3f, (size >> 8) & 0xff, size & 0xff, 0x7f, 0x80, 0x0a, 0x40, 0x00];
    return Uint8Array.from([...bytes, crc7(bytes)]);
  }

  // The end of the run: what the program wrote goes into the image.
  finish() {
    this.report(`SD card read ${this.reads} blocks, wrote ${this.writes}`);
    closeSync(this.handle);
    if (this.written.size > 0) {
      const handle = openSync(this.file, 'r+');
      for (const [number, data] of this.written) {
        writeSync(handle, data, 0, BLOCK, number * BLOCK);
      }

      closeSync(handle);
    }
  }
}
