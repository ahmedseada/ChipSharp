# uno-ws2812-ring

A ring of 16 WS2812B LEDs on the Arduino Uno's D6: a dot runs round it over a dim blue, a lap a second, red, then
green, then white, and again. `Ws2812Pin` (ChipSharp.Components) sends the LEDs' bits on a pin the chip times itself
(`Bitstream` in ChipSharp.Hardware); the Uno has no peripheral for that, so its runtime sends them with a loop counted
in the clock's cycles, interrupts off, at the WS2812B-V5's times: a 0 high 313 ns and a 1 high 625 ns of a 1250 ns bit
at 16 MHz, inside the datasheet's table. Any pin would do: no SPI bus is used (the Uno's SPI clock, 2 MHz, misses the
WS2812's times: `Ws2812` over SPI is no way on the Uno).

**Not yet tried on a real board**: it has been built and checked on the PC only.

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
port with avrdude, to optiboot at 115200 baud, as `examples/uno-blink` says. The same program builds for `-t nano`
(5.6 KB), and for a Pro Micro (`-t promicro`, 7.9 KB) as it is.

## Wokwi

`diagram.json` is the circuit for Wokwi: a `wokwi-led-ring` of 16 LEDs to the right of the Uno, its DIN on D6, its VCC
on 5V and its GND on GND, wired directly (Wokwi needs no resistor). It has **not been tried in Wokwi** (Wokwi needs an
account, which these examples were written without): it was written from the parts' pin names (`uno:6`, `ring:DIN`,
`ring:VCC`, `ring:GND`) and wokwi-elements' sizes alone, so a wire may need nudging. Start an Arduino Uno project,
replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...",
and choose `UnoWs2812Ring.hex`.

The interpreter does not run this example: the bit stream is the native code's alone.
