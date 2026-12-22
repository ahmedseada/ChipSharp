# blackpill-lcd-clock

A clock on a 16x2 character LCD (with its PCF8574 I2C backpack at its usual address, 39: `LcdAddress.Pcf8574`), its time from a DS1307 real-time clock (at 104, its one address): the program reads the DS1307 once and starts the chip's clock from it (`Clock.Start`), then shows the date and the time each second. A DS1307 that does not answer or run is set to a date to start from.

## Wiring

Both parts on I2C bus 0 (the chip's I2C1):

| Board | To |
|---|---|
| `B7` (PB7) | SDA of both |
| `B6` (PB6) | SCL of both |
| `5V` | their VCC |
| `GND` | their GND |

PB6 and PB7 are 5 V tolerant, so modules whose I2C lines are pulled up to 5 V can be wired straight to them; the bus needs those pull-ups (the runtime leaves the chip's own off).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (which ChipSharp does not use yet), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillLcdClock.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillLcdClock.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillLcdClock.elf` and says what it takes: **28.9 KB** of flash and **280 bytes** of SRAM, besides the heap's 96 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F412 with the STM32F411CE's memory (`BlackPillRenodeTests`; [the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)): with nothing on its bus (Renode has no LCD or DS1307 to put there), I2C1's address byte to the LCD's address (39) is not acknowledged, and the program says `No LCD answers at address 39: check its wiring.` and ends.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
