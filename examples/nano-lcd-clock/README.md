# nano-lcd-clock

A clock: the date and the time on a 16x2 character LCD, once a second,

```
+----------------+
|Fri 27 Nov 2026 |
|18:00:05        |
+----------------+
```

its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program reads the DS1307 once, at start-up, and starts the Nano's own clock from it (`Clock.Start(Ds1307.Read())`): from then on `DateTime.Now` is that time plus what Timer1 has counted since. A DS1307 that does not run (a new one is halted) is set to 27 November 2026, 18:00, and starts. The text of the date is written into a span on the stack with `TryFormat`, which the LCD shows: no heap. Over the console (USART0, 115200 baud) it says where the time came from.

It is `examples/uno-lcd-clock`'s program, line for line, and so `examples/pico-clock` on the Nano's I2C bus.

## Wiring

| Nano | To |
|---|---|
| `A4` (SDA) | the LCD's I2C backpack's SDA and the DS1307's SDA |
| `A5` (SCL) | the backpack's SCL and the DS1307's SCL |
| `5V` | the backpack's VCC and the DS1307's 5V |
| `GND` | the backpack's GND and the DS1307's GND |

`I2c.Open` turns A4's and A5's pull-ups on; the modules have their own as well. The LCD's backpack is at address 39, `LcdAddress.Pcf8574` (63, `LcdAddress.Pcf8574A`, on a PCF8574A), the DS1307 at 104. Both are 5 V parts, and so is the Nano: they wire straight to it, with no level shifter, as on the Uno.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoLcdClock.dll -t nano
chipsharp flash bin\Release\net10.0\NanoLcdClock.dll -t nano
```

It takes **23.7 KB** of the Nano's 30 KB of flash and **96 bytes** of its 2 KB of RAM (`build` says `flash 23.7 KB of 30 KB (79.1%), RAM 96 bytes of 2 KB (stack 512 bytes reserved)`), the most of the Nano's examples, with 6 KB to spare. `build` also notes that the date is written as .NET's invariant culture writes it. `flash` uploads `NanoLcdClock.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoLcdClock.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD and a simulated DS1307 two seconds before 19:00:

```
chipsim atmega328p chipsharp-output\nano\NanoLcdClock.hex --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoLcdClock.hex --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58
```

It prints `The time from the DS1307: 2026-11-27 18:59:58`, then the LCD's two rows each second, `|Fri 27 Nov 2026 |` and `|18:59:58        |` up to `|19:00:01        |`. `ds1307` with no date counts from the PC's time; `ds1307@halted` is a new one, which the program sets (`DS1307 0x68 set to 2026-11-27 18:00:00 (Friday, day 6), running`).

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit, wired directly: a `wokwi-lcd1602` with `"pins": "i2c"` above the Nano, its VCC, SDA and SCL up the Nano's left side and its GND from the GND beside D2, round the top; a `wokwi-ds1307` to the Nano's right. Where the parts' pins come in another order than the Nano's (an LCD's SDA above its SCL, A4 left of A5) and where the bus goes to both parts, wires cross, in five places. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:A4`, `lcd:SDA`, `rtc:SDA`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoLcdClock.hex`.
