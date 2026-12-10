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
falling edge of `pin`, before the next rising edge.

**Which chips have it.** A target whose file says `"pulseCounter"` (how many pins count at once) among its
capabilities, and lists the pins in `"pinFunctions"."pulseCounter"`. On every other target `chipsharp check` refuses
the class:

```
ChipSharp.Hardware.PulseCounter needs a counter of a pin's edges in hardware, and the target 'uno' has none (no "pulseCounter" in its file): 3 places in the top-level statements (IL_0001, IL_000c and IL_0018). Build the program for a chip that has one (docs/hardware/pulse-counter.md lists them). A slow signal, a few kHz, can be counted in C# instead: Pin.WatchRising and an [Interrupt(Event.Pin)] method that adds 1.
```

It also refuses a constant pin the target does not list, and a constant `Gate` output that is not one of the board's
pins. No other chip's runtime has any code for it, and a program that never uses `PulseCounter` links none of it. The
interpreter (`--engine interpreter`) has none either: the pulse counter is the native code's alone.
