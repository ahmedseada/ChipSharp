# digispark-serial

A count on the Digispark's console, once a second, with the time since start-up, and the LED blinking with it:

```
ChipSharp on a Digispark: a count every second
count 0, up 4 ms
count 1, up 1006 ms
count 2, up 2009 ms
```

**Not yet tried on a real board.** It is built and checked on the PC only; the boards arrive later.

The ATtiny85 has no UART, and the Digispark's USB plug is the bootloader's alone: it is no serial port. So ChipSharp sends the console's text bit by bit on a pin, **P0** (PB0) on the target `digispark` (its `"consoleTx"`), at **115200 baud, 8N1**: each bit 143 cycles of 16.5 MHz (115385 baud, 0.2% fast), interrupts held off for a byte (87 us). P0 is off the USB pins (P3, P4) and the LED (P1). A USB-UART adapter reads it on the PC. The console has no input on this chip: `chipsharp check` refuses `Console.Read`.

## Wiring

| Digispark | To |
|---|---|
| the micro-USB plug | the PC: power, and the uploads |
| `P0` | the USB-UART adapter's `RX` (or `RXD`) |
| `GND` | the adapter's `GND` |

The adapter (CP2102, CH340G, PL2303) at **5 V logic** (its jumper on 5V, where it has one); leave its `TX` and its `5V` or `VCC` unconnected, as the Digispark has its own power from USB. Open the adapter's port (not the Digispark's: it has none) in a terminal at 115200 baud: the Arduino IDE's serial monitor, or PuTTY.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\DigisparkSerial.dll -t digispark
chipsharp flash bin\Release\net10.0\DigisparkSerial.dll -t digispark
```

It takes **4.9 KB** of the Digispark's 5.9 KB of flash and **70 bytes** of its 512 bytes of RAM (`build` says `flash 4.9 KB of 5.9 KB (83.9%), RAM 70 bytes of 512 bytes (stack 256 bytes reserved)`). Most of it is the text: the string interpolation and the numbers written as .NET writes them.

`flash` writes it through the micronucleus bootloader and asks for the board to be plugged in, as `examples/digispark-blink` says: unplug the Digispark, run `flash`, then plug it in within 60 s.

## Simulate

Without a board, in the ATtiny85's model in ChipSharp's simulator at the Digispark's 16.5 MHz (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\digispark\DigisparkSerial.hex --board digispark --ms 2100
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkSerial.hex --chip attiny85 --board digispark --ms 2100
```

It prints the console's bits as measured on P0 (PB0), `CONSOLE 115385 baud, 8N1 on PB0 (bit 8.667 us = 143.00 cycles, 0.2% fast)`, then each line it sends as `CONSOLE: ...`, a second apart, and the LED (`PB1`) with them. The model reads P0 as the adapter would, and a byte whose bits are more than 2% off 115200 baud is an error.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
