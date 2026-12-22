# nano-analog

Two potentiometers on A6 and A7, read and printed on the console each time one is turned:

```
ChipSharp on an Arduino Nano: the knobs on A6 and A7
A6 204 (996 mV), A7 819 (3999 mV)
A6 512 (2500 mV), A7 819 (3999 mV)
```

This is what the Uno cannot do. The Nano's ATmega328P is the 32-pin TQFP, which has two more analog inputs than the Uno's DIP: ADC6 and ADC7, A6 and A7 on the Nano's header, pins 20 and 21 by Arduino's numbers (after A5's 19). `Adc.Read(20)` and `Adc.Read(21)` read them as A0 to A5 are read, 0 to 1023 for 0 to 5 V; the program prints each reading and its volts in thousandths (the reading times 5000 over 1024, as `Adc.Volts` has them), when either moves by 8 or more (about 40 mV). For the Uno the build stops, naming the two pins:

```
GPIO 20 cannot be an analog input on the target 'uno': 2 places in the top-level statements (IL_0002 and IL_0020). An analog input can be pins 14 to 19 (A0 to A5).
```

A6 and A7 are analog inputs and nothing else: they are in no port of the chip, so they have no digital input or output, no pull-up and no pin change interrupt, and `chipsharp check -t nano` refuses them for `Pin`, `Pin.Watch` and `Pwm`.

## Wiring

| Nano | To |
|---|---|
| `A6` | the first potentiometer's wiper (its middle pin) |
| `A7` | the second potentiometer's wiper |
| `5V` | one end of each potentiometer |
| `GND` | the other end of each |
| the board's USB port | the PC, for the console lines (USART0, **115200 baud**) |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoAnalog.dll -t nano
chipsharp flash bin\Release\net10.0\NanoAnalog.dll -t nano
```

It takes **5.3 KB** of the Nano's 30 KB of flash and **68 bytes** of its 2 KB of RAM (`build` says `flash 5.3 KB of 30 KB (17.7%), RAM 68 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoAnalog.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoAnalog.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with the knobs at 1 V and 4 V, then A6 turned to 2.5 V at 0.4 s and A7 to 0 V at 0.7 s (a reading works too: `--adc A6=512`):

```
chipsim atmega328p chipsharp-output\nano\NanoAnalog.hex --ms 1000 --adc A6=1V --adc A7=4V --adc A6=2.5V@400ms --adc A7=0V@700ms
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoAnalog.hex --ms 1000 --adc A6=1V --adc A7=4V --adc A6=2.5V@400ms --adc A7=0V@700ms
```

It prints the first line, `A6 204 (996 mV), A7 819 (3999 mV)` at once, `A6 512 (2500 mV), A7 819 (3999 mV)` some 15 ms after 0.4 s and `A6 512 (2500 mV), A7 0 (0 mV)` after 0.7 s.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), with A6 and A7 on its header, and `diagram.json` here is the circuit, wired directly: two `wokwi-potentiometer`s below the Nano, on its left, their wipers on A6 and A7, their ends on 5V and GND. A6's wire, on its way under the nearer knob to the farther one, crosses the nearer knob's three wires. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:A6`, `nano:A7`, `knob6:SIG`) alone, so a wire may need nudging, and whether Wokwi's Nano reads A6 and A7 as avr8js does has not been seen either. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoAnalog.hex`; turn the knobs, and the serial monitor under the circuit prints the readings.
