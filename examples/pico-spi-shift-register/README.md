# pico-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on SPI0: three pins (GPIO 17, 18, 19) for eight segments, and a second 74HC595 chained after the first would drive eight more on the same three. It prints each number over the console too (UART0, GPIO 0, 115200 baud): `digit 0`, `digit 1`, ... No heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP19` (pin 25, SPI0 TX) | the 74HC595's DS (serial data) |
| `GP18` (pin 24, SPI0 SCK) | its SHCP (shift clock) |
| `GP17` (pin 22) | its STCP (latch) |
| `GND` (pin 23) | its OE and GND, and the display's COM |
| `3V3(OUT)` (pin 36) | its MR and VCC |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

The 74HC595's Q0 to Q6 drive the segments A to G and Q7 the decimal point, each through a 220 ohm resistor; the display is a common-cathode one. SPI sends a byte most significant bit first, so after one byte Qn holds bit n; the latch's rising edge puts the byte on the outputs at once, so the digit never flickers.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoSpiShiftRegister.dll -t pico
chipsharp flash bin\Release\net10.0\PicoSpiShiftRegister.dll -t pico
```

It takes **5.5 KB** of the Pico's 2 MB of flash and **24 bytes** of its 264 KB of RAM (`build` says `flash 5.5 KB of 2048 KB (0.3%), RAM 24 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoSpiShiftRegister.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The digit shows 0, then 1, 2, ... 9 and 0 again, a number every half second. One that stays dark: check OE (to GND) and MR (to 3V3).

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With a simulated 74HC595, its latch on GPIO 17:

```
chipsim rp2040 chipsharp-output\pico\PicoSpiShiftRegister.uf2 --ms 1200 --spi 0=74hc595@17
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoSpiShiftRegister.uf2 --ms 1200 --spi 0=74hc595@17
```

It prints `SPI0 mode 0, 992063 Hz`, then at each latch (`GPIO17 high`) the outputs that changed: Q0 to Q5 high for the 0, then Q0, Q3, Q4 and Q5 low for the 1, with `UART0: digit 0`, `UART0: digit 1`, ...

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-74hc595` on `GP17`, `GP18` and `GP19` and a common-cathode `wokwi-7segment` on its outputs, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoSpiShiftRegister.uf2`.
