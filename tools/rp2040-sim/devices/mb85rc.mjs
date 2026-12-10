// Fujitsu's (RAMXEED's) MB85RC I2C FRAMs, as their datasheets describe them (MB85RC64V, DS501-00013-8v1-E; the others
// the same but for their address bits): device type 1010, then three bits of the device address, then R/W. A write's
// first bytes are the memory address, high byte first, and every byte after them is stored at once, the address going
// up by one and rolling over at the array's end, with no page and no write cycle: the chip answers its address again at
// once ("acknowledge polling not required"). A read reads from the address on, likewise.
//
//     mb85rc04   512 bytes, one address byte, A8 the device address's bit 0 (A2, A1 pins): answers base and base + 1
//     mb85rc16   2 KB, one address byte, A10-A8 the device address's bits 2-0 (no pins): answers 0x50 to 0x57
//     mb85rc64, mb85rc256, mb85rc512   8, 32 and 64 KB, two address bytes, A2-A0 pins: answers its address
//     mb85rc1m   128 KB (MB85RC1MT), two address bytes, A16 the device address's bit 0 (A2, A1 pins): answers base and
//                base + 1
//
// --i2c 0:0x50=mb85rc256 puts one at 0x50 (the base: 0x50 for an mb85rc16). What the bus does is printed by the bus
// (catalog.mjs's I2cBus); the FRAM prints nothing of its own.

export const MB85RC_SIZES = { mb85rc04: 512, mb85rc16: 2048, mb85rc64: 8192, mb85rc256: 32768, mb85rc512: 65536, mb85rc1m: 131072 };

export class Mb85rc {
  constructor(name, address, size) {
    this.name = name.toUpperCase();
    this.size = size;
    this.memory = new Uint8Array(size);
    this.pointer = 0;
    this.pending = 0; // the address bytes this write has still to send
    this.addressBytes = size <= 2048 ? 1 : 2;

    // the device addresses it answers, each with the memory address's upper bits it stands for
    const upper = size <= 2048 ? (size >> 8) - 1 : size > 65536 ? 1 : 0;
    const base = address & ~upper & 0x7f;
    const shift = size <= 2048 ? 8 : 16;
    this.views = [];
    for (let bits = 0; bits <= upper; bits++) {
      this.views.push([base | bits, this.view(bits << shift)]);
    }
  }

  // The device at one of its addresses: its upper address bits given by that address.
  view(high) {
    const fram = this;
    return {
      name: fram.name,
      start(read) {
        if (!read) {
          fram.pending = fram.addressBytes;
          fram.pointer = high;
        }

        return true;
      },
      write(value) {
        if (fram.pending > 0) {
          const low = fram.pending === 2 ? (value & 0xff) << 8 : value & 0xff;
          fram.pointer = fram.pending === fram.addressBytes ? high | low : fram.pointer | low;
          fram.pending--;
        } else {
          fram.memory[fram.pointer] = value & 0xff;
          fram.pointer = (fram.pointer + 1) % fram.size;
        }

        return true;
      },
      read() {
        const value = fram.memory[fram.pointer];
        fram.pointer = (fram.pointer + 1) % fram.size;
        return value;
      },
      stop() {},
    };
  }
}
