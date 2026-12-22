# SPI

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);   // bus 0 (SPI0), 1 MHz, mode 0
Pin.Output(17);                      // the device's chip select, a pin of the program's: high when idle
Pin.Write(17, true);
Pin.Write(17, false);                // select the device, then send a command and read the answer at once
Spi.Transfer(0, command, answer);    // command and answer: spans as long as each other
Pin.Write(17, true);
```

| Method | What it does |
|---|---|
| `Spi.Open(bus, sck, tx, rx, frequency, mode)` | Sets the bus up as its controller: 8 bits, most significant first, the clock the nearest the chip makes at or below `frequency` (2 kHz to 62.5 MHz), SPI `mode` 0 to 3; -1 for no `rx` (a device that only listens) or no `tx`. The Pico's bus 0 (SPI0) has SCK on GPIO 2, 6, 18 or 22, TX on 3, 7, 19 or 23, RX on 0, 4, 16 or 20; bus 1 (SPI1) SCK on 10, 14 or 26, TX on 11, 15 or 27, RX on 8, 12, 24 or 28. The Uno's one bus 0, and the Nano's, has SCK on D13, TX on D11, RX on D12, 125 kHz to 8 MHz (16 MHz / 2 to 128); the CH32V003's SCK on PC5 (21), TX on PC6 (22), RX on PC7 (23), 187.5 kHz to 24 MHz (48 MHz / 2 to 256); the ESP32's bus 0 (SPI2) and bus 1 (SPI3) to 40 MHz on their own pins (SPI2: SCK 14, TX 13, RX 12; SPI3: 18, 23, 19), to 13.3 MHz on any others (20 MHz with no `rx`), from 77 Hz (153 Hz in a program that uses `Wifi`, built with ESP-IDF, whose APB is 80 MHz: [ESP-IDF builds](../targets/esp-idf.md#on-the-esp32)); the ESP32-S3's bus 0 (GP-SPI2) and bus 1 (GP-SPI3) on any of the board's pins, 39063 Hz to 20 MHz (the crystal over 1024 to over 2), the same in a program that uses `Wifi`, built with ESP-IDF ([ESP-IDF builds](../targets/esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)) |
| `Spi.Write(bus, data)` | Sends the bytes, and drops what comes back; or the bytes themselves, `Spi.Write(bus, command, value)`, which C# keeps on the stack (a `params` span) |
| `Spi.Read(bus, data)` | Fills the span with what the device sends, sending zeros |
| `Spi.Transfer(bus, write, read)` | Both at once, a byte back for each byte sent (the two spans may be one) |
| `Spi.WriteByte(bus, value)`, `Spi.ReadByte(bus)`, `Spi.TransferByte(bus, value)` | One byte as a value, with no span: sent, read (0 to 255), or both at once ([Names, not numbers](names.md#bytes-on-the-spi-bus)) |

SPI has no answer to wait for, so these return nothing. Chip select is a `Pin` the program drives, so one bus serves
several devices: low before the transfer, high after it; the methods return once the last bit has left. A 74HC595
shift register takes its latch the same way (`examples/pico-spi-shift-register`).

## Frames that are not bytes

Some parts take frames of another size than 8 bits: a display that wants a data/command bit before each byte (9 bits), a
10- or 12-bit converter, a chain of shift registers. SPI marks no frames on the wire: the part sees clocks and bits while its
chip select is low. So the bytes of `Spi.Write` carry any frames, on every chip with SPI.

**16 bits** are two bytes, the high one first, under one chip select:

```csharp
Pin.Write(cs, false);
Spi.Write(0, Bits.HighByte(word), Bits.LowByte(word));
Pin.Write(cs, true);
```

**1 to 16 bits**: `SpiFrames` puts them together, each frame the most significant bit first, right after the one before:

```csharp
Span<byte> buffer = stackalloc byte[16];                       // on the stack, 3 bytes at least
var frames = new SpiFrames(bus: 0, bits: 9, buffer);
Pin.Write(cs, false);
frames.Write(command);                                         // the ninth bit 0
frames.Write(256 + value);                                     // the ninth bit 1
frames.End();                                                  // never leave it out
Pin.Write(cs, true);
```

| Member | What it does |
|---|---|
| `new SpiFrames(bus, bits, buffer)` | Frames of `bits` bits, as many as you write, spare bits after the last. Sends nothing yet |
| `new SpiFrames(bus, bits, buffer, spare, frames)` | Exactly `frames` frames, spare bits where `spare` says (below) |
| `Write(frame)`, `Write(frames)` | One frame, or a span of `ushort`s (or several values): the lowest `bits` bits of each; those above are ignored |
| `End()` | Sends what still waits. The last bit is out when it returns |
| `SpiFrames.Pack(bits, frames, bytes, spare)` | Sends nothing: puts the frames into `bytes` and returns how many bytes they are. For frames sent more than once, and for a look at the bits on .NET |

**Spare bits.** The bus sends whole bytes, so frames that do not fill the last one bring 1 to 7 zeros with them. 8 frames of
any size have none. Where they go is the part's to say:

| `SpareBits` | For a part that | Such as |
|---|---|---|
| `Last`, the usual one | drops an unfinished frame when its chip select goes high, or takes the first bits and ignores the rest | The ILI9341 (datasheet V1.11, 7.1.11) and ST7789VW (V1.0, 8.5) displays; the MCP4822 DAC (DS20002249B, 5.2), whose frames are 16 bits |
| `First` | moves every bit in and keeps the last ones when its latch or chip select goes high | A chain of 74HC595 ([SCLS041J](https://www.ti.com/lit/ds/symlink/sn74hc595.pdf), 8.1 and table 8-1); the TLC5615 DAC ([SLAS142E](https://www.ti.com/lit/ds/symlink/tlc5615.pdf), figure 11: 4 dummy bits, then its 12) |

`First` on a display or an MCP4822 shifts everything: they take the first bits after their chip select. A part that counts
its clocks and wants no more takes neither: send it frames that fill whole bytes.

With `First` the spare bits leave before anything else, so the number of frames is given at the start:

```csharp
var word = new SpiFrames(bus: 0, bits: 12, buffer, SpareBits.First, frames: 1);     // a TLC5615: 10 bits and 2 more
Pin.Write(cs, false);
word.Write(level * 4);                                         // level: 0 to 1023
word.End();
Pin.Write(cs, true);
```

Another number of frames would come shifted, so it stops the program: one too many at that `Write`, none of whose frames is
sent (`More SPI frames were written than the number given: this Write sent none.`), too few at `End` (`Fewer SPI frames were
written than the number given: the last were not sent.`). A program that forgets `End` loses the frames that still wait, and
nothing can notice that.

`chipsharp check` refuses a constant size that is not 1 to 16 bits; one known only when the program runs stops it: `An SPI
frame has 1 to 16 bits. (Parameter 'bits')`. A longer frame is several: 24 bits are 3 of 8.

**What it costs.** Nothing on the heap. For each frame of a span, in the simulators: on an Uno 6 µs of its time at 8 bits, 8
at 16 and 17 at 9 to 12, on a Pico 0.2 µs and 0.5. One frame at a time costs more (60 µs on the Uno, 2 on the Pico), so give a
span where you can. A small program on an Uno grows by 1.3 KB of flash with `Pack` and `Spi.Write`, and by 4.1 KB with a
`SpiFrames`, 1.4 KB of which is what its exceptions print with, which a program that has other exceptions has already.

Proven so far: every size, with both places of the spare bits, against bits set one by one, the same on .NET, on the PC and
on the simulated Pico and Uno; and `First` on the simulators' 74HC595. Not yet tried on a real board. A display that uses it
is [`Tft3Wire`](../components/displays.md#colour-tft-on-three-wires-st7735-st7789-ili9341).

The chip can be the device on another board's bus too, behind a select pin: [SPI peripheral](spi-peripheral.md).
