// A ring of 16 WS2812B LEDs on an Arduino Uno: a dot runs round it over a dim blue, a lap a second, red, then green,
// then white, and again.
//
// The ring's DIN is on D6, through ChipSharp.Components' Ws2812Pin: a pin the chip times itself, bit by bit
// (ChipSharp.Hardware's Bitstream). The Uno has no peripheral for that, so its runtime sends the bits with a loop counted
// in the clock's cycles, interrupts off, at the WS2812B-V5's times (a 0 high 300 ns, a 1 high 625 ns, 1.25 us a bit; at
// 16 MHz, 313 and 625 ns of a 1250 ns bit). Any pin would do: no SPI bus is used.
//
// Wiring: the ring's DIN (or DI, IN) to D6 through a 330 ohm resistor, its 5V (or VCC) to the Uno's 5V, its GND to GND.
// At the brightness below the ring draws some 10 to 25 mA; at full white each LED draws up to 60 mA, 1 A for the ring,
// more than a USB port gives: power a brighter ring from its own 5 V, its GND to the Uno's GND too.
//
// Not yet tried on a real board: it has run in the avr8js simulator, whose WS2812 device decodes the pin's pulses
// (README.md). Build it with ChipSharp for the target "uno" (ChipSharp.Components.dll is next to the program's .dll):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\UnoWs2812Ring.dll -t uno     # chipsharp-output\uno\UnoWs2812Ring.hex
//     chipsharp flash bin\Release\net10.0\UnoWs2812Ring.dll -t uno     # builds it, then writes it through the Uno's port
//
// (Run on .NET, Show throws: the bit stream is the chip's.)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int DataPin = 6;  // D6: the ring's DIN
const int Leds = 16;

Span<byte> colours = stackalloc byte[Leds * Ws2812Pin.BytesPerLed];
var ring = new Ws2812Pin(DataPin, colours);
ring.Brightness = 32;   // an eighth: the dot's 255 shows as 32, the background's blue 40 as 5

var lap = 0;
for (var at = 0; ; at++)
{
    if (at == Leds)
    {
        at = 0;
        lap = (lap + 1) % 3;                           // red, green, white
    }

    ring.Fill(0, 0, 40);
    ring.Set(at, lap != 1 ? 255 : 0, lap != 0 ? 255 : 0, lap == 2 ? 255 : 0);
    ring.Show();
    Timing.DelayMilliseconds(1000 / Leds);             // 62 ms a step: a lap a second
}
