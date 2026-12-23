# attiny85-storage

Counts the ATtiny85's start-ups and keeps the count when the power goes, and blinks it on an LED: one blink after the first start-up, two after the next, and so on, then a pause of two seconds, over and over.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

The count is one byte at the end of the chip's 512-byte data EEPROM, read and written with `Storage` (ChipSharp.Hardware) on its own: `Storage.Read` of the byte at `Storage.Size - 1`, which reads `Storage.Erased` (255) when it was never written, then `Storage.Write` of the new count (an EEPROM needs no erase first). `Settings`, which spreads its writes, takes more flash than the Digispark's 6012 bytes leave, and the program prints nothing, to stay small: the blinks are the count. One byte written at each start-up lasts about 100,000 start-ups. The count goes back to 1 after 254.

The LED is on PB1, the Digispark's own (P1), so the same program builds for both targets: `attiny85`, the chip on its own on a breadboard at 8 MHz with an LED of your own, and `digispark` at 16.5 MHz (below, "On the Digispark").

## Wiring

The ATtiny85 wired to the Uno as ISP (or to a USBASP), as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 6 (`PB1`) | a 330 ohm resistor, then the LED's anode (long leg); its cathode to GND |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Storage.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85Storage.dll -t attiny85 --port COM5
```

It takes **4.8 KB** of the ATtiny85's 8 KB of flash and **67 bytes** of its 512 bytes of RAM (`build` says `flash 4.8 KB of 8 KB (60.6%), RAM 67 bytes of 512 bytes (stack 256 bytes reserved)`). `build` prints a third line too, where the data is kept: the whole 512-byte EEPROM, a byte at a time. `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says; through a USBASP, `--programmer usbasp` in place of `--port COM5`. Through ISP the chip is erased before it is written, and the chip erase takes the EEPROM with it (unless the EESAVE fuse is set, which ChipSharp never writes): after each upload the count starts again at 1.

## On the chip

After the upload the LED blinks once, waits two seconds, blinks once again, and so on. Take the power away and give it back (or reset the chip: pin 1 to GND for a moment, with the programmer unplugged from it): two blinks, then two again. Each start-up adds one.

## In the simulator

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the EEPROM kept in a file. Run it twice:

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85Storage.hex --ms 1500 --eeprom-file chipsharp-output\attiny85\eeprom.bin
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Storage.hex --chip attiny85 --ms 1500 --eeprom-file chipsharp-output\attiny85\eeprom.bin
```

The first run blinks once: `PB1 high` at 3.8 ms (after the EEPROM's write, 3.4 ms) and `PB1 low` at 204 ms. The second blinks twice: `PB1 high` at 3.8 and 504 ms, `low` at 204 and 704 ms. Delete `eeprom.bin` to start again from an erased EEPROM.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.

## On the Digispark

**Not yet tried on a real board.** The Digispark's own LED on P1 blinks the count; nothing to wire. Build and flash it for `digispark`:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Storage.dll -t digispark
chipsharp flash bin\Release\net10.0\Attiny85Storage.dll -t digispark
```

It takes **5.0 KB** of the Digispark's 5.9 KB of flash and **68 bytes** of its 512 bytes of RAM (`build` says `flash 5.0 KB of 5.9 KB (85.5%), RAM 68 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it with ChipSharp's own client of the micronucleus bootloader: **unplug the Digispark, run `flash`, then plug it in** (within 60 s), as `examples/digispark-blink` says. micronucleus writes the flash only, so the count goes on across uploads. Each plug-in is a start-up: micronucleus waits some 6 s, then the program blinks the new count. In the simulator, at the Digispark's 16.5 MHz, twice:

```
chipsim attiny85 chipsharp-output\digispark\Attiny85Storage.hex --board digispark --ms 1500 --eeprom-file chipsharp-output\digispark\eeprom.bin
```

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85Storage.hex --chip attiny85 --board digispark --ms 1500 --eeprom-file chipsharp-output\digispark\eeprom.bin
```

The first run blinks once, the second twice, as the chip's runs do.
