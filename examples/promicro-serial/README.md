# promicro-serial

A command prompt on the Pro Micro's USB console:

```
> 
ChipSharp on a Pro Micro. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board.** It is built and checked on the PC only; the board arrives later.

The console is the chip's own USB port: the program makes it a CDC serial port, as the Arduino Leonardo's `Serial` is, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install). `on` and `off` light the RX LED (PB0, pin 17, lit while low) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`), as `Console.ReadLine` would make a string, which needs a heap the chip's 2.5 KB of RAM has no room for. It is `examples/ch32v003-serial` with the Pro Micro's LED.

As with the Leonardo's `Serial`, what the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (the Arduino IDE's serial monitor, PuTTY and most terminals do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200 baud: closing the port at 1200 baud resets the board into its bootloader, which is how `chipsharp flash` uploads.

## Wiring

| Pro Micro | To |
|---|---|
| the USB-C port | the PC: power, the console, and the uploads |

The chip's serial port USART1 is free for the program beside the console: `Uart.Open(0, 1, 0, 115200)` opens it on D1 (TX) and D0 (RX), the pins labelled TX0 and RX1, for a USB-to-serial adapter or another chip (5 V levels).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroSerial.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroSerial.dll -t promicro
```

It takes **7.4 KB** of the Pro Micro's 28 KB of flash and **88 bytes** of its 2.5 KB of RAM (`build` says `flash 7.4 KB of 28 KB (26.6%), RAM 88 bytes of 2.5 KB (stack 512 bytes reserved)`). `flash` resets the board into its bootloader through this very port (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial) on the port the bootloader comes up as, as `examples/promicro-blink` says; close the terminal first, as the flasher needs the bootloader's port and the reset needs the program's. When no port answers (the first upload, or a program that stopped answering USB), touch RST to GND twice within a second, and `flash` takes the bootloader's port as it appears.

## Simulate

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), whose PC opens the board's USB port, then types Enter, `on` and `status`:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroSerial.hex --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroSerial.hex --chip atmega32u4 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

It prints the enumeration (`USB SET_CONFIGURATION 1`, `USB port opened: 115200 baud, DTR on`), then what the console writes, each line as `USB: ...`: the list after the first Enter, `> on`, `LED on` (and `D17 low`: the LED lit), `> status`, `LED on, 2 commands`.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
