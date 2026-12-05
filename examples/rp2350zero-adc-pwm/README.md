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

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk and has not run on an RP2350-Zero yet.
