# attiny85-blink

Blinks an LED on an ATtiny85's PB4: half a second on, half a second off, with a delay loop.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

This is the ATtiny85 on its own (an ATtiny85-20PU, the DIP-8, on a breadboard) at 8 MHz from its internal oscillator, the target `attiny85`, flashed through an **Arduino Uno as ISP**: the Uno runs Arduino's ArduinoISP sketch and `chipsharp flash` talks to it. PB4 is free of the ISP wires (PB0, PB1, PB2, PB5), so the Uno can stay wired while the program runs.

## Wiring

The chip's pins (DIP-8, the notch at the top, pin 1 at its dot): 1 PB5 (RESET), 2 PB3, 3 PB4, 4 GND, 5 PB0, 6 PB1, 7 PB2, 8 VCC.

| ATtiny85 | To |
|---|---|
| pin 3 (`PB4`) | a 330 ohm resistor, then the LED's anode (long leg); its cathode to GND |
| pin 8 (`VCC`) | the Uno's `5V` |
| pin 4 (`GND`) | the Uno's `GND` |
| pin 1 (`RESET`) | the Uno's `D10` (ISP) |
| pin 5 (`PB0`) | the Uno's `D11` (ISP: MOSI) |
| pin 6 (`PB1`) | the Uno's `D12` (ISP: MISO) |
| pin 7 (`PB2`) | the Uno's `D13` (ISP: SCK) |

And on the Uno, once it runs ArduinoISP: a **10 uF capacitor** from its `RESET` to `GND` (the minus leg to GND), so that opening its port does not reset it (the auto-reset would start the Uno's bootloader instead of ArduinoISP). A 100 nF capacitor between the ATtiny85's VCC and GND, close to the chip, is good practice.

## The Uno as ISP, once

1. In the Arduino IDE: File > Examples > 11.ArduinoISP > ArduinoISP, and upload it to the Uno, with nothing on its RESET.
2. Put the 10 uF capacitor from the Uno's RESET to GND, and wire the ATtiny85 as above.

The sketch speaks STK500 version 1 at 19200 baud (its `BAUDRATE`) and clocks the ISP at 1 MHz / 6, slow enough for a new ATtiny85, which runs at 1 MHz.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port (the Arduino IDE shows it under Tools > Port):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Blink.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85Blink.dll -t attiny85 --port COM5
```

It takes **1.4 KB** of the ATtiny85's 8 KB of flash and **20 bytes** of its 512 bytes of RAM (`build` says `flash 1.4 KB of 8 KB (17.0%), RAM 20 bytes of 512 bytes (stack 256 bytes reserved)`).

`flash` builds the program, then writes it through ArduinoISP with ChipSharp's own STK500 client (avr-serial, docs/tools/avr-serial.md): it checks the chip's signature, erases the chip (through ISP the flash is erased first), writes the pages and reads them back. `--flasher avrdude` runs `avrdude -c stk500v1 -p attiny85 -P COM5 -b 19200 -U flash:w:Attiny85Blink.hex:i` instead, with no `-D` for the same reason. `--port` is needed: ChipSharp never guesses which serial port is the programmer. `flash` never writes the fuses: `chipsharp fuses` does, below.

A new chip has its factory fuses: the internal 8 MHz oscillator divided by 8 (CKDIV8), 1 MHz. The runtime sets the clock's prescaler to 1 as the program starts, so the program runs at 8 MHz all the same, and **the fuse step below is optional**. To have 8 MHz from reset on, write the board's fuses once (CKDIV8 off; docs/targets/attiny85.md says more):

```
chipsharp fuses -t attiny85 --port COM5
```

(or `--programmer usbasp`, no port). It reads the chip's fuses first, says by name what will change (`CKDIV8 on -> off`) and asks before it writes (`--yes` for a script), then reads them back; `--read` only says what they are. It never writes RSTDISBL on (PB5 would stop being the reset, and no ISP programmer would reach the chip again: only a high-voltage programmer brings it back), DWEN on or SPIEN off, whatever a board file asks.

## Simulate

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85Blink.hex --ms 1600
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Blink.hex --chip attiny85 --ms 1600
```

It prints `PB4 low` and `PB4 high` as the program starts, then a change every 500 ms.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
