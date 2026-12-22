// A chain of APA102 (or SK9822) LEDs on an SPI bus's clock and TX, for --spi <bus>=apa102 (catalog.mjs), as Shiji
// Lighting's APA102 datasheet describes its data: a start frame of 32 zero bits; a frame of 32 bits for each LED, three 1
// bits, 5 bits of global brightness, then blue, green and red, the high bit first; the data reaches the far end of a
// chain of n only after n / 2 more clocks (Tim's "Understanding the APA102 Superled", cpldcpu.com, 2014), and an SK9822
// shows what it took only at the next 32 zero bits ("SK9822 - a clone of the APA102?", cpldcpu.com, 2016).
//
// The chain takes every byte on TX (no chip select). It finds a frame from the bytes as they come: after at least 4 zero
// bytes, a byte whose top three bits are 1 starts the LEDs' frames, 4 bytes each, and a zero byte where the next LED's
// would start ends them. What it prints, a line when the colours change, at the end of each frame:
//
//     SPI0 APA102 30 LEDs: ff0000/4 00ff00/4 ...   each LED's red, green and blue, then its global brightness (0 to 31)
//
// and, once each: "the start frame had fewer than 32 zero bits" (fewer than 4 zero bytes before the LEDs' frames, after
// a frame), "N zero bytes after the frames of M LEDs: the last LEDs need 4 (the SK9822's reset frame) and M / 2 bits"
// (fewer zero bytes after the last frame than 4 + (M + 15) / 16, counted when the next frame starts or the run ends),
// "SPI mode 1: the LEDs read the data as the clock rises (mode 0 or 3)". The model shows that the program and the driver
// work together on the chip's bus; only real LEDs show the colours.

const hex = (value) => value.toString(16).padStart(2, '0');

export class Apa102 {
  constructor(clock, report) {
    this.clock = clock;
    this.report = report;
    this.zeros = 0;          // zero bytes in a row since the last LED's frame
    this.leds = null;        // the frames of the frame going on: [ [brightness byte, blue, green, red], ... ]
    this.frame = [];         // the bytes of the LED's frame going on
    this.count = 0;          // the LEDs in the last frame
    this.after = null;       // zero bytes after the last frame, until the next one starts
    this.printed = null;
    this.said = new Set();
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(`APA102 ${text}`);
    }
  }

  transfer(value, mode) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the LEDs read the data as the clock rises (mode 0 or 3)`);
    }

    if (this.leds !== null && this.frame.length > 0) {
      this.frame.push(value);
      if (this.frame.length === 4) {
        this.leds.push(this.frame);
        this.frame = [];
      }

      return null;
    }

    if (this.leds !== null) {
      if ((value & 0xe0) === 0xe0) {
        this.frame = [value];  // the next LED's frame
        return null;
      }

      this.end();              // a byte that starts no frame: the LEDs' frames have ended
    }

    if (value === 0) {
      this.zeros++;
      return null;
    }

    if ((value & 0xe0) === 0xe0) {
      if (this.after === null && this.zeros < 4) {
        this.once('the start frame had fewer than 32 zero bits');
      }

      this.checkEnd(4);

      this.leds = [];
      this.frame = [value];
      this.zeros = 0;
    }

    return null;
  }

  // The LEDs' frames have ended: their colours, when they changed.
  end() {
    const leds = this.leds;
    this.leds = null;
    this.frame = [];
    this.zeros = 0;
    this.count = leds.length;
    this.after = 0;
    const text = `${leds.length} LEDs: ${leds.map(([global, blue, green, red]) =>
      `${hex(red)}${hex(green)}${hex(blue)}/${global & 0x1f}`).join(' ')}`;
    if (text !== this.printed) {
      this.report(`APA102 ${text}`);
      this.printed = text;
    }
  }

  // The zero bytes after the last frame: 4 for the SK9822's reset frame and n / 2 bits for the far end of the chain,
  // and `start` more when the next frame's start frame is among them.
  checkEnd(start) {
    if (this.after !== null && this.zeros < 4 + Math.ceil(this.count / 16) + start) {
      this.once(`${this.zeros - start} zero bytes after the frames of ${this.count} LEDs: the last LEDs need 4 (the ` +
        `SK9822's reset frame) and ${this.count} / 2 bits`);
    }

    this.after = null;
  }

  // The run ends: a frame cut off is printed as far as it came; the end after the last frame is checked.
  finish() {
    if (this.leds !== null && this.leds.length > 0) {
      this.end();
      return;
    }

    this.checkEnd(0);
  }
}
