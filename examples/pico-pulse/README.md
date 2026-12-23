# pico-pulse

A finger's pulse on the Raspberry Pi Pico: the LED flashes with each beat, and the serial port says how many there are a minute, from the infrared light of a MAX30102 (`Max30102` and `HeartBeat` of `ChipSharp.Components`).

> **This is not a medical device.** It is a toy for learning how such a sensor works. A finger that moves, a cold one, or the light of the room give wrong numbers. Do not use it to find out anything about anybody's health, and do not build anything on it that somebody's health depends on.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only, against a made-up pulse: how well it finds a real one is unknown.

```
This is not a medical device.
put a finger on the sensor
a finger: hold it still
72 a minute
```

Lay a finger on the sensor, lightly, and hold it still for a few seconds: pressed hard, the blood is pushed out of it. If the finger is not seen, or the light is too much, give `Open` another current for the LEDs: `sensor.Open(ledMilliamps: 12)` (0 to 51, 7 unless said).

## Wiring

| Pico | MAX30102 module |
|---|---|
| `3V3` (pin 36) | VIN |
| `GND` | GND |
| `GP4` (pin 6), I2C0's SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

Its INT, IRD and RD pins stay free. The chip itself runs on 1.8 V, and some modules are said to pull SDA and SCL up to that, too low for a 3.3 V board to read reliably: if the sensor is not found, look at that first.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoPulse.dll -t pico
chipsharp flash bin\Release\net10.0\PicoPulse.dll -t pico
```

It takes 7.6 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`I2c.Open(0, sda: 18, scl: 19, ...)`, the LED on 7): 9.0 KB. On a 5 V board the module needs level shifters.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoPulse.uf2 --ms 4500 --i2c 0:87=max30102@72
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoPulse.uf2 --ms 4500 --i2c 0:87=max30102@72
```

It prints `UART0: 72 a minute` and turns `GPIO25` on for 0.1 s with each beat. `max30102@50` is a slower heart (30 to 240).

More: [MAX30102](../../docs/components/i2c-sensors.md#max30102-pulse).
