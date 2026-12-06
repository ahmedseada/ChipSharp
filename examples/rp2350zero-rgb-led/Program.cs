// The Waveshare RP2350-Zero's own LED cycles colours: red, yellow, green, cyan, blue, magenta, half a second each.
//
// The board's only LED is a WS2812 RGB LED on GPIO 16 (pico-sdk's PICO_DEFAULT_WS2812_PIN), which takes its colour as 24
// timed pulses: ChipSharp.Components' Ws2812Pin makes them with one of the RP2350's PIO state machines
// (ChipSharp.Hardware's Bitstream), at the WS2812B-V5's times (a 0 high 300 ns, a 1 high 625 ns, 1.25 us a bit; the
// RP2350 makes 320 and 640 of a 1280 ns bit). Nothing to wire: the LED is on the board. If red and green come out the
// other way round (yellow and cyan stay), the LED takes its colours in another order: give Ws2812Order.Rgb as the
// third argument.
//
// Not yet tried on a real board: it has run in rp2350js, whose PIO drives GPIO 16 and whose WS2812 device decodes the
// pulses (README.md). This runs on the RP2350, not on .NET: build it with ChipSharp for the target "rp2350-zero", hold
// BOOT while plugging the board in, and copy the .uf2 to the drive RP2350 (chipsharp flash does that):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroRgbLed.dll -t rp2350-zero   # chipsharp-output\rp2350-zero\Rp2350ZeroRgbLed.uf2
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroRgbLed.dll -t rp2350-zero   # builds it, then copies it to the drive
//
// (Run on .NET, Show throws: the bit stream is the chip's.)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int LedPin = 16;  // the board's WS2812, its DIN

Span<byte> colour = stackalloc byte[Ws2812Pin.BytesPerLed];
var led = new Ws2812Pin(LedPin, colour);
led.Brightness = 32;    // an eighth: the LED is bright a hand's breadth from the eye

for (var step = 0; ; step = (step + 1) % 6)
{
    // red, yellow, green, cyan, blue, magenta: each channel on for three steps of the six
    var red = step <= 1 || step == 5 ? 255 : 0;
    var green = step >= 1 && step <= 3 ? 255 : 0;
    var blue = step >= 3 ? 255 : 0;
    led.Set(0, red, green, blue);
    led.Show();
    Timing.DelayMilliseconds(500);
}
