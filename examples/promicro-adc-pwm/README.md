# promicro-adc-pwm

A potentiometer sets an LED's brightness: the Pro Micro reads the knob's voltage on A0 and drives the LED on D9 with PWM, high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the USB console:

```
knob 2.500 V, LED 50%
knob 4.995 V, LED 100%
```

`Adc.Read(18)` gives 0 to 1023 for 0 to 5 V; `Pwm.Output(9, 1000)` makes D9 a PWM output at 1000 Hz (Timer1's compare A, any frequency), and `Pwm.PulseMicroseconds` sets how long it is high in each 1000 us period, the knob's share of it, in whole microseconds (`Pwm.Duty` would take a double, whose division the AVR does in software). No heap: numbers, and text printed straight away. It is `examples/pico-adc-pwm` on the Pro Micro's pins.

**Not yet tried on a real board.** It is built and checked on the PC and in the simulators only.

## Wiring

| Pro Micro | To |
|---|---|
| `A0` | the potentiometer's wiper (its middle pin) |
| `VCC` | one end of the potentiometer (5 V on the 5 V Pro Micro) |
| `GND` | the potentiometer's other end, and the LED's cathode |
| `D9` | a 220 ohm resistor, then the LED's anode (long leg) |
| the USB-C port | the PC, which powers the board, flashes it and reads the console |

A0 is the chip's pin 18 by ChipSharp's (and the Leonardo's) numbers: PF7, ADC7. D9 is PB5, OC1A.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\ProMicroAdcPwm.dll -t promicro
chipsharp flash bin\Release\net10.0\ProMicroAdcPwm.dll -t promicro
```

It takes **13.4 KB** of the Pro Micro's 28 KB of flash and **113 bytes** of its 2.5 KB of RAM (`build` says `flash 13.4 KB of 28 KB (47.8%), RAM 113 bytes of 2.5 KB (stack 512 bytes reserved)`). `flash` resets the board into Caterina through its USB console (opened at 1200 baud and closed) and uploads with ChipSharp's own flasher (avr-serial), as `examples/promicro-blink` says. When no port answers (the first upload), touch RST to GND twice within a second, and `flash` takes Caterina's port as it appears.

## On the board

Turn the knob: the LED goes from off, at one end, to fully on, at the other, with no flicker. Open the board's serial port in a terminal (any speed but 1200 baud, which resets the board into Caterina) and turn the knob again: a line comes for each change of 0.1 V. Lines written before a terminal opens the port are dropped, as the Leonardo's `Serial` drops them.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knob at 0 V, at 2.5 V from 0.4 s and at 5 V from 0.8 s:

```
chipsim atmega32u4 chipsharp-output\promicro\ProMicroAdcPwm.hex --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroAdcPwm.hex --chip atmega32u4 --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms
```

It prints the PC opening the port at 124 ms (the first reading, 0 V, came before that, and its line is dropped), then `D9 PWM 1000.00 Hz, duty 50.00% (500.00 us high)` and `USB: knob 2.500 V, LED 50%` after 400 ms, and `USB: knob 4.995 V, LED 100%` and `D9 PWM steady high` after 800 ms.

## Wokwi

Wokwi has no ATmega32U4 board (its AVR boards are the Uno, the Nano, the Mega and the ATtiny85), so there is no `diagram.json` here.
