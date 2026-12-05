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
with `Pwm.Output(9, 50)` (see [Arduino Uno](../targets/uno.md#the-chips-timers-clock-and-buses)). Its timers are shared as the Pico's
slices: `Pin 6 shares Timer0 with pin 5, which runs at 1000 Hz, ...`. The CH32V003's are TIM1's channels on PD2, PA1, PC3 and PC4 and TIM2's on PD4,
PD3 and PC0, one frequency a timer, 1 Hz to 24 MHz; `chipsharp check` refuses two constant frequencies on one timer
(see [CH32V003](../targets/ch32v003.md)). The ESP32's are any 16 pins that can drive, on the LEDC's 8 timers: 8 frequencies at
once, 1 Hz to 1 MHz (see [The ESP32's peripherals](../targets/esp32.md#the-esp32s-peripherals)). The ESP32-S3's are any 8 of the board's
pins, on the LEDC's 4 timers: 4 frequencies at once, 5 Hz to 1 MHz (see [The ESP32-S3's
peripherals](../targets/esp32s3.md#the-esp32-s3s-peripherals)).
