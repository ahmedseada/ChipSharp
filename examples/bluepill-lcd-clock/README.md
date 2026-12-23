# bluepill-lcd-clock

A clock on a 16x2 character LCD (with its PCF8574 I2C backpack at its usual address, 39: `LcdAddress.Pcf8574`), its time from a DS1307 real-time clock (at 104, its one address): the program reads the DS1307 once and starts the chip's clock from it (`Clock.Start`), then shows the date and the time each second. A DS1307 that does not answer or run is set to a date to start from.

## Wiring

Both parts on I2C bus 0 (the chip's I2C1):

| Board | To |
|---|---|
| `B7` (PB7) | SDA of both |
| `B6` (PB6) | SCL of both |
| `5V` | their VCC |
| `G` | their GND |

PB6 and PB7 are 5 V tolerant, so modules whose I2C lines are pulled up to 5 V can be wired straight to them; the bus needs those pull-ups (the chip has none on an open-drain output).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Blue Pill has no USB-serial chip (its USB port is the chip's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `G` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillLcdClock.dll -t bluepill
chipsharp flash bin\Release\net10.0\BluePillLcdClock.dll -t bluepill
```

`build` writes `chipsharp-output\bluepill\BluePillLcdClock.elf` and says what it takes: **28.7 KB** of flash and **280 bytes** of SRAM, besides the heap's 12 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3.3`, `IO` to the ST-LINK's SWDIO, `CLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the Blue Pill's page](../../docs/targets/bluepill.md) says how to set the ST-LINK up.

## In Renode

The tests run it in Renode's STM32F103 (`BluePillRenodeTests`; [the Blue Pill in Renode](../../docs/targets/bluepill.md#the-blue-pill-in-renode)): with nothing on its bus (Renode has no LCD or DS1307 to put there), I2C1's address byte to the LCD's address (39) is not acknowledged, and the program says `No LCD answers at address 39: check its wiring.` and ends.

**Not yet tried on a real board**: the Blue Pill support is built from ST's manuals, and no Blue Pill has run it yet.
