# nrf52840-lcd-clock

A clock on a 16x2 character LCD (with its PCF8574 I2C backpack at its usual address, 39: `LcdAddress.Pcf8574`), its time from a DS1307 real-time clock (at 104, its one address): the program reads the DS1307 once and starts the chip's clock from it (`Clock.Start`), then shows the date and the time each second. A DS1307 that does not answer or run is set to a date to start from.

## Wiring

Both parts on I2C bus 0 (the chip's TWIM0):

| Board | To |
|---|---|
| `P0.17` (D2) | SDA of both |
| `P0.20` (D3) | SCL of both |
| `VCC` (3.3 V) | their VCC |
| `GND` | their GND |

The nRF52840's pins are not 5 V tolerant: power the modules from 3.3 V, so that their pull-ups pull to 3.3 V (the chip's own pull-ups are on too, weak). The `VCC` pin's 3.3 V is on while P0.13 is high, as the bootloader leaves it.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB, which the bootloader uses for its drive and ChipSharp does not use yet, so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840LcdClock.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840LcdClock.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840LcdClock.uf2` and says what it takes: **28.2 KB** of flash and **540 bytes** of RAM, besides the heap's 224 KB. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: with nothing on its bus (Renode has no LCD or DS1307 to put there), TWIM0's address byte to the LCD's address (39) is not acknowledged, and the program says `No LCD answers at address 39: check its wiring.` and ends.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
