# Arduino Nano

Partly tested on a real board: most of its first eight examples ran on a real Nano, none failed; the rest, and nano-pwm-fade and nano-storage, not yet run (December 2026).

The classic Arduino Nano (v3) is the Uno's chip at the Uno's clock: an ATmega328P, in its 32-pin TQFP
(ATmega328P-AU), at 16 MHz. What [Arduino Uno](uno.md) says holds for it (the runtime, the pins and their
numbers, the timers, the console, the buses, the simulator), and the Uno's tests run on it too: the conformance suite
and the corpora, through llvm and in the VM. What differs is in its two board files, `nano.json` and
`nano-old-bootloader.json`, both from Arduino's AVR core (`boards.txt`, the variant `eightanaloginputs`):

| | `nano` | `nano-old-bootloader` | `uno`, beside them |
|---|---|---|---|
| Arduino's menu | Arduino Nano, ATmega328P | Arduino Nano, ATmega328P (Old Bootloader) | Arduino Uno |
| Bootloader, and the upload's speed | optiboot, 115200 baud | ATmegaBOOT, 57600 baud | optiboot, 115200 baud |
| Flash for the program | 30 KB (30720 bytes) | 30 KB (30720 bytes) | 31.5 KB (32256 bytes) |
| Analog inputs | A0 to A7: 14 to 21 | A0 to A7: 14 to 21 | A0 to A5: 14 to 19 |
| USB serial chip | FTDI FT232RL (Arduino's), WCH CH340G (most clones) | the same | ATmega16U2 |

- **The same pins as the Uno**: D0 to D13 are 0 to 13 and A0 to A5 14 to 19 on both, with the same jobs (the console
  on D0 and D1, INT0 and INT1 on D2 and D3, PWM on D3, D5, D6, D9 and D11, SPI on D10 to D13, I2C on A4 and A5, the LED
  "L" on D13, a bit stream on any of them: `Ws2812Pin`'s WS2812 LEDs, [as on the Uno](uno.md#the-chips-timers-clock-and-buses)),
  so a program for the Uno is a program for the Nano: the Uno's examples are the Nano's as they are
  ([below](#examples-for-the-nano); `uno-ws2812-ring` builds for `-t nano` unchanged, 5.6 KB).
- **30 KB with either bootloader**: optiboot takes 512 bytes, but the Nano's fuses keep a 2 KB boot section (high
  fuse 0xDA) that the bootloader cannot write, so Arduino gives a Nano's program 30720 bytes with both
  (ArduinoCore-avr's pull request 546 says why it stays so). `chipsharp build -t nano` checks against that:
  `flash 1.2 KB of 30 KB (3.9%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)` for `uno-blink`. Of the corpora,
  every program the Uno runs through llvm runs on the Nano too; in the VM ([interpreter mode](../tools/interpreter-mode.md))
  two that fit the Uno's 31.5 KB do not fit the Nano's 30 (`Chips/Floats` needs 31.3 KB with the VM, `Tuples/Basics`
  30.7 KB).
- **A6 and A7** are the TQFP's ADC6 and ADC7, numbered after A5 as Arduino numbers them: 20 and 21. They are analog
  inputs and nothing else: in no port, so no digital input or output, no pull-up, no pin change interrupt.
  `Adc.Input(20)` and `Adc.Read(21)` read them, 0 to 1023 against 5 V as A0 to A5; `chipsharp check -t nano` refuses
  them for `Pin`, `Pin.Watch` and `Pwm` (`pin 20 (A6) cannot be a pin a program uses on the target 'nano'` ... `A pin a
  program uses can be pins 0 to 19 (D0 to A5).`), and `-t uno`, whose DIP has neither, refuses 20 and 21 for all four
  (`GPIO 20 cannot be an analog input on the target 'uno'`). The simulator sets them as the others: `--adc A6=1V`
  (which `Adc.Read(20)` reads as 204). `examples/nano-analog` reads both.
- **Flashing**: `chipsharp flash ... -t nano` writes it as for the Uno, with ChipSharp's own STK500 client
  ([avr-serial](../tools/avr-serial.md)), at the bootloader's speed: 115200 baud, or 57600 for
  `-t nano-old-bootloader` (`chipsharp flash` prints `connecting to the bootloader (STK500) at 57600 baud`).
  `--flasher avrdude` runs avrdude instead (`avrdude -c arduino -p atmega328p -P COM7 -b 115200 -D -U flash:w:...:i`;
  `-b 57600` for `-t nano-old-bootloader`).
  Without `--port` it finds the board by its USB serial chip, the FT232RL (USB 0403:6001) or the CH340G (1a86:7523),
  as it finds an Uno; that chip's DTR line resets the ATmega328P into its bootloader, as on the Uno. On Windows a
  CH340G needs WCH's driver first.
- **Wokwi** has the board as `wokwi-arduino-nano`, and loads the `.hex` as it does the Uno's. Each of the Nano's
  examples has a circuit on it (`diagram.json`), wired directly; none has been tried in Wokwi yet. (Wokwi's Nano part
  names D0 TX and D1 RX in its metadata, the other way round from the board: a circuit wires its pins by their names,
  `nano:0` and `nano:1`, and these wire neither.)

## The two bootloaders

A Nano's bootloader is what `chipsharp flash` talks to through the USB serial chip, and the two speak at different
speeds: the Nanos Arduino has made since it moved them to optiboot have optiboot (`-t nano`, 115200 baud); older ones,
and many clones, ATmegaBOOT (`-t nano-old-bootloader`, 57600 baud). Nothing on the board says which; to tell, flash
with `-t nano` first:

```
> chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano
```

When the bootloader does not answer at 115200 baud, `flash` says so (`did not answer as its bootloader should`) and
names `-t nano-old-bootloader` (AvrSerialFlasher.cs); the Nano then likely has the old bootloader, and
`-t nano-old-bootloader` uploads the same `.hex` at 57600 baud. A Nano that the Arduino IDE uploads to only with
"Processor: ATmega328P (Old Bootloader)" has it too. The program is the same either way: the bootloader decides only
the upload's speed, and both leave it 30 KB. The console is the program's own, 115200 baud with either.

chipsim runs both bootloaders, the real ones from Arduino's AVR core, and `chipsharp flash` writes through them over a
TCP port: `chipsim atmega328p --boot ATmegaBOOT_168_atmega328.hex --serial-tcp 5702 --ms 13000`, then `chipsharp flash
NanoBlink.hex -t nano-old-bootloader --port socket://127.0.0.1:5702` ([avr-serial](../tools/avr-serial.md#in-chipsim-by-hand)).

## Examples for the Nano

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t nano` in their folders, or flashed with
`chipsharp flash ... -t nano` (`-t nano-old-bootloader` for the old bootloader); each has a README (what it does, its
wiring on the Nano's headers, the commands, the simulator's run) and a `diagram.json` for Wokwi, not tried in Wokwi yet.
The sizes are `chipsharp build -t nano`'s, of the Nano's 30 KB of flash and 2 KB of RAM.

| Example | What it does | Nano |
|---|---|---|
| `nano-blink` | Blinks the LED "L" (D13) with a delay loop | 1.2 KB, 17 bytes of RAM |
| `nano-timer-blink` | Blinks the LED "L" from the timer event (Timer1), while `Main` does nothing | 1.6 KB, 26 bytes of RAM |
| `nano-button` | A button between D2 and GND toggles the LED "L" through the pin event (INT0, falling edges), D2's pull-up on | 1.6 KB, 26 bytes of RAM |
| `nano-serial` | A count on the console (USART0, 115200 baud) every second, and what is typed into it sent straight back | 5.0 KB, 134 bytes of RAM |
| `nano-traffic-light` | The Uno's traffic light: one signal (A0, A1, A2) for two lanes, the turn's countdown on a 7-segment display (D3, D4, D7 to D11), a 16x2 LCD on I2C, a button on D2 that cuts a green short, the LED "L" blinking from the timer event; over the serial port exactly what the Pico's traffic lights print, line for line | 13.0 KB, 136 bytes of RAM |
| `nano-lcd-clock` | The date and the time on a 16x2 LCD, once a second, from a DS1307 read at start-up (`Clock.Start(Ds1307.Read())`) or a date it sets a halted one to; both on I2C (A4, A5), 5 V parts wired straight to the 5 V Nano | 23.7 KB, 96 bytes of RAM |
| `nano-servo` | A servo on D9 follows a potentiometer on A0 (`Pwm.PulseMicroseconds` of 1 to 2 ms at 50 Hz), each change of 5 degrees on the console | 10.1 KB, 98 bytes of RAM |
| `nano-analog` | The Nano's own: two potentiometers on A6 and A7, the analog inputs the Uno does not have, their readings and millivolts on the console each time one is turned; `-t uno` refuses it | 5.3 KB, 68 bytes of RAM |
| `nano-pwm-fade` | An LED on D9 fades up and down, a second each way (`Pwm.Output(9, 1000)`, then `Pwm.PulseMicroseconds` 20 us longer or shorter every 20 ms) | 6.9 KB, 48 bytes of RAM |
| `nano-storage` | Counts the start-ups in the EEPROM with `Settings.GetInt` and `SetInt` and says `boot 1`, `boot 2`, ... on the console; the Nano resets when the serial monitor opens, so each opening counts one | 14.8 KB, 578 bytes of RAM |

All but `nano-analog` are the Uno's examples (`examples/uno-*`), their C# the Uno's line for line but for the board's
name in the serial example's first line: a test compares them, and checks that each README's wiring table, its
circuit's wires and its program name the same pins. `nano-pwm-fade` and `nano-storage` have not been tried on a real
Nano yet. The tests build each as its README says, check the size it gives, and run it in
avr8js with its README's command (`node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\<Name>.hex ...`): the
pins and their times, the button, the console, the servo's pulses, the LCD's text, A6 and A7 set with `--adc A6=...`.
chipsim runs the same commands with the same lines: `chipsim atmega328p chipsharp-output\nano\<Name>.hex ...` ([The AVR
chips in chipsim](../hardware/simulator.md#the-avr-chips-in-chipsim)).
The circuits are wired directly (Wokwi needs no resistors); a real LED or segment needs a resistor of 220 ohm in series.

The owner's two-lane traffic light with an LCD as it is (`PicoTrafficLightLcd`, which the ESP32-C5, the ESP32 and the
ESP32-S3 run unchanged as their `-lcd-traffic-light`) has no Nano example, as it has no Uno one: its `List<Lane>`, its
classes and its iterator make objects, which need a heap, and the ATmega328P has none. `nano-traffic-light` is that
traffic light written with no heap, the Uno's.

## Limits on the Nano

- **No heap**: 2 KB of RAM, 512 bytes of it the stack's, as on the Uno: classes, strings that are kept, boxes,
  delegates and lambdas, collections, `throw` and `Console.ReadLine` are refused by `chipsharp check -t nano` and
  `build`, place by place (see [Limits on the Uno](uno.md#limits-on-the-uno)).
- **30 KB of flash**, 1.5 KB less than the Uno's 31.5, whichever bootloader the Nano has: a program too large is
  refused by the memory report, with both sizes.
- **A6 and A7 are analog inputs only**: `Adc` reads them; `Pin`, `Pin.Watch`, `Pwm` and `Bitstream` cannot use them.
- The rest is the Uno's: the same stack check and the same stack (2048 bytes less the RAM of the build's line, less 128: [how
  much stack a program has](uno.md#limits-on-the-uno)), `nint` of 16 bits, structs with no padding, PWM on five pins, one serial
  port (the console's, D0 and D1), one I2C bus and one SPI bus.
