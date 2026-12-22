# promicro-blink

Blinks the Pro Micro's RX LED: half a second on, half a second off, with a delay loop.

**Not yet tried on a real board.** It is built and checked on the PC only; the board arrives later.

The Pro Micro (5 V, 16 MHz, an ATmega32U4, Leonardo-compatible) has no LED on D13: its two LEDs are the RX LED on PB0 (pin 17) and the TX LED on PD5 (pin 30), each lit while its pin is low (SparkFun's `promicro` and Arduino's `leonardo` variants: `RXLED1` is `PORTB &= ~(1<<0)`). `Pin.Output(17)` lights it at once, as the pin's latch is low from start-up, and each `Pin.Toggle` turns it off or on.

## Wiring

Nothing: the RX LED is on the board.

| Pro Micro | To |
|---|---|
| the USB-C port | the PC, which powers the board and flashes it |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroBlink.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroBlink.dll -t promicro
```

It takes **3.3 KB** of the Pro Micro's 28 KB of flash and **30 bytes** of its 2.5 KB of RAM (`build` says `flash 3.3 KB of 28 KB (11.9%), RAM 30 bytes of 2.5 KB (stack 512 bytes reserved)`). Most of it is the USB console, which every program has: it is how the PC resets the board for the next upload.

`flash` builds the program, then uploads `ProMicroBlink.hex` as the Arduino IDE does for a Leonardo or a Pro Micro: it opens the board's serial port (the program's USB console) at 1200 baud and closes it, which resets the chip into its bootloader, Caterina; Caterina comes up as a serial port of its own, under another number, for about 8 seconds; `flash` waits for that new port, then writes the program to Caterina with ChipSharp's own AVR109 client (avr-serial, docs/tools/avr-serial.md) at 57600 baud, and reads it back. `--flasher avrdude` runs `avrdude -c avr109 -p atmega32u4 -P <the new port> -b 57600 -D -U flash:w:ProMicroBlink.hex:i` instead. Without `--port` it touches only a port with the program's USB ids (ChipSharp's test ids 1209:0001, or an Arduino or SparkFun sketch's), never another serial port.

The first upload, or one after a program that has stopped answering USB: no port answers the touch, and `flash` says so. Then reset the board by hand: touch RST to GND twice within a second (a double tap; the Pro Micro has no reset button). Caterina then stays for about 8 seconds, and `flash` takes its port as soon as it appears (it waits 30 seconds for it). A board whose bootloader is waiting already (after a double tap) is flashed at once.

Windows 10 and 11 need no driver: the program's port and Caterina's are both USB CDC serial ports, which Windows' own `usbser.sys` takes.

## Simulate

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), whose ATmega32U4 has the chip's USB controller and a PC on its port:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroBlink.hex --chip atmega32u4 --ms 1600
```

It prints `D17 low` (the LED lit) and `D17 high` as the program starts, then a change every 500 ms; meanwhile the PC enumerates the board (`USB device 1209:0001 ...`, `USB SET_CONFIGURATION 1`) and opens its port. With `--usb-touch 1000` it also closes the port at 1200 baud at 1 s, and the run ends with the watchdog's reset into the bootloader (`watchdog reset: ... 0x7777 at 0x0800 ...`), as `chipsharp flash` resets the board.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
