// Painting with a finger or a pen on a TFT module with a touch screen (an ILI9341 of 320x240 with an XPT2046), on the
// Raspberry Pi Pico. It first asks for a press on each of three marks, works out from them where the screen's edges are in
// what the touch controller measures, and prints that; then it paints where the screen is pressed, a bigger dot the
// harder the press. The bar at the top picks a colour, and its last field clears the picture. Not yet tried on a real
// board.
//
//   map: left 285, right 3715, top 3932, bottom 78, swapped False
//
// Write those numbers in the program (below, "kept") and it does not ask again. The display is on SPI0 and the touch
// controller on SPI1, as each needs a clock of its own: README.md has the wiring. Build it with ChipSharp for the target
// "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Width = 320;
const int Height = 240;
const int Margin = 20;                      // the marks, this far in from the corners
const int Bar = 24;                         // the height of the bar of colours
const int Fields = 6;                       // five colours, and "clear"

Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
var tft = new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.Ili9341, rotation: 1);
tft.Open();
Spi.Open(1, sck: 10, tx: 11, rx: 12, frequency: 2_000_000, mode: 0);
var screen = new Xpt2046(bus: 1, cs: 13, irq: 14);
screen.Open();

var map = Calibrate(tft, screen);
// your own screen's numbers, once you have them, in place of the line above:
// var map = new TouchCalibration(left: 285, right: 3715, top: 3932, bottom: 78, Width, Height, swapped: false);
Console.WriteLine($"map: left {map.Left}, right {map.Right}, top {map.Top}, bottom {map.Bottom}, swapped {map.Swapped}");

Page(tft);
var color = ColorOf(0);
while (true)
{
    if (!screen.Read(out var touch))
    {
        continue;
    }

    var x = map.X(touch);
    var y = map.Y(touch);
    if (y >= Bar + 4)
    {
        var size = 2 + touch.Pressure / 1024;                   // 2 to 5 pixels
        tft.Rect(x - size / 2, y - size / 2, size, size, color);
        continue;
    }

    var field = x * Fields / Width;
    if (y < Bar && field < Fields - 1)
    {
        color = ColorOf(field);
    }
    else if (y < Bar)
    {
        Page(tft);
        Released(screen);
    }
}

// Three marks, one after another, each waiting for a press and its end.
static TouchCalibration Calibrate(Tft tft, Xpt2046 screen)
{
    tft.Fill(Color.Black);
    tft.Write(70, 110, "press each mark", Color.White, Color.Black, scale: 2);
    var topLeft = Mark(tft, screen, Margin, Margin);
    var topRight = Mark(tft, screen, Width - 1 - Margin, Margin);
    var bottomRight = Mark(tft, screen, Width - 1 - Margin, Height - 1 - Margin);
    return TouchCalibration.FromTaps(topLeft, topRight, bottomRight, Width, Height, Margin);
}

static TouchPoint Mark(Tft tft, Xpt2046 screen, int x, int y)
{
    Cross(tft, x, y, Color.Yellow);
    TouchPoint touch;
    while (!screen.Read(out touch))
    {
    }

    Timing.DelayMilliseconds(50);                               // the finger settles: the place it holds counts
    if (screen.Read(out var held))
    {
        touch = held;
    }

    Cross(tft, x, y, Color.Gray);
    Released(screen);
    return touch;
}

static void Cross(Tft tft, int x, int y, Rgb color)
{
    tft.Rect(x - 8, y, 17, 1, color);
    tft.Rect(x, y - 8, 1, 17, color);
}

// Until the screen has not been pressed for a while.
static void Released(Xpt2046 screen)
{
    for (var quiet = 0; quiet < 10; quiet = screen.IsTouched ? 0 : quiet + 1)
    {
        Timing.DelayMilliseconds(10);
    }
}

// The bar of colours over an empty picture.
static void Page(Tft tft)
{
    tft.Fill(Color.Black);
    for (var field = 0; field < Fields - 1; field++)
    {
        tft.Rect(field * Width / Fields, 0, Width / Fields - 2, Bar, ColorOf(field));
    }

    tft.Write(Width - 44, 8, "clear", Color.White, Color.Black);
}

static Rgb ColorOf(int field) => field switch
{
    0 => Color.White,
    1 => Color.Red,
    2 => Color.Green,
    3 => Color.Cyan,
    _ => Color.Gold,
};
