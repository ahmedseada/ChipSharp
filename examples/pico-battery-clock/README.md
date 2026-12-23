# pico-battery-clock

The time, how full a battery is and what a load takes, once a second on the Raspberry Pi Pico: a PCF8563 keeps the date and time on a coin cell of its own, a MAX17048 says how full a LiPo cell is, and an INA226 the current and power (`Pcf8563`, `Max17048` and `Ina226` of `ChipSharp.Components`).

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
2026-12-22 18:00:01  battery 87.5 % 3.850 V  load 200 mA 2395 mW
```

The clock is set when it says that it lost its power, to the time in `Program.cs`: put the time now there before the first run. After that it keeps it, and the program leaves it alone. A part that does not answer when the program starts is left out.

## Wiring

All three share the two wires of I2C0.

| Pico | PCF8563 | MAX17048 | INA226 |
|---|---|---|---|
| `3V3` (pin 36) | VCC | | VCC (VS) |
| `GND` | GND | GND | GND |
| `GP4` (pin 6), I2C0's SDA | SDA | SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL | SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) | | |

The MAX17048 takes its power from the LiPo cell it measures: the cell's + to its BAT (CELL) and - to GND. The INA226 sits in the load's supply: the supply's + to IN+ (VIN+), the load to IN- (VIN-), and VBUS to IN- on modules that do not join them. Its module's shunt is taken for 100 mOhm ("R100"): `shuntMilliohms` says another, and `maxMilliamps` the largest current.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoBatteryClock.dll -t pico
chipsharp flash bin\Release\net10.0\PicoBatteryClock.dll -t pico
```

It takes 9.7 KB of the Pico's flash and 48 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`I2c.Open(0, sda: 18, scl: 19, ...)`): 12.2 KB. The PCF8563 and the INA226 take 5 V; the MAX17048's SDA and SCL do too (5.5 V at most).

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoBatteryClock.uf2 --ms 3500 --i2c 0:81=pcf8563@halted --i2c 0:54=max17048 --i2c 0:64=ina226
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoBatteryClock.uf2 --ms 3500 --i2c 0:81=pcf8563@halted --i2c 0:54=max17048 --i2c 0:64=ina226
```

It prints the time from 18:00:00 on, a line a second. `pcf8563@2027-01-01T00:00:00` is a clock that has kept its time: the program does not set it then.

More: [PCF8563](../../docs/components/ds1307.md#pcf8563), [MAX17048](../../docs/components/i2c-sensors.md#max17048-battery), [INA226](../../docs/components/i2c-sensors.md#ina226-current-power).
