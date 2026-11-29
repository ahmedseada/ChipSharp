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

`I2c.Open` turns A4's and A5's pull-ups on; the modules have their own as well. The LCD's backpack is at address 0x27 (0x3F on a PCF8574A), the DS1307 at 0x68. Both are 5 V parts, and so is the Nano: they wire straight to it, with no level shifter, as on the Uno.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoLcdClock.dll -t nano
chipsharp flash bin\Release\net10.0\NanoLcdClock.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `build` also notes that the date is written as .NET's invariant culture writes it. `flash` uploads `NanoLcdClock.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoLcdClock.dll -t nano-old-bootloader
```
