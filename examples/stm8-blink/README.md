# stm8-blink

Blinks the LED of the blue STM8S103F3P6 board: on for half a second, off for half a second, forever (`Pin.Toggle` and
`Timing.DelayMilliseconds(500)` in a loop). The Pico's and the Uno's blink with another pin number.

## Wiring

Nothing to wire: the board's own LED is on PB5 (pin 13 by ChipSharp's numbers, port * 8 + bit), from 3.3 V through a
resistor, so it is lit while PB5 is low. `Pin.Output` drives the pin low (lit), the first toggle lets it go (dark).
PB5 is a true open-drain pin: "high" is the pin let go, which the LED's resistor pulls up.

| Board | To |
|---|---|
| The SWIM header: 3V3, SWIM (PD1), GND, NRST | An ST-LINK V2's 3.3V, SWIM, GND and RST, to flash it; it powers the board too |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Stm8Blink.dll -t stm8s103-board
chipsharp flash bin\Release\net10.0\Stm8Blink.dll -t stm8s103-board
```

`build` makes `chipsharp-output\stm8s103-board\Stm8Blink.hex`: **763 bytes** of the 8 KB of flash and **16 bytes** of
the 1 KB of RAM (`build` says `flash 763 bytes of 8 KB (9.3%), RAM 16 bytes of 1 KB (stack 256 bytes reserved)`).
`flash` builds it, then writes it through an ST-LINK V2 (a clone will do) with ChipSharp's own SWIM client,
`stlink-swim`: no tool to install, only the ST-LINK's driver on Windows (ST's STSW-LINK009, or WinUSB through Zadig;
`chipsharp setup -t stm8s103-board --check` says whether it is there). It writes each 64-byte block the program
touches, reads the flash back and compares it, then restarts the chip, which runs the program. `--flasher stm8flash`
writes it with stm8flash instead, the fallback (`chipsharp setup -t stm8s103-board --with-fallback` installs it). See
[Flashing the PFS154 and the STM8S103](../../docs/targets/pfs154-stm8s103.md#flashing-the-pfs154-and-the-stm8s103).

Many blue boards come read-out protected. Then `flash` stops before writing anything and gives the one command that
takes the protection off, which erases the chip; it is stm8flash's (`stm8flash -c stlinkv2 -p stm8s103f3 -u`, from
`--with-fallback`), once per board, after which `flash` writes it as above.

Without a board, run it in ChipSharp's simulator (`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8Blink.hex --ms 2000
```

It prints PB5's changes: `PB5 low` (lit) and `PB5 input` (let go: dark) at once, then low and let go every 500 ms.
