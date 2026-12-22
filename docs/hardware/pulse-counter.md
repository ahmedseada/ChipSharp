# Pulse counters

```csharp
PulseCounter.Open(18);                                  // GPIO 18 an input; its rising edges counted from 0
var hertz = PulseCounter.Measure(18, 10_000) * 100;     // the edges in exactly 10 ms, times 100: a frequency
var edges = PulseCounter.Read(18);                      // every rising edge since Open
PulseCounter.Gate(18, output: 21, periods: 16, timeoutMicroseconds: 1_000_000);
```

A pulse counter counts the rising edges of a signal on a pin in hardware, up to a few MHz, while the program does
other things. C# cannot see each edge of a signal that fast; the chip's counter can.

| Member | What it does |
|---|---|
| `PulseCounter.Open(pin)` | Makes the pin an input and starts counting its rising edges from 0 (again from 0 on a pin that counts already). A pull given with `Pin.Input(pin, Pull.Up)` before stays |
| `PulseCounter.Read(pin)` | The rising edges since `Open` or `Clear`, as a `uint`. It does not wait; an interrupt handler can call it |
| `PulseCounter.Clear(pin)` | The count back to 0 |
| `PulseCounter.Measure(pin, microseconds)` | Waits that long and returns the rising edges in exactly that time, which the chip's own timer measures. A frequency in hertz is the result times 1000000 divided by `microseconds`. `Read`'s count goes on meanwhile |
| `PulseCounter.Gate(pin, output, periods, timeoutMicroseconds)` | Waits for a falling edge on `pin`, drives `output` high, and drives it low again right after `periods` more falling edges. So a part clocked by `pin`'s signal sees `output` high in exactly `periods` of its cycles. `output` is a plain output, low, before and after. True once done; false, with `output` low, when the signal had no edge for `timeoutMicroseconds` |
| `PulseCounter.Close(pin)` | Stops counting: the counter is free for another pin, and the pin stays an input. Nothing for a pin that does not count |

Every method checks its pin and numbers. A pin the chip cannot count, a pin used before `Open`, a number at or below
0 for `Measure`'s time or `Gate`'s periods and timeout, and one pin more than the chip counts at once stop the program
with a message.

**Why `Gate`.** It is the step a Padauk programmer needs to calibrate a chip's oscillator: the chip toggles a pin once
per loop pass, and adds 1 to its trim register in each pass that sees another pin high. The programmer must hold that
pin high for an exact number of the chip's passes, in step with them. Each change of `output` comes right after a
falling edge of `pin`, before the chip's next sample of it, 5 of its cycles later (625 ns at 8 MHz).

**Which chips have it.** A target whose file says `"pulseCounter"` (how many pins count at once) among its
capabilities, and lists the pins in `"pinFunctions"."pulseCounter"`:

| Chip (boards) | Counter | Pins | Highest rate | `Measure`'s window | `Gate` |
|---|---|---|---|---|---|
| ESP32 (`esp32-devkitc`, `esp32-cam`) | PCNT, 8 units of 16 bits | any input (GPIO 0-19, 21-23, 25-27, 32-39), through the GPIO matrix | about 10 MHz (20 MHz in theory) | CCOUNT, the CPU's cycles (25 ns) | polls a second unit that counts falling edges, interrupts masked |
| ESP32-S3 (`esp32s3-devkitc`), ESP32-C6 (`esp32c6-supermini`) | PCNT, 4 units of 16 bits | any GPIO, through the GPIO matrix | about 10 MHz (20 MHz in theory) | SYSTIMER, 16 MHz | as the ESP32's, the time looked at between edges only |
| RP2040 (`pico`, `pico-w`, `pico-usb`) | PIO1's 4 state machines, 32 bits | GPIO 0-29 | about 30 MHz in theory (each half 2 cycles of 125 MHz) | TIMER, 1 MHz | in hardware: a PIO program on a free state machine |
| RP2350 (`rp2350-zero`, `rp2350-zero-usb`) | PIO2's 4 state machines, 32 bits | GPIO 0-29 | about 37 MHz in theory (2 cycles of 150 MHz) | TIMER0, 1 MHz | in hardware: a PIO program on a free state machine |

The ESP32-C3 has no pulse counter (no PCNT). The ESP32-C5 has one (4 units, up to half its APB clock: 24 MHz at its
48 MHz) with its registers laid out another way, which ChipSharp does not drive yet: both say `"pulseCounter": false`.
On every other target `chipsharp check` refuses the class:

```
ChipSharp.Hardware.PulseCounter needs a counter of a pin's edges in hardware, and the target 'uno' has none (no "pulseCounter" in its file): 3 places in the top-level statements (IL_0001, IL_000c and IL_0018). Build the program for a chip that has one (docs/hardware/pulse-counter.md lists them). A slow signal, a few kHz, can be counted in C# instead: Pin.WatchRising and an [Interrupt(Event.Pin)] method that adds 1.
```

It also refuses a constant pin the target does not list, and a constant `Gate` output that is not one of the board's
pins. No other chip's runtime has any code for it, and a program that never uses `PulseCounter` links none of it. The
interpreter (`--engine interpreter`) has none either: the pulse counter is the native code's alone.

