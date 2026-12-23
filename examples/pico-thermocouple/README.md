# pico-thermocouple

Two thermocouples on the Raspberry Pi Pico, read once a second: one on a MAX31855, which also reads below 0 °C, says how warm the chip itself is and what is wrong with the wires, and one on a MAX6675, the older and cheaper chip (`Max31855` and `Max6675` of `ChipSharp.Components`). The LED is lit while the first is above 60 °C.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
MAX31855: 21.75 C (the chip 24.06 C), MAX6675: 22.00 C
MAX31855: no thermocouple, MAX6675: 22.25 C
```

With only one of the two chips, leave the other's lines out of `Program.cs`. A MAX6675 that is not there may read as 0.00 C: with its line low, the two cannot be told apart.

## Wiring

Each chip comes on a small module with a screw terminal for the thermocouple. Mind its two wires' colours: swapped, the reading goes down when it should go up.

| Pico | MAX31855 module | MAX6675 module |
|---|---|---|
| `3V3` (pin 36) | VCC (VIN) | VCC |
| `GND` | GND | GND |
| `GP18` (pin 24), SPI0's SCK | CLK (SCK) | SCK |
| `GP16` (pin 21), SPI0's RX | DO (SO) | SO |
| `GP17` (pin 22) | CS | |
| `GP20` (pin 26) | | CS |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) | |

The chips take no data, so SPI0's TX (`GP19`) goes nowhere.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoThermocouple.dll -t pico
chipsharp flash bin\Release\net10.0\PicoThermocouple.dll -t pico
```

It takes 6.9 KB of the Pico's flash and 24 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`Spi.Open(0, sck: 13, tx: 11, rx: 12, ...)`, `cs: 10` and `cs: 9`, the LED on 7). A MAX31855 takes 3.0 to 3.6 V only: on a 5 V board it needs a module with a regulator and level shifters.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), each chip's temperature from a list with its times, the MAX31855's thermocouple coming loose after 3.1 s:

```
chipsim rp2040 chipsharp-output\pico\PicoThermocouple.uf2 --ms 4500 --spi 0=max31855@17=21.75/24.0625,-0.25/-3@1100ms,75.5/25@2100ms,open@3100ms --spi 0=max6675@20=22,22.25@1100ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoThermocouple.uf2 --ms 4500 --spi 0=max31855@17=21.75/24.0625,-0.25/-3@1100ms,75.5/25@2100ms,open@3100ms --spi 0=max6675@20=22,22.25@1100ms
```

It prints a line a second, `UART0: MAX31855: -0.25 C (the chip -3.00 C), MAX6675: 22.00 C` among them, and `GPIO25 high` for the 75.5 °C.

More: [Thermocouples](../../docs/components/i2c-spi-parts.md#thermocouples-max6675-max31855).
