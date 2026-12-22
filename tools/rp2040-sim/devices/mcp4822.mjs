// The Microchip MCP4822 two-channel 12-bit DAC on an SPI bus, with its chip select on a pin of the program's
// (--spi 0=mcp4822@17), as its datasheet (DS20002249B, MCP4802/4812/4822) describes it:
//
//   - a write is 16 bits while chip select is low, most significant first, in SPI mode 0 or 3 (5.1: modes 0,0 and
//     1,1), up to 20 MHz: bit 15 the channel (0 A, 1 B), bit 14 ignored, bit 13 GA (1: gain 1x, 0: 2x), bit 12 SHDN
//     (1: on, 0: that channel shut down, its output 500 kohm to ground), bits 11-0 the code (register 5-1); clocks
//     after the 16th are ignored, and chip select going high before the 16th aborts the write (5.2)
//   - the output, VOUT = 2.048 V x code / 4096 x gain (equation 4-1, register 5-1), changes when chip select goes high
//     (/LDAC tied low, as 3.5 allows and a board that does not use it wires it; a pin on /LDAC is not modelled)
//   - both channels start shut down (4.1.3, the power-on reset)
//
// Each write is a line, with the bus's name before it; a select of fewer than 16 bits changes nothing, and one of more
// takes the first 16, each saying so; a mode or clock it does not take is said once:
//
//     SPI0 MCP4822 A: code 2048, gain 2x, on: 2.048 V
//     SPI0 MCP4822 B: code 0, gain 1x, shut down
//     SPI0 MCP4822 a select of 1 byte: not 16 bits, ignored
//     SPI0 MCP4822 a select of 3 bytes: the first 16 bits taken, the rest ignored
//     SPI0 MCP4822 SPI mode 1: the chip takes mode 0 or 3

export class Mcp4822 {
  constructor(report) {
    this.name = 'MCP4822';
    this.report = report;
    this.bytes = [];
    this.outputs = [null, null]; // each channel's volts; null while shut down
    this.said = new Set();
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`MCP4822 ${text}`);
    }
  }

  // A byte from the bus while chip select is low: it sends nothing back (its SDO is not wired).
  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 20e6) {
      this.once(`clock ${hertz} Hz, above its 20 MHz`);
    }

    this.bytes.push(value & 0xff);
    return null;
  }

  // Chip select goes high: a write of 16 bits (the first 16) is carried out.
  deselect() {
    const bytes = this.bytes;
    this.bytes = [];
    if (bytes.length === 0) {
      return;
    }

    if (bytes.length < 2) {
      this.report('MCP4822 a select of 1 byte: not 16 bits, ignored');
      return;
    }

    if (bytes.length > 2) {
      this.report(`MCP4822 a select of ${bytes.length} bytes: the first 16 bits taken, the rest ignored`);
    }

    const word = (bytes[0] << 8) | bytes[1];
    const channel = word >> 15;
    const gain = word & 0x2000 ? 1 : 2;
    const on = (word & 0x1000) !== 0;
    const code = word & 0xfff;
    this.outputs[channel] = on ? (2.048 * code * gain) / 4096 : null;
    this.report(`MCP4822 ${channel === 0 ? 'A' : 'B'}: code ${code}, gain ${gain}x, ` +
      (on ? `on: ${this.outputs[channel].toFixed(3)} V` : 'shut down'));
  }

  // A channel's output in volts (0 shut down), for a device beside it.
  volts(channel) {
    return this.outputs[channel] ?? 0;
  }
}
