# h743-lcd-clock

A clock on a 16x2 character LCD (with its PCF8574 I2C backpack at its usual address, 39: `LcdAddress.Pcf8574`), its time from a DS1307 real-time clock (at 104, its one address): the program reads the DS1307 once and starts the chip's clock from it (`Clock.Start`), then shows the date and the time each second. A DS1307 that does not answer or run is set to a date to start from. It is `bluepill-lcd-clock` on the WeAct H743, whose I2C1 is on pins of the same names.

## Wiring

Both parts on I2C bus 0 (the chip's I2C1):

| Board | To |
|---|---|
| `PB7` | SDA of both |
| `PB6` | SCL of both |
| `3V3` | their VCC |
| `GND` | their GND |

Powered from 3.3 V, the modules' own pull-ups pull the bus to 3.3 V (the chip pulls up only an input, so the bus needs them). A 5 V LCD may need its backpack's contrast turned up at 3.3 V; to run the modules on 5 V, put an I2C level shifter between them and the board. PB6 is the board's QUADSPI flash's chip select too: the flash keeps still while its clock (PB2) does not run, and this program does not use it (`ExternalFlash`).

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB (the console of `-t weact-h743-usb`), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743LcdClock.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743LcdClock.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743LcdClock.elf` and says what it takes, besides the heap's 864 KB in the AXI SRAM, SRAM1-SRAM3 and SRAM4:

```
flash 28.1 KB of 2048 KB (1.4%), dtcm 332 bytes of 128 KB (stack 16 KB reserved), heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4: 864 KB in all
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## What to expect

1. With a new DS1307 (halted) or none: the console says `No DS1307 running: the clock starts at 2026-11-27 18:00:00`, and the LCD shows `Fri 27 Nov 2026` and `18:00:00`, counting on each second.
2. Press the board's reset button: a DS1307 that runs now says `The time from the DS1307: 2026-11-27 18:00:..` with the seconds it kept, and the LCD goes on from there.
3. No LCD, or one on the wrong pins: `No LCD answers at address 39: check its wiring.`, and the program ends.

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): with nothing on its bus (Renode has no LCD or DS1307 to put there), I2C1's address byte to the LCD's address (39) is not acknowledged, and the program says `No LCD answers at address 39: check its wiring.` and ends.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
