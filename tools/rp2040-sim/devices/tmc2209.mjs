// A TMC2209 stepper driver's serial port and registers on a UART (--serial 1=tmc2209), as Trinamic's "TMC2209 DATASHEET
// (Rev. 1.08 / 2022-MAY-25)" describes them, with no motor:
//
//   - one wire (figure 4.1): the chip's RX hears each byte its TX sends, then the driver's answers
//   - a write is 05, the address, the register with bit 7 set, 32 bits (high byte first) and a CRC; a read is 05, the
//     address, the register and a CRC, answered with 05 FF, the register, the 32 bits and a CRC (4.1)
//   - the CRC is the message's bits, each byte's lowest first, divided by x^8 + x^2 + x + 1 (4.2)
//   - the answer comes SENDDELAY's pause after the request: 8 bit times for 0 and 1, 3 x 8 for 2 and 3, ... (5.1)
//   - a pause of more than 63 bit times between two bytes ends the message, and after that, or a wrong CRC, the driver
//     listens again only once the wire has been idle for 12 bit times (4.1.1)
//   - a message sent before the driver's output is off, 4 bit times after its answer (4.3), is lost
//   - each write it takes adds one to IFCNT (4.1.1); a register that cannot be read answers 0
//
//     --serial 1=tmc2209           a driver at address 0, just powered (GSTAT's reset flag set)
//     --serial 1=tmc2209@2         at address 1, 2 or 3
//     --serial 1=tmc2209@noisy     each third answer has a bit wrong
//     --serial 1=tmc2209@deaf      each third write is lost on the way
//
// It prints each write it takes, with the current GCONF, CHOPCONF and IHOLD_IRUN give through 110 milliohm (9.):
//
//     UART1 TMC2209 write IHOLD_IRUN 00021208: run 581 mA, hold 275 mA, 256 microsteps
//     UART1 TMC2209 a message with a wrong CRC: 05 00 02 8e

export const TMC2209_OPTIONS = ['1', '2', '3', 'noisy', 'deaf'];

const NAMES = { 0x00: 'GCONF', 0x01: 'GSTAT', 0x03: 'SLAVECONF', 0x10: 'IHOLD_IRUN', 0x14: 'TCOOLTHRS', 0x40: 'SGTHRS', 0x6c: 'CHOPCONF' };
const READABLE = new Set([0x00, 0x01, 0x02, 0x05, 0x06, 0x07, 0x12, 0x41, 0x6a, 0x6b, 0x6c, 0x6f, 0x70, 0x71, 0x72]);

// The remainder of the bits, then eight zeros, by the polynomial 1 0000 0111.
function crcOf(bytes) {
  const bits = [...bytes.flatMap((byte) => Array.from({ length: 8 }, (_, i) => (byte >> i) & 1)), 0, 0, 0, 0, 0, 0, 0, 0];
  for (let i = 0; i + 8 < bits.length; i++) {
    if (bits[i] === 1) {
      [1, 0, 0, 0, 0, 0, 1, 1, 1].forEach((bit, k) => { bits[i + k] ^= bit; });
    }
  }

  return bits.slice(-8).reduce((value, bit) => value << 1 | bit, 0);
}

const hex = (bytes) => bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ');

