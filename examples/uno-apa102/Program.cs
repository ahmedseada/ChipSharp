// A rainbow that turns round a strip of 16 APA102 (or SK9822) LEDs on an Arduino Uno's SPI bus, dimmed with the LEDs'
// own brightness; a press of the button on D2 freezes it in white and back. No heap, which the Uno has none of: the
// strip's 64 bytes are on the stack. Unlike a WS2812, an APA102 has a clock wire, so the Uno's SPI bus drives it at
// 4 MHz with no timing of its own. It is examples/pico-apa102 on the Uno.
//
// The serial port (USART0: D1 sends, 115200 baud) prints each press.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Leds = 16;
const int Button = 2;

Pin.Input(Button, Pull.Up);                        // to GND: high until pressed
Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: Apa102.Frequency, mode: Apa102.Mode);   // CI on D13, DI on D11
Span<byte> frames = stackalloc byte[Leds * Apa102.BytesPerLed];
var strip = new Apa102(bus: 0, frames);
strip.Current = 4;                                 // of 31: bright enough indoors

var white = false;
var held = !Pin.Read(Button);                      // held at power-up is no press
for (var turn = 0; ; turn = (turn + 6) % 360)
{
    var down = !Pin.Read(Button);
    if (down && !held)
    {
        white = !white;
        Console.WriteLine(white ? "white" : "rainbow");
    }

    held = down;
    if (white)
    {
        strip.Fill(Color.White);
    }
    else
    {
        for (var i = 0; i < Leds; i++)
        {
            strip.Set(i, new Hsv(hue: turn + i * 360 / Leds));
        }
    }

    strip.Show();
    Timing.DelayMilliseconds(50);
}
