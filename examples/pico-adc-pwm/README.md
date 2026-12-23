# pico-adc-pwm

A potentiometer sets an LED's brightness: the Raspberry Pi Pico reads the knob's voltage on GPIO 26 (ADC0) and drives the LED on GPIO 15 with PWM at 1000 Hz (`Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console (UART0, GPIO 0, 115200 baud): `knob 1.650 V, LED 50%`. No heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP26` (pin 31, ADC0) | the potentiometer's wiper (its middle leg) |
| `3V3(OUT)` (pin 36) | one end of the potentiometer |
| `GND` (pin 33, AGND) | its other end |
| `GP15` (pin 20) | a 220 ohm resistor, then the LED's anode (long leg); its cathode to GND |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoAdcPwm.dll -t pico
chipsharp flash bin\Release\net10.0\PicoAdcPwm.dll -t pico
```

It takes **10.8 KB** of the Pico's 2 MB of flash and **128 bytes** of its 264 KB of RAM (`build` says `flash 10.8 KB of 2048 KB (0.5%), RAM 128 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoAdcPwm.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

Turning the knob from one end to the other takes the LED from dark to fully lit, and the terminal shows a line at each 0.1 V of change: `knob 0.000 V, LED 0%` to `knob 3.299 V, LED 100%`.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With the knob at 0 V, then 1.65 V at 100 ms and 3.3 V at 300 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoAdcPwm.uf2 --ms 400 --adc 26=0V --adc 26=1.65V@100ms --adc 26=3.3V@300ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoAdcPwm.uf2 --ms 400 --adc 26=0V --adc 26=1.65V@100ms --adc 26=3.3V@300ms
```

It prints `UART0: knob 0.000 V, LED 0%` and `GPIO15 PWM steady low`, then at 1.65 V `UART0: knob 1.650 V, LED 50%` and `GPIO15 PWM 1000.00 Hz, duty 50.01% (500.12 us high)`, and at 3.3 V `UART0: knob 3.299 V, LED 100%` and `GPIO15 PWM steady high`.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-potentiometer` on `3V3`, `GND.8` and `GP26`, a `wokwi-led` from `GP15` to `GND.4` (Wokwi needs no resistor), UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoAdcPwm.uf2`.
