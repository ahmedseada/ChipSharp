# uno-led-keys

LED and key boards on the Arduino Uno: a TM1638 "LED&KEY" board (`Tm1638`) counts the presses of its buttons, and an HT16K33 4-digit 7-segment backpack (`Ht16k33`) shows the time since the start, its colon blinking. No heap, which the Uno has none of. It is `examples/pico-led-keys` on the Uno, without the 8x8 matrix.

- **S1** counts up, **S2** counts down, **S8** sets the count to 0; each button lights its LED while it is held.
- The serial port (USART0: D1 sends, 115200 baud) says whether the backpack answered, then each new count.

**Not yet tried on real boards**: it has run in the simulators only, chipsim and avr8js (below). Wokwi has neither part, so there is no `diagram.json`.

## Wiring

| Uno | To |
|---|---|
| `D2` | the TM1638 board's STB |
| `D3` | its CLK |
| `D4` | its DIO |
| `A4` (SDA), `A5` (SCL) | the backpack's SDA (D) and SCL (C) |
| `5V`, `GND` | both boards' VCC and GND |

Both boards are 5 V parts, as the Uno is: no level shifter. The backpack keeps its address pads open (112).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoLedKeys.dll -t uno
chipsharp flash bin\Release\net10.0\UnoLedKeys.dll -t uno
```

It takes 11.4 KB of the Uno's 31.5 KB of flash and 74 bytes of its 2 KB of RAM.

## Simulate

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), S1 pressed at 500 ms and S8 at 900 ms:

```
chipsim atmega328p chipsharp-output\uno\UnoLedKeys.hex --ms 1300 --tm1638 D2,D3,D4=0,1@500ms,0@600ms,128@900ms,0@1000ms --i2c 0:0x70=ht16k33@digits
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoLedKeys.hex --ms 1300 --tm1638 D2,D3,D4=0,1@500ms,0@600ms,128@900ms,0@1000ms --i2c 0:0x70=ht16k33@digits
```

It prints `USART0: 4 digits: ready`, the backpack's time (`HT16K33 0x70 "00:00"`, `"00 00"` as the colon blinks, `"00:01"`), and for each press the key read, the board (`TM1638 |       1| LEDs *....... brightness 4`) and `USART0: count 1`, then `count 0`.

More: [LED and key board (TM1638)](../../docs/components/displays.md#led-and-key-board-tm1638), [LED backpacks with key scan (HT16K33)](../../docs/components/displays.md#led-backpacks-with-key-scan-ht16k33).
