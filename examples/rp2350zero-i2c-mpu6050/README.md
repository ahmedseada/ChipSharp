# rp2350zero-i2c-mpu6050

Reads an MPU-6050 accelerometer and gyroscope on I2C0 twice a second and prints its acceleration, rotation and temperature, no heap.

## Wiring

The MPU-6050's SDA to GPIO 4, SCL to GPIO 5, VCC to 3V3, GND to GND, AD0 to GND (address 104, `Mpu6050Address.Ad0Low`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroI2cMpu6050.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroI2cMpu6050.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroI2cMpu6050.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroI2cMpu6050.uf2 --ms 1200 --i2c 0:104=mpu6050
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroI2cMpu6050.uf2 --ms 1200 --i2c 0:104=mpu6050
```

`MPU-6050 at address 104, WHO_AM_I 104`, then the simulated part's readings twice a second (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
