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

rp2350js runs it through the RP2350's own bootrom (tools/rp2350-sim: `npm ci` there once):

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroI2cMpu6050.uf2 --ms 1200 --i2c 0:104=mpu6050
```

`MPU-6050 at address 104, WHO_AM_I 104`, then the simulated part's readings twice a second (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in rp2350js only, not on an RP2350-Zero yet.
