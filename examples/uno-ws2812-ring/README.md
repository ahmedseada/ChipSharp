# uno-ws2812-ring

A ring of 16 WS2812B LEDs on the Arduino Uno's D6: a dot runs round it over a dim blue, a lap a second, red, then
green, then white, and again. `Ws2812Pin` (ChipSharp.Components) sends the LEDs' bits on a pin the chip times itself
(`Bitstream` in ChipSharp.Hardware); the Uno has no peripheral for that, so its runtime sends them with a loop counted
in the clock's cycles, interrupts off, at the WS2812B-V5's times: a 0 high 313 ns and a 1 high 625 ns of a 1250 ns bit
at 16 MHz, inside the datasheet's table. Any pin would do: no SPI bus is used (the Uno's SPI clock, 2 MHz, misses the
WS2812's times: `Ws2812` over SPI is no way on the Uno).

**Not yet tried on a real board**: it has run in the simulators only, chipsim and avr8js (below).

## Wiring

| Uno | The ring |
|---|---|
| `D6` | DIN (or DI, IN), through a 330 ohm resistor, which is kind to the first LED |
| `5V` | 5V (or VCC, PWR) |
| `GND` | GND |

The Uno's 5 V logic is what a ring at 5 V wants on DIN (0.7 × VDD, 3.5 V, by the earlier WS2812B datasheet): no level
shifter. At the brightness the program sets (an eighth) the ring draws some 10 to 25 mA; at full white each LED draws up
to 60 mA, 1 A for the ring, more than a USB port gives: power a brighter ring from its own 5 V supply, its GND to the
Uno's GND too, and put a 470 to 1000 µF capacitor across the ring's 5V and GND. If red and green come out the other way
round, give the ring's order as the third argument of `new Ws2812Pin(...)` (`Ws2812Order.Rgb`); an older ring that
shows wrong colours may want `Ws2812Timing.Classic` as the fourth.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoWs2812Ring.dll -t uno
chipsharp flash bin\Release\net10.0\UnoWs2812Ring.dll -t uno
```

It takes **5.6 KB** of the Uno's 31.5 KB of flash and **78 bytes** of its 2 KB of RAM (`build` says `flash 5.6 KB of
31.5 KB (17.7%), RAM 78 bytes of 2 KB (stack 512 bytes reserved)`): the colours' 48 bytes are on the stack, and 60 bytes
of RAM are the bit streams' table (each pin's loop and reset). `flash` uploads `UnoWs2812Ring.hex` through the Uno's USB
port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as docs/targets/uno.md says. The same program builds for `-t nano`
(5.6 KB), and for a Pro Micro (`-t promicro`, 7.9 KB) as it is.

## In the simulator

ChipSharp's simulator runs it (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), and so
does avr8js (tools/avr-sim: `npm ci` there once), every instruction's cycles counted; the simulators' WS2812 chain
(`--pin D6=ws2812`) watches D6's edges at the cycle they come and decodes them back into the LEDs' colours, holding each
bit to the WS2812B-V5's and the SK6812's tables:

```
chipsim atmega328p chipsharp-output\uno\UnoWs2812Ring.hex --ms 1100 --pin D6=ws2812
```

Or in avr8js, which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoWs2812Ring.hex --ms 1100 --pin D6=ws2812
```

Both print:

```
[     1.268 ms] WS2812 D6 bits: 0 is 313/938 ns, 1 is 625/625 ns
[     1.268 ms] WS2812 D6 200000 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005
[    64.336 ms] WS2812 D6 000005 200000 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005
...
[  1010.359 ms] WS2812 D6 002000 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005 000005
```

Each LED's colour as red, green and blue, two hex digits each as the simulator prints them: the dot's 255 at an eighth is 32 (`20`), the background's blue 40 is 5;
green from the second lap, a step every 63 ms (the 62 ms delay, the 480 us of bits, the 300 us reset). Every bit is a 0
high 313 ns or a 1 high 625 ns of 1250, inside the tables (the chain says so when one is not); `UnoExampleTests` checks
it.

## Wokwi

`diagram.json` is the circuit for Wokwi: a `wokwi-led-ring` of 16 LEDs to the right of the Uno, its DIN on D6, its VCC
on 5V and its GND on GND, wired directly (Wokwi needs no resistor). It has **not been tried in Wokwi** (Wokwi needs an
account, which these examples were written without): it was written from the parts' pin names (`uno:6`, `ring:DIN`,
`ring:VCC`, `ring:GND`) and wokwi-elements' sizes alone, so a wire may need nudging. Start an Arduino Uno project,
replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...",
and choose `UnoWs2812Ring.hex`.

The interpreter does not run this example: the bit stream is the native code's alone.
