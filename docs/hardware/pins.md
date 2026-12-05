# Pins

`Pin.Output(pin)` drives the pin (`Write`, `Toggle`), `Pin.Read(pin)` reads it. An output starts at the level last
written to the pin, low from start-up, so a `Write` before `Output` sets the level it starts at, and calling `Output`
again on an output keeps its level:

```csharp
Pin.Write(7, true);         // an active-low relay's input: off (high) before the pin drives at all,
Pin.Output(7);              // so it never twitches on at start-up
```

On the Uno, the Nano and the CH32V003 the level written is also an input's pull, so a pin with its pull-up on
(`Pull.Up`, `Pin.Release`) becomes an output driving high, as Arduino's `pinMode` has it: `Pin.Low` (or a `Write`
low first) pulls it low. On the PFS154 a write to another pin of the same port sets a non-output pin's level to the one
it reads, so write the pin just before `Output` there.

`Pin.Input` takes a pull, the chip's own resistor, the same on every chip:

```csharp
Pin.Input(15);              // no pull: the pin floats until something drives it, the same on every chip
Pin.Input(15, Pull.Up);     // pull-up: reads high until something (a button to GND) pulls it low; every chip has one
Pin.Input(15, Pull.Down);   // pull-down: reads low until a button to the supply pulls it high; only some chips have one
```

`Pull.None` is the one-argument form. The pull-downs are the Raspberry Pi Pico's, the ESP32-C5's, the ESP32's (but on
GPIO 34-39, inputs with no pull at all), the ESP32-S3's and the CH32V003's; the ATmega328P, the PFS154 and the
STM8S103F3 have pull-ups only, and `chipsharp check` refuses a constant `Pull.Down` for them (the capability
`"pullDown"`: `Pin.Input(pin, Pull.Down) needs a pull-down, and the target 'uno' has none`). A program that never asks
for a pull links no code for one. The pins a program may use are the board file's `"pinFunctions"`: on the
ESP32-DevKitC GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39, on the ESP32-S3-DevKitC-1 GPIO 0-18, 21, 38-42 and 45-48
(see [ESP32 and ESP32-S3](../targets/esp32-esp32s3.md)), on the Uno and the Nano 0 to 19, D0 to A5 (the Nano's A6 and
A7, 20 and 21, are analog inputs only: see [Arduino Nano](../targets/nano.md)).
