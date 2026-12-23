# pico-environment

The air's temperature, humidity and pressure on the Raspberry Pi Pico, every two seconds, from whichever of four sensors are there: an SHT4x (temperature and humidity), a BMP180 (pressure and temperature), an MCP9808 (temperature, the most exact) and an LM75 (temperature, the cheapest): `Sht4x`, `Bmp180`, `Mcp9808` and `Lm75` of `ChipSharp.Components`.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
SHT4x 25.00 C 45.00 %  BMP180 15.00 C 699.62 hPa  MCP9808 25.25 C  LM75 23.12 C
```

One of them is enough: a sensor that does not answer is left out of the line, and looked for again each time, so it can be plugged in later. An LM75A of TI's (and other 9-bit LM75s) wants `cheap.Open(Lm75Resolution.Half)`.

## Wiring

All four share the two wires of I2C0, each at an address of its own.

| Pico | Each module |
|---|---|
| `3V3` (pin 36) | VCC (VIN) |
| `GND` | GND |
| `GP4` (pin 6), I2C0's SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

Leave the MCP9808's and the LM75's address pins (A0 to A2) low, as their modules have them.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoEnvironment.dll -t pico
chipsharp flash bin\Release\net10.0\PicoEnvironment.dll -t pico
```

It takes 9.7 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`I2c.Open(0, sda: 18, scl: 19, ...)`): 13.7 KB. The BMP180 and the SHT4x take 3.6 V at most: on a 5 V board they need modules with a regulator and level shifters.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoEnvironment.uf2 --ms 3500 --i2c 0:68=sht4x --i2c 0:119=bmp180 --i2c 0:24=mcp9808 --i2c 0:72=lm75
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoEnvironment.uf2 --ms 3500 --i2c 0:68=sht4x --i2c 0:119=bmp180 --i2c 0:24=mcp9808 --i2c 0:72=lm75
```

It prints the line above twice. The BMP180's and the MCP9808's readings are their data sheets' own examples. Leave an `--i2c` out to see a sensor missing.

More: [SHT4x, BMP180, MCP9808 and LM75](../../docs/components/i2c-sensors.md#sht4x-temperature-humidity).
