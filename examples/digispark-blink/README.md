# digispark-blink

Blinks the Digispark's LED: half a second on, half a second off, with a delay loop.

**Not yet tried on a real board.** It is built and checked on the PC only; the boards arrive later.

The Digispark is an ATtiny85 at 16.5 MHz with the micronucleus bootloader, which takes the program through the board's USB plug. Its LED is on P1 (PB1) on the Model A, the common one (Digistump's Start example: "LED on Model A"), lit while the pin is high; on the Model B it is on P0: change `Led` to 0. `Pin.Output(1)` makes the pin drive its latch, low from start-up, so the LED starts off, and each `Pin.Toggle` turns it on or off.

## Wiring

Nothing: the LED is on the board.

| Digispark | To |
|---|---|
| the micro-USB plug | the PC, which powers the board and flashes it |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\DigisparkBlink.dll -t digispark
chipsharp flash bin\Release\net10.0\DigisparkBlink.dll -t digispark
```

It takes **1.5 KB** of the Digispark's 5.9 KB of flash and **21 bytes** of its 512 bytes of RAM (`build` says `flash 1.5 KB of 5.9 KB (25.7%), RAM 21 bytes of 512 bytes (stack 256 bytes reserved)`).

`flash` builds the program, then writes it with ChipSharp's own client of the micronucleus bootloader, and says when to plug the board in: **unplug the Digispark, run `flash`, then plug it in** (within 60 s). micronucleus runs for some 6 s after the board is plugged in; ChipSharp checks it, writes the program below it and starts it; a board plugged in before `flash` runs its old program, so plug it in again. With `--flasher micronucleus` (a board with micronucleus 1.x needs it) it runs `micronucleus --run --timeout 60 DigisparkBlink.hex` instead, as Digistump's Arduino core does: ChipSharp finds micronucleus on the PATH, in `D:\Tools\micronucleus`, or where `CHIPSHARP_MICRONUCLEUS` says (`chipsharp setup -t digispark --with-fallback` installs it).

On Windows the bootloader (USB 16d0:0753) needs WinUSB once, with [Zadig](https://zadig.akeo.ie) (plug the board in, and within its 6 s pick "Unknown Device" or "Digispark Bootloader", WinUSB, Install Driver); `--flasher micronucleus` needs libusb-win32 there instead (Zadig's, or Digistump's driver package: [DigistumpArduino releases](https://github.com/digistump/DigistumpArduino/releases), `Digistump.Drivers.zip`). On Linux a udev rule must let your user open it: the flash's message gives the line. Without the driver ChipSharp never sees the board and stops after 60 s, and `flash` says so. A USB 3 port can miss the bootloader's low-speed USB: a USB 2 port or a hub is surer.

## Simulate

Without a board, in the ATtiny85's model in ChipSharp's simulator at the Digispark's 16.5 MHz (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\digispark\DigisparkBlink.hex --board digispark --ms 1600
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkBlink.hex --chip attiny85 --board digispark --ms 1600
```

It prints `PB1 low` and `PB1 high` as the program starts (P1 is PB1), then a change every 500 ms.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
