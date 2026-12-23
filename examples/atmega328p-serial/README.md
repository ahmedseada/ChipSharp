# atmega328p-serial

A command prompt on an ATmega328P on its own, through a USB-UART adapter: open the adapter's port in a terminal at **38400 baud**, press Enter, then type a command.

```
> 
ChipSharp on an ATmega328P. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

`on` lights the LED on D13, `off` puts it out, `status` says whether it is lit and how many commands have come; anything else is answered with what was typed. A line is read char by char (`Console.Read`) into a span on the stack, as `Console.ReadLine` would make a string, which needs a heap the chip's 2 KB of RAM has no room for: `examples/promicro-serial`'s prompt, on this chip's console.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

The console is USART0, TX on PD1 (the DIP-28's pin 3) and RX on PD0 (pin 2). The program opens it at 38400 baud (`Uart.Open(0, 1, 0, 38400)`), not the console's usual 115200: at 8 MHz, 115200 baud is 111111, 3.5% slow (the datasheet's Table 24-6), and the chip's own oscillator adds its own error, which together can be more than a serial line allows; 38400 baud is 0.2% off at 8 MHz and at 16 MHz, so a terminal reads it on either board. `Uart.Open` also has the chip receive into a buffer by its interrupt, so nothing typed is lost while the program is busy.

## Wiring

The chip on the breadboard, powered and wired for ISP, with the LED on pin 19, as `examples/atmega328p-blink` says, and a USB-UART adapter at **5 V logic** (CH340G, CP2102 or PL2303):

| ATmega328P | To |
|---|---|
| pin 3 (`TX`, PD1, D1) | the USB-UART adapter's `RX` (or `RXD`) |
| pin 2 (`RX`, PD0, D0) | the adapter's `TX` (or `TXD`) |
| pin 8 (`GND`) | the adapter's `GND` |
| pin 19 (`D13`) | a 1 kOhm resistor, then the LED's anode; its cathode to GND |

The adapter's DTR stays unconnected: there is no bootloader to reset into. Its 5V pin may power the chip (pins 7 and 20) when the programmer does not: one of them, not two. Windows Update installs each adapter's driver (CH340G USB 1a86:7523, CP2102 10c4:ea60, PL2303 067b:2303).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, for the chip at 8 MHz as it comes:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Atmega328pSerial.dll -t atmega328p-bare
chipsharp flash bin\Release\net10.0\Atmega328pSerial.dll -t atmega328p-bare --programmer usbasp
```

or, through the Uno as ISP on COM5:

```
chipsharp flash bin\Release\net10.0\Atmega328pSerial.dll -t atmega328p-bare --port COM5
```

It takes **6.6 KB** of the chip's 32 KB of flash and **144 bytes** of its 2 KB of RAM, the receive buffer's among them (`build` says `flash 6.6 KB of 32 KB (20.6%), RAM 144 bytes of 2 KB (stack 512 bytes reserved)`). `flash` writes it through ISP with ChipSharp's own flashers (`usbasp`, or avr-serial to ArduinoISP), as `examples/atmega328p-blink` says; `--flasher avrdude` uses avrdude instead. `--port` is the programmer's, never the USB-UART adapter's: the chip has no bootloader to take a program over its serial port.

## On the chip

Open a terminal (the Arduino IDE's serial monitor, PuTTY) at 38400 baud, 8N1, on the adapter's port, and press Enter: the list of commands comes. `on` lights the LED, `off` puts it out, `status` answers `LED on, 2 commands`. What you type is echoed as you type it; a backspace takes the last char back. Garbage on the terminal means its speed is not 38400.

## In the simulator

Without a chip, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), at 8 MHz, the terminal typing Enter, `on` and `status`:

```
chipsim atmega328p chipsharp-output\atmega328p-bare\Atmega328pSerial.hex --clock 8000000 --ms 700 --send "\r@300ms" --send "on\r@400ms" --send "status\r@500ms"
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\atmega328p-bare\Atmega328pSerial.hex --clock 8000000 --ms 700 --send "\r@300ms" --send "on\r@400ms" --send "status\r@500ms"
```

It prints `USART0 baud 38461`, then for the three lines typed `USART0: ChipSharp on an ATmega328P. Commands: on, off, status`, `USART0: > on`, `D13 high`, `USART0: LED on`, `USART0: > status` and `USART0: LED on, 2 commands`, and the last prompt, `>  (no line ending)`.

## Wokwi

Wokwi has no ATmega328P on its own (its Arduino Uno, `wokwi-arduino-uno`, runs the 16 MHz board's `.hex`, and Wokwi has no chip at 8 MHz), so there is no `diagram.json` here.

## On the 16 MHz board

The same program, with the crystal and the low fuse as `examples/atmega328p-blink` says ("On the 16 MHz board"); 38400 baud is 38461 there too:

```
chipsharp build bin\Release\net10.0\Atmega328pSerial.dll -t atmega328p-bare-16mhz
chipsharp flash bin\Release\net10.0\Atmega328pSerial.dll -t atmega328p-bare-16mhz --programmer usbasp
```

It takes `flash 6.6 KB of 32 KB (20.6%), RAM 144 bytes of 2 KB (stack 512 bytes reserved)`. In the simulator, without `--clock`:

```
chipsim atmega328p chipsharp-output\atmega328p-bare-16mhz\Atmega328pSerial.hex --ms 700 --send "\r@300ms" --send "on\r@400ms" --send "status\r@500ms"
```
