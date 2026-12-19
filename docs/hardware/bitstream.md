# Bit streams (pins the chip times)

```csharp
Bitstream.Open(16, zeroHigh: 300, oneHigh: 625, period: 1250, reset: 300_000);   // nanoseconds: a WS2812B-V5's bits
Span<byte> grb = stackalloc byte[3];                                              // one LED: green, red, blue
grb[1] = 255;                                                                      // red
Bitstream.Write(16, grb);                                                          // the bits, then the line low 300 us
```

A bit stream is a pin the chip times itself, bit by bit, for parts that take their data as pulses on one wire: each
bit a high and then a low, the high's length saying 0 or 1 (WS2812 and SK6812 LEDs and their kin; their datasheets
call it NRZ). C# cannot time a pin to a tenth of a microsecond; hardware that runs its own small program on a pin by its
own clock can. ChipSharp.Components' `Ws2812Pin` is a chain of LEDs over it
([Addressable RGB LEDs](../components/displays.md#addressable-rgb-leds-ws2812b-sk6812)).

| Member | What it does |
|---|---|
| `Bitstream.Open(pin, zeroHigh, oneHigh, period, reset)` | Makes the pin a bit stream output, low. Every bit lasts `period` nanoseconds, high for `zeroHigh` of them for a 0 and `oneHigh` for a 1 (0 < zeroHigh < oneHigh < period, up to 1 ms); after the last bit of each `Write` the line stays low for `reset` nanoseconds. The same pin and times again change nothing (but the reset), so a part may call it before each write |
| `Bitstream.Write(pin, data)` | Sends the bytes, each from its most significant bit, and returns once the last bit has left and the line has been low for the reset time (at once for no bytes) |

**Which chips have it.** A target whose file says `"bitstream": true`:

| Chip (boards) | How | Pins at once | Ticks |
|---|---|---|---|
| RP2040 (`pico`, `pico-w`) | PIO0's and PIO1's state machines | 8 | 8 ns (125 MHz) |
| RP2350 (`rp2350-zero`, `pico-plus2`) | PIO0's and PIO1's state machines | 8 | 6.7 ns (150 MHz) |
| ESP32 (`esp32-devkitc`, `esp32-cam`) | the RMT's 8 channels | 8 | 25 ns ([The ESP32](#the-esp32)) |
| ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`) | the RMT's TX channels | 4 | 25 ns ([The ESP32-S3, C3, C5 and C6](#the-esp32-s3-c3-c5-and-c6)) |
| ESP32-C3 (`esp32c3-supermini`), ESP32-C6 (`esp32c6-supermini`) | the RMT's TX channels | 2 | 25 ns |
| ESP32-C5 (`esp32c5-devkitc`, `esp32c5-mini`) | the RMT's TX channels | 2 | 20.8 ns (48 MHz) |

The boards' own WS2812s are on bit stream pins: GPIO 16 on the RP2350-Zero, GPIO 48 on the ESP32-S3 N16R8, GPIO 38
(v1.1) or 48 (v1.0) on the ESP32-S3-DevKitC-1, GPIO 27 on the ESP32-C5-DevKitC-1, GPIO 8 on the ESP32-C6 SuperMini.

Every other chip has none, and `chipsharp check` refuses the class there:

```
ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target 'uno' has none (no "bitstream": true in its file): 2 places in the top-level statements (IL_0016 and IL_003c). Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, -t rp2350-zero), or the ESP32s' RMT (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32c3-supermini, -t esp32c5-devkitc, -t esp32c6-supermini). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX instead, on the chips whose SPI clock can draw their bits (docs/components/displays.md).
```

No other chip's runtime has any code for it, and a program that never uses `Bitstream` links none of it: on the
ESP32s it is compiled in the PWM file's object, so an image that does not use it stays byte for byte as it was. The
interpreter (`--engine interpreter`) has none either: the bit stream is the native code's alone.

The RP2040's and the RP2350's PIO keep sending while an interrupt runs. The ESP32s' RMT is refilled from the program's
bytes as it sends, so interrupts wait while that goes on: about 30 µs an LED (on the ESP32, only past the 21 LEDs its
memory holds at once on the first pin).

**How the RP2040 and the RP2350 make it.** Each pin is a PIO state machine's (PIO0's four, then PIO1's: 8 pins at
once), running pico-sdk's `ws2812.pio` (pico-examples, BSD-3-Clause), four instructions with one side-set pin:

```
out x, 1      side 0 [T3 - 1]   ; the next bit; the line low (the end of the bit before), T3 cycles
jmp !x, 3     side 1 [T1 - 1]   ; the line high, T1 cycles: every bit starts so
jmp 0         side 1 [T2 - 1]   ; a 1: high T2 cycles more
nop           side 0 [T2 - 1]   ; a 0: low T2 cycles, then T3 more
```

So a 0 is high T1 and low T2 + T3, a 1 high T1 + T2 and low T3. pico-sdk fixes T1, T2 and T3 at 3, 3 and 4 and
divides the clock by a fraction (150 MHz / 8 MHz = 18.75 on the RP2350); `Open` instead works out T1, T2 and T3 (1 to
16 cycles each: one side-set bit leaves four of delay) and a whole divider (1 to 65535) from the times asked for, the
nearest it can make, so every edge falls on a cycle of the chip's clock with no fractional divider's jitter. The
autopull at 8 bits, shifting left, takes each byte from the TX FIFO (joined: 8 deep); when it runs dry, `out` stalls,
and its side-set keeps the line low. `Write` waits for room in the FIFO for each byte, then for the last byte's bits,
then sleeps through the reset. The registers, as pico-sdk's `ws2812_program_init` and `pio_sm_init` set them, and the
instructions' encodings are the datasheets' (RP2040 chapter 3, RP2350 chapter 11), checked by the tests against
Raspberry Pi's SVD files and the words `pioasm` makes of `ws2812.pio`.

What each chip makes of a WS2812's times (a 0's high and low, a 1's high and low, in nanoseconds):

| Asked for | RP2040, 125 MHz | RP2350, 150 MHz |
|---|---|---|
| 300 / 950, 625 / 625 (`Ws2812Timing.V5`) | 288 / 960, 624 / 624 (a divider of 6; 6, 7, 13 cycles) | 320 / 960, 640 / 640 (6; 8, 8, 16) |
| 400 / 850, 800 / 450 (`Ws2812Timing.Classic`) | 400 / 840, 800 / 440 (5; 10, 10, 11) | 400 / 840, 800 / 440 (6; 10, 10, 11) |
| 375 / 875, 750 / 500 (pico-sdk's) | 384 / 864, 736 / 512 (4; 12, 11, 16) | 380 / 887, 760 / 507 (19; 3, 3, 4) |

**Interrupts.** The PIO times every bit, so an interrupt during `Write` does not change one. A handler that runs
longer than the FIFO and the state machine hold (8 bytes and the one being sent: some 90 us at 1.25 us a bit) lets
the line rest low between two bytes, and a part whose reset is that short (the earlier WS2812B's, 50 us) takes it as
the end of the frame.

**Mistakes** stop the program with a message: a pin the chip does not have (`GPIO 30 does not exist: a bit stream's
pin on the RP2040 is GPIO 0 to 29.`), times out of order, times the PIO cannot make (a 0's and a 1's high within one
cycle of each other), a ninth pin (`GPIO 10 cannot be a bit stream: PIO0's and PIO1's 8 state machines drive 8 other
pins already.`), and a `Write` before `Open` (`GPIO 5 is not a bit stream: call Bitstream.Open(5, zeroHigh, oneHigh,
period, reset) first.`).

**What it costs**: `Open` and `Write` are 1.7 KB of the RP2040's flash (1.9 KB of the RP2350's; `Open`, with its search
for the divider, two thirds of it) and 196 bytes of RAM, the eight state machines' table, and bring the runtime's
failure output with them: a program of the snippet above is 5.1 KB on the Pico and 6.0 KB on the RP2350-Zero (a blink:
1.2 and 2.8 KB). The examples with `Ws2812Pin`: `pico-ws2812` 6.2 KB and 208 bytes of RAM, `rp2350zero-rgb-led` 6.1 KB
and 236 bytes. A program that does not use it is byte for byte as it was.

**How it is tested**, not yet on a real board: on the PC, the divider and parts each chip makes for each timing,
within the datasheets' tables; the instructions as `pioasm` assembles `ws2812.pio`; the registers, bits, the RESETS bit
and the GPIO functions against the SVDs; `chipsharp check` on every board. In the simulators, whose WS2812 chains decode
a pin's edges (`--pin 2=ws2812`: [Pins in the simulator](simulator.md#pins-in-the-simulator)): on the Pico (rp2040js's
PIO, run by the harness in simulated time) and the RP2350-Zero (rp2350js's own PIO), five chains at once, the fifth on
PIO1, every bit within the tables, and the examples `pico-ws2812` and `rp2350zero-rgb-led`. No logic analyser has looked
at a chip's pin yet.

## The ESP32

Not yet tried on a real board. chipsim's model of the RMT is all it has run on: Espressif's QEMU has none (its
`esp32.rmt` is an unimplemented device).

**How the ESP32 makes it.** The RMT, the remote control peripheral (TRM v5.9, chapter 30), has 8 channels:

- Each pin is a channel's, 0 to 7 in the order the pins open: 8 pins at once.
- A channel's output reaches any pin that can drive through the GPIO matrix (signals 87 to 94). GPIO 34-39 cannot drive.
- A channel counts the APB, 40 MHz in ChipSharp: a tick is 25 ns. A part longer than 819 us takes ticks of 50 ns.
- Each bit is one word of the RMT's memory: the high for its ticks, then the low for the rest. A word of 0 after the last
  bit ends the write. The line stays low between writes.
- Each time is the nearest tick: the 0's high, the 1's high and the bit, each rounded on its own; the lows are what is
  left.

What it makes of a WS2812's times (a 0's high and low, a 1's high and low, in nanoseconds): all three exactly.

| Asked for | ESP32, ticks of 25 ns |
|---|---|
| 300 / 950, 625 / 625 (`Ws2812Timing.V5`) | 300 / 950, 625 / 625 (12, 38; 25, 25 ticks) |
| 400 / 850, 800 / 450 (`Ws2812Timing.Classic`) | 400 / 850, 800 / 450 (16, 34; 32, 18) |
| 375 / 875, 750 / 500 (pico-sdk's) | 375 / 875, 750 / 500 (15, 35; 30, 20) |

**The memory.** The RMT has 512 words, 8 blocks of 64. A write runs alone, so its channel takes every block from its
own to the last:

- the first pin opened (channel 0) has 512 words: 63 bytes at once, 21 LEDs;
- the eighth (channel 7) has 64 words: 7 bytes, 2 LEDs.

A longer write is refilled while the RMT sends it, as ESP-IDF does: one half of the memory while the RMT sends the
other half. The RMT's threshold event says when a half is sent; `Write` polls it. There is no interrupt handler: one
would be in every program.

**Interrupts.** While halves are still to be refilled, interrupts wait. A late refill would send old bits. For WS2812
LEDs this is about 30 us for each LED past what the memory holds (21 LEDs on the first pin). A write that fits in the
memory makes interrupts wait for nothing. In chipsim the refills keep up with bits of about 350 ns and longer; a long
write of shorter bits stops the program, saying how many bytes fit at once.

**Mistakes** stop the program with a message, as on the RP2040:

- a pin that cannot drive, or that the chip does not have: `GPIO 34 cannot be a bit stream: the ESP32's outputs are
  GPIO 0-19, 21-23, 25-27, 32 and 33 (34-39 are inputs only).`;
- times out of order, as on the RP2040;
- times the RMT cannot make: `The ESP32's RMT cannot make bits of 1250 ns high for 300 or 310 ns: ...` (the 0's and the
  1's high in the same tick);
- a ninth pin: `GPIO 32 cannot be a bit stream: the RMT's 8 channels drive 8 other pins already.`;
- a `Write` before `Open`, as on the RP2040;
- a refill too late: `GPIO 18's bits of 75 ns went out faster than the CPU could write the next ones into the RMT's
  memory: write 63 bytes at most at once with bits so short.`

**Pins.** `chipsharp check` holds a constant pin to the board's list (`"pinFunctions"."bitstream"`), a pin given to
`Bitstream` or to `new Ws2812Pin(...)` (which keeps it in a field, so the check looks at the constructor's argument):

- the DevKitC: every pin that can drive but the module's flash, GPIO 6-11 (`new Ws2812Pin(34, ...)`: `GPIO 34 cannot
  be a bit stream on the target 'esp32-devkitc'. A bit stream can be GPIO 0 to 5, 12 to 19, 21 to 23, 25 to 27, 32 or
  33.`);
- the ESP32-CAM: PWM's pins, GPIO 0-4, 12-15 and 33. Not the camera's, the flash's or the PSRAM's.

**What it costs.** `Open` and `Write` are 1.8 KB of IRAM and 225 bytes of RAM (the 8 channels' table), with the
runtime's failure output. The snippet at the top of this page is 5.9 KB of IRAM and 1.9 KB of DRAM on the DevKitC (a
blink: 3.7 KB and 568 bytes). The example `pico-ws2812`, built for `esp32-devkitc` unchanged (GPIO 2), is 6.9 KB and
2.2 KB. A program that does not use it is byte for byte as it was: the code is in the PWM file's object
(`esp32_bitstream.h`, included by `esp32_pwm.c`), as the pulse counters are.

**How it is tested**, not yet on a real board:

- On the PC: the RMT's registers and bits against Espressif's SVD; `chipsharp check` on the DevKitC and the ESP32-CAM.
- In chipsim, whose RMT model sends each word at its own tick and refills as the chip would (`--pin GPIO18=ws2812`):
  a chain frame by frame; five chains at once (RGB, SK6812RGBW, the earlier WS2812B's timing, and two on `Bitstream`
  itself); a 30-LED frame on the eighth pin and a 40-LED one on the first, each refilled as it goes; every bit within
  the tables; the words the runtime writes for each timing; every message.
- chipsim's time is in ticks of 62.5 ns, so its chains print the 300 ns high as 313 (`bits: 0 is 313/938 ns, 1 is
  625/625 ns`). The RMT's own times are the table's.
- No logic analyser has looked at an ESP32's pin yet.

## The ESP32-S3, C3, C5 and C6

These chips' RMT is a later design than the ESP32's: its TX channels are separate from its RX channels, and each TX
channel has its own 48 words of RAM. Not yet tried on a real board: chipsim's model of it (`EspRmt2`) runs it, and
Espressif's QEMU has no RMT.

**Which chips, and how many pins.** One pin for each TX channel of the RMT:

| Chip | Boards | TX channels | Ticks |
|---|---|---|---|
| ESP32-S3 | `esp32s3-devkitc`, `esp32s3-n16r8` | 4 (channels 0-3) | 25 ns (the 40 MHz crystal) |
| ESP32-C3 | `esp32c3-supermini` | 2 (channels 0-1) | 25 ns (the 40 MHz crystal) |
| ESP32-C5 | `esp32c5-devkitc`, `esp32c5-mini` | 2 (channels 0-1) | 20.8 ns (the 48 MHz crystal) |
| ESP32-C6 | `esp32c6-supermini` | 2 (channels 0-1) | 25 ns (the 40 MHz crystal) |

**How the RMT makes it** (`espressif_bitstream.h`, shared by the four chips; each chip's numbers are in its chip
header):

- Each bit is one word of the RMT's RAM: a high for its ticks, then a low for the rest of the bit.
- The channels count the crystal, not APB, so the times do not change with the CPU's clock.
- A time is the nearest whole number of ticks. A WS2812's 300, 625 and 1250 ns are exact at 40 MHz. At the C5's 48 MHz
  they are 292, 625 and 1250 ns (14, 30 and 60 ticks).
- A part longer than an entry holds (15 bits, 819 us at 40 MHz) takes a larger divider: 50 ns ticks for the 1 ms bits.
- Each part must be longer than 11 cycles of the crystal (275 ns at 40 MHz): the TRM's shortest entry, 5 APB cycles
  and 6 of the RMT's clock. On the C5 it is 12 cycles (250 ns): behind ESP-IDF's bootloader its APB is 40 MHz.
- Each TX channel has its own block of 48 words. The RX channels' blocks are left alone.
- A frame longer than 48 bits is sent from the block in a loop, refilled as it goes: the block filled first, then half
  of it again each time the RMT says it has sent 24 words (its TX threshold event), as ESP-IDF's driver does.
- The event is polled, not an interrupt: a handler would be in every program.
- The end of the frame is a word of 0, the RMT's end-marker. The line then idles low for the reset time.

**Interrupts.** A refill must come within 24 bits (30 us at 1.25 us a bit). So `Write` holds interrupts off while the
RMT sends: about 30 us for each LED, 1.8 ms for 60 LEDs. The reset time after the frame is slept with interrupts on.
A pin event or a timer event that comes meanwhile runs once the frame is out.

**Mistakes** stop the program with a message, as on the RP chips:

- a pin the chip does not have (`GPIO 22 does not exist: a bit stream's pin on the ESP32-S3 is GPIO0 to GPIO21 and
  GPIO26 to GPIO48.`);
- times out of order (the same message as the RP chips');
- times the RMT cannot make (`The ESP32-S3's RMT cannot make bits of 2000 ns high for 200 or 1100 ns: at 40 MHz (25 ns
  a tick) each part (a 0's and a 1's high and low) must be longer than 11 cycles of the crystal, 275 ns, and a 0's high
  a tick shorter than a 1's.`);
- one pin more than the TX channels (`GPIO 5 cannot be a bit stream: the ESP32-S3's RMT has 4 TX channels, and they
  drive 4 other pins already.`);
- a `Write` before `Open` (the RP chips' message).

`chipsharp check` also refuses a constant pin the board keeps for itself (its `"pinFunctions"."bitstream"`): the flash's,
the PSRAM's, USB's and UART0's, given to `Bitstream` or to `new Ws2812Pin(...)`. With the reason where the board file
gives one (its `"pinUses"`):

```
GPIO 12 cannot be a bit stream on the target 'esp32c6-supermini': 1 place in the top-level statements (IL_0014). GPIO 12 is the USB D- of the board's USB-C port (the chip's USB Serial/JTAG: the console, and the only way to flash). A bit stream can be GPIO 0 to 9 or 14 to 23.
```

It warns of a pin the board means for something else (its `"pinWarnings"`: the C6 SuperMini's BOOT on GPIO 9), but
not of the boards' own LEDs as bit streams.

**What it costs.** A program that does not use `Bitstream` is byte for byte as it was. `examples/esp32s3n16r8-rgb-led`
is 6.7 KB of code on the N16R8 board, `examples/esp32c6-rgb-led` 5.0 KB (its `.rom.bin`) on the C6 SuperMini.

**How it is tested**, not yet on a real board:

- On the PC: the registers and bits the C uses against each chip's SVD, the chip's RMT data against ESP-IDF v6.1.1, and
  the ticks of each timing at each crystal, inside the datasheets' tables (`EspressifBitstreamRuntimeTests`).
- In chipsim (`--pin GPIO48=ws2812`): one chain on each TX channel at once, a strip of 30 LEDs (720 bits, refilled 29
  times), an SK6812RGBW chain, the earlier WS2812B's timing, `Bitstream` itself, every bit within the tables; the
  examples `esp32s3n16r8-rgb-led` and `esp32c6-rgb-led`; the C5 DevKitC-1's own LED on GPIO 27 and the C6
  SuperMini's on GPIO 8; and each message (`Esp32s3Ws2812Tests`, `Esp32c3Ws2812Tests`, `Esp32c5Ws2812Tests`,
  `Esp32c6Ws2812Tests`, `Esp32c6ExampleTests`).
- `chipsharp check`: every board passes `Ws2812Pin` on its LED's pin, and refuses one on a pin it keeps, with
  `Bitstream` or `new Ws2812Pin(...)` (`Ws2812PinProgramTests`, `BitstreamPinCheckTests`).
- chipsim's RMT model is strict: a channel takes its settings only at `CONF_UPDATE`, and what it does not model (the
  carrier, loop mode, FIFO access, the RX channels, the RMT's interrupt) stops the run, saying so.
- Espressif's QEMU (9.2.2) has no RMT: on the S3 its registers are an unimplemented device, and its C3, C5 and C6
  machines have none (`hw/riscv/esp32c3.c`, `esp32c5.c`, `esp32c6.c` in its sources).

Sources: ESP-IDF v6.1.1 (`rmt_ll.h`, `rmt_struct.h`, `soc_caps.h`, `gpio_sig_map.h`, `rmt_tx.c`), the ESP32-C3 TRM v1.4
chapter 33 and the ESP32-S3 TRM pre-release v0.5 chapter 33.
