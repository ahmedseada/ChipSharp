# pico-button

A push button toggles the Raspberry Pi Pico's LED: each press turns it on or off, through a pin interrupt, while `Main` does nothing at all. `Pin.Input(15, Pull.Down)` turns GPIO 15's pull-down on, so the pin is low until the button takes it to 3.3 V, and `Pin.WatchRising(15)` starts the pin event, which runs the `[Interrupt(Event.Pin)]` method on each press. A real button bounces, so one press may toggle the LED more than once.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP15` (pin 20) | one leg of a push button |
| `3V3(OUT)` (pin 36) | the button's other leg |

The LED is the Pico's own, on GPIO 25. The RP2350-Zero's twin (`rp2350zero-button`) has its button to GND with the pull-up instead, for the RP2350's erratum E9.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoButton.dll -t pico
chipsharp flash bin\Release\net10.0\PicoButton.dll -t pico
```

It takes **1.3 KB** of the Pico's 2 MB of flash and **8 bytes** of its 264 KB of RAM (`build` says `flash 1.3 KB of 2048 KB (0.1%), RAM 8 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoButton.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

Each press lights the LED, or puts it out; letting the button go does nothing.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). The button pressed at 200 ms and at 600 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoButton.uf2 --ms 1000 --input 15=high@200ms --input 15=low@300ms --input 15=high@600ms --input 15=low@700ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoButton.uf2 --ms 1000 --input 15=high@200ms --input 15=low@300ms --input 15=high@600ms --input 15=low@700ms
```

It prints `GPIO15 input pull-down`, then `GPIO25 high` as GPIO 15 goes high at 200 ms and `GPIO25 low` at 600 ms; the releases do nothing.
