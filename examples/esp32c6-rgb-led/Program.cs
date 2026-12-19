// The ESP32-C6 SuperMini's own RGB LED cycles colours: red, yellow, green, cyan, blue and magenta, half a second each.
//
// The board's RGB LED is a WS2812 on GPIO 8 (the board file's "RGB_LED"; arduino-esp32's variant for the board:
// PIN_RGB_LED 8), which takes its colour as 24 timed pulses that a plain pin cannot make: ChipSharp.Components'
// Ws2812Pin makes them with one of the ESP32-C6's two RMT TX channels (ChipSharp.Hardware's Bitstream), at the
// WS2812B-V5's times (a 0 high 300 ns, a 1 high 625 ns, 1.25 us a bit: 12, 25 and 50 ticks of the RMT's 40 MHz).
// Nothing to wire: the LED is on the board. If red and green come out the other way round (yellow and cyan stay), the
// LED takes its colours in another order: give Ws2812Order.Rgb as the third argument.
//
// A chain of your own works the same: for a 16-LED ring, its DIN on GPIO 2, change LedPin to 2 and LedCount to 16, and
// the six colours go round the ring (README.md has the wiring).
//
// Not yet tried on a real board: it has run in chipsim, whose RMT drives GPIO 8 and whose WS2812 decodes the pulses
// (README.md). This runs on the ESP32-C6, not on .NET: build it with ChipSharp for the target "esp32c6-supermini" and
// flash it through the board's USB-C port (chipsharp flash runs esptool):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Esp32c6RgbLed.dll -t esp32c6-supermini
//     chipsharp flash bin\Release\net10.0\Esp32c6RgbLed.dll -t esp32c6-supermini
//
// Simulate:  chipsim esp32c6 chipsharp-output\esp32c6-supermini\Esp32c6RgbLed.rom.bin --ms 3200 --pin GPIO8=ws2812
//
// (Run on .NET, Show throws: the bit stream is the chip's.)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int LedPin = 8;    // the board's WS2812, its DIN
const int LedCount = 1;  // the board's one LED; 16 for a 16-LED ring

Span<byte> colours = stackalloc byte[LedCount * Ws2812Pin.BytesPerLed];
var leds = new Ws2812Pin(LedPin, colours);
leds.Brightness = 32;    // an eighth: the LED is bright a hand's breadth from the eye

for (var step = 0; ; step = (step + 1) % 6)
{
    for (var led = 0; led < leds.Count; led++)
    {
        // red, yellow, green, cyan, blue, magenta: each channel on for three colours of the six; on a chain, each LED
        // one colour on from the one before
        var colour = (step + led) % 6;
        var red = colour <= 1 || colour == 5 ? 255 : 0;
        var green = colour >= 1 && colour <= 3 ? 255 : 0;
        var blue = colour >= 3 ? 255 : 0;
        leds.Set(led, red, green, blue);
    }

    leds.Show();
    Timing.DelayMilliseconds(500);
}
