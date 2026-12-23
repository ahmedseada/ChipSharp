# pico-blink

Blinks the Raspberry Pi Pico's own LED (GPIO 25): half a second on, half a second off, with a delay loop (`Pin.Toggle` and `Timing.DelayMilliseconds(500)`). It is ChipSharp's first program, and the Uno's, the Nano's, the STM8's and the CH32V003's blinks are the same C# with another pin number.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

Nothing: the LED is on the board, on GPIO 25. On a Pico W the LED is wired to the Wi-Fi chip, which ChipSharp does not drive yet: there an LED of your own goes on GPIO 25 (GPIO 25 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode, its long leg, the LED's cathode to GND).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoBlink.dll -t pico
chipsharp flash bin\Release\net10.0\PicoBlink.dll -t pico
```

It takes **1.2 KB** of the Pico's 2 MB of flash and **8 bytes** of its 264 KB of RAM (`build` says `flash 1.2 KB of 2048 KB (0.1%), RAM 8 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoBlink.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The LED lights as the program starts, then goes out and on again every half second.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoBlink.uf2 --ms 1600
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoBlink.uf2 --ms 1600
```

It prints `GPIO25 low` and `GPIO25 high` at once, then a change every 500 ms (`GPIO25 low` at 500.022 ms, `GPIO25 high` at 1000.021 ms, ...).
