# pico-timer-blink

Blinks the Raspberry Pi Pico's LED from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` runs the `[Interrupt(Event.Timer)]` method every 500 ms, whatever `Main` is doing. It is `pico-blink` with the waiting done by the chip's timer instead of a delay loop.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

Nothing: the LED is on the board, on GPIO 25 (on a Pico W, an LED of your own there: see `pico-blink`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoTimerBlink.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTimerBlink.dll -t pico
```

It takes **1.3 KB** of the Pico's 2 MB of flash and **16 bytes** of its 264 KB of RAM (`build` says `flash 1.3 KB of 2048 KB (0.1%), RAM 16 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoTimerBlink.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The LED lights half a second after the program starts, then goes out and on again every half second.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoTimerBlink.uf2 --ms 1600
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTimerBlink.uf2 --ms 1600
```

It prints `GPIO25 low` at once, then a change every 500 ms from the timer event (`GPIO25 high` at 500.021 ms, `GPIO25 low` at 1000.021 ms, ...).
