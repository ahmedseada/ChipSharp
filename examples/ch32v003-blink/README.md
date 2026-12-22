# ch32v003-blink

Blinks an LED on WCH's CH32V003 evaluation board: on for half a second, off for half a second, forever (`Pin.Toggle`
and `Timing.DelayMilliseconds(500)` in a loop). The Pico's, the Uno's and the STM8's blink with another pin number.

## Wiring

The board's LEDs are on the header P4, each from VCC through 1K, wired to no pin until a wire does: one from **LED1** to
**PD0** (pin 24 by ChipSharp's numbers, port * 8 + bit) lights it while PD0 is low. `Pin.Output` drives the pin low
(lit), the first toggle high (dark). PD0 is the pin WCH's own GPIO_Toggle example blinks.

| Board | To |
|---|---|
| `PD0` | `LED1` on the header P4 |
| The debug header: SWIO (PD1), GND, VCC | A WCH-LinkE's SWDIO, GND and 3V3, to flash it; it powers the board too |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-evt
```

`build` makes `chipsharp-output\ch32v003-evt\Ch32v003Blink.bin`: **1.7 KB** of the 16 KB of flash and **44 bytes** of
the 2 KB of SRAM (the stack's 512 bytes besides). `flash` writes it through a WCH-LinkE with ChipSharp's own client (`--flasher wlink`: wlink); see
[Flashing the CH32V003](../../docs/targets/ch32v003.md#flashing-the-ch32v003).

Without a board, run it in ChipSharp's simulator (`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Blink.bin --ms 2000
```

It prints PD0's changes: `PD0 low` (lit) and `PD0 high` (dark) at once, then low and high every 500 ms.

## On the CH32V003 core board

The same program builds for the black CH32V003F4P6 core board with a USB-C port (`ch32v003-core`), to the same `.bin`.
That board has no LED a program can switch (its red LED is on PD1, the WCH-LinkE's wire, which no program may use), so
an LED and a 1K resistor in series stand for LED1:

| Core board | To |
|---|---|
| `V` | the 1K resistor, then the LED's long leg; the LED's short leg to `PD0` (lit while PD0 is low) |
| The debug header: `SWD`, `G`, `V` | A WCH-LinkE's SWDIO, GND and 3V3, to flash it; it powers the board too (leave the USB-C unplugged) |

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-core
chipsharp flash bin\Release\net10.0\Ch32v003Blink.dll -t ch32v003-core
```

`build` makes `chipsharp-output\ch32v003-core\Ch32v003Blink.bin`, the same bytes as for the evaluation board. The rest
of the board, and what is still to be checked on it with a multimeter: [The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
