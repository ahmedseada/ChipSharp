# Bit streams (pins the chip times)

```csharp
Bitstream.Open(16, zeroHigh: 300, oneHigh: 625, period: 1250, reset: 300_000);   // nanoseconds: a WS2812B-V5's bits
Bitstream.Write(16, 0, 255, 0);                                                    // one LED's green, red, blue: red
```

A bit stream is a pin the chip times itself, bit by bit, for parts that take their data as pulses on one wire: each
bit a high and then a low, the high's length saying 0 or 1 (WS2812 and SK6812 LEDs and their kin; their datasheets
call it NRZ). C# cannot time a pin to a tenth of a microsecond; hardware that runs its own small program on a pin by its
own clock can, and so can a loop in the runtime whose every instruction's cycles are counted (the AVRs'). ChipSharp.Components' `Ws2812Pin` is a chain of LEDs over it
([Addressable RGB LEDs](../components/displays.md#addressable-rgb-leds-ws2812b-sk6812)).

| Member | What it does |
|---|---|
| `Bitstream.Open(pin, zeroHigh, oneHigh, period, reset)` | Makes the pin a bit stream output, low. Every bit lasts `period` nanoseconds, high for `zeroHigh` of them for a 0 and `oneHigh` for a 1 (0 < zeroHigh < oneHigh < period, up to 1 ms); after the last bit of each `Write` the line stays low for `reset` nanoseconds. The same pin and times again change nothing (but the reset), so a part may call it before each write |
| `Bitstream.Write(pin, data)` | Sends the bytes (a span, or the bytes themselves: `Bitstream.Write(pin, green, red, blue)`, kept on the stack), each from its most significant bit, and returns once the last bit has left and the line has been low for the reset time (at once for no bytes) |

**Which chips have it.** A target whose file says `"bitstream": true`:

| Chip (boards) | How | Pins at once | Ticks |
|---|---|---|---|
| RP2040 (`pico`, `pico-w`) | PIO0's and PIO1's state machines | 8 | 8 ns (125 MHz) |
| RP2350 (`rp2350-zero`, `pico-plus2`) | PIO0's and PIO1's state machines | 8 | 6.7 ns (150 MHz) |
| ESP32 (`esp32-devkitc`, `esp32-cam`) | the RMT's 8 channels | 8 | 25 ns ([The ESP32](#the-esp32)) |
| ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`) | the RMT's TX channels | 4 | 25 ns ([The ESP32-S3, C3, C5 and C6](#the-esp32-s3-c3-c5-and-c6)) |
| ESP32-C3 (`esp32c3-supermini`), ESP32-C6 (`esp32c6-supermini`) | the RMT's TX channels | 2 | 25 ns |
| ESP32-C5 (`esp32c5-devkitc`, `esp32c5-mini`) | the RMT's TX channels | 2 | 20.8 ns (48 MHz) |
| ATmega328P (`uno`, `nano`, `nano-old-bootloader`, `atmega328p-bare-16mhz`; `atmega328p-bare`) | a loop counted in the clock's cycles, interrupts off ([The AVRs](#the-avrs-atmega328p-atmega32u4-attiny85)) | any | 62.5 ns (16 MHz); 125 ns (8 MHz) |
| ATmega32U4 (`promicro`) | the same loop | any | 62.5 ns (16 MHz) |
| ATtiny85 (`attiny85`; `digispark`) | the same loop | any | 125 ns (8 MHz); 60.6 ns (16.5 MHz) |

The boards' own WS2812s are on bit stream pins: GPIO 16 on the RP2350-Zero, GPIO 48 on the ESP32-S3 N16R8, GPIO 38
(v1.1) or 48 (v1.0) on the ESP32-S3-DevKitC-1, GPIO 27 on the ESP32-C5-DevKitC-1, GPIO 8 on the ESP32-C6 SuperMini.

**In a program that uses Wi-Fi** on the ESP32 and ESP32-S3 boards, built with ESP-IDF (Wi-Fi wave 2, piece E2b:
[ESP-IDF builds](../targets/esp-idf.md#pulse-counters-and-bit-streams-in-a-wi-fi-program)): the same channels, pins,
25 ns ticks, times and messages, so `Ws2812Pin` works there too. The ESP32's RMT counts ESP-IDF's 80 MHz APB over twice
the divider; the refills run from IRAM; and every wait for the RMT has a time limit (twice the frame's time and a
millisecond), so a write never hangs where no RMT answers (Espressif's QEMU).

Every other chip has none, and `chipsharp check` refuses the class there:

```
ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target 'bluepill' has none (no "bitstream": true in its file): 2 places in the top-level statements (IL_0016 and IL_003c). Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, -t rp2350-zero), the ESP32s' RMT (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32c3-supermini, -t esp32c5-devkitc, -t esp32c6-supermini), or an AVR's loop counted in cycles (-t uno, -t nano, -t promicro, -t attiny85, -t digispark). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX instead, on the chips whose SPI clock can draw their bits (docs/components/displays.md).
```

No other chip's runtime has any code for it, and a program that never uses `Bitstream` links none of it: on the
ESP32s it is compiled in the PWM file's object, and on the AVRs it is in files of its own whose every function and
variable the linker leaves out, so an image that does not use it stays byte for byte as it was. The interpreter
(`--engine interpreter`) has none either: the bit stream is the native code's alone.

The RP2040's and the RP2350's PIO keep sending while an interrupt runs. The ESP32s' RMT is refilled from the program's
bytes as it sends, so interrupts wait while that goes on: about 30 µs an LED (on the ESP32, only past the 21 LEDs its
memory holds at once on the first pin). On the AVRs the CPU makes every edge, so interrupts wait for the whole write,
the same 30 µs an LED.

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

## The AVRs (ATmega328P, ATmega32U4, ATtiny85)

Not yet tried on a real board. An AVR has no peripheral that times a pin bit by bit, and its SPI clock misses a
WS2812's (16 MHz / 2, 4, 8, ...: [Addressable RGB LEDs](../components/displays.md#addressable-rgb-leds-ws2812b-sk6812)).
But every instruction of its CPU takes a cycle count the AVR Instruction Set Manual gives (DS40002198C, 2024: OUT 1,
ST 2, LD 2, SBRC 1 or 2, SBIW 2, RJMP 2, BREQ and BRNE 1 or 2, ...), so the runtime makes every edge itself, in a loop
counted in the clock's cycles with interrupts off, as Adafruit's NeoPixel library and light_ws2812 do
(`avr_bitstream.c` and `avr_bitstream.S` in src/ChipSharp.Runtime.Avr, shared by the three chips).

**The loops.** The runtime has two shapes of bit for each clock, made once for the board by `AvrRuntime.NearestShape`:
the whole cycles nearest `Ws2812Pin`'s two timings, the WS2812B-V5's and SK6812's (300, 625, 1250 ns) and the earlier
WS2812B's (400, 800, 1250 ns). `Open` takes the one whose four times (a 0's high and low, a 1's high and low) are
nearest those asked for, each within 150 ns (the earlier WS2812B's and the SK6812's tolerance), and refuses times
neither makes. Every bit of a loop is as many cycles as the next, a byte's last one too:

| Clock (boards) | Writes | `Ws2812Timing.V5`: 0 high / low, 1 high / low | `Ws2812Timing.Classic` | The loop |
|---|---|---|---|---|
| 16 MHz (`uno`, `nano`, `atmega328p-bare-16mhz`, `promicro`) | ST, one loop for every port | 313 / 938, 625 / 625 (5, 10, 20 cycles) | 375 / 875, 813 / 438 (6, 13, 20) | a bit at a time, some 60 bytes |
| 16.5 MHz (`digispark`) | OUT | 303 / 909, 606 / 606 (5, 10, 20) | 424 / 848, 788 / 485 (7, 13, 21) | a bit at a time |
| 8 MHz (`atmega328p-bare`, `attiny85`) | OUT, a loop for each port | 250 / 1000, 625 / 625 (2, 5, 10) | 375 / 875, 750 / 500 (3, 6, 10) | a byte's 8 bits written out, 150 to 250 bytes |

Every time is inside the table of the parts its shape is for, at the clock's nominal frequency: the WS2812B-V5's and
the SK6812's for `V5`, the earlier WS2812B's for `Classic`. A clock's error moves them all alike: a crystal's is
nothing to them, an internal RC oscillator's (`atmega328p-bare`, `attiny85`: the ATtiny85's factory calibration is 10%
at most) can be; at 8 MHz a chip 7.7% fast makes `V5`'s 1 high 580 ns, the WS2812B-V5's least.

- **The writes.** A loop writes the whole PORTx: its value with the pin high and with it low, read once interrupts are
  off, so the port's other pins keep their levels. With ST through a pointer (2 cycles) when that makes the same
  shapes as OUT would, so one loop of each shape serves every port; else with OUT (1 cycle), whose I/O address is part
  of the instruction: a loop of each shape for each port (ports B, C and D on the ATmega328P at 8 MHz, six loops).
- **A bit at a time** (16 MHz and up): the high written, this bit's level worked out (SBRC, MOV) and written, the next
  bit shifted in (LSL), the low written; a byte's last bit takes a path of its own exactly as long, which loads the next
  byte, sets 8 bits and counts the bytes left.
- **A byte's 8 bits written out** (8 MHz, whose 10 cycles a bit leave no room for that): each bit works out the next
  one's level between its writes; the next byte is loaded at bit 7, the bytes left counted at bit 6, and the loop goes
  round at bit 0, all in the bits' spare cycles.
- **Clocks.** The chips' files give the clocks the loops are made for, `"bitstream": { "clockHz": [8000000, 20000000] }`
  (the ATmega32U4's to 16 MHz, its highest): below 8 MHz a bit of 1.25 µs leaves the loop too few cycles. `chipsharp
  check` refuses `Bitstream` on a board whose `"clockHz"` is outside, saying why (a board file of one's own for an
  ATtiny85 at 1 MHz, `{ "inherits": "attiny85", "clockHz": 1000000, ... }`):

```
ChipSharp.Hardware.Bitstream on the target 'tiny-1mhz' is a loop counted in the chip's clock cycles, made for 8 MHz to 20 MHz, and the target runs at 1 MHz (its "clockHz"): 2 places in the top-level statements (IL_0015 and IL_003a). Run the chip at 8 MHz to 20 MHz (a board file whose "clockHz" is one of them, as -t attiny85's 8 MHz and -t digispark's 16.5 MHz), or build the program for a chip with a peripheral that times the pin (docs/hardware/bitstream.md lists them).
```

- **Pins.** Any pin of the chip's ports, any number of pins at once, each with its own shape and reset:
  `"pinFunctions"."bitstream"` is the plain pins (the Uno's 0-19, the Pro Micro's headers, the ATtiny85's PB0-PB4), and
  `chipsharp check` refuses another constant pin (the Nano's A6 and A7, analog inputs only). On the ATtiny85 the
  console's pin can be one too, as with `Pin`: a program that writes to the console as well sends both on it.
- **Interrupts** wait while the bits go: 24 bits an LED, 30 µs at 1.25 µs a bit, 480 µs for a ring of 16. The clock's
  overflow interrupt comes late, not lost, while a write is shorter than a round of its timer: Timer1's 32.8 ms on the
  ATmega328P and the ATmega32U4 (65.5 ms at 8 MHz), Timer0's 2 ms on the ATtiny85 at 8 MHz (some 68 LEDs) and 0.99 ms
  at 16.5 MHz (some 34); a longer chain makes the clock lose a round. A serial port's receiver holds two bytes and a
  third in its shift register, so at 115200 baud bytes that arrive during a write longer than some 260 µs (8 LEDs) may
  be lost, as with Adafruit's library.
- **The bytes** must be in RAM: a `stackalloc`'d span or a static array, as `Ws2812Pin`'s buffer is. A program's
  constants are in flash on an AVR, which the loop's LD cannot read (LPM, a cycle longer, has no room in the 8 MHz
  loops).

**Mistakes** stop the program with a message: a pin the runtime does not drive (`Pin 20 cannot be a bit stream: on the
Arduino Nano it is one of pins 0 to 19 (D0 to A5).`), times no loop makes or a reset past 65.535 ms (`The ATmega328P at
16 MHz makes a bit stream's zeroHigh, oneHigh and period 313, 625 and 1250 ns or 375, 813 and 1250 ns, within 150 ns,
and a reset of 0 to 65535000 ns: not 500, 1200, 2500 and 300000.`), a `Write` before `Open` (`Pin 6 is not a bit
stream: call Bitstream.Open first.`), and bytes in flash (`Bitstream.Write sends bytes from RAM, not flash: copy
constant ones into a stackalloc'd span first.`).

**What it costs**: the snippet at the top of this page (on pin 6, or PB1) is 3.4 KB on the Uno (a blink: 1.2 KB), 4.3
KB at 8 MHz (`atmega328p-bare`, six loops), 5.8 KB on the Pro Micro, 4.0 KB on the ATtiny85 and the Digispark; RAM, 3
bytes a pin the runtime knows (its shape and its reset): 60 bytes on the ATmega328P, 93 on the ATmega32U4, 15 on the
ATtiny85. `examples/uno-ws2812-ring` (16 LEDs on D6) is 5.6 KB and 78 bytes of RAM on the Uno; the same program on the
Digispark's P1 fits its 6012 bytes with some 180 to spare (5833). A program that does not use it is byte for byte as it was.

**How it is tested**, not yet on a real board: on the PC (`AvrBitstreamTests`), the shapes at 8, 16 and 16.5 MHz with
every time inside the tables, a loop for every clock from 8 to 20 MHz and none below 7, ST where it makes what OUT
would, each board's header, the loops' registers, and `chipsharp check` on every AVR board, at 1 MHz and on pins no
loop drives. In tools/avr-sim, whose WS2812 chains watch a pin's edges at the cycle they come (`--pin D6=ws2812`, the
RP simulators' device: [Pins in the simulator](simulator.md#pins-in-the-simulator); `AvrBitstreamSimulatorTests`): on
the Uno, the ATmega328P at 8 MHz, the Pro Micro and the ATtiny85, a `V5` chain and a `Classic` one on three ports, on
the Digispark both timings through `Bitstream` itself, each frame's colours as set and every bit one width, inside the
tables; each message; and `examples/uno-ws2812-ring` (`UnoExampleTests`). chipsim's AVR chips print the same for each
of those runs (`chipsim atmega328p Name.hex --pin D6=ws2812`, `chipsim attiny85 Name.hex --pin PB1=ws2812`;
`tests/scenarios/avr`). No logic analyser has looked at a chip's pin yet.
