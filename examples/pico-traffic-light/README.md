# pico-traffic-light

A traffic light: two lanes of LEDs, two countdown 7-segment displays and a button, with no heap (static methods, arrays kept in `Main` and passed down, a `ref` parameter, fixed text, a volatile field and an interrupt). The lanes take turns: green 4 s, yellow 1 s, red 2 s with both lanes red, then a pause of 1 s. The step display counts the step down, the turn display the whole turn. A press of the button on GPIO 22 (through the pin event) ends the current green at once. Each second goes to the console (UART0, GPIO 0, 115200 baud). `pico-traffic-light-m3` is the same program with classes, a list and an event, and prints the same, line for line.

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
chipsharp build bin\Release\net10.0\PicoTrafficLight.dll -t pico
chipsharp flash bin\Release\net10.0\PicoTrafficLight.dll -t pico
```

It takes **5.2 KB** of the Pico's 2 MB of flash and **20 bytes** of its 264 KB of RAM (`build` says `flash 5.2 KB of 2048 KB (0.3%), RAM 20 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoTrafficLight.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

Lane 1 goes green, the step display counting 4, 3, 2, 1 and the turn display 8 down to 1, then yellow, then red with both lanes red, then lane 2 takes its turn. A press of the button during a green cuts it short. The terminal shows `road : 1`, `    green 4`, ... and `lane : 1 interrupted, move to lane 2` at a press.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). The button pressed at 2.5 s, during lane 1's green:

```
chipsim rp2040 chipsharp-output\pico\PicoTrafficLight.uf2 --ms 9000 --input 22=high@2500ms --input 22=low@2700ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoTrafficLight.uf2 --ms 9000 --input 22=high@2500ms --input 22=low@2700ms
```

Over UART0, `road : 1`, `    green 4`, `    green 3`, `    green 2`, then at the press `lane : 1 interrupted, move to lane 2`, `    yellow 1`, `    red 2`, `    red 1`, and `road : 2` at 6.5 s; and each LED's and segment's changes.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the six LEDs, the two common-cathode displays, a push button between `GP22` and 3V3 (`"bounce": "0"`), UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoTrafficLight.uf2`.
