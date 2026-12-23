# pico-orientation

How a board lies in the room, on the Raspberry Pi Pico, five times a second: the heading, roll and pitch from a BNO055, which works them out itself; or, without one, what an MPU-9250 measures, its acceleration, rotation and the direction of north for a board held flat: `Bno055` and `Mpu9250` of `ChipSharp.Components`.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
heading 123.3 roll 1.5 pitch -2.0  calibrated 0300
heading 123.3 roll 1.5 pitch -2.0  calibrated 3333
```

The four digits are how well the whole, the gyroscope, the accelerometer and the magnetometer are calibrated, 3 being done; the LED is lit once all are. The BNO055 does it by itself after every power-up: leave it still for some seconds, turn it slowly onto each of its six sides, then draw an 8 in the air with it. Until the last digit is 3 the heading is not north.

With an MPU-9250:

```
99 -201 973 mg  10 -20 5 deg/s  north 306.3
```

The direction of north is missing when the module carries an MPU-6500, which many sold as MPU-9250 do: it has no magnetometer.

## Wiring

| Pico | The module |
|---|---|
| `3V3` (pin 36) | VCC (VIN) |
| `GND` | GND |
| `GP4` (pin 6), I2C0's SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

On a BNO055 module leave ADR low (or open), and its mode pins PS0 and PS1 low: they choose I2C. On an MPU-9250 module leave AD0 low, and NCS high if it has one.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoOrientation.dll -t pico
chipsharp flash bin\Release\net10.0\PicoOrientation.dll -t pico
```

It takes 10.2 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoOrientation.uf2 --ms 2200 --i2c 0:40=bno055
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoOrientation.uf2 --ms 2200 --i2c 0:40=bno055
```

It prints the lines above. `--i2c 0:104=mpu9250` in its place has the other sensor, and `mpu9250@6500` the one without a magnetometer.

More: [BNO055 and MPU-9250](../../docs/components/i2c-sensors.md#bno055-orientation).
