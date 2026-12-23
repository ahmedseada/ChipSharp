# uno-blink

Blinks the Arduino Uno's LED "L" (D13): half a second on, half a second off, with a delay loop.

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

Nothing: the LED "L" is on the board. To see an LED of your own blink with it:

| Uno | To |
|---|---|
| `D13` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t uno
chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno
```

It takes **1.2 KB** of the Uno's 31.5 KB of flash and **17 bytes** of its 2 KB of RAM (`build` says `flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)`). The other 512 bytes of the chip's 32 KB are the Uno's bootloader, optiboot.

`flash` builds the program, then uploads `UnoBlink.hex` through the Uno's USB port to optiboot at 115200 baud, as the Arduino IDE does, but with ChipSharp's own STK500 client (avr-serial, docs/tools/avr-serial.md) in place of avrdude: it resets the Uno into optiboot, writes the pages and reads each one back. Without `--port` it takes the one serial port that looks like an Arduino's (the Uno's own USB ids, or a clone's CH340, FT232R or CP210x chip); with more than one, it lists them, and `--port COM5` picks one. Close the serial monitor first: `flash` needs the port. avr-serial has not yet uploaded to a real Uno (the Uno's runs of December 2026 were uploaded with avrdude); `--flasher avrdude` runs `avrdude -c arduino -p atmega328p -P COM5 -b 115200 -D -U flash:w:UnoBlink.hex:i` instead, when avrdude is installed (`chipsharp setup -t uno --with-fallback`).

## On the board

The LED "L" lights at once, then goes off and on every half second.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\uno\UnoBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoBlink.hex --ms 1600
```

It prints `D13 low` as the program starts, `D13 high` at once, then a change every 500 ms (`D13 low` at 500 ms, `high` at 1000 ms, `low` at 1500 ms).

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the circuit: an LED plugged into D13 and the GND beside it (Wokwi needs no resistors). Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoBlink.hex`.
