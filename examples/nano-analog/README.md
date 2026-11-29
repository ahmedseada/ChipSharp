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

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoAnalog.dll -t nano
chipsharp flash bin\Release\net10.0\NanoAnalog.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` uploads `NanoAnalog.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoAnalog.dll -t nano-old-bootloader
```
