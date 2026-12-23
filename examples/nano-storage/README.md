# nano-storage

Counts the Arduino Nano's start-ups and keeps the count when the power goes: it says `boot 1` on the console the first time, `boot 2` after a reset, and so on. The count is kept in the chip's own 1 KB data EEPROM through `Settings` (ChipSharp.Components): `Settings.GetInt(1)` gives 0 for a number never set, and `Settings.SetInt(1, boots)` keeps the new count. `Settings` writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every start-up (an EEPROM byte lasts about 100,000 writes).

It is `examples/uno-storage`'s program, line for line.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Nano | To |
|---|---|
| the board's USB port | the PC, for the console (USART0 through the USB serial chip, **115200 baud**) |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoStorage.dll -t nano
chipsharp flash bin\Release\net10.0\NanoStorage.dll -t nano
```

It takes **13.2 KB** of the Nano's 30 KB of flash and **578 bytes** of its 2 KB of RAM (`build` says `flash 13.2 KB of 30 KB (44.1%), RAM 578 bytes of 2 KB (stack 512 bytes reserved)`), most of both `Settings`'. `build` prints a third line too, where the data is kept: the whole 1 KB EEPROM, a byte at a time. `flash` uploads `NanoStorage.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoStorage.dll -t nano-old-bootloader
```

Either bootloader writes the flash only, so flashing again leaves the count as it was. Close the serial monitor before flashing: `flash` needs the port.

## On the board

Open the serial monitor at 115200 baud on the Nano's port. Opening it resets the Nano (its DTR, as for an upload), so each time it opens it shows the next count: `boot 1` the first time, then `boot 2`, `boot 3`. The reset button does the same, and so does unplugging the Nano and plugging it in again: the count survives the power going.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the EEPROM kept in a file. Run it twice:

```
chipsim atmega328p chipsharp-output\nano\NanoStorage.hex --ms 500 --eeprom-file chipsharp-output\nano\eeprom.bin
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoStorage.hex --ms 500 --eeprom-file chipsharp-output\nano\eeprom.bin
```

The first run prints `USART0 baud 117647` and `USART0: boot 1` (at 75 ms: the first `SetInt` sets up the EEPROM's log), the second `USART0: boot 2`. Delete `eeprom.bin` to start again from an erased EEPROM.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the Nano on its own: Wokwi's serial monitor, under the circuit, is its USART0. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without); Wokwi may start each simulation with an erased EEPROM, and then it says `boot 1` each time. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoStorage.hex`.
