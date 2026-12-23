# attiny85-adc-pwm

A potentiometer sets an LED's brightness: the ATtiny85 reads the knob's voltage on PB2 and drives the LED on PB1 with PWM, high for as much of each period as the knob is turned up. `Adc.Read(2)` gives 0 to 1023 for 0 to 5 V, and that reading is the pulse, in microseconds, of a period of about 1024 us (`Pwm.Output(1, 977)`, Timer1's OC1A): 0 is off, 1023 fully on.

**Not yet tried on a real chip.** It is built and checked on the PC and in the simulators only.

Both pins are free on the Digispark too (P1 is its LED), so the same program builds for both targets: `attiny85`, the chip on its own on a breadboard at 8 MHz, and `digispark` at 16.5 MHz (below, "On the Digispark"). It prints nothing: the readings in whole microseconds need no arithmetic, and a console line, or `Pwm.Duty`'s double, would take the Digispark past its 6012 bytes (the avr25 core has no multiply, so the double's division alone takes kilobytes). With the console the program took 7.6 KB.

## Wiring

The ATtiny85 wired to the Uno as ISP (or to a USBASP), as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 7 (`PB2`) | the potentiometer's wiper (its middle pin) |
| pin 8 (`VCC`) | one end of the potentiometer |
| pin 4 (`GND`) | the potentiometer's other end |
| pin 6 (`PB1`) | a 330 ohm resistor, then the LED's anode (long leg); its cathode to GND |

PB2 is also the ISP's SCK and PB1 its MISO: if the flash fails with the knob wired, turn the knob away from either end (or take its wiper off PB2) while the chip is written.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85AdcPwm.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85AdcPwm.dll -t attiny85 --port COM5
```

It takes **5.3 KB** of the ATtiny85's 8 KB of flash and **32 bytes** of its 512 bytes of RAM (`build` says `flash 5.3 KB of 8 KB (66.5%), RAM 32 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says; through a USBASP, `--programmer usbasp` in place of `--port COM5`.

## On the chip

Turn the knob: the LED goes from off, at one end, to fully on, at the other, with no flicker (977 periods a second are too fast to see).

## In the simulator

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knob at 0 V, at 2.5 V from 0.4 s and at 5 V from 0.8 s:

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85AdcPwm.hex --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85AdcPwm.hex --chip attiny85 --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms
```

It prints `PB1 low` (the knob at 0 V: no pulse), then `PB1 PWM 976.56 Hz, duty 50.00% (512.00 us high)` after 400 ms and `PB1 PWM steady high` after 800 ms.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`, Timer0 but not Timer1, so its PWM would not run), but not the Digispark board, and its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.

## On the Digispark

**Not yet tried on a real board.** The LED is the Digispark's own on P1; the knob's wiper goes to P2, its ends to the board's 5V and GND. Build and flash it for `digispark`:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85AdcPwm.dll -t digispark
chipsharp flash bin\Release\net10.0\Attiny85AdcPwm.dll -t digispark
```

It takes **5.6 KB** of the Digispark's 5.9 KB of flash and **33 bytes** of its 512 bytes of RAM (`build` says `flash 5.6 KB of 5.9 KB (94.6%), RAM 33 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it with ChipSharp's own client of the micronucleus bootloader: **unplug the Digispark, run `flash`, then plug it in** (within 60 s), as `examples/digispark-blink` says. In the simulator, at the Digispark's 16.5 MHz:

```
chipsim attiny85 chipsharp-output\digispark\Attiny85AdcPwm.hex --board digispark --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms
```

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85AdcPwm.hex --chip attiny85 --board digispark --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms
```

Both print the same pulses as the chip's run, at 976.56 Hz.
