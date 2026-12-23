# pico-distance-light

Three sensors that look at what is in front of them, on the Raspberry Pi Pico: a VL53L0X measures how far it is, a TCS34725 what colour it is, and an APDS-9960 which way a hand passes over it (`Vl53l0x`, `Tcs34725` and `Apds9960` of `ChipSharp.Components`). The LED is lit while something is nearer than 20 cm.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only. The swipes above all: how well the program tells them is unknown until a hand has passed over a real sensor.

```
291 mm, red 1200 green 600 blue 300
swipe left
```

A sensor that is not there is left out. Up, down, left and right are the APDS-9960's own sides, as its datasheet draws them: if they come out turned, turn the module.

## Wiring

The VL53L0X and the TCS34725 answer at the same address, so the TCS34725 is on the Pico's second I2C bus.

| Pico | VL53L0X | APDS-9960 | TCS34725 |
|---|---|---|---|
| `3V3` (pin 36) | VIN | VCC | VIN |
| `GND` | GND | GND | GND |
| `GP4` (pin 6), I2C0's SDA | SDA | SDA | |
| `GP5` (pin 7), I2C0's SCL | SCL | SCL | |
| `GP26` (pin 31), I2C1's SDA | | | SDA |
| `GP27` (pin 32), I2C1's SCL | | | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) | | |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoDistanceLight.dll -t pico
chipsharp flash bin\Release\net10.0\PicoDistanceLight.dll -t pico
```

It takes 12.1 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

The Uno has one I2C bus: there, use the VL53L0X or the TCS34725, not both. A program that uses `Vl53l0x` contains settings of STMicroelectronics' under their own license: pass its notice on with the program (section 16 of `THIRD-PARTY-NOTICES.txt`).

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoDistanceLight.uf2 --ms 3500 --i2c 0:41=vl53l0x@150 --i2c 0:57=apds9960@left --i2c 1:41=tcs34725
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoDistanceLight.uf2 --ms 3500 --i2c 0:41=vl53l0x@150 --i2c 0:57=apds9960@left --i2c 1:41=tcs34725
```

It prints `UART0: 150 mm, red 1200 green 600 blue 300` a second, `UART0: swipe left` between them, and `GPIO25 high`, since 150 mm is near.

More: [VL53L0X](../../docs/components/i2c-sensors.md#vl53l0x-distance), [TCS34725](../../docs/components/i2c-sensors.md#tcs34725-colour), [APDS-9960](../../docs/components/i2c-sensors.md#apds-9960-proximity-colour-gestures).
