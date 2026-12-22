// An I2C device made of 16-bit registers, the most significant byte first, behind a pointer, as the INA226, MCP9808,
// LM75 and MAX17048 have them: a write's first byte chooses the register, the next two (one for a register of 8 bits)
// write it; a read reads the chosen register, high byte first, and again from its high byte after its low one (the
// pointer stays where it was put, as the datasheets have it). A device of this kind extends it and gives its
// registers' values (value) and what writing them does (written); widths names the registers of 8 bits.

export class WordRegisterDevice {
  constructor(name, bytes = {}) {
    this.name = name;
    this.words = new Uint16Array(256);
    this.bytes = bytes;    // register -> 1 for an 8-bit register
    this.pointer = 0;
    this.chosen = false;
    this.pending = [];     // this write's bytes after the pointer
    this.index = 0;        // the next byte a read gives of the register
  }

  start(read) {
    this.index = 0;
    if (!read) {
      this.chosen = false;
      this.pending = [];
    }

    return true;
  }

  write(value) {
    if (!this.chosen) {
      this.pointer = value & 0xff;
      this.chosen = true;
      return true;
    }

    this.pending.push(value & 0xff);
    const width = this.bytes[this.pointer] ?? 2;
    if (this.pending.length === width) {
      const word = width === 1 ? this.pending[0] : (this.pending[0] << 8) | this.pending[1];
      this.pending = [];
      if (this.writable(this.pointer)) {
        this.words[this.pointer] = word;
        this.written(this.pointer, word);
      }
    }

    return true;
  }

  read() {
    const width = this.bytes[this.pointer] ?? 2;
    const word = this.value(this.pointer) & 0xffff;
    const byte = width === 1 ? word & 0xff : this.index % 2 === 0 ? word >> 8 : word & 0xff;
    this.index++;
    return byte;
  }

  stop() {}

  // Whether a write reaches the register (a read-only one keeps its value).
  writable(register) {
    return true;
  }

  value(register) {
    return this.words[register];
  }

  written(register, word) {}
}

// The Sensirion CRC-8 (polynomial 0x31, start 0xFF, no reflection, no final XOR) of bytes, as the SHT3x and SHT4x put
// after each pair: 0x92 for 0xBE 0xEF.
export function sensirionCrc(bytes) {
  let crc = 0xff;
  for (const byte of bytes) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit++) {
      crc = crc & 0x80 ? ((crc << 1) ^ 0x31) & 0xff : (crc << 1) & 0xff;
    }
  }

  return crc;
}
