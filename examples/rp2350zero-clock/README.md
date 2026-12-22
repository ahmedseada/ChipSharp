# rp2350zero-clock

A clock: the date and the time on a 16x2 I2C LCD, its time from a DS1307 real-time clock read once at start-up (`Clock.Start`), no heap.

## Wiring

Both parts on I2C1: SDA to GPIO 26, SCL to GPIO 27, VCC to 3V3, GND to GND (the LCD's backpack at address 39, the DS1307 at 104). A 5 V module's pull-ups must not take the RP2350's pins to 5 V: take them off, or use a level shifter.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroClock.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroClock.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroClock.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

rp2350js runs it through the RP2350's own bootrom (tools/rp2350-sim: `npm ci` there once):

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroClock.uf2 --ms 2500 --i2c 1:39=lcd1602 --i2c 1:104=ds1307@2026-11-27T18:00:00
```

`LCD 0x27: |Fri 27 Nov 2026 |` and `|18:00:00        |`, then a second more each second (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in rp2350js only, not on an RP2350-Zero yet.
