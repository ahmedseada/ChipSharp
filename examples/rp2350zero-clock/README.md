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

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroClock.uf2 --ms 2500 --i2c 1:39=lcd1602 --i2c 1:104=ds1307@2026-11-27T18:00:00
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroClock.uf2 --ms 2500 --i2c 1:39=lcd1602 --i2c 1:104=ds1307@2026-11-27T18:00:00
```

`LCD 0x27: |Fri 27 Nov 2026 |` and `|18:00:00        |`, then a second more each second (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
