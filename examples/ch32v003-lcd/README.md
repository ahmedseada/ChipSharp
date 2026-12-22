# ch32v003-lcd

A potentiometer's reading and its voltage on a 16x2 character LCD, on WCH's CH32V003 evaluation board:

```
+----------------+
|Knob on PD4     |
|0512 = 1.650 V  |
+----------------+
```

The board reads the knob ten times a second on an analog input (`Adc.Read`: A7 on PD4, 0 to 1023 against the chip's
VDD) and writes the row again when the reading has moved by 2 or more. The LCD is an HD44780 behind a PCF8574 I2C
backpack at its usual address (39, `LcdAddress.Pcf8574`), on I2C1 (SDA PC1, SCL PC2), driven by `Lcd` from ChipSharp.Components, unchanged from the Pico's,
the Uno's and the STM8's. No heap.

It is `stm8-lcd` on the CH32V003, the backpack on the same legs of the chip (the CH32V003F4P6 has the STM8S103F3P6's
pinout, and its PC1 and PC2 are the STM8's PB5 and PB4) and the knob on PD4. The numbers are written as the STM8's
are, a digit at a time (`Lcd.Write` of a char) in fixed places with leading zeros, so they need no clearing: `0099`
leaves nothing of a `1023` before it. The voltage is the reading's share of VDD in whole millivolts (`Vdd` in
`Program.cs`: 3300); the chip has no float, and a `double` would take 3 KB more of its flash.

## Wiring

| Board | To |
|---|---|
| `PC1` (SDA) | the backpack's SDA |
| `PC2` (SCL) | the backpack's SCL |
| `VCC` | the backpack's VCC and the potentiometer's one end |
| `GND` | the backpack's GND and the potentiometer's other end |
| `PD4` (A7) | the potentiometer's wiper |

- **The pull-ups.** The bus needs pull-up resistors on SDA and SCL, and the chip has none on I2C's pins: the
  backpack's own (to its VCC) pull them up. Keep the backpack on the board's VCC, so that the bus is never above the
  chip's supply.
- **3.3 V or 5 V.** Powered from the WCH-LinkE's 3V3, the board, the knob and the backpack run on 3.3 V, which
  `Vdd` says. A 1602 made for 5 V may show faint text at 3.3 V: then power the board from 5 V (the LinkE's 5V, or the
  board's USB-C port; the chip runs on 2.7 to 5.5 V) and set `Vdd` to 5000.
- Without an LCD, `Lcd.Open` returns false and the `Lcd` calls do nothing.

The example uses the portable API alone (`Adc`, `I2c`, `Timing`, `Lcd`): the same C# builds for the STM8 board, the
Pico or the Uno with their pins.

There is no `diagram.json`: Wokwi has no CH32V003 part.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Lcd.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003Lcd.dll -t ch32v003-evt
```

It takes **6.0 KB** of the 16 KB of flash and **76 bytes** of the 2 KB of SRAM; `flash` writes it through a WCH-LinkE
(its SWDIO to the board's SWIO, PD1, GND to GND, 3V3 to VCC), as the
[CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a simulated LCD at
address 39, the knob at 0 V and at half way from 400 ms:

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Lcd.bin --ms 1000 --i2c 0:39=lcd1602 --adc PD4=0V --adc PD4=1.65V@400ms
```

It prints the I2C transfers and, once they have settled, the LCD's rows: `LCD 0x27: |0000 = 0.000 V  |` at 98 ms
(`Lcd.Open` waits 50 ms for the display to power up), `LCD 0x27: |0512 = 1.650 V  |` at 509 ms.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The backpack and the potentiometer go to `V` and
`G` in place of `VCC` and `GND`. The WCH-LinkE goes to the debug header: SWDIO to `SWD`, GND to `G`, 3V3 to `V` (the
USB-C unplugged). `Vdd` in `Program.cs` (3300) is right while the LinkE's 3V3 powers the board; from USB-C, `V` is some
5 V less the drop of the part next to the connector: measure it from `V` to `G` and set `Vdd` to that.
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
