# uno-traffic-light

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

It is the owner's two-lane traffic light with an LCD (`PicoTrafficLightLcd`) rewritten for a board with no heap: record structs in static tables, a struct of three pins, static classes, a method for the event, literals and numbers on the LCD. That traffic light as it is makes objects (its `List<Lane>`, its classes and its iterator), which need a heap, and the Uno's 2 KB of RAM has none.

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

| Uno | To |
|---|---|
| `D3`, `D4`, `D7`, `D8`, `D9`, `D11`, `D10` | a common-cathode 7-segment display's segments A, B, C, D, E, F, G, each through a 220 ohm resistor |
| `A0`, `A1`, `A2` | the red, yellow and green LEDs' anodes, each through a 220 ohm resistor |
| `D2` | one side of the push button (`Pull.Up` turns D2's pull-up on: no resistor) |
| `A4` (SDA), `A5` (SCL) | the LCD's I2C backpack (address 39): its SDA and SCL |
| `5V` | the backpack's VCC |
| `GND` | the display's common pin (COM), the LEDs' cathodes, the button's other side, the backpack's GND |

D0 and D1 are the serial port's, D13 the LED "L"'s; D5, D6, D12 and A3 are free. Without an LCD, `Lcd.Open` returns false and the traffic light runs without it.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoTrafficLight.dll -t uno
chipsharp flash bin\Release\net10.0\UnoTrafficLight.dll -t uno
```

It takes **13.0 KB** of the Uno's 31.5 KB of flash and **136 bytes** of its 2 KB of RAM (`build` says `flash 13.0 KB of 31.5 KB (41.4%), RAM 136 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoTrafficLight.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead.

## On the board

The lights run lane 1's turn, then lane 2's, the display counting each turn down from 8 and the LCD naming the lane and the step; the LED "L" blinks once a second. A press of the button during a green cuts it short: the light goes to yellow at once. The serial monitor, at 115200 baud, shows the lines above.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 2.5 s (during lane 1's green), with a simulated LCD at address 39:

```
chipsim atmega328p chipsharp-output\uno\UnoTrafficLight.hex --ms 16000 --input D2=low@2500ms --input D2=high@2700ms --i2c 0:39=lcd1602
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoTrafficLight.hex --ms 16000 --input D2=low@2500ms --input D2=high@2700ms --i2c 0:39=lcd1602
```

It prints the console's lines (`road : 1`, `    green 4`, ..., `lane : 1 interrupted, move to lane 2` at 2.5 s), the LCD's rows each second (`|Road 1   turn 8s|`, `|green         4s|`), and every pin change: the lights on A0 to A2, the display's segments, D13 every 500 ms.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors): the 7-segment display and the button above the Uno, the display's common pin on the GND beside D13 and on the button's other side; the three LEDs below, their cathodes chained and on GND; the LCD in I2C mode at the bottom. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoTrafficLight.hex`.
