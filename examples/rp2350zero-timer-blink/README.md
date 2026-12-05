# rp2350zero-timer-blink

Blinks an LED of your own on GPIO 15 from the timer event: `Timing.EveryMilliseconds(500)` runs an `[Interrupt(Event.Timer)]` method every half second while `Main` does nothing.

## Wiring

An LED of your own on GPIO 15: GPIO 15 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode (its long leg), the LED's cathode to GND. The board's own LED, a WS2812 RGB LED on GPIO 16, takes timed pulses that a plain pin cannot give; ChipSharp does not drive it yet.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroTimerBlink.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroTimerBlink.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroTimerBlink.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk and has not run on an RP2350-Zero yet.
