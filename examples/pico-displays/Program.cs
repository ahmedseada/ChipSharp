// Three small displays on the Raspberry Pi Pico, on one SPI bus: the Nokia 5110's LCD (84x48) says how long the program has
// run and how warm the chip is, a round colour TFT (240x240, GC9A01) shows the seconds as a clock's hand, and a 2.13-inch
// e-paper panel (250x122, SSD1680) keeps the temperature of the last ten minutes, also without power. Not yet tried on a
// real board.
//
// Each display has pins of its own beside the bus's two: README.md has the wiring. With only one or two of them, leave the
// others' lines out; an e-paper that is not there is found missing, and the program goes on without it. Build it with
// ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Minutes = 10;                     // between two pictures on the e-paper: each one flashes for two seconds
const int Middle = 120;                     // the round display's middle, both ways

Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 4_000_000, mode: 0);   // the Nokia's LCD takes no more
var lcd = new Pcd8544(bus: 0, cs: 17, dc: 20, reset: 21);
var dial = new Gc9a01(bus: 0, cs: 13, dc: 14, reset: 15);
var paper = new Ssd1680(bus: 0, cs: 9, dc: 10, reset: 11, busy: 12, Ssd1680Panel.Size122x250, rotation: 1);

lcd.Open();
lcd.Line(0, "ChipSharp");
dial.Open();
Face(dial);

var refreshing = false;                     // the e-paper is at work on a picture
for (var seconds = 0; ; seconds++)
{
    var degrees = (int)(Adc.Temperature() + 0.5);                       // the chip's own sensor, to the nearest degree
    lcd.Line(2, "running");
    lcd.Write(8, 2, seconds);
    lcd.Line(4, "chip");
    lcd.Write(8, 4, degrees);
    lcd.Write(11, 4, "C");

    Hand(dial, (seconds + 59) % 60, Color.Black);                       // the last one wiped out
    Hand(dial, seconds % 60, Color.Orange);

    if (refreshing && !paper.IsBusy)
    {
        paper.Sleep();                                                  // the picture stays
        refreshing = false;
    }

    if (seconds % (Minutes * 60) == 0)
    {
        refreshing = paper.Open();                                      // false: no panel there
        if (refreshing)
        {
            Picture(paper, degrees, seconds / 60);
            paper.Start();                                              // two seconds of flashing: the loop goes on
        }
    }

    Timing.DelayMilliseconds(1000);
}

// The e-paper's picture, drawn once for every 8 rows of it in a buffer of 250 bytes: it would fit whole in the Pico's RAM,
// and like this in an Uno's too.
static void Picture(Ssd1680 paper, int degrees, int minute)
{
    Span<byte> band = stackalloc byte[250];
    for (var top = paper.FirstBand; top < paper.Height; top += 8)
    {
        Frame.Clear(band);
        Frame.Rect(band, paper.Width, 0, -top, paper.Width, paper.Height, fill: false, on: true);
        Frame.Text(band, paper.Width, 12, 12 - top, "The chip's temperature");
        Digits(band, paper.Width, 40, 40 - top, degrees);
        Frame.Text(band, paper.Width, 150, 60 - top, "degrees C");
        Frame.Text(band, paper.Width, 12, 104 - top, "after minute");
        Digit(band, paper.Width, 90, 104 - top, minute / 100 % 10, size: 1);
        Digit(band, paper.Width, 96, 104 - top, minute / 10 % 10, size: 1);
        Digit(band, paper.Width, 102, 104 - top, minute % 10, size: 1);
        paper.Write(top, band);
    }
}

// A number of two digits, six times as large as Frame's text.
static void Digits(Span<byte> picture, int width, int x, int y, int number)
{
    Digit(picture, width, x, y, number / 10 % 10, size: 6);
    Digit(picture, width, x + 6 * Font5x7.Advance, y, number % 10, size: 6);
}

static void Digit(Span<byte> picture, int width, int x, int y, int digit, int size)
{
    for (var column = 0; column < Font5x7.Advance; column++)
    {
        var dots = Font5x7.Column((char)('0' + digit), column);
        for (var row = 0; row < Font5x7.Height; row++)
        {
            if (Bits.IsSet(dots, row))
            {
                Frame.Rect(picture, width, x + column * size, y + row * size, size, size, fill: true, on: true);
            }
        }
    }
}

// The round display's face: a mark for each five seconds.
static void Face(Gc9a01 dial)
{
    dial.Fill(Color.Black);
    for (var mark = 0; mark < 60; mark += 5)
    {
        dial.Rect(Middle + Across(mark, 112) - 2, Middle - Across(mark + 15, 112) - 2, 5, 5, Color.SkyBlue);
    }
}

// The hand of second 0 to 59, 0 straight up.
static void Hand(Gc9a01 dial, int second, Rgb color) =>
    dial.Line(Middle, Middle, Middle + Across(second, 95), Middle - Across(second + 15, 95), color);

// How far right of the middle a hand of a length ends at a second: its sine, from a quarter of the circle.
static int Across(int second, int length)
{
    second %= 60;
    var half = second % 30;
    var size = Sines[half <= 15 ? half : 30 - half] * length / 120;
    return second < 30 ? size : -size;
}

partial class Program
{
    // the sine of 0, 6, 12 ... 90 degrees, times 120
    private static ReadOnlySpan<byte> Sines => [0, 13, 25, 37, 49, 60, 71, 80, 89, 97, 104, 110, 114, 117, 119, 120];
}
