// The ams AS5600 magnetic angle sensor, at I2C address 0x36, as its datasheet (v1-06, 2018-Jun-20) describes it, figure
// 21: ZMCO (0x00); ZPOS (0x01-0x02), MPOS (0x03-0x04), MANG (0x05-0x06) and CONF (0x07-0x08), which the program writes
// and which are lost at power-off; STATUS (0x0B: MD bit 5, a magnet detected; ML bit 4, too weak; MH bit 3, too
// strong); RAW ANGLE (0x0C-0x0D); ANGLE (0x0E-0x0F); AGC (0x1A); MAGNITUDE (0x1B-0x1C). Each 12-bit value has its bits
// 11:8 in the low four bits of its first register. The address pointer goes up a byte each byte, but a read of RAW
// ANGLE, ANGLE or MAGNITUDE begun at its high byte goes back to it after the low byte, so a read again reads the same
// pair ("Automatic Increment of the Address Pointer"). The other registers read-only; BURN (0xFF) is not carried out:
// a write to it is printed (AS5600 0x36 BURN 80 written), so that a test sees one.
//
// The magnet is still, at the raw angle the option gives (as5600@1024, a quarter turn; 0 when none is given), or
// missing (as5600@none), too weak (as5600@weak) or too strong (as5600@strong), which STATUS, AGC and MAGNITUDE follow:
// AGC in the middle of its 0-255 range (5 V) for a magnet that is right and at an end for one that is not, MAGNITUDE
// 2000, 300 or 3900 (these numbers are the model's: the datasheet gives none). ANGLE is RAW ANGLE from ZPOS on; with MPOS
// (or MANG) set too, scaled to 4096 over the range from ZPOS, as "Angle Programming" says the output is, capped at
// 4095 past it (the datasheet's ZPOS/MPOS/MANG section reads otherwise of the resolution, and says nothing of past the
// range: a test should lean on the start position alone). Bits 7:4 of ZPOS's and MPOS's first registers, blank in
// figure 21, hold 0101 here, as note 1 says a chip's blank fields may hold factory settings, so that a write that does
// not keep them shows.

import { RegisterDevice } from './registers.mjs';

const ZPOS = 0x01;
const MPOS = 0x03;
const MANG = 0x05;
const STATUS = 0x0b;
const RAW_ANGLE = 0x0c;
const ANGLE = 0x0e;
const AGC = 0x1a;
const MAGNITUDE = 0x1b;
const BURN = 0xff;
const WRITABLE_LAST = 0x08; // ZPOS to CONF: 0x01 to 0x08
const FACTORY = 0x50; // bits 7:4 of ZPOS's and MPOS's first registers

const MAGNETS = {
  good: { status: 0x20, agc: 128, magnitude: 2000 },
  none: { status: 0x00, agc: 255, magnitude: 0 },
  weak: { status: 0x30, agc: 255, magnitude: 300 },
  strong: { status: 0x28, agc: 0, magnitude: 3900 },
};

// What follows '@' in --i2c 0:0x36=as5600@<this>: a raw angle from 0 to 4095, or none, weak or strong; null when it is
// none of them.
export function parseMagnet(text) {
  if (text in MAGNETS && text !== 'good') {
    return { magnet: text, raw: 0 };
  }

  return /^\d+$/.test(text) && Number(text) <= 4095 ? { magnet: 'good', raw: Number(text) } : null;
}

export class As5600 extends RegisterDevice {
  constructor(address, log, at) {
    super('AS5600');
    this.address = address;
    this.log = log;
    const { magnet, raw } = at === null || at === undefined ? { magnet: 'good', raw: 0 } : parseMagnet(at);
    this.magnet = MAGNETS[magnet];
    this.raw = magnet === 'good' ? raw : 0;
    this.registers[ZPOS] = FACTORY;
    this.registers[MPOS] = FACTORY;
    this.pair = null; // the special pair a read began at, whose high byte the pointer goes back to
  }

  start(read) {
    super.start(read);
    this.pair = read && [RAW_ANGLE, ANGLE, MAGNITUDE].includes(this.pointer) ? this.pointer : null;
    return true;
  }

  write(value) {
    if (!this.chosen) {
      return super.write(value);
    }

    const register = this.pointer;
    if (register === BURN) {
      this.log(`AS5600 0x${this.address.toString(16)} BURN ${value.toString(16).padStart(2, '0')} written`);
    }

    if (register >= ZPOS && register <= WRITABLE_LAST) {
      return super.write(value);
    }

    // a read-only register keeps what it has; the pointer goes on
    this.pointer = (this.pointer + 1) & 0xff;
    return true;
  }

  read() {
    const at = this.pointer;
    const value = this.value(at);
    this.pointer = this.pair !== null && at === this.pair + 1 ? this.pair : (at + 1) & 0xff;
    return value;
  }

  value(register) {
    switch (register) {
      case STATUS:
        return this.magnet.status;
      case RAW_ANGLE:
      case RAW_ANGLE + 1:
        return byteOf(this.raw, register - RAW_ANGLE);
      case ANGLE:
      case ANGLE + 1:
        return byteOf(this.angle(), register - ANGLE);
      case AGC:
        return this.magnet.agc;
      case MAGNITUDE:
      case MAGNITUDE + 1:
        return byteOf(this.magnet.magnitude, register - MAGNITUDE);
      default:
        return register <= WRITABLE_LAST ? this.registers[register] : 0;
    }
  }

  // ANGLE: RAW ANGLE from ZPOS on, scaled to the range from ZPOS to MPOS (or MANG) when one is set
  angle() {
    const zero = this.twelve(ZPOS);
    const max = this.twelve(MPOS);
    const range = max !== 0 ? (max - zero) & 0xfff : this.twelve(MANG);
    const offset = (this.raw - zero) & 0xfff;
    return range === 0 ? offset : Math.min(4095, Math.floor((offset * 4096) / range));
  }

  twelve(register) {
    return ((this.registers[register] & 0x0f) << 8) | this.registers[register + 1];
  }
}

// The first (bits 11:8) or second (7:0) register of a 12-bit value.
function byteOf(value, second) {
  return second ? value & 0xff : (value >> 8) & 0x0f;
}
