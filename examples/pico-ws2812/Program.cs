// A strip of 8 WS2812B LEDs (a NeoPixel stick) on the Raspberry Pi Pico: a red dot runs along it over a dim blue, five
// steps a second.
//
// The strip's DIN is on GPIO 2, through ChipSharp.Components' Ws2812Pin: a pin the chip times itself, bit by bit, with
// one of its PIO state machines (ChipSharp.Hardware's Bitstream), at the WS2812B-V5's times (a 0 high 300 ns, a 1 high
// 625 ns, 1.25 us a bit; the RP2040 makes 288 and 624 of a 1248 ns bit). Any GPIO would do: no SPI bus is used.
//
// Wiring: the strip's DIN to GPIO 2 (a 330 ohm resistor in series is kind to the first LED), its GND to the Pico's GND,
// its 5V to VBUS (pin 40: the USB's 5 V). Eight LEDs at the brightness below draw some 10 to 60 mA; at full white each
// LED draws up to 60 mA, too much for a board's USB beyond a few. A strip at 5 V wants a high of 3.5 V on DIN by the
// earlier WS2812B datasheet; the Pico's 3.3 V usually works, and a level shifter (a 74AHCT125) makes it sure.
//
// Not yet tried on a real board: it has run in the rp2040js simulator, whose WS2812 device decodes the pin's pulses
// (README.md). Build it with ChipSharp for the target "pico" (ChipSharp.Components.dll is next to the program's .dll):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\PicoWs2812.dll -t pico     # chipsharp-output\pico\PicoWs2812.uf2
//     chipsharp flash bin\Release\net10.0\PicoWs2812.dll -t pico     # BOOTSEL held while plugging in
//
// (Run on .NET, Show throws: the bit stream is the chip's.)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int DataPin = 2;  // the strip's DIN
const int Leds = 8;

Span<byte> colours = stackalloc byte[Leds * Ws2812Pin.BytesPerLed];
var strip = new Ws2812Pin(DataPin, colours);
strip.Brightness = 64;  // a quarter: red 255 shows as 64, the background's blue 40 as 10

for (var at = 0; ; at = (at + 1) % Leds)
{
    strip.Fill(0, 0, 40);
    strip.Set(at, 255, 0, 0);
    strip.Show();
    Timing.DelayMilliseconds(200);
}
