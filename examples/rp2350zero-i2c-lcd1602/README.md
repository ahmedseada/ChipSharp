# rp2350zero-i2c-lcd1602

A title and a count on a 16x2 character LCD (an HD44780 behind a PCF8574 backpack at address 39, `LcdAddress.Pcf8574`) on I2C1, no heap.

## Wiring

The backpack's SDA to GPIO 26, SCL to GPIO 27, VCC to 3V3, GND to GND. A 5 V module's pull-ups must not take the RP2350's pins to 5 V.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroI2cLcd1602.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroI2cLcd1602.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroI2cLcd1602.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

rp2350js runs it through the RP2350's own bootrom (tools/rp2350-sim: `npm ci` there once):

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroI2cLcd1602.uf2 --ms 1200 --i2c 1:39=lcd1602
```

`LCD 0x27: |Hello, ChipSharp|` and `|count 1         |` (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in rp2350js only, not on an RP2350-Zero yet.
