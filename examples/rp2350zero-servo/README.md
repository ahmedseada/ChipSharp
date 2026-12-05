# rp2350zero-servo

A hobby servo on GPIO 14 sweeps from 0 to 180 degrees and back: 50 Hz PWM, pulses of 1 to 2 ms (`Pwm.PulseMicroseconds`).

## Wiring

The servo's signal to GPIO 14, its + to the board's 5V pin, its - to GND.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroServo.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroServo.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroServo.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk and has not run on an RP2350-Zero yet.
