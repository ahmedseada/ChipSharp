# h743-adc-pwm

A potentiometer sets an LED's brightness: the program reads the knob's voltage on PA0 (ADC1's INP16, `Adc.Read`, 16 bits: 0 to 65535) every 20 ms and drives the LED on PB0 with PWM at 1 kHz (TIM3's channel 3, `Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console: `knob 1.650 V, LED 50%`. No heap.

## Wiring

| Board | To |
|---|---|
| `PA0` | the potentiometer's wiper (its middle pin) |
| `3V3` | one end of the potentiometer |
| `GND` | its other end |
| `PB0` | an LED's anode (long leg), its cathode through a 220 ohm resistor to `GND` |

Any potentiometer from 1 to 100 kohm will do. The board's own LED (PE3) has no timer channel, so the LED is one of your own. PA0 and PB0 are on the board's header, wired to nothing else on it.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The board's USB-C port is the chip's own USB (the console of `-t weact-h743-usb`), so a USB-UART adapter (CP2102, CH340G, PL2303) brings it to the PC: the adapter's `RXD` to `PA9`, its `TXD` to `PA10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743AdcPwm.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743AdcPwm.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743AdcPwm.elf` and says what it takes:

```
flash 9.6 KB of 2048 KB (0.5%), dtcm 112 bytes of 128 KB (stack 16 KB reserved)
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## What to expect

1. The console says the knob's voltage at once: `knob 0.000 V, LED 0%` with the knob turned to `GND`.
2. Turn the knob: the LED grows brighter, and a line comes for each 0.1 V, up to `knob 3.299 V, LED 100%` (3.3 V reads 65535, which the program counts as 3299 mV).
3. Halfway, about `knob 1.650 V, LED 50%`: PB0 is then high for half of each millisecond (a multimeter on PB0 reads about 1.65 V).

## In Renode

Renode's STM32H743 has ADC1 and TIM3 ([the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)), and the run gives PA0 its voltages (the ADC's `SetVoltage`). With 0 V from the start, 1.65 V from 100 ms and 3.3 V from 300 ms (`H743RenodeTests`), the console says

```
knob 0.000 V, LED 0%
knob 1.650 V, LED 50%
knob 3.299 V, LED 100%
```

and PB0 is low at 0 V, then 1000 pulses a second, each 500 us high, at 1.65 V, then high from 300 ms on.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
