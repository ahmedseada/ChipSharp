# pico-led-keys

LED and key boards on the Raspberry Pi Pico: a TM1638 "LED&KEY" board (`Tm1638`) counts the presses of its buttons, and two HT16K33 backpacks on I2C (`Ht16k33`) show the time since the start, on a 4-digit 7-segment backpack with its colon blinking, and a beating heart on an 8x8 matrix backpack. No heap.

- **S1** counts up, **S2** counts down, **S8** sets the count to 0; each button lights its LED while it is held.
- The console (UART0, GPIO 0, 115200 baud) says which backpacks answered, then each new count.

**Not yet tried on real boards.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | To |
|---|---|
| `GP10` (pin 14) | the TM1638 board's STB |
| `GP11` (pin 15) | its CLK |
| `GP12` (pin 16) | its DIO |
| `GP4` (pin 6), I2C0's SDA | both backpacks' SDA (D) |
| `GP5` (pin 7), I2C0's SCL | both backpacks' SCL (C) |
| `3V3` (pin 36), `GND` | the TM1638 board's VCC and GND, both backpacks' VCC (+) and GND (-) |

- The 4-digit backpack keeps its address pads open (112); bridge the 8x8 backpack's **A0** pad (113). A backpack at another address: change the `Ht16k33` lines in `Program.cs`.
- The TM1638 is a 5 V chip, but the LED&KEY board runs from 3.3 V too (dimmer), and then its pull-ups do not put 5 V on the Pico's pins. Do not power it from 5 V on a Pico.
- The backpacks have their own pull-ups for SDA and SCL.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLedKeys.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLedKeys.dll -t pico
```

It takes 9.1 KB of the Pico's flash and 40 bytes of its RAM, with no heap.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the TM1638 board and both backpacks; S1 is pressed at 500 ms and 700 ms, S2 at 900 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoLedKeys.uf2 --ms 1300 --tm1638 10,11,12=0,1@500ms,0@600ms,1@700ms,0@800ms,2@900ms,0@1000ms --i2c 0:112=ht16k33@digits --i2c 0:113=ht16k33@matrix
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoLedKeys.uf2 --ms 1300 --tm1638 10,11,12=0,1@500ms,0@600ms,1@700ms,0@800ms,2@900ms,0@1000ms --i2c 0:112=ht16k33@digits --i2c 0:113=ht16k33@matrix
```

It prints `UART0: 4 digits: ready` and `UART0: 8x8 matrix: ready`, the backpacks as they show (`HT16K33 0x70 "00:00"`, then `"00 00"` as the colon blinks; `HT16K33 0x71 ........ .##..##. ######## ...`), and for each press the key read, the board (`TM1638 |       1| LEDs *....... brightness 4`) and `UART0: count 1`, 2, then 1 again.

More: [LED and key board (TM1638)](../../docs/components/displays.md#led-and-key-board-tm1638), [LED backpacks with key scan (HT16K33)](../../docs/components/displays.md#led-backpacks-with-key-scan-ht16k33).
