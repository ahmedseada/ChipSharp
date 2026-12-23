# promicro-timer-blink

Blinks the Pro Micro's RX LED from the timer event, while `Main` does nothing at all: `Timing.EveryMilliseconds(500)` has Timer1's compare B run the `[Interrupt(Event.Timer)]` method every 500 ms, to the microsecond.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

The RX LED is on PB0 (pin 17), lit while the pin is low: `Pin.Output(17)` lights it at once, as the pin's latch is low from start-up, and each tick of the timer toggles it. It is `examples/nano-timer-blink`'s program with the Pro Micro's LED (the Pro Micro has no LED on D13).

## Wiring

Nothing: the RX LED is on the board.

| Pro Micro | To |
|---|---|
| the USB-C port | the PC, which powers the board and flashes it |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroTimerBlink.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroTimerBlink.dll -t promicro
```

It takes **3.8 KB** of the Pro Micro's 28 KB of flash and **39 bytes** of its 2.5 KB of RAM (`build` says `flash 3.8 KB of 28 KB (13.4%), RAM 39 bytes of 2.5 KB (stack 512 bytes reserved)`), most of it the USB console every program has. `flash` resets the board into its bootloader, Caterina, through its USB console (opened at 1200 baud and closed), waits for the port Caterina comes up as, and uploads with ChipSharp's own flasher (avr-serial, AVR109), as `examples/promicro-blink` says. When no port answers (the first upload, or after a program that stopped answering USB), touch RST to GND twice within a second, and `flash` takes Caterina's port as it appears. Windows 10 and 11 need no driver.

## On the board

The RX LED lights as the program starts, goes off half a second later, and on and off every half second from then on.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), whose ATmega32U4 has the chip's USB controller and a PC on its port:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroTimerBlink.hex --ms 1600
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroTimerBlink.hex --chip atmega32u4 --ms 1600
```

It prints `D17 low` (the LED lit) as the program starts, then `D17 high` at 501 ms, `low` at 1001 ms and `high` at 1501 ms; meanwhile the PC enumerates the board (`USB device 1209:0001 ...`, `USB SET_CONFIGURATION 1`) and opens its port.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
