// The ESP32-S3 N16R8 board's own LED cycles colours: red, yellow, green, cyan, blue, magenta, half a second each.
//
// The board's LED is a WS2812 RGB LED on GPIO 48 (the DevKitC-1 v1.0's pin, which the USB-C N16R8 clones keep; on some
// of them it lights only once the pads marked RGB are bridged), which takes its colour as 24 timed pulses:
// ChipSharp.Components' Ws2812Pin makes them with one of the ESP32-S3's RMT TX channels (ChipSharp.Hardware's
// Bitstream), at the WS2812B-V5's times (a 0 high 300 ns, a 1 high 625 ns, 1.25 us a bit: whole ticks of the RMT's
// 40 MHz). Nothing to wire: the LED is on the board. If red and green come out the other way round (yellow and cyan
// stay), the LED takes its colours in another order: give Ws2812Order.Rgb as the third argument.
//
// Not yet tried on a real board: it has run in chipsim, whose RMT drives GPIO 48 and whose WS2812 decodes the pulses
// (README.md). This runs on the ESP32-S3, not on .NET: build it with ChipSharp for the target "esp32s3-n16r8" and flash
// it through either USB-C port (chipsharp flash runs esptool):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8
//     chipsharp flash bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8
//
// Simulate:  chipsim esp32s3 chipsharp-output\esp32s3-n16r8\Esp32s3N16r8RgbLed.rom.bin --ms 3200 --pin GPIO48=ws2812
//
// (Run on .NET, Show throws: the bit stream is the chip's.)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int LedPin = 48;  // the board's WS2812, its DIN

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
