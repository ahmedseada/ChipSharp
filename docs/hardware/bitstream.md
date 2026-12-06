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

**Which chips have it.** A target whose file says `"bitstream": true`: the RP2040 (`pico`, `pico-w`) and the RP2350
(`rp2350-zero`), through PIO. Every other chip has none, and `chipsharp check` refuses the class there:

```
ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target 'uno' has none (no "bitstream": true in its file): 2 places in the top-level statements (IL_0016 and IL_003c). Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, -t rp2350-zero). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX instead, on the chips whose SPI clock can draw their bits (docs/components/displays.md).
```

No other chip's runtime has any code for it, and a program that never uses `Bitstream` links none of it. The
interpreter (`--engine interpreter`) has none either: the bit stream is the native code's alone.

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
