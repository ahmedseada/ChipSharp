# ch32v003-lcd-clock

A clock on WCH's CH32V003 evaluation board: the date and the time on a 16x2 character LCD, once a second, from a
DS1307 real-time clock. It is `uno-lcd-clock` on the CH32V003's I2C bus, with the same screens and console lines:

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

The program reads the DS1307 once, at start-up, and starts the chip's own clock from it (`Clock.Start(Ds1307.Read())`):
from then on `DateTime.Now` is that time plus what SysTick has counted since, and the DS1307, which keeps the time on
its battery while the board has no power, is not read again. A DS1307 that does not answer or does not run (a new one
is halted) is set to a date to start from (`Ds1307.Write`), and starts. The console (USART1, PD5, 115200 baud) says
where the time came from: `The time from the DS1307: 2026-11-27 18:59:58`, or `No DS1307 running: the clock starts at
2026-11-27 18:00:00`.

No heap, and no `TryFormat`: the Uno's writes its text with `TryFormat("ddd dd MMM yyyy")`, which brings DateTime's
formats along and takes the program to 18.6 KB, more than the chip's 16 KB of flash. Here the text is written into a
span on the stack digit by digit, with the names of the day and the month from fixed text in flash, and `Lcd.Line`
shows the span. `Ds1307` and `Lcd`, with the I2C bus and DateTime's parts, are most of its 10.0 KB.

## Wiring

| Board | To |
|---|---|
| `PC1` (SDA) | the LCD backpack's SDA and the DS1307's SDA |
| `PC2` (SCL) | the LCD backpack's SCL and the DS1307's SCL |
| `VCC` | the backpack's VCC and the DS1307's VCC |
| `GND` | the backpack's GND and the DS1307's GND |
| `PD5` (TX) | a WCH-LinkE's RX (or a 3.3 V USB-to-serial adapter's), and `GND`: the console, 115200 baud |

- **The pull-ups.** The chip has no pull-ups on I2C's pins: the backpack's resistors (to its VCC) pull SDA and SCL up
  for both parts. Keep both on the board's VCC, so that the bus is never above the chip's supply.
- **5 V.** A DS1307 runs on 4.5 to 5.5 V (below, it keeps the time on its battery and does not answer): power the
  board from 5 V, the WCH-LinkE's 5V or the board's USB-C port (the chip runs on 2.7 to 5.5 V). A 1602 shows its
  text best on 5 V too.
- With no LCD at its address (39) it says so on the console and stops.

The example uses the portable API alone (`I2c`, `Clock`, `Timing`, `Console`, `Lcd`, `Ds1307`): the same C# builds
for the Uno or the Pico with their pins.

There is no `diagram.json`: Wokwi has no CH32V003 part.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003LcdClock.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003LcdClock.dll -t ch32v003-evt
```

It takes **10.0 KB** of the 16 KB of flash and **100 bytes** of the 2 KB of SRAM; `flash` writes it through a
WCH-LinkE (its SWDIO to the board's SWIO, PD1, GND to GND, and 5V to VCC for the DS1307), as the
[CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD and a
simulated DS1307, from the PC's time (`ds1307`), from a date, or halted (`ds1307@halted`):

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003LcdClock.bin --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58
```

It prints the console's line at 68 ms, then the LCD's rows each second: `LCD 0x27: |Fri 27 Nov 2026 |` and
`LCD 0x27: |18:59:58        |` at 94 ms, `|18:59:59        |` at 1091 ms, `|19:00:00        |` at 2091 ms, ... A halted
DS1307 is set (`DS1307 0x68 set to 2026-11-27 18:00:00 (Friday, day 6), running`) and the clock starts there.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The backpack and the DS1307 go to `V` and `G` in
place of `VCC` and `GND`. The WCH-LinkE goes to the debug header: SWDIO to `SWD`, GND to `G`, and its 5V to `V` for the
DS1307 (the USB-C unplugged); its RX to the pin marked `TX` (PD5). From USB-C, `V` is some 5 V less the drop of the part
next to the connector, which may leave a DS1307 below its 4.5 V.
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
