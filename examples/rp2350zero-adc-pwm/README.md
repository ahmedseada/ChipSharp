# rp2350zero-adc-pwm

A potentiometer on GPIO 26 (ADC0) sets the brightness of an LED on GPIO 15 with PWM at 1 kHz; each change of 0.1 V or more goes to the console.

## Wiring

The potentiometer's ends to 3V3 and GND, its wiper to GPIO 26. An LED from GPIO 15 through a 220 ohm resistor to GND. A USB-UART adapter on GPIO 0 for the console (its RX to GPIO 0, GND to GND).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroAdcPwm.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroAdcPwm.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroAdcPwm.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroAdcPwm.uf2 --ms 400 --adc 26=0V --adc 26=1.65V@100ms --adc 26=3.3V@300ms
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroAdcPwm.uf2 --ms 400 --adc 26=0V --adc 26=1.65V@100ms --adc 26=3.3V@300ms
```

At 1.65 V: `GPIO15 PWM 1000.00 Hz, duty 50.01% (500.12 us high)` and `UART0: knob 1.650 V, LED 50%` (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
