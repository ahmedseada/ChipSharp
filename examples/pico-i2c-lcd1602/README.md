# pico-i2c-lcd1602

A title and a count on a 16x2 character LCD, an HD44780 behind a PCF8574 I2C backpack at address 39, the count going up once a second (`Hello, ChipSharp`, `count 12`). Over the console (UART0, GPIO 0, 115200 baud) it says whether the display answered. `Lcd` comes from ChipSharp.Components; no heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP26` (pin 31, I2C1 SDA) | the backpack's SDA |
| `GP27` (pin 32, I2C1 SCL) | the backpack's SCL |
| `3V3(OUT)` (pin 36) | the backpack's VCC |
| `GND` (pin 38) | the backpack's GND |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the line (its GND to GND) |

`I2c.Open` turns the Pico's pull-ups on. A 1602 module is a 5 V part: on 5 V (VBUS) its text has more contrast, but then the backpack's own pull-ups take SDA and SCL to 5 V, more than the RP2040's pins stand: take them off the backpack, or use a level shifter.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoI2cLcd1602.dll -t pico
chipsharp flash bin\Release\net10.0\PicoI2cLcd1602.dll -t pico
```

It takes **7.6 KB** of the Pico's 2 MB of flash and **60 bytes** of its 264 KB of RAM (`build` says `flash 7.6 KB of 2048 KB (0.4%), RAM 60 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoI2cLcd1602.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The LCD shows `Hello, ChipSharp` on its first row and `count 0`, `count 1`, ... on its second, once a second; the terminal shows `LCD 16x2 at address 39 on I2C1`. A blank display with its backlight on wants its contrast turned (the backpack's blue trimmer).

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With a simulated LCD at address 39 on I2C1:

```
chipsim rp2040 chipsharp-output\pico\PicoI2cLcd1602.uf2 --ms 1200 --i2c 1:39=lcd1602
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoI2cLcd1602.uf2 --ms 1200 --i2c 1:39=lcd1602
```

It prints `UART0: LCD 16x2 at address 39 on I2C1`, then what the LCD shows: `LCD 0x27: |Hello, ChipSharp|` and `LCD 0x27: |count 0         |`, then `count 1` a second later.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-lcd1602` with `"pins": "i2c"` on `GP26`, `GP27`, 3V3 and `GND.8`, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoI2cLcd1602.uf2`.
