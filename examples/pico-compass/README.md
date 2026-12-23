# pico-compass

A compass on the Raspberry Pi Pico, read twice a second: the direction of magnetic north from a GY-273 module, whichever chip it carries (`Qmc5883l` or `Hmc5883l` of `ChipSharp.Components`), and from an ADXL345 (`Adxl345`) whether the module is held flat, without which the direction is wrong. The LED is lit while it points north.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
QMC5883L found
323.3 degrees, NW
tilted: hold it flat
```

Most modules sold as "HMC5883L" carry a QMC5883L, another chip at another address: the program tries both. Without an ADXL345 the program leaves the check out. The direction is from the module's X arrow, before any correction: iron and magnets near it (the board's own, a loudspeaker, a table's legs) turn it, and magnetic north is some degrees away from true north, by where you are.

## Wiring

Both modules share the two wires of I2C0. Mount them the same way up, chips on top.

| Pico | GY-273 (compass) | GY-291 (ADXL345) |
|---|---|---|
| `3V3` (pin 36) | VCC | VCC |
| `GND` | GND | GND |
| `GP4` (pin 6), I2C0's SDA | SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL | SCL |
| `3V3` | | CS (some modules wire it already) |
| `GND` | | SDO |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) | |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoCompass.dll -t pico
chipsharp flash bin\Release\net10.0\PicoCompass.dll -t pico
```

It takes 8.3 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`I2c.Open(0, sda: 18, scl: 19, ...)`, the LED on 7): 9.9 KB. The parts are 3.3 V ones: a 5 V board needs modules with a regulator and level shifters.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoCompass.uf2 --ms 1300 --i2c 0:30=hmc5883l
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoCompass.uf2 --ms 1300 --i2c 0:30=hmc5883l
```

It prints `UART0: 323.3 degrees, NW`: the simulated field is 400 mG along X and -300 mG along Y, 323.1 degrees. `--i2c 0:13=qmc5883l` is the other chip, and `--i2c 0:83=adxl345` with either a board that is tilted.

More: [Compasses](../../docs/components/i2c-sensors.md#qmc5883l-and-hmc5883l-compass), [ADXL345](../../docs/components/i2c-sensors.md#adxl345-acceleration).
