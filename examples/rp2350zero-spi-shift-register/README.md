# rp2350zero-spi-shift-register

Counts from 0 to 9 on a 7-segment digit through a 74HC595 shift register on SPI1: three pins (GPIO 9, 10, 11) for eight segments, no heap.

## Wiring

The 74HC595's DS to GPIO 11 (SPI1 TX), SHCP to GPIO 10 (SPI1 SCK), STCP to GPIO 9 (the latch); OE to GND, MR and VCC to 3V3, GND to GND; Q0 to Q6 to the segments A to G through 220 ohm resistors, the display's COM to GND.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroSpiShiftRegister.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroSpiShiftRegister.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroSpiShiftRegister.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk and has not run on an RP2350-Zero yet.
