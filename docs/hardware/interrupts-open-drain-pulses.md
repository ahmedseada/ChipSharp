# Interrupts off, open-drain lines and pulses

Some parts answer in slots of a few microseconds: a 1-Wire bus (a DS18B20) samples a bit within 15 µs of the fall
that starts it, a DHT sensor's bits differ by 40 µs, an HC-SR04's echo is a pulse to time. Three things in
`ChipSharp.Hardware` are for them, each a few instructions in the chip's runtime:

```csharp
int state = Interrupts.Off();              // every interrupt held back: no handler can stretch the slot
Pin.Low(4);                                // a 1-Wire read slot: the line pulled low,
Pin.Release(4);                            // let go (the bus's 4.7 kOhm pulls it up unless the device holds it low),
bool bit = Pin.Read(4);                    // and sampled
Interrupts.Restore(state);                 // back as they were

int echo = Pin.PulseIn(15, true, 30_000);  // an HC-SR04's echo: microseconds high, 0 after 30 ms with none
```

| Call | What it does |
|---|---|
| `Interrupts.Off()` | Turns every interrupt of the chip off and returns how they were: a number to give `Restore` as it is |
| `Interrupts.Restore(state)` | Puts them back as `state` says: on only when they were on, so an `Off` inside another, or in a handler, leaves them off |
| `Pin.Low(pin)` | The pin drives low: `Pin.Output` then `Pin.Write(pin, false)`, never high on the way, in a few instructions |
| `Pin.Release(pin)` | The pin lets go: `Pin.Input(pin, Pull.Up)`, in a few instructions; the line's own resistor does the work (the chip's pull-up is weak) |
| `Pin.PulseIn(pin, high, timeoutMicroseconds)` | Arduino's `pulseIn`: waits for a pulse at that level to start (first for one already going on to end), times it until the pin leaves the level, and returns its microseconds; 0 when the timeout, counted from the call, passes first (or is 0 or less) |