export class Tmc2209 {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`TMC2209 ${text}`);
    this.address = /^\d$/.test(option ?? '') ? Number(option) : 0;
    this.noisy = option === 'noisy';
    this.deaf = option === 'deaf';
    this.registers = new Map([[0x00, 0x101], [0x01, 1], [0x02, 0], [0x03, 0], [0x06, 0x21000040 | this.address << 2],
      [0x10, 0x1f00], [0x12, 0xfffff], [0x41, 300], [0x6c, 0x10000053], [0x6f, 0xc01f0000]]);
    this.bytes = [];
    this.last = -Infinity;    // when the last byte ended
    this.lost = false;        // out of step: waits for 12 idle bit times
    this.busyUntil = 0;       // its own answer, and 4 bit times
    this.answers = 0;
    this.writes = 0;
  }

  receive(value) {
    this.wire.uart.feedByte(value); // the one wire: the chip hears itself
    const bit = this.wire.bit;
    const now = this.clock.nanos;
    const gap = (now - this.last) / bit - 10; // idle bits before this byte
    this.last = now;
    if (now - 10 * bit < this.busyUntil) {
      this.report(`a byte while it was answering: ${hex([value])}`);
      this.bytes = [];
      this.lost = true;
      return;
    }

    if (this.bytes.length > 0 && gap + 10 > 63) {
      this.report(`a pause of ${Math.round(gap)} bit times in a message`);
      this.bytes = [];
    }

    if (this.lost && gap < 12) {
      return;
    }

    this.lost = false;
    this.bytes.push(value);
    if ((this.bytes[0] & 0x0f) !== 5) {
      this.report(`no sync: ${hex(this.bytes)}`);
      this.bytes = [];
      this.lost = true;
      return;
    }

    if (this.bytes.length < 4 || (this.bytes.length < 8 && this.bytes[2] & 0x80)) {
      return;
    }

    const message = this.bytes;
    this.bytes = [];
    if (crcOf(message.slice(0, -1)) !== message.at(-1)) {
      this.report(`a message with a wrong CRC: ${hex(message)}`);
      this.lost = true;
      return;
    }

    if (message[1] !== this.address) {
      return;
    }

    if (message.length === 4) {
      this.answer(message[2]);
    } else {
      this.write(message[2] & 0x7f, message.slice(3, 7).reduce((all, byte) => all * 256 + byte, 0));
    }
  }

  answer(register) {
    const value = READABLE.has(register) ? this.registers.get(register) ?? 0 : 0;
    const message = [5, 0xff, register, value >>> 24, value >>> 16 & 0xff, value >>> 8 & 0xff, value & 0xff];
    message.push(crcOf(message));
    if (this.noisy && ++this.answers % 3 === 0) {
      message[5] ^= 0x10;
      this.report('answers with a bit wrong');
    }

    const delay = this.registers.get(0x03) >> 8 & 0xf;
    const pause = 8 * ((delay >> 1) * 2 + 1) * this.wire.bit;
    this.wire.send(message, pause);
    this.busyUntil = this.clock.nanos + pause + (80 + 4) * this.wire.bit;
    this.last = this.busyUntil;
  }

  write(register, value) {
    if (this.deaf && ++this.writes % 3 === 0) {
      this.report(`misses a write to ${register.toString(16).padStart(2, '0')}`);
      return;
    }

    this.registers.set(0x02, (this.registers.get(0x02) + 1) & 0xff);
    if (register === 0x01) {
      this.registers.set(0x01, this.registers.get(0x01) & ~value); // a 1 clears its flag
    } else if (register !== 0x02 && register !== 0x06) {
      this.registers.set(register, value);
    }

    const name = NAMES[register] ?? register.toString(16).padStart(2, '0');
    this.report(`write ${name} ${value.toString(16).padStart(8, '0')}${this.meaning(register)}`);
  }

  meaning(register) {
    const chopper = this.registers.get(0x6c);
    if (register !== 0x10 && register !== 0x6c) {
      return '';
    }

    const levels = this.registers.get(0x10);
    const full = (chopper & (1 << 17)) !== 0 ? 180 : 325;
    const current = (scale) => Math.round((scale + 1) / 32 * full / (110 + 20) / Math.SQRT2 * 1000);
    return `: run ${current(levels >> 8 & 31)} mA, hold ${current(levels & 31)} mA, ${256 >> (chopper >>> 24 & 15)} microsteps` +
      `${(this.registers.get(0x00) & 1) !== 0 ? ', times the trimmer' : ''}`;
  }
}
