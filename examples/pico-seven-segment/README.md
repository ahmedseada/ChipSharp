# pico-seven-segment

Counts from 0 to 9 on a 7-segment display, one digit a second, a pin a segment, and prints each over the console (UART0, GPIO 0, 115200 baud): `digit 0`, `digit 1`, ... `SevenSegment` comes from ChipSharp.Components: `new SevenSegment(firstPin: 2)` makes GPIO 2 to 8 outputs and the display blank, `Show` lights a digit's segments. No heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP2` to `GP8` (pins 4, 5, 6, 7, 9, 10, 11) | the segments A to G, each through a 220 ohm resistor |
| `GND` (pin 3) | the display's COM (common cathode) |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

For a common-anode display, COM goes to 3V3 and the program's `new SevenSegment` takes `commonAnode: true`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoSevenSegment.dll -t pico
chipsharp flash bin\Release\net10.0\PicoSevenSegment.dll -t pico
```

It takes **2.9 KB** of the Pico's 2 MB of flash and **16 bytes** of its 264 KB of RAM (`build` says `flash 2.9 KB of 2048 KB (0.1%), RAM 16 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoSevenSegment.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The display shows 0, then 1, 2, ... 9 and 0 again, a digit a second. A digit with the wrong segments lit has two of the wires swapped.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoSevenSegment.uf2 --ms 2100
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoSevenSegment.uf2 --ms 2100
```

It prints each pin's changes: GPIO 2 to 7 high for the 0, then GPIO 2, 5, 6 and 7 low for the 1 at 1000 ms, and so on, with `UART0: digit 0`, `UART0: digit 1`, ... as each digit shows.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): a common-cathode `wokwi-7segment` with A to G on `GP2` to `GP8` and its `COM.2` on `GND.1`, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoSevenSegment.uf2`.
