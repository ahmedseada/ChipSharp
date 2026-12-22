// A colour TFT on three wires (chip select, clock, data) with a Raspberry Pi Pico: a knob's position as a bar and a number.
// Not yet tried on a real panel.
//
// The display's board must be set to its 3-wire interface, which has no DC pin: README.md says which boards can, and how.
// Everything is drawn straight on the panel: no picture in RAM, no heap. Build it with ChipSharp for the target "pico", as
// README.md says.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Knob = 26;                             // a potentiometer between 3V3 and GND, its middle pin here
const int Highest = 4095;                        // what Adc.Read gives at 3.3 V: 12 bits
const int Left = 20;                             // the bar's place on the screen
const int Top = 150;
const int Thick = 40;

Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
var tft = new Tft3Wire(bus: 0, cs: 17, reset: 21, panel: TftPanel.Ili9341, rotation: 1);      // 320 across, 240 down
tft.Open();
tft.Fill(Color.Black);
tft.Write(Left, 20, "The knob", Color.SkyBlue, Color.Black, scale: 3);

var full = tft.Width - 2 * Left;
tft.Rect(Left - 2, Top - 2, full + 4, Thick + 4, Color.Gray);
tft.Rect(Left, Top, full, Thick, Color.Black);

Adc.Input(Knob);
var shown = 0;                                   // the pixels of the bar that are lit
var last = -1;
while (true)
{
    // sixteen readings together are steadier than one
    var sum = 0;
    for (var i = 0; i < 16; i++)
    {
        sum += Adc.Read(Knob);
    }

    var percent = sum / 16 * 100 / Highest;
    if (percent != last)
    {
        last = percent;

        // only the part of the bar that changes is drawn
        var wanted = full * percent / 100;
        if (wanted > shown)
        {
            tft.Rect(Left + shown, Top, wanted - shown, Thick, Color.Orange);
        }
        else
        {
            tft.Rect(Left + wanted, Top, shown - wanted, Thick, Color.Black);
        }

        shown = wanted;

        // three places, so that a shorter number leaves nothing of a longer one
        var x = Left;
        for (var place = 100; place > 0; place /= 10)
        {
            var digit = percent / place % 10;
            if (percent >= place || place == 1)
            {
                tft.Write(x, 80, digit, Color.White, Color.Black, scale: 6);
            }
            else
            {
                tft.Write(x, 80, " ", Color.White, Color.Black, scale: 6);
            }

            x += 36;
        }

        tft.Write(x, 80, "%", Color.White, Color.Black, scale: 6);
    }

    Timing.DelayMilliseconds(50);
}
