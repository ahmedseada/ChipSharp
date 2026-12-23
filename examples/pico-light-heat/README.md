# pico-light-heat

The light, the ultraviolet and the warmth of what a sensor looks at, on the Raspberry Pi Pico, every two seconds, from whichever of three sensors are there: a VEML7700 (lux), an LTR-390UV (the UV index) and an MLX90614 (the temperature of a thing without touching it): `Veml7700`, `Ltr390` and `Mlx90614` of `ChipSharp.Components`.

> **The MLX90614 is not a medical thermometer here.** Skin is colder than the body, and the sensor sees far more than a forehead. And the UV index is one of a hobby sensor: do not decide by it how long to stay in the sun.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
1659 lx  UV index 5.5  28.75 C, the sensor 24.37 C
```

One of them is enough: a sensor that does not answer is left out of the line, and looked for again each time. In bright sun the VEML7700 is set to its shortest time by itself.

## Wiring

All three share the two wires of I2C0, each at an address of its own.

| Pico | Each module |
|---|---|
| `3V3` (pin 36) | VCC (VIN) |
| `GND` | GND |
| `GP4` (pin 6), I2C0's SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

The bus runs at 100 kHz, the most the MLX90614 takes. Its modules come with a 3 V chip (MLX90614Bxx, Dxx) or a 5 V one (Axx): see which yours has. The LTR-390UV must see the sky with nothing in front of it: glass keeps the UV out.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLightHeat.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLightHeat.dll -t pico
```

It takes 9.5 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoLightHeat.uf2 --ms 4500 --i2c 0:16=veml7700 --i2c 0:83=ltr390 --i2c 0:90=mlx90614
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoLightHeat.uf2 --ms 4500 --i2c 0:16=veml7700 --i2c 0:83=ltr390 --i2c 0:90=mlx90614
```

It prints the line above twice. The light and the 28.75 °C are the data sheets' own examples. `veml7700@120000` and `ltr390@120000:1130` are a summer's noon.

More: [VEML7700, LTR-390UV and MLX90614](../../docs/components/i2c-sensors.md#mlx90614-temperature-without-touching).
