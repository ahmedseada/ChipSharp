# nano-blink

Blinks the Arduino Nano's LED "L" (D13): half a second on, half a second off, with a delay loop.

It is `examples/uno-blink`'s program, line for line: the Nano numbers its pins D0 to D13 and A0 to A5 as the Uno does, so `Pin.Output(13)` is D13 on both.

## Wiring

Nothing: the LED "L" is on the board. To see a LED of your own blink with it:

| Nano | To |
|---|---|
| `D13` | the LED's anode (long leg), through a 220 ohm resistor |
| `GND` | the LED's cathode |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoBlink.dll -t nano
chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano
```

It takes **1.2 KB** of the Nano's 30 KB of flash and **17 bytes** of its 2 KB of RAM (`build` says `flash 1.2 KB of 30 KB (3.9%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)`), the Uno's own build of it to the byte, as the chip is the same. `flash` builds the program, then uploads `NanoBlink.hex` through the Nano's USB port to optiboot at 115200 baud, as the Arduino IDE does, but with ChipSharp's own STK500 client (avr-serial, docs/tools/avr-serial.md) in place of avrdude; `--flasher avrdude` runs avrdude instead (`avrdude -c arduino -p atmega328p -P COM7 -b 115200 -D -U flash:w:...:i`). Without `--port` it takes the one serial port with the Nano's USB serial chip: an FT232RL on Arduino's own Nano, a CH340G on most clones (on Windows a CH340G needs WCH's driver). A Nano whose upload fails at 115200 baud (`did not answer as its bootloader should`) likely has the old bootloader, as many clones do; flash it at 57600 baud with

```
chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano-old-bootloader
```

The program is the same for both: only the upload's speed differs.

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim atmega328p chipsharp-output\nano\NanoBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoBlink.hex --ms 1600
```

It prints `D13 low` as the program starts, `D13 high` at once, then a change every 500 ms.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit: an LED from D13 to the GND beside it, wired directly (Wokwi needs no resistors). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`nano:13`, `nano:GND.1`: wokwi-elements' `arduino-nano-element.ts`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoBlink.hex`.
