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
| `Spi.WriteFrames(bus, bits, frames)`, `Spi.TransferFrames(bus, bits, write, read)` | The same with frames of 1 to 16 bits: [Frames that are not bytes](#frames-that-are-not-bytes) |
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

**1 to 16 bits**: `Spi.WriteFrames` sends them, each frame the most significant bit first, right after the one before, and
`Spi.TransferFrames` receives a frame for each one it sends:

```csharp
Pin.Write(cs, false);
Spi.WriteFrames(0, 9, command, 256 + 17);                      // a display's: the ninth bit 0, then 1
Pin.Write(cs, true);

Span<ushort> answer = stackalloc ushort[2];
Pin.Write(cs, false);
Spi.TransferFrames(0, 12, [208 * 16, 0], answer);              // an XPT2046's 24 clocks as 2 frames of 12
Pin.Write(cs, true);
var x = (answer[0] & 7) * 512 + answer[1] / 8;                 // the 12 bits after its control byte and a clock
```

| Method | What it does |
|---|---|
| `Spi.WriteFrames(bus, bits, frames)` | Sends a span of `ushort`s, or the values themselves: the lowest `bits` bits of each; those above are ignored. What comes back is dropped |
| `Spi.WriteFrames(bus, bits, frames, spare)` | The same with the spare bits where `spare` says (below). The frames are a span here, or in brackets: `Spi.WriteFrames(0, 12, [level], SpareBits.First)` |
| `Spi.TransferFrames(bus, bits, write, read, spare)` | Both at once: `read`, as long as `write`, gets the frame that came back for each, its other bits 0. The two may be the same span, but not overlap in part. `spare` may be left out |

They go through 32 bytes of the stack, 16 frames at a time, however many there are. Between two parts only the clock
pauses, which SPI allows; chip select is your pin, as ever. An interrupt handler may call them, as it may `Spi.Write`: but
not on a bus that Main may be using at that moment, as nothing keeps the two apart.

**Frames that come one by one**, from a loop that works each out, do not need an array first: `SpiFrames` gathers them in a
small buffer and sends it when it is full. `SpiFrames.Pack` puts frames that go out more than once into bytes, once.

```csharp
Span<byte> buffer = stackalloc byte[16];                       // on the stack, 3 bytes at least
var frames = new SpiFrames(bus: 0, bits: 9, buffer);
Pin.Write(cs, false);
frames.Write(command);
for (var i = 0; i < 100; i++) frames.Write(256 + i);
frames.End();                                                  // never leave it out
Pin.Write(cs, true);
```

| Member | What it does |
|---|---|
| `new SpiFrames(bus, bits, buffer)` | Frames of `bits` bits, as many as you write, spare bits after the last. Sends nothing yet |
| `new SpiFrames(bus, bits, buffer, spare, frames)` | Exactly `frames` frames, spare bits where `spare` says (below) |
| `Write(frame)`, `Write(frames)` | One frame, or several |
| `End()` | Sends what still waits. The last bit is out when it returns |
| `SpiFrames.Pack(bits, frames, bytes, spare)` | Sends nothing: puts the frames into `bytes` and returns how many bytes they are. It runs on .NET too |

**Spare bits.** The bus sends whole bytes, so frames that do not fill the last one bring 1 to 7 zeros with them. 8 frames of
any size have none. Where they go is the part's to say:

| `SpareBits` | For a part that | Such as |
|---|---|---|
| `Last`, the usual one | drops an unfinished frame when its chip select goes high, or takes the first bits and ignores the rest | The ILI9341 (datasheet V1.11, 7.1.11) and ST7789VW (V1.0, 8.5) displays; the MCP4822 DAC (DS20002249B, 5.2), whose frames are 16 bits |
| `First` | moves every bit in and keeps the last ones when its latch or chip select goes high | A chain of 74HC595 ([SCLS041J](https://www.ti.com/lit/ds/symlink/sn74hc595.pdf), 8.1 and table 8-1); the TLC5615 DAC ([SLAS142E](https://www.ti.com/lit/ds/symlink/tlc5615.pdf), figure 11: 4 dummy bits, then its 12) |

`First` on a display or an MCP4822 shifts everything: they take the first bits after their chip select. A part that counts
its clocks and wants no more takes neither: send it frames that fill whole bytes.

```csharp
Pin.Write(cs, false);
Spi.WriteFrames(0, 12, [(ushort)(level * 4)], SpareBits.First);   // a TLC5615: 10 bits, level 0 to 1023, and 2 more
Pin.Write(cs, true);
```

`Spi.TransferFrames` skips what comes back with the spare bits, on whichever side they are.

A `SpiFrames` with `First` sends the spare bits before it has the frames, so the number of frames is given at the start
(`new SpiFrames(0, 12, buffer, SpareBits.First, frames: 3)`). Another number would come shifted, so it stops the program: one
too many at that `Write`, none of whose frames is sent (`More SPI frames were written than the number given: this Write sent
none.`), too few at `End` (`Fewer SPI frames were written than the number given: the last were not sent.`). A program that
forgets `End` loses the frames that still wait, and nothing can notice that.

`chipsharp check` refuses a constant size that is not 1 to 16 bits; one known only when the program runs stops it: `An SPI
frame has 1 to 16 bits. (Parameter 'bits')`. There is no call for longer frames, as the wire has no mark between two: 32 bits
are 2 of 16, 24 are 3 of 8, 18 are 2 of 9. `Spi.TransferFrames` with a `read` of another length than `write` stops the program
too, before anything is sent, as `Spi.Transfer` does.

**What it costs.** Nothing on the heap. In the simulators, a frame of a span of 64, with its sending at 8 MHz on the Uno; the
Pico's simulator gives the bus no time, so there it is the program's alone:

| | 8 bits | 9 | 12 | 16 |
|---|---|---|---|---|
| `Spi.WriteFrames`, Uno | 11 µs | 22 µs | 23 µs | 16 µs |
| `Spi.TransferFrames`, Uno | 19 µs | 42 µs | 45 µs | 26 µs |
| `Spi.WriteFrames`, Pico | 0.5 µs | 0.9 µs | 1.1 µs | 0.9 µs |
| `Spi.TransferFrames`, Pico | 0.8 µs | 1.6 µs | 1.7 µs | 1.2 µs |

A call for one frame takes some 90 µs on the Uno and 3 on the Pico, and a `SpiFrames` that is given one at a time 60 and 2 for
each, so give a span where you can. Of an Uno's flash `Spi.WriteFrames` takes 1.0 KB more than `Spi.Transfer` in a small program
and `Spi.TransferFrames` 1.9 KB (3.5 KB when the compiler cannot see that its two spans are as long as each other: the
exception's text comes with it); of its stack some 50 bytes more. A `SpiFrames` takes 4.1 KB, 1.4 KB of which is what its
exceptions print with. On the Pico the two calls take 0.2 and 0.5 KB.

Proven so far: every size, with both places of the spare bits, at lengths from 0 to 50 frames, against bits set and read one by
one on the simulated Pico and Uno; the frames that come back also with RX wired to TX, and from the simulators' MAX31855 and
XPT2046; `First` on their 74HC595. Not yet tried on a real board. A display that uses frames of 9 bits is
[`Tft3Wire`](../components/displays.md#colour-tft-on-three-wires-st7735-st7789-ili9341).

### What the chips' own SPI could do

**Background only: ChipSharp does not use it.** Several chips have frames of other sizes in hardware. The bits on the wire are the
same either way, but for the spare ones, so packing them into bytes serves every chip alike.

| Chip | Frame sizes of its SPI | From |
|---|---|---|
| RP2040, RP2350 | 4 to 16 bits | RP2040 datasheet, 4.4.4, SSPCR0's DSS; RP2350 datasheet, 12.3 (the same PL022) |
| STM32F103, STM32F411 | 8 or 16 | RM0008 Rev 21, 25.5.1, and RM0383 Rev 4, 20.5.1: CR1's DFF, written while the SPI is off |
| STM32H743 | bus 0 (SPI1) 4 to 32, bus 1 (SPI4) 4 to 16 | RM0433 Rev 9, 50.3, table 422 |
| ESP32, ESP32-S3, ESP32-C3, ESP32-C6 | no frames: a transfer of any number of bits, 512 at most without DMA | TRMs: ESP32 v5.9, 20.3.4 and register 20.11; S3 v1.8, register 30.7; C3 v1.4, 27.7; C6 v1.2, 28.7 |
| ESP32-C5 | the same, by its registers' names; its manual was not at hand | |
| CH32V003 | 8 or 16 | CH32V003RM V1.5, 14.3.1: CTLR1's DFF |
| ATmega328P, ATmega32U4 | 8 | DS40002061B, 19.5.3; the ATmega32U4's datasheet was not at hand, its registers are the same |
| nRF52840 | 8: its transfers count bytes | Product Specification, SPIM: TXD.MAXCNT, and CONFIG, which has no size |
| STM8S103 | 8 | RM0016 (DocID14587 Rev 14), 20.4.1 and 20.4.5 |
| ATtiny85, ESP8266 | any: ChipSharp clocks the bits itself | |

The chip can be the device on another board's bus too, behind a select pin: [SPI peripheral](spi-peripheral.md).
