# pico-traffic-light-m3

The traffic light of `pico-traffic-light`, written with classes, a list, an enum, a table of steps and an event instead of loose methods and parameters: the same lights, displays, button and console lines (UART0, GPIO 0, 115200 baud), line for line. It uses the heap (the list, the lanes, the event, the steps' names), so it needs a chip with one: fine on the Pico, too big for a CH32V003.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP16`, `GP17`, `GP18` (pins 21, 22, 24) | lane 1's red, yellow and green LEDs |
| `GP19`, `GP20`, `GP21` (pins 25, 26, 27) | lane 2's red, yellow and green LEDs |
| `GP2` to `GP8` (pins 4, 5, 6, 7, 9, 10, 11) | the step display's segments A to G |
| `GP9` to `GP15` (pins 12, 14, 15, 16, 17, 19, 20) | the turn display's segments A to G |
| `GP22` (pin 29) | one leg of the button; its other leg to `3V3(OUT)` (pin 36) |
| `GND` (pins 23, 28, 33 or 38) | the LEDs' cathodes and the displays' COM |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

Each LED from its pin through a 220 ohm resistor to its anode (the long leg), its cathode to GND; each segment through a 220 ohm resistor; the displays common cathode. The button needs no resistor: the pin's pull-down holds it low until a press takes it to 3.3 V.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoTrafficLightM3.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTrafficLightM3.dll -t pico
```

It takes **17.2 KB** of the Pico's 2 MB of flash and **1.1 KB** of its 264 KB of RAM, and the heap the rest (`build` says `flash 17.2 KB of 2048 KB (0.8%), RAM 1.1 KB + heap 224 KB of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoTrafficLightM3.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

Lane 1 goes green, the step display counting 4, 3, 2, 1 and the turn display 8 down to 1, then yellow, then red with both lanes red, then lane 2 takes its turn. A press of the button during a green cuts it short. The terminal shows `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2` at a press.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). The button pressed at 2.5 s, during lane 1's green:

```
chipsim rp2040 chipsharp-output\pico\PicoTrafficLightM3.uf2 --ms 9000 --input 22=high@2500ms --input 22=low@2700ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTrafficLightM3.uf2 --ms 9000 --input 22=high@2500ms --input 22=low@2700ms
```

It prints what `pico-traffic-light` prints, line for line: over UART0, `road : 1`, `    green 4`, `    green 3`, `    green 2`, then at the press `lane : 1 interrupted, move to lane 2`, `    yellow 1`, `    red 2`, `    red 1`, and `road : 2` at 6.5 s; and each LED's and segment's changes.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the six LEDs, the two common-cathode displays, a push button between `GP22` and 3V3 (`"bounce": "0"`), UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoTrafficLightM3.uf2`.
