# uno-storage

Counts the Arduino Uno's start-ups and keeps the count when the power goes: it says `boot 1` on the console the first time, `boot 2` after a reset, and so on. The count is kept in the chip's own 1 KB data EEPROM through `Settings` (ChipSharp.Components): `Settings.GetInt(1)` gives 0 for a number never set, and `Settings.SetInt(1, boots)` keeps the new count. `Settings` writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every start-up (an EEPROM byte lasts about 100,000 writes). No heap: numbers, and text printed straight away.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Uno | To |
|---|---|
| the board's USB port | the PC, for the console (USART0 through the USB chip, **115200 baud**) |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoStorage.dll -t uno
chipsharp flash bin\Release\net10.0\UnoStorage.dll -t uno
```

It takes **14.8 KB** of the Uno's 31.5 KB of flash and **578 bytes** of its 2 KB of RAM (`build` says `flash 14.8 KB of 31.5 KB (47.0%), RAM 578 bytes of 2 KB (stack 512 bytes reserved)`), most of both `Settings`'. `build` prints a third line too, where the data is kept: the whole 1 KB EEPROM, a byte at a time. `flash` uploads `UnoStorage.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead. The bootloader writes the flash only, so flashing again leaves the count as it was. Close the serial monitor before flashing: `flash` needs the port.

## On the board

Open the Arduino IDE's serial monitor at 115200 baud on the Uno's port. Opening it resets the Uno (its DTR, as for an upload), so each time it opens it shows the next count: `boot 1` the first time, then `boot 2`, `boot 3`. The RESET button does the same, and so does unplugging the Uno and plugging it in again: the count survives the power going.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the EEPROM kept in a file. Run it twice:

```
chipsim atmega328p chipsharp-output\uno\UnoStorage.hex --ms 500 --eeprom-file chipsharp-output\uno\eeprom.bin
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoStorage.hex --ms 500 --eeprom-file chipsharp-output\uno\eeprom.bin
```

The first run prints `USART0 baud 117647` and `USART0: boot 1` (at 75 ms: the first `SetInt` sets up the EEPROM's log), the second `USART0: boot 2`. Delete `eeprom.bin` to start again from an erased EEPROM.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the Uno on its own: Wokwi's serial monitor, under the circuit, is its USART0. It has **not been tried in Wokwi**; Wokwi may start each simulation with an erased EEPROM, and then it says `boot 1` each time. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoStorage.hex`.
