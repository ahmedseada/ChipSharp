// The 3-wire (3-line, 9-bit) serial interface of a display, over a model of the same display with a D/C pin: --spi
// 0=ili9341-3wire@17,21=screen.png (spi-parts.mjs). While its chip select is low every nine clocks are a frame, a bit that says
// command (0) or data (1) and then a byte, the most significant bit first, as the datasheets of the ILI9341 (V1.11, 7.1.9), the
// ST7789VW (V1.0, 8.4) and the ST7735S (V1.1, 9.4) have it. The bus hands over its bytes as ever; how they were made into
// clocks does not show on the wire, so this cuts their bits into frames and gives the model each frame's byte, with the first
// bit in place of the D/C pin's level.
//
// A frame that is not finished when the chip select goes high is dropped, and the next one begins with the next select ("Data
// Transfer Break and Recovery": ILI9341 7.1.11, ST7789VW 8.5, ST7735S 9.5). What was dropped is counted, at the end:
//
//     SPI0 ILI9341 3-wire: 22857 frames, 167 bits of unfinished frames dropped

const DC = Symbol('the D/C bit'); // the pin the model asks for

export class ThreeWire {
  // make(pins, sim) makes the model on those pins and that simulation (spi-parts.mjs's); it has a name.
  constructor(make, pins, sim) {
    const level = (pin) => (pin === DC ? this.data : sim.pins.level(pin));
    this.display = make({ ...pins, dc: DC }, { ...sim, pins: { ...sim.pins, level } });
    this.report = sim.report;
    this.data = false;
    this.held = 0; // the bits of a frame that is not finished
    this.bits = 0;
    this.frames = 0;
    this.dropped = 0;
  }

  transfer(value, mode, hertz) {
    this.held = (this.held << 8) | value;
    this.bits += 8;
    if (this.bits >= 9) {
      this.bits -= 9;
      const frame = this.held >> this.bits;
      this.held &= (1 << this.bits) - 1;
      this.frames++;
      this.data = (frame & 0x100) !== 0;
      this.display.transfer(frame & 0xff, mode, hertz);
    }

    return null;
  }

  deselect() {
    this.dropped += this.bits;
    this.held = 0;
    this.bits = 0;
    this.display.deselect();
  }

  finish() {
    this.report(`${this.display.name} 3-wire: ${this.frames} frames, ${this.dropped} bits of unfinished frames dropped`);
    this.display.finish();
  }
}