**In a program that uses Wi-Fi** on the ESP32 and ESP32-S3 boards, built with ESP-IDF (Wi-Fi wave 2, piece E2b:
[ESP-IDF builds](../targets/esp-idf.md#pulse-counters-and-bit-streams-in-a-wi-fi-program)): the same units, pins,
`Gate` and messages. `Measure`'s window and `Gate`'s timeout are ESP-IDF's microsecond timer there (`esp_timer`: the
window exact to a microsecond), and the PCNT samples at ESP-IDF's 80 MHz APB, so it counts up to about 20 MHz.

## The ESP32

The ESP32's pulse counter (PCNT; TRM chapter 23) has 8 units. `Open` gives the pin a unit: its channel 0 adds 1 at each
rising edge, whatever its control input says. The GPIO matrix connects any pin to a unit, so every pin the board leaves
a program can count, the input-only GPIO 34-39 too.

- **Rate.** The unit's input filter is off: at its reset value it drops every pulse shorter than 16 APB cycles (400 ns
  at ChipSharp's 40 MHz), so a signal above 1.25 MHz would not count. Without it the unit samples the pin at the
  APB's 40 MHz. A high or a low shorter than one APB cycle (25 ns) can be missed: 20 MHz in theory, about 10 MHz with
  each half at least two cycles long. (The TRM's 40 MHz is at an APB of 80 MHz.)
- **32 bits from 16.** A unit's counter has 16 bits. It goes from 0 to 32766, and the 32767th edge puts it back to 0 and
  sets a flag. Each call for the pin adds 32767 to the count when it finds the flag. The flag remembers one wrap, not
  two: **call `PulseCounter` for the pin at least once every 32767 edges** (at 1 MHz every 32 ms; at 1 kHz every 32 s),
  or the count misses 32767. `Measure` and `Gate` look often enough themselves. No interrupt does it: an interrupt
  handler would be in every ESP32 program, counting or not.
- **`Measure`** reads the count right after the CPU's cycle counter (CCOUNT, 40 MHz, the crystal) reaches each end of
  the window, with interrupts masked. In between it sleeps with interrupts on, and wakes every millisecond to look at
  the wrap. So the window is exact to a few cycles.
- **`Gate`** takes a second unit for the time it runs, which counts the pin's falling edges, and polls it with
  interrupts masked. It sets the output at the first falling edge it sees and clears it once `periods` more are counted.
  A counter never misses an edge, whatever the loop's speed. The edge that ends the gate is known before the one that
  starts it, so the looks for the end start right after the start: a gate of 1 period ends at the very next edge, 875
  ns later at 8 MHz. The looks are written in assembly, so their timing is known: the output changes at most 18 CPU
  cycles (450 ns) after the edge reaches the counter, in chipsim 190 to 500 ns after the edge (1200 gates at 8 MHz). A
  Padauk chip's calibration loop samples the line 5 of its cycles after the falling edge, so the gate keeps step with
  a part at 2 MHz (2.5 us, by far) and at 8 MHz (625 ns). A real chip's bus timing may differ from chipsim's (a
  peripheral read 4 cycles there): 8 MHz is the case to watch first on a board. A gate longer than about 32700 periods
  waits for the 16-bit counter's wraps; its unit then wraps a little early, so the end never comes right after a wrap.
  Because of the second unit, `Gate` stops the program when all 8 units count pins: 7 pins at most may count while it
  runs.
- **What it costs**: a blink that also opens a pin, measures, gates, reads, clears and closes it is 7.5 KB of IRAM and
  1.6 KB of DRAM (the blink alone: 3.9 KB and 568 bytes); much of it is the runtime's failure output, which the
  messages bring with them. A program that never uses `PulseCounter` is byte for byte as it was. The code is compiled
  in the PWM file's object, not one of its own: an ESP image carries the SHA-256 of the whole ELF file, and an object
  more adds its file's name to the ELF's symbols.
- **Mistakes** stop the program with a message: a pin the chip does not have (`GPIO 20 cannot be a pulse counter's
  input: the ESP32's are GPIO 0-19, 21-23, 25-27 and 32-39.`), a ninth pin, a use before `Open` (`GPIO 16 does not
  count: call PulseCounter.Open(16) first.`), a `Measure` time, `Gate` periods or timeout at or below 0, and a `Gate`
  output that cannot drive (GPIO 34-39) or is the counted pin.

## The ESP32-S3 and the ESP32-C6

Their PCNT is one design, register for register, and so is the code (`espressif_pulse_counter.h`, in the Espressif
layer): the ESP32's with 4 units (the S3's TRM chapter 38, the C6's chapter 31). Each chip's header gives its data: the
units' GPIO matrix signals (the S3's from 33, the C6's from 101) and the clock (the S3's SYSTEM register, the C6's PCR).

- **Rate**: the TRMs give 40 MHz at an APB of 80 MHz (the S3) and half the APB clock (the C6). ChipSharp runs both on
  the crystal's 40 MHz: 20 MHz in theory, about 10 MHz with each half at least two cycles long.
- **32 bits from 16**, as on the ESP32: **call `PulseCounter` for the pin at least once every 32767 edges**.
- **`Measure`** reads the count right after a read of SYSTIMER (16 ticks a microsecond) finds each end of the window,
  with interrupts masked: the window is exact to one read of SYSTIMER, a fraction of a microsecond.
- **`Gate`**, as on the ESP32: a second unit counts the falling edges, polled with interrupts masked, the looks in
  assembly. SYSTIMER is slow to read, so the gate looks at the time only after 64 looks with no edge: never between a
  running signal's edges. In chipsim the output changes 190 to 440 ns after the edge on the S3, 130 to 380 ns on the
  C6 (1200 gates at 8 MHz), so both keep step with a Padauk part at 2, 4, 6 and 8 MHz. `Gate` needs a free unit: 3
  pins at most may count while it runs.
- **What it costs**: compiled in the shared PWM file's object, where the chip's header has the PCNT (the S3, the C6); a
  program that never uses `PulseCounter` is byte for byte as it was, on the C3 and the C5 too.

## The RP2040 and the RP2350

A counter is a PIO state machine (RP2040 datasheet 3.4, RP2350 datasheet 11.4) that runs three instructions:

```
wait 0 pin 0      ; the pin low
wait 1 pin 0      ; then high: a rising edge
jmp x--, 0        ; X less 1, and again
```

- **Count.** X starts at 0, so the count is 0 - X: 32 bits, no interrupt, no limit. `Read` writes `in x, 32` to the
  state machine's INSTR register, which runs it at once and goes on waiting; with autopush the value comes out of the
  RX FIFO. `Clear` forces `set x, 0`. Any GPIO 0-29 can count.
- **Rate.** An edge takes three cycles of the chip's clock: each half of the signal must last about two cycles. That is
  about 30 MHz on the RP2040 (125 MHz) and 37 MHz on the RP2350 (150 MHz), in theory.
- **`Measure`** reads the count right after the timer (1 MHz, the crystal's) ticks over at each end of the window, with
  interrupts masked. In between it sleeps.
- **`Gate`** runs a second program on a state machine no pin counts with, for the time it runs:

  ```
  pull block        ; periods - 1, from the TX FIFO
  mov y, osr
  wait 1 pin 0      ; the pin high, then
  wait 0 pin 0      ; low: a falling edge
  set pins, 1       ; the output high
  wait 1 pin 0
  wait 0 pin 0      ; each falling edge after it
  jmp y--, 5        ; periods of them
  set pins, 0       ; the output low
  push block        ; done
  ```

  The output changes a few cycles (8 ns, 6.7 ns each) after each falling edge, on the PIO's own clock, whatever the
  program or an interrupt does meanwhile. The program waits for the push and watches the count of the counted pin:
  when it stands still for the timeout, it stops the state machine and forces the output low.
- **Which PIO.** The RP2350 uses PIO2, which nothing else of ChipSharp uses. The RP2040 has only PIO0 and PIO1, and
  `Bitstream` takes PIO0 first, then PIO1 from its 5th pin on, putting PIO1 through a reset when it first does. So on the
  RP2040 a program that uses both should open its bit streams first, or keep to 4 of them. The counters take PIO1's
  state machines from 3 down and skip any that runs. `Gate` needs a free state machine: 3 pins at most may count
  while it runs.
- **What it costs**: the blink of the ESP32's numbers above is 5.7 KB of the Pico's flash and 20 bytes of RAM (the
  blink alone: 1.3 KB and 8 bytes), 6.9 KB and 48 bytes on the RP2350-Zero (2.9 KB and 40 bytes); much of it the
  failure output. A program that never uses `PulseCounter` is byte for byte as it was.
- **Mistakes** stop the program with a message, as on the ESP32; a fifth pin: `GPIO 9 cannot count: the RP2040's
  counters are PIO1's 4 state machines, and none is free`.

## How it is tested

Not yet on a real board. In chipsim, rp2040js and rp2350js (`--wave`, `--loop`:
[Hardware in the simulators](simulator.md#signals-on-pins)):

- the conformance cases on every chip that has it (`tests/ChipSharp.Tests/Conformance/PulseCounterConformanceTests.cs`):
  a 100 kHz and a 1 MHz square wave counted and measured to the edge, `Clear`, a stopped signal; `Gate` against a part
  in a Padauk chip's calibration loop at 2 MHz and 8 MHz, 1, 16 and 160 passes each, which the part counts, and the
  timeout; gates of 1, 1, 2 and 16 periods on parts at 2, 4, 6 and 8 MHz; and the stop when a pin is used before
  `Open`;
- on the ESP32, the ESP32-S3 and the ESP32-C6: 1200 gates of 1, 1, 2 and 16 periods at varied phases, on a part at 6
  MHz and one at 8 MHz, every one exact, and gates of 32700 to 65535 periods at 8 MHz, across the counter's wrap; 40
  gates of 16 periods at 2 and 8 MHz on the RP2040 and the RP2350;
- `chipsharp check`'s refusals and pins (`tests/ChipSharp.Tests/Analysis/PulseCounterCheckTests.cs`).
