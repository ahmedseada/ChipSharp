# blackpill-adc-pwm

A potentiometer sets an LED's brightness: the program reads the knob's voltage on PA1 (ADC1's IN1, `Adc.Read`, 0 to 4095) every 20 ms and drives the LED on PA8 with PWM at 1 kHz (TIM1's channel 1, `Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console: `knob 1.650 V, LED 50%`. No heap. It is `bluepill-adc-pwm` on the Black Pill: the same pins, the same program.

## Wiring

| Board | To |
|---|---|
| `A1` (PA1) | the potentiometer's wiper (its middle pin) |
| `3V3` | one end of the potentiometer |
| `GND` | its other end |
| `A8` (PA8) | an LED's anode (long leg), its cathode through a 220 ohm resistor to `GND` |

Any potentiometer from 1 to 100 kohm will do. PA0 has the board's KEY button on it, so the knob is on PA1; the board's own LED (PC13) has no timer channel, so the LED is one of your own.

The console is USART1 at **115200 baud** on PA9 (TX) and PA10 (RX). The Black Pill's USB-C port is the chip's own USB (the console of `-t blackpill-f411-usb`), not a serial port, so a USB-UART adapter (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `A9`, its `TXD` to `A10`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its USB-C port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillAdcPwm.dll -t blackpill-f411
chipsharp flash bin\Release\net10.0\BlackPillAdcPwm.dll -t blackpill-f411
```

`build` writes `chipsharp-output\blackpill-f411\BlackPillAdcPwm.elf` and says what it takes:

```
flash 9.9 KB of 512 KB (1.9%), SRAM 108 bytes of 128 KB (stack 8 KB reserved)
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's 4-pin SWD header (3.3 V, SWDIO, SWCLK and GND, each to the ST-LINK's pin of that name), checks it, and resets the chip, which runs the program; [the Black Pill's page](../../docs/targets/blackpill.md) says how to set the ST-LINK up.

## What to expect

1. The console says the knob's voltage at once: `knob 0.000 V, LED 0%` with the knob turned to `GND`.
2. Turn the knob: the LED grows brighter, and a line comes for each 0.1 V, up to `knob 3.299 V, LED 100%` (3.3 V reads 4095, which the program counts as 3299 mV).
3. Halfway, about `knob 1.650 V, LED 50%`: PA8 is then high for half of each millisecond (a multimeter on PA8 reads about 1.65 V).

## In Renode

Not run there: Renode's STM32F412, the Black Pill's machine, has no ADC ([the Black Pill in Renode](../../docs/targets/blackpill.md#the-black-pill-in-renode)), so the program waits for ever in its first `Adc.Read`. It is built only; the PWM half is TIM1's, the one `blackpill-servo` runs in Renode. The analog half is for the board alone.

**Not yet tried on a real board**: the Black Pill support is built from ST's manuals, and no Black Pill has run it yet.
