# promicro-storage

Counts the Pro Micro's start-ups and keeps the count when the power goes: `boot 1` the first time, `boot 2` after a reset, and so on, said on the USB console once a second. The count is kept in the chip's own 1 KB data EEPROM through `Settings` (ChipSharp.Components): `Settings.GetInt(1)` gives 0 for a number never set, and `Settings.SetInt(1, boots)` keeps the new count. `Settings` writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every start-up. No heap: numbers, and text printed straight away.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

What is written before a terminal opens the USB port is dropped (as the Leonardo's `Serial` drops it), and opening the port does not reset the board, unlike an Uno's. So the program says the count again every second: open the port whenever you like.

## Wiring

Nothing but the USB cable.

| Pro Micro | To |
|---|---|
| the USB-C port | the PC, which powers the board, flashes it and reads the console |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroStorage.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroStorage.dll -t promicro
```

It takes **15.5 KB** of the Pro Micro's 28 KB of flash and **599 bytes** of its 2.5 KB of RAM (`build` says `flash 15.5 KB of 28 KB (55.2%), RAM 599 bytes of 2.5 KB (stack 512 bytes reserved)`), most of both `Settings`' and the USB console's. `build` prints a third line too, where the data is kept: the whole 1 KB EEPROM, a byte at a time. `flash` resets the board into Caterina through its USB console (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial), as `examples/promicro-blink` says. When no port answers (the first upload), touch RST to GND twice within a second, and `flash` takes Caterina's port as it appears. Caterina writes the flash only, so flashing again leaves the count as it was.

## On the board

Open the board's serial port in a terminal (any speed but 1200 baud, which resets the board into Caterina): `boot 1` comes once a second. Unplug the board and plug it in again, or touch RST to GND once, and open the port again: `boot 2`. (A double touch of RST starts Caterina instead, for an upload: the program then starts after Caterina's 8 seconds, and counts that boot too.)

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the EEPROM kept in a file. Run it twice:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroStorage.hex --ms 2500 --eeprom-file chipsharp-output\promicro\eeprom.bin
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroStorage.hex --chip atmega32u4 --ms 2500 --eeprom-file chipsharp-output\promicro\eeprom.bin
```

The first run prints, after the PC opens the port at 124 ms, `USB: boot 1` at 1076 ms and again at 2076 ms; the second `USB: boot 2` (at 1046 and 2046 ms). Delete `eeprom.bin` to start again from an erased EEPROM.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
