# pico-touch-pads

Twelve touch pads on the Raspberry Pi Pico: an MPR121 says which pads (or pieces of foil, or fruit) are touched, a PCF8575 lights an LED for each, and an MCP4725 gives a voltage that is higher the higher the pad, 0 to 3 V, for a synthesizer's control input or a lamp's dimmer (`Mpr121`, `Pcf8575` and `Mcp4725` of `ChipSharp.Components`).

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

```
pads: 0 3, 1000 mV
```

The MPR121 measures its pads as it starts: do not touch them then. If a pad feels too dull or too keen, change the thresholds: `pads.Open(touch: 10, release: 6)` (15 and 10 unless said; smaller is keener).

## Wiring

All three share the two wires of I2C0.

| Pico | MPR121 | PCF8575 | MCP4725 |
|---|---|---|---|
| `3V3` (pin 36) | VCC (3.3 V only) | VCC | VCC |
| `GND` | GND | GND, A0, A1, A2 | GND |
| `GP4` (pin 6), I2C0's SDA | SDA | SDA | SDA |
| `GP5` (pin 7), I2C0's SCL | SCL | SCL | SCL |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) | | |

The pads go to the MPR121's pins 0 to 11, each with a wire of its own. The LEDs go from `3V3` through 1 kOhm each to the PCF8575's P00 to P07 and P10 to P13: its pins take a current in, and give next to none out. The voltage is at the MCP4725's OUT. Adafruit's MCP4725 board has another address: `new Mcp4725(0, AddressPins.None, Mcp4725Chip.Mcp4725A1)`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoTouchPads.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTouchPads.dll -t pico
```

It takes 7.4 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

On the Uno it is the same program with its pins changed (`I2c.Open(0, sda: 18, scl: 19, ...)`): 8.7 KB. The MPR121 takes 3.6 V at most: on a 5 V board it needs level shifters.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoTouchPads.uf2 --ms 1500 --i2c 0:90=mpr121@9 --i2c 0:32=pcf8575 --i2c 0:96=mcp4725
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTouchPads.uf2 --ms 1500 --i2c 0:90=mpr121@9 --i2c 0:32=pcf8575 --i2c 0:96=mcp4725
```

It prints `MCP4725 0x60 output 1241 of 4096` and `UART0: pads: 0 3, 1000 mV`: 9 is pads 0 and 3 (1 + 8).

More: [MPR121](../../docs/components/i2c-spi-parts.md#touch-controller-mpr121), [PCF8575](../../docs/components/i2c-spi-parts.md#io-expander-pcf8575), [MCP4725](../../docs/components/i2c-spi-parts.md#mcp4725-analog-output).
