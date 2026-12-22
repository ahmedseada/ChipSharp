# I2S audio

```csharp
I2s.Open(0, sck: 26, ws: 27, dataIn: 28, dataOut: -1, sampleRate: 16_000, bits: 32, I2sChannels.Left);
Span<int> sound = stackalloc int[256];
I2s.Read(0, sound);                       // 16 ms of a microphone: waits until 256 samples have arrived
var waiting = I2s.Available(0);           // how many more have come since, without waiting
```

I2S carries digital audio on three wires: a bit clock (SCK, also called BCLK), a word select (WS, also LRCLK) that says
which slot of a frame, left or right, the bits belong to, and a data line each way. Microphones (INMP441, SPH0645),
amplifiers (MAX98357A) and converters (PCM5102, PCM1808) take it. The chip is the bus's controller: it drives SCK and
WS, one frame of two slots a sample period, and moves each slot's sample most significant bit first, in the Philips
format (WS changes one SCK before a slot's first bit). ChipSharp.Components' `Inmp441` and `Max98357a` are the usual
microphone and amplifier over it ([Audio parts](../components/audio.md)).

| Member | What it does |
|---|---|
| `I2s.Open(bus, sck, ws, dataIn, dataOut, sampleRate, bits, channels)` | Starts the bus: SCK and WS run from now on, the chip receives on `dataIn` and sends on `dataOut` (-1 for none: a microphone needs no `dataOut`, an amplifier no `dataIn`; one at least). `sampleRate` frames a second, 8_000 to 96_000; each slot `bits` wide, 16 or 32 (SCK runs at 32 or 64 times the rate); `channels` which slots the program's samples are. What is sent starts silent. Open again to change it |
| `I2s.Read(bus, Span<short>)`, `I2s.Read(bus, Span<int>)` | Fills the span with what arrived, the oldest first; waits until that many samples have arrived (at most the span's length over the sample rate) |
| `I2s.Write(bus, ReadOnlySpan<short>)`, `I2s.Write(bus, ReadOnlySpan<int>)` | Puts the samples in the ring to be sent; waits while the ring is full and returns once the last is in it (not once it is played) |
| `I2s.Available(bus)` | How many samples have arrived and wait: a `Read` of that many returns at once. It does not wait; 0 on a bus that only sends |
| `I2s.Close(bus)` | Stops the bus: SCK and WS stop, what waits in the ring is dropped, the pins are inputs again |

| `I2sChannels` | Received | Sent |
|---|---|---|
| `Stereo` | both slots: left, right, left, right, ... | the same |
| `Left` | the left slot (WS low), one sample a frame; the right dropped | the left slot; the right silent |
| `Right` | the right slot (WS high); the left dropped | the right slot; the left silent |
| `Mono` | the left slot | the sample in both slots, so an amplifier that plays the left, the right or their mix plays it at full level |

## Samples

A sample is a signed whole number whose full range is the type's, whatever the slot's width: a `short` is a slot's top
16 bits (-32768 to 32767), an `int` its 32 (a 16-bit slot's sample in the top 16 bits and the bottom 16 zero; an
INMP441's 24-bit sample in the top 24 and the bottom 8 zero). So a program picks the type for what it does: `short`
for half the memory and arithmetic that fits in 16 bits, `int` for every bit a part sends. The same code works with
16- and 32-bit slots, and a level computed from the samples means the same on every chip.

Why this and not raw words: the parts differ in how many bits they fill (an INMP441 24 of 32, a MAX98357A takes 16, 24
or 32), and a left-aligned value is what every one of them means by full scale. A program never shifts bits by hand.

## The rings

The chip moves the samples itself, with DMA, between the pins and rings of buffers in the runtime's own memory: nothing
of the program's and no heap, so it keeps receiving and sending while the program does other things, and an interrupt
does not drop a sample. Each ring is a few blocks; the DMA works through them in a circle.

- **Receiving**, the program reads often enough that the ring does not fill, or the oldest samples are overwritten.
- **Sending**, `Write` fills the blocks ahead of the one being played; what was written is played once, then silence
  follows with the clocks running (an amplifier stays quiet, with no click). A block is sent once it is full: the last
  few milliseconds of a sound, a block's worth less than full, wait for the next `Write`.

| Chip | Receive ring | Send ring | A block |
|---|---|---|---|
| RP2040, RP2350 | 16 blocks: 2048 slots (21 ms of stereo at 48 kHz, 64 ms of a 16 kHz microphone) | 8 blocks, 1024 slots | 128 slots |
| ESP32, ESP32-S3 | 12 blocks of 512 bytes (32 ms of 32-bit stereo at 48 kHz) | 8 blocks of 512 bytes | 512 bytes: 128 32-bit or 256 16-bit slots |

On the RP2040 and the RP2350 the DMA itself puts silence back once a block is played (a third channel writes a silent
block's address into the block's place in the list), so a program that stops calling `I2s` hears silence. On the ESP32
and the ESP32-S3 the runtime does it at each call of `I2s`: a program that stops sending and also stops calling `I2s`
for longer than the send ring lasts (21 ms of 32-bit stereo at 48 kHz) hears its last blocks again, until it writes
silence, calls `I2s.Close` or calls any `I2s` method (`Available` will do). ChipSharp.Components' `Max98357a.Mute`
switches the amplifier off with its SD pin.

The RAM it takes, in a program that uses `I2s` only: 12.5 KB on the RP2040 and the RP2350 (one bus), 20 KB on the ESP32s
(both buses' rings).

## Which chips have it

A target whose file says `"i2s"` (how many buses) among its capabilities, and an `"i2s"` table with each bus's pins,
the sample rates and the slot widths:

| Chip (boards) | How | Buses | Pins | Rates, slots |
|---|---|---|---|---|
| RP2040 (`pico`, `pico-w`, `pico-usb`) | a state machine of PIO1 drives SCK and WS and shifts the slots; DMA, no interrupt | 1 | any GPIO; WS the GPIO right after SCK (PIO's side-set pins are consecutive) | 8 to 96 kHz from the state machine's divider (125 MHz, fractional), 16- or 32-bit slots |
| RP2350 (`rp2350-zero`, `rp2350-zero-usb`) | the same, at 150 MHz | 1 | the same | the same |
| ESP32 (`esp32-devkitc`, `esp32-cam`) | I2S0 and I2S1, their own DMA | 2; 1 (bus 1) in a program that uses the [camera](camera-bus.md) | any GPIO that drives (GPIO 34-39 data in only) through the GPIO matrix, but GPIO 6-11, the modules' flash | 8 to 96 kHz from PLL_D2_CLK (160 MHz), MCLK 256 times the rate |
| ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`) | I2S0 and I2S1, GDMA | 2 | any GPIO through the GPIO matrix, but GPIO 26-32, the modules' flash and PSRAM | 8 to 96 kHz from PLL_F160M_CLK (160 MHz), MCLK 256 times the rate |

On every other target `chipsharp check` refuses the class:

```
ChipSharp.Hardware.I2s needs an I2S bus, and the target 'uno' has none (no "i2s" in its file): 6 places in the top-level statements (IL_0011, IL_0073, IL_00ef and 3 more). Build the program for a chip that has one: the ESP32 and the ESP32-S3 (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32s3-n16r8) or the RP2040 and the RP2350 (-t pico, -t rp2350-zero). The nRF52840's I2S, the STM32F411's and STM32H743's SPI/I2S and the ESP32-C3's, C5's and C6's I2S come later (docs/hardware/i2s.md).
```

It also names each constant of `I2s.Open` the target does not have: a bus, a pin not in its bus's list, a pin given
twice, both data pins -1, WS not right after SCK on the RP2040 and the RP2350, a sample rate or a slot width outside
the table, channels outside `I2sChannels`. I2s.Open's pins get the board's caveats as warnings (an ESP32's strapping
pins). On the chip, a bus, pin, rate or width it cannot take, a bus used before `Open`, and a `Read` of a bus with no
`dataIn` (or a `Write` of one with no `dataOut`) stop the program with a message, for instance
`I2S bus 0 does not receive: open it with a dataIn pin.` A program that never uses `I2s` links none of it, and builds to
the same bytes as before. The interpreter's PC build (`host-vm`) has none (its file has no `"i2s"`).

**In a program that uses Wi-Fi** on the ESP32 and the ESP32-S3 (built with ESP-IDF: [ESP-IDF builds](../targets/esp-idf.md)),
`I2s` is refused for now: `ChipSharp.Hardware.I2s is not in a program that uses Wifi on 'esp32s3-devkitc' yet`. The
same program without `Wifi` is the freestanding build, which has it.

### The RP2040 and the RP2350

A state machine of PIO1 runs a 12-instruction program: each bit is four of its cycles, SCK low for two and high for
two; the data changes as SCK falls and is read as it rises; WS changes with the last bit of each slot. Its divider is
clk_sys over 8 times the slot's bits times the sample rate, a fraction, so SCK has a jitter of one cycle of clk_sys (8
ns at 125 MHz, 6.7 ns at 150 MHz), which the parts take. Five DMA channels (7 to 11) move the slots: two keep the
receive ring filling for good, three feed the send ring and put silence back behind it.

PIO1 is shared: the pulse counters' state machines on the RP2040 (rp2040_pulse_counter.c) take theirs from 3 down and
I2S the lowest free one, so they run together; but `Bitstream` uses PIO1 for its 5th to 8th pins and puts PIO1 through a
reset when its 5th pin opens, so a program with I2S has 4 bit streams (PIO0's).

### The ESP32 and the ESP32-S3

The I2S peripherals in their standard mode, set up as ESP-IDF sets them, MCLK 256 times the sample rate from a 160 MHz
clock divided by N + b/a, SCK MCLK over 4 (32-bit slots) or 8 (16-bit). Both ways on one bus, the receiving side takes
the sending side's SCK and WS inside the chip (ESP-IDF's full duplex). On the classic ESP32 the 160 MHz clock needs the
BBPLL, which the ROM may leave off when it starts a program flashed at 0x1000: the first `Open` starts it at 320 MHz,
as ESP-IDF's start-up does; the CPU stays on the crystal. No ChipSharp program has done that on a real board yet:
`examples/esp32cam-i2s-probe` shows whether it works, with no parts, by counting the samples that arrive in a second.

## In the simulator

tools/rp2040-sim has an INMP441 and a MAX98357A on three pins each (devices/i2s.mjs), which watch SCK and WS as the
parts do:

```
node run.mjs Program.uf2 --ms 120 --i2s mic@26,27,14=440 --i2s speaker@26,27,15
[    30.192 ms] I2S speaker GPIO26/27/15: 160 frames, 15999 Hz, 32-bit slots; left peak 8000, 500 Hz; right peak 8000, 500 Hz
```

`mic@<sck>,<ws>,<sd>=<hertz>` sends a sine in the left slot (`mic-right`: the right; `=<file>`: a raw 16-bit mono
file's samples); `speaker@<sck>,<ws>,<din>[=<file>]` prints every 10 ms what it heard, each slot's peak (its top 16
bits) and frequency, and keeps the samples in the file. QEMU and chipsim do not model the ESP32s' I2S.

## Coming later

- The nRF52840's I2S peripheral (EasyDMA, MCK from its 32 MHz clock: the nRF52840 product specification, 6.10).
- The STM32F411's and STM32H743's SPI/I2S (I2S mode of SPI2 and SPI3, PLLI2S on the F411; SAI too on the H743).
- The ESP32-C3's, C5's and C6's I2S: the S3's peripheral, register for register, with their own GDMA or AHB-DMA and
  clocks (PCR on the C5 and C6); esp32s3_i2s.h is the start.
- I2S in a program that uses Wi-Fi on the ESP32s (ESP-IDF's own driver, i2s_std).
- On the ESP32s, silence after the last block without the program's calls (the DMA's owner bits, tried on a board).
- How much the ring may take without waiting (`Write`'s room), 24-bit slots, a part as the bus's controller (the chip
  a slave), and PDM microphones.

The Arduino Uno and the other AVRs, the CH32V003, the STM8 and the Padauk chips have no I2S.