While interrupts are off no `[Interrupt]` method runs, nor the runtime's own handlers: an event that comes meanwhile
runs once they are back, several of one event as one. The delays, the clock and the console's output go on working
(each polls its timer or its port while interrupts are off; the RP2040's delays stop sleeping then), not what waits for
an interrupt (`Console.Read`); a handler may call `Off` and `Restore` too. Keep them off for microseconds, a
millisecond at most: a serial port loses the bytes past its hardware FIFO (one every 87 µs at 115200 baud), the timer
event comes late, and on the Uno the clock counts one missed round of Timer1 (32.768 ms) at most, on the STM8S103 one
of TIM1 (65.536 ms). `Pin.PulseIn` waits, so a
handler cannot call it (`chipsharp check`: `an interrupt handler cannot time a pulse (Pin.PulseIn)`); it runs with
interrupts on unless the program turns them off around it, and a handler that runs during the pulse makes it longer.
The pins are the board's, as `Pin`'s: `check` holds a constant pin to the target's `"pinFunctions.pin"`, and the
runtime ignores a number no pin has.

How each chip does them (a program that never calls one links none of it: each is a function in a section of its own,
or, on the STM8S103 and the PFS154, whose linker takes a module whole, a module or a file of its own):

| Chip | `Interrupts.Off` / `Restore` | `Pin.Low` / `Release` | `Pin.PulseIn` |
|---|---|---|---|
| RP2040 (Pico) | PRIMASK (`cpsid i`), and back | SIO's latch and output enable; the pad written whole, with the pull-up | SIO's input and the timer's microseconds, read each turn |
| ATmega328P (Uno, Nano) | SREG's I bit (`cli`), and back | PORTx and DDRx, the pin's port and bit from a table in flash (so is `Pin.Read`'s now) | PINx and Timer1's count, read each turn |
| CH32V003 | mstatus.MIE, and back | as `Pin.Output`; `Release` a floating input first, then OUTDR high and the pull | INDR and SysTick's count, read each turn |
| ESP32-C5, ESP32-S3 | the chip's mstatus.MIE or PS.INTLEVEL 3 (the Espressif layer's own pair), and back | the GPIO block's latch and enable, the IO MUX with the pull-up | GPIO_IN read 16 times between looks at SYSTIMER, which is read again at each edge |
| ESP32 | PS.INTLEVEL 3, and back | as `Pin.Output`; `Release` with the IO MUX's or RTCIO's pull-up | GPIO_IN read 16 times between looks at TIMG0's timer 0, read again at each edge |
| STM8S103F3 | CC's I1:I0 (`sim`), and back | ODR, DDR and CR1, the pin's mask from a table (so is `Pin.Read`'s now) | IDR and TIM1's count, read each turn |
| PFS154 | `disgint`, and the runtime's byte that keeps its other functions from turning them back on; `engint` when they were on | `Low` is `Pin.Output`; `Release` PAC/PBC then PAPH/PBPH | none: `check` refuses it (`"pulseIn": false`) |
| PC (host) | nothing to do: a PC program has no interrupts of its own (`Off` returns 0) | none: the PC has no pins (as for `Pin`'s other calls, the build stops at the link) | none: `check` refuses it |

`Pin.PulseIn` is refused where the runtime does not time pulses, the target file's `"pulseIn"` (true on every chip
but the PFS154): `Pin.PulseIn needs the runtime's timing of a pulse, and the target 'pfs154-bare' has none`. The
PFS154's runtime is PDK14 assembly at the board's 2 MHz, half a microsecond an instruction, where a loop of the pin,
T16 and a 32-bit count would take microseconds a turn; there, time a pulse in C# with `Pin.Read` and
`Stopwatch.GetTimestamp()`.

The calls exist for the 8-bit chips first: there `Pin.Output` and `Pin.Input` work out the pin's port and bit with
shifts (a loop on those chips) and change each register apart, which a 1-Wire slot cannot afford.

**Timing, measured in the simulators** (`TimingSimulatorTests`, `UnoTimingTests`, `Esp32c5TimingTests`,
`Ch32v003TimingTests`, `XtensaTimingTests`, `Stm8sTimingTests`, with nothing but each simulator's own pin log and
`--input`): a 1-Wire read slot of the three calls back to back with interrupts off (`Off`, `Low`, `Release`, `Read`,
`Restore`), its low from the pin log and its read's time from 64 slots, each with the line driven low half a
microsecond later after its fall than the one before (a read that still sees the line high came first); `Pin.PulseIn`
timing pulses of known lengths driven on the pin; and 100 pairs of `Off` and `Restore` between two edges of a pin.
rp2040js and avr8js print their pin log to the microsecond (so a time there is known to half of one); chipsim's lines
are taken at its 62.5 ns ticks.

| Chip (simulator) | Slot's low (fall to release) | Read after the fall | `Pin.PulseIn` of 10, 50, 100, 1000 and 5800 µs high, 80 µs low | An `Off` and `Restore` pair |
|---|---|---|---|---|
| Pico (rp2040js) | under 1 µs | under 1 µs | 11, 50, 101, 1001, 5801; 80 | 0.17 µs |
| Uno (avr8js) | 2 to 3 µs | 5 to 6.5 µs | 9, 49, 100, 998, 5801; 80 | 1.7 µs |
| CH32V003 (chipsim) | 1.3 µs | 2 to 2.5 µs | 10, 49, 100, 1000, 5799; 80 | 0.54 µs |
| ESP32-C5 (chipsim) | 0.31 µs | 1 to 1.5 µs | 9, 49, 100, 999, 5799; 80 | 0.35 µs |
| ESP32 (chipsim) | 0.88 µs | 2.4 to 3 µs | 10, 49, 100, 1000, 5800; 78 | 0.58 µs |
| ESP32-S3 (chipsim) | 0.7 µs | 1.9 to 2.5 µs | 10, 50, 100, 999, 5800; 79 | 0.58 µs |
| STM8S103 (chipsim) | 5.25 µs | 8.8 to 9.7 µs | 7, 47, 99, 1001, 5801; 82 | 3.3 µs |

So the three calls read a slot well within the DS18B20's 15 µs on every chip, the Uno's under the 12 µs aimed at and the
STM8S103's too; but on the fast chips their low is shorter than the 1 µs a device needs, so a driver stretches it there
(`OneWire` does, with counted `Pin.Read` calls: its own slots are in [1-Wire bus](../components/timing-protocol-parts.md#1-wire-bus)). `Pin.PulseIn` comes
within a microsecond of a pulse on the Pico and the 32-bit chips, within 2 on the Uno and 3 on the STM8S103 (a turn of
its loop there), says 0 when no pulse starts within its timeout, and waits out a pulse already going on at the call.
With interrupts off for 500 µs, a timer event (`Timing.AfterMicroseconds`) and a pin event due meanwhile ran their
handlers once each, only after `Restore`: 1 to 2 µs after it on the Pico, 2 to 13 µs on the 32-bit chips, 16 to 39 µs on
the Uno, 18 to 43 µs on the STM8S103. The PFS154's calls are not measured (it times no pulses), nor any chip on a board,
where flash caches and wait states the simulators do not model can make them slower; rp2040js also fires a timer's alarm
up to a microsecond early, so the Pico's delays there are that much short.

What the calls take of each chip, over a program's other `Pin` calls (bytes of flash, and in parentheses of RAM where
they add any; the `*DriverSizeTests` hold each within about a tenth more):

| Calls | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Interrupts.Off` and `Restore` | 28 | 46 | 36 | 40 | 56 | 60 (4) | 74 |
| `Pin.Low` and `Pin.Release` | 104 | 156 | 208 | 136 | 468 | 292 (12) | 183 |
| `Pin.PulseIn` | 300 | 512 | 304 | 536 | 616 | 784 | 330 |
