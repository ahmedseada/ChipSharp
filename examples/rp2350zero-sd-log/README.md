# rp2350zero-sd-log

Logs a potentiometer's reading to LOG.TXT on an SD card (FAT16 or FAT32) once a second, through ChipSharp.Components' SdCard and Fat on SPI1, no heap.

## Wiring

| Part | Its pin | RP2350-Zero |
|---|---|---|
| SD card (module or breakout) | SCK | GPIO 10 (SPI1 SCK) |
| | DI (MOSI) | GPIO 11 (SPI1 TX) |
| | DO (MISO) | GPIO 12 (SPI1 RX) |
| | CS | GPIO 13 |
| | VCC, GND | 3V3, GND |
| Potentiometer | ends | 3V3, GND |
| | wiper | GPIO 26 (ADC0) |
| LED | anode, through 220 ohm | GPIO 15 |
| | cathode | GND |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroSdLog.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroSdLog.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroSdLog.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroSdLog.uf2 --ms 1500
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroSdLog.uf2 --ms 1500
```

With no card on SPI1: `UART0: No SD card to log on: NoCard`, and the LED blinks fast (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
