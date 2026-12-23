# PWM outputs

```csharp
Pwm.Output(15, 1000);               // GPIO 15 at 1 kHz, low
Pwm.Duty(15, 0.25);                 // high a quarter of each period, as .NET IoT's PwmChannel.DutyCycle (0 to 1)
Pwm.Output(16, 50);                 // a servo's 50 Hz
Pwm.PulseMicroseconds(16, 1500);    // high 1.5 ms each period: the servo's middle (1 ms and 2 ms: its ends)
Pwm.Stop(15);                       // the pin no longer driven
```

Every GPIO of the Pico can be a PWM output, from 8 Hz to 62.5 MHz, with the duty cycle in up to 65,535 steps (fewer
above 1.9 kHz) and changing at the end of a period. Its 8 slices have two outputs each, which share the slice's
frequency: GPIO 2n and 2n + 1 are slice n's (GPIO 0 and 1 slice 0, ..., GPIO 14 and 15 slice 7), and from GPIO 16 on the
slices come round again, so GPIO n and n + 16 are the very same output. A second frequency on a slice whose other
output is in use, or a pin whose twin is a PWM output already, stops the program saying so:

```
Unhandled exception. System.InvalidOperationException: GPIO 17 shares PWM slice 0 with GPIO 0, which runs at 1000 Hz, and a slice runs at one frequency. Give both the same frequency, stop GPIO 0 first, or use a pin of another slice.
```

The Uno's PWM pins, and the Nano's, are D3, D5, D6 and D11, on two 8-bit timers at a few frequencies (the nearest is
taken), and D9, whose edges Timer1's compare times to the half microsecond, the servo's pin: the same code runs there
with `Pwm.Output(9, 50)` (see [Arduino Uno](../targets/uno.md#the-chips-timers-clock-and-buses)). D9's pulses and gaps
are made from 20 us on (40 us on an 8 MHz board, where the limit, 40 counts of Timer1, is 40 microseconds); a shorter
one is not made, the pin left low or high that period. Its timers are shared as the Pico's
slices: `Pin 6 shares Timer0 with pin 5, which runs at 1000 Hz, ...`. The CH32V003's are TIM1's channels on PD2, PA1, PC3 and PC4 and TIM2's on PD4,
PD3 and PC0, one frequency a timer, 1 Hz to 24 MHz; `chipsharp check` refuses two constant frequencies on one timer
(see [CH32V003](../targets/ch32v003.md)). The ESP32's are any 16 pins that can drive, on the LEDC's 8 timers: 8 frequencies at
once, 1 Hz to 1 MHz (see [The ESP32's peripherals](../targets/esp32.md#the-esp32s-peripherals)). The ESP32-S3's are any 8 of the board's
pins, on the LEDC's 4 timers: 4 frequencies at once, 5 Hz to 1 MHz (see [The ESP32-S3's
peripherals](../targets/esp32s3.md#the-esp32-s3s-peripherals)). A program that uses `Wifi` on either chip, built with
ESP-IDF, has the same outputs, frequencies and messages ([ESP-IDF builds](../targets/esp-idf.md#pwm-the-adc-and-the-dac-in-a-wi-fi-program)); the ESP32's timers count
ESP-IDF's 80 MHz APB there, so a frequency may take one bit more of resolution (1 kHz at 15 bits rather than 14).

## At a fatal stop

When a program stops for good as a failure, the runtime takes every PWM output low before it stops: the pin becomes a
plain output of its port, driven low, in place of the PWM's signal (at once, mid-pulse too), and the timer or channel
behind it stops. The interrupts go off first, so no handler of the program's starts an output again. A DAC output goes
to 0 V and off at the same moment ([Analog outputs](dac.md#at-a-fatal-stop)). So a stage a PWM output drives (a
MOSFET, a motor driver, a supply through an RC filter) is no longer driven once the program has failed.

A fatal stop is any stop the program does not come back from:

- an exception nothing catches (a throw, or a failure such as an index outside an array), right after its message has
  gone out on the console (a few milliseconds at 115200 baud);
- a failure message of the hardware (a pin that is no PWM pin, a duty outside 0 to 1);
- a stack overflow, and the runtime's own fatal errors (the heap verifier's);
- a fault of the CPU that the runtime traps, and an interrupt nothing handles: HardFault (and on the Cortex-M3, M4, M7
  and M33 MemManage, BusFault, UsageFault) on the RP2040, RP2350, STM32 and nRF52840; an exception of the core on the
  ESP32s, the ESP8266 and the CH32V003.

How each chip does it:

| Chip | The pin | Then |
|---|---|---|
| RP2040, RP2350 | SIO's output, low (GPIO_OUT cleared, output enabled, the pin SIO's) | the slice stops |
| STM32F103, F411, H743 | a push-pull output of its port, low (ODR's bit cleared first) | the channel off, the timer stops |
| nRF52840 | the GPIO's output, low (PSEL disconnected) | the instance stops, off |
| CH32V003 | a push-pull output of its port, low | the channel off, the timer stops |
| ESP32, ESP32-S3, C3, C5, C6 | the GPIO's simple output, low (in place of the LEDC's signal) | the channel's signal off |
| ESP8266 | low (the software PWM's pin is a GPIO output already) | FRC1 stops |
| ATmega328P, ATmega32U4, ATtiny85 | its port's output, low (the compare output off); D9's edges stop | the timer stops |
| STM8S103 | its port's output, low (the channel's output off) | TIM2 stops |
| PFS154 | its failure stop is the chip's RESET: every pin an input, every timer off, as at power-on | the program starts again |

What stays as it was:

- a program that ends (Main returns): its PWM outputs keep running, as before;
- an exception a `catch` takes: the program goes on, and so do its outputs;
- a program that hangs in a loop of its own: nothing stops, so nothing goes off;
- the ESP32's and ESP32-S3's double exception and interrupts above level 1, which ChipSharp never turns on: the core
  stops at once, in assembly, with the runtime itself in doubt;
- the interpreter (`--engine interpreter`): its firmware is the same for every program, and frozen;
- the other pins: a pin the program drives with `Pin.Write` stays as it is. Its right level at a stop depends on the
  circuit (an enable that is active low, a reset line, a relay), so only the program knows it; a `try`/`catch` around
  the work can set them.

`Bitstream` (the WS2812 pins of the RP2040, the RP2350, the ESP32s and the AVRs) needs nothing: `Write` waits for the
stream to end, and between streams the line rests low (the state machine, the RMT or the AVR's loop holds it so).

Only a program that calls `Pwm.Output` or `Dac.Output` has this code (its build has `chipsharp_outputs_off.h`, the sign
the runtime looks for): every other program is built as before, byte for byte. The conformance suite checks it in the
simulators: a PWM output high all the time, then a failure, and the pin driven low at the failure stop with no period
after it (rp2040js, rp2350js, avr8js, chipsim, Renode; the nRF52840's PWM has no model in Renode).
