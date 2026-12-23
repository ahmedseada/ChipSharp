# pico-air-quality

The air of a room on the Raspberry Pi Pico, every 5 seconds, from whichever of four sensors are there: an SCD4x (CO2, temperature, humidity), an ENS160 and an SGP30 (volatile organic compounds: solvents, cooking, people) and a PMS5003 (dust): `Scd4x`, `Ens160`, `Sgp30` and `Pms5003` of `ChipSharp.Components`. The board's LED is lit while the CO2 is 1000 ppm or more: time to open a window.

> **These are hobby sensors, not a safety alarm.** None of them can warn of carbon monoxide, gas or a fire. Do not use them in place of a smoke or CO alarm, and do not build anything on them that somebody's health depends on.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
CO2 500 ppm 25.0 C 37 %  ENS160 2 120 ppb  SGP30 warms up  PMS5003 warms up
CO2 500 ppm 25.0 C 37 %  ENS160 2 120 ppb  SGP30 125 ppb  PM2.5 23 PM10 30 ug/m3
```

## What each needs before its numbers mean something

| Sensor | After power-up | Its calibration |
|---|---|---|
| SCD4x | 5 s to the first reading, a few minutes until it is the room's | By itself: it takes the lowest CO2 of a week for fresh air. Air the room out for more than 3 minutes at least once a week, or turn it off: `co2.SelfCalibration(false)` |
| ENS160 | 3 minutes; a new one an hour, until it has once run for a day | By itself |
| SGP30 | 15 s, and it learns what clean air is while it runs | By itself; a program can keep what it learned (`Baseline`, `RestoreBaseline`) |
| PMS5003 | 30 s, for its fan | None |

The program never starts a calibration: `Scd4x.Recalibrate` and `MhZ19.CalibrateZero` change a sensor for good, and only you know whether it stands in fresh air.

## Wiring

| Pico | The sensors |
|---|---|
| `VBUS` (pin 40), 5 V | the PMS5003's VCC (pin 1): its fan needs 5 V |
| `3V3` (pin 36) | VCC (VIN) of the SCD4x, ENS160 and SGP30 modules |
| `GND` | GND of all four |
| `GP4` (pin 6), I2C0's SDA | SDA of the three modules |
| `GP5` (pin 7), I2C0's SCL | SCL of the three modules |
| `GP8` (pin 11), UART1's TX | the PMS5003's RX (pin 4), for sleep and wake |
| `GP9` (pin 12), UART1's RX | the PMS5003's TX (pin 5): 3.3 V logic |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

Leave the PMS5003's SET and RESET open. An ENS160 module whose ADDR is low wants `new Ens160(bus: 0)`. The SCD4x draws 200 mA for a moment: give it a supply that holds.

An MH-Z19 measures CO2 too, on a serial port: in the PMS5003's place, with `new MhZ19(port: 1)`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoAirQuality.dll -t pico
chipsharp flash bin\Release\net10.0\PicoAirQuality.dll -t pico
```

It takes 13.6 KB of the Pico's flash and 960 bytes of its RAM (the serial ports' buffers), with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoAirQuality.uf2 --ms 32000 --i2c 0:98=scd4x --i2c 0:83=ens160@warm --i2c 0:88=sgp30 --serial 1=pms5003
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoAirQuality.uf2 --ms 32000 --i2c 0:98=scd4x --i2c 0:83=ens160@warm --i2c 0:88=sgp30 --serial 1=pms5003
```

It prints the lines above; the run takes about as long as it says. Leave an option out to see a sensor missing, and `@warm` to see the ENS160 warm up.

More: [CO2 and air quality](../../docs/components/i2c-sensors.md#scd4x-co2), [the PMS5003 and the MH-Z19](../../docs/components/serial-bus-parts.md#dust-sensor-pms5003).
