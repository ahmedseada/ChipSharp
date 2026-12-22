# nano-traffic-light

A traffic light with a 16x2 character LCD on I2C that shows the lane and the time left:

```
+----------------+
|Road 1   turn 8s|      the lane, and the seconds left in its whole turn
|green         4s|      the step, and its seconds left ("switching" in the pause before the next lane)
+----------------+
```

Two lanes take turns. In each turn the active lane goes green (4 s), yellow (1 s), red (2 s), then waits 1 s more before the other lane's turn; one set of three lights shows the active lane's light, and the LCD and the console say which lane that is. A 7-segment display counts the whole turn down (8 7 6 5 4 3 2 1). A press of the button ends the current green at once: the lane goes to yellow, and the turn goes on with what is left of it. The LED "L" (D13) blinks once a second from the timer event, whatever the main loop is doing. Over the console (USART0, 115200 baud) it prints exactly what the Pico's traffic lights print, line for line:

```
road : 1
    green 4
    green 3
lane : 1 interrupted, move to lane 2
    yellow 1
```

It is `examples/uno-traffic-light`'s program, line for line: the owner's two-lane traffic light with an LCD rewritten for a board with no heap (record structs in static tables, a struct of three pins, static classes, a method for the event, literals and numbers on the LCD).

That traffic light as it is (`PicoTrafficLightLcd`, which the ESP32-C5, the ESP32 and the ESP32-S3 run unchanged as their `-lcd-traffic-light`) has no Nano example: its `List<Lane>`, its classes and its iterator make objects, which need a heap, and the Nano's ATmega328P, with 2 KB of RAM, has none. The Uno has no such example for the same reason.

## Wiring

| Nano | To |
|---|---|
| `D3`, `D4`, `D7`, `D8`, `D9`, `D11`, `D10` | a common-cathode 7-segment display's segments A, B, C, D, E, F, G, each through a 220 ohm resistor |
| `A0`, `A1`, `A2` | the red, yellow and green LEDs' anodes, each through a 220 ohm resistor |
| `D2` | one side of the push button (`Pull.Up` turns D2's pull-up on: no resistor) |
| `A4` (SDA), `A5` (SCL) | the LCD's I2C backpack (address 39): its SDA and SCL |
| `5V` | the backpack's VCC |
| `GND` | the display's common pin (COM), the LEDs' cathodes, the button's other side, the backpack's GND |

D0 and D1 are the serial port's, D13 the LED "L"'s; D5, D6, D12 and A3 are free, and A6 and A7, which are analog inputs only. Without an LCD, `Lcd.Open` returns false and the traffic light runs without it.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoTrafficLight.dll -t nano
chipsharp flash bin\Release\net10.0\NanoTrafficLight.dll -t nano
```

It takes **13.0 KB** of the Nano's 30 KB of flash and **136 bytes** of its 2 KB of RAM (`build` says `flash 13.0 KB of 30 KB (43.4%), RAM 136 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoTrafficLight.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoTrafficLight.dll -t nano-old-bootloader
```

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s (during lane 1's green), with a simulated LCD at address 39:

```
chipsim atmega328p chipsharp-output\nano\NanoTrafficLight.hex --ms 16000 --input D2=low@2500ms --input D2=high@2700ms --i2c 0:39=lcd1602
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoTrafficLight.hex --ms 16000 --input D2=low@2500ms --input D2=high@2700ms --i2c 0:39=lcd1602
```

It prints the console's lines (`road : 1`, `    green 4`, ..., `lane : 1 interrupted, move to lane 2` at 2.5 s), the LCD's rows each second (`|Road 1   turn 8s|`, `|green         4s|`), and every pin change: the lights on A0 to A2, the display's segments, D13 every 500 ms.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the 7-segment display above the Nano, E and D straight down onto D9 and D8; the button beside it, between D2 and the GND beside it, the display's common pin on the button's GND side; the three LEDs below on the left, their cathodes chained and on GND.1 by a wire round the LCD; the LCD in I2C mode on the right. A4 and A5 come in the other order from the LCD's SDA and SCL, so those two wires cross. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the parts' pin names (`nano:3`, `turn:A`, `btn:1.l`, `lcd:SDA`) alone, so a wire may need nudging. Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoTrafficLight.hex`.
