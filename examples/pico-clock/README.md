# pico-clock

A clock: the date and the time on a 16x2 character LCD once a second (`Fri 27 Nov 2026`, `18:00:05`), from a DS1307 real-time clock, which keeps the time on its battery while the board has no power. The program reads the DS1307 once, at start-up, and starts the Pico's own clock from it (`Clock.Start`): from then on `DateTime.Now` is that time plus what the Pico's timer has counted. A DS1307 that does not answer or does not run (a new one is halted) is set to a date to start from. Over the console (UART0, GPIO 0, 115200 baud) it says where the time came from. No heap: the text is written into a span on the stack.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP26` (pin 31, I2C1 SDA) | the LCD backpack's SDA and the DS1307's SDA |
| `GP27` (pin 32, I2C1 SCL) | the backpack's SCL and the DS1307's SCL |
| `3V3(OUT)` (pin 36) | the backpack's VCC and the DS1307's VCC (5V on its module) |
| `GND` (pin 38) | both GNDs |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

The LCD is an HD44780 behind a PCF8574 backpack at address 39, the DS1307 at address 104. `I2c.Open` turns the Pico's pull-ups on. Both modules are 5 V parts: on 5 V their own pull-ups take SDA and SCL to 5 V, more than the RP2040's pins stand, so take those resistors off or use a level shifter. A real DS1307 keeps time from its supply only at 4.5 V or more; a DS3231 module works at 3.3 V with the same registers.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoClock.dll -t pico
chipsharp flash bin\Release\net10.0\PicoClock.dll -t pico
```

It takes **19.2 KB** of the Pico's 2 MB of flash and **88 bytes** of its 264 KB of RAM (`build` says `flash 19.2 KB of 2048 KB (0.9%), RAM 88 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoClock.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The LCD shows the date on its first row and the time on its second, a second more each second. Unplugged and plugged in again, it goes on from the DS1307's time, which its battery kept.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With a simulated LCD at address 39 and a simulated DS1307 at address 104, set to a date:

```
chipsim rp2040 chipsharp-output\pico\PicoClock.uf2 --ms 2500 --i2c 1:39=lcd1602 --i2c 1:104=ds1307@2026-11-27T18:00:00
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoClock.uf2 --ms 2500 --i2c 1:39=lcd1602 --i2c 1:104=ds1307@2026-11-27T18:00:00
```

It prints `UART0: The time from the DS1307: 2026-11-27 18:00:00`, then what the LCD shows, `LCD 0x27: |Fri 27 Nov 2026 |` and `LCD 0x27: |18:00:00        |`, and a second more each second. Without the date (`--i2c 1:104=ds1307`) the DS1307 starts from the PC's time.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-lcd1602` with `"pins": "i2c"` and a `wokwi-ds1307`, both on `GP26` and `GP27` and on 3V3, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoClock.uf2`.
