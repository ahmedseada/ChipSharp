# promicro-lcd-clock

A clock: the date and the time on a 16x2 character LCD, once a second,

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program reads the DS1307 once, at start-up, and starts the Pro Micro's own clock from it (`Clock.Start(Ds1307.Read())`): from then on `DateTime.Now` is that time plus what Timer1 has counted since. A DS1307 that does not run (a new one is halted) is set to 27 November 2026, 18:00, and starts. The text of the date is written into a span on the stack with `TryFormat`, which the LCD shows: no heap. Over the USB console it says where the time came from. It is `examples/uno-lcd-clock` on the Pro Micro's I2C bus.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Pro Micro | To |
|---|---|
| `D2` (SDA) | the LCD's I2C backpack's SDA and the DS1307's SDA |
| `D3` (SCL) | the backpack's SCL and the DS1307's SCL |
| `VCC` | the backpack's VCC and the DS1307's 5V (5 V on the 5 V Pro Micro) |
| `GND` | the backpack's GND and the DS1307's GND |
| the USB-C port | the PC, which powers the board, flashes it and reads the console |

`I2c.Open` turns D2's and D3's pull-ups on; the modules have their own as well. The LCD's backpack is at address 39, `LcdAddress.Pcf8574` (63, `LcdAddress.Pcf8574A`, on a PCF8574A), the DS1307 at 104. Both are 5 V parts, and so is the 5 V Pro Micro: no level shifter.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroLcdClock.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroLcdClock.dll -t promicro
```

It takes **26.4 KB** of the Pro Micro's 28 KB of flash and **109 bytes** of its 2.5 KB of RAM (`build` says `flash 26.4 KB of 28 KB (94.2%), RAM 109 bytes of 2.5 KB (stack 512 bytes reserved)`): the Uno's clock (24.0 KB) and the USB console every Pro Micro program has, 1.6 KB below Caterina. `build` also notes that the date is written as .NET's invariant culture writes it. `flash` resets the board into Caterina through its USB console (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial), as `examples/promicro-blink` says. When no port answers (the first upload), touch RST to GND twice within a second, and `flash` takes Caterina's port as it appears.

## On the board

The LCD shows the date on its top row and the time on the bottom one, the seconds going up. With the DS1307's battery in, unplug the board and plug it in again: the clock goes on from where the DS1307 kept it. The console's line (`The time from the DS1307: ...`, or `No DS1307 running: ...` for a new one, which it starts) is written at start-up, before a terminal can open the port, so it is dropped on a real board, as the Leonardo's `Serial` drops it: the LCD is what to look at.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD and a simulated DS1307 two seconds before 19:00:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroLcdClock.hex --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroLcdClock.hex --chip atmega32u4 --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58
```

It prints the LCD's two rows each second, `|Fri 27 Nov 2026 |` and `|18:59:58        |` at 78 ms, then `|18:59:59        |` up to `|19:00:01        |`, and the bus's transfers. The PC opens the port at 124 ms, after the console's line, so the run prints no `USB:` line.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
