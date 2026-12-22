// A rainbow that turns round a strip of 30 APA102 (or SK9822) LEDs on the Raspberry Pi Pico's SPI0, dimmed with the
// LEDs' own brightness; a press of the button on GPIO 15 freezes it in white and back. No heap.
//
// The console (UART0, GPIO 0, 115200 baud) prints each press.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Leds = 30;
const int Button = 15;

Pin.Input(Button, Pull.Up);                        // to GND: high until pressed
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: Apa102.Frequency, mode: Apa102.Mode);   // CI on GP18, DI on GP19
Span<byte> frames = stackalloc byte[Leds * Apa102.BytesPerLed];
var strip = new Apa102(bus: 0, frames);
strip.Current = 4;                                 // of 31: bright enough indoors, and a strip of 30 draws little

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
