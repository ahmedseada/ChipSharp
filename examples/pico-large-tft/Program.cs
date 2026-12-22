// A 3.5- or 4.0-inch colour TFT of 480x320 pixels on the Raspberry Pi Pico as a small instrument: the chip's own temperature as
// large digits, the lowest and the highest so far, and a graph of the last seven minutes, a column each second. Not yet tried
// on a real board.
//
// The two chips of these modules have the same members here, so one word chooses between them, below. README.md says which
// module has which, and its wiring. Everything is drawn straight on the panel: no picture in RAM, no heap. Build it with
// ChipSharp for the target "pico", as README.md says.

using ChipSharp.Components;
using ChipSharp.Hardware;
using Display = ChipSharp.Components.St7796;     // or Ili9488: the red 3.5-inch modules

const int Left = 40;                             // the graph's place on the screen
const int Top = 110;
const int Columns = 420;
const int Rows = 180;
const int Coldest = 10;                          // degrees C at its bottom, and what a degree is high
const int RowsPerDegree = 6;

Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 15_000_000, mode: 0);
var tft = new Display(bus: 0, cs: 17, dc: 20, reset: 21, rotation: 1, options: TftOptions.None);
tft.Open();
tft.Fill(Color.Black);
tft.Write(Left, 10, "Chip temperature", Color.SkyBlue, Color.Black, scale: 2);
for (var degrees = Coldest; degrees <= Coldest + Rows / RowsPerDegree; degrees += 10)
{
    tft.Write(10, RowOf(degrees * 10) - 4, degrees, Color.Gray, Color.Black);
}

var lowest = int.MaxValue;                       // in tenths of a degree, as all here
var highest = int.MinValue;
for (var second = 0; ; second++)
{
    var tenths = (int)(Adc.Temperature() * 10);  // the chip's own sensor
    lowest = tenths < lowest ? tenths : lowest;
    highest = tenths > highest ? tenths : highest;
    Number(tft, Left, 40, tenths, scale: 7, Color.White);
    tft.Write(300, 40, "low", Color.SkyBlue, Color.Black, scale: 2);
    Number(tft, 360, 40, lowest, scale: 2, Color.SkyBlue);
    tft.Write(300, 70, "high", Color.Orange, Color.Black, scale: 2);
    Number(tft, 360, 70, highest, scale: 2, Color.Orange);

    // the column of this second, over what was there seven minutes ago, and a gap ahead of it
    var x = Left + second % Columns;
    var y = RowOf(tenths);
    tft.Rect(x, Top, 1, Rows, Color.Black);
    for (var degrees = Coldest + 10; degrees < Coldest + Rows / RowsPerDegree; degrees += 10)
    {
        tft.Pixel(x, RowOf(degrees * 10), Color.Gray);
    }

    tft.Rect(x, y, 1, Top + Rows - y, Color.Teal);
    tft.Rect(x, y - 1, 1, 3, Color.White);
    tft.Rect(x + 1, Top - 1, x + 8 < Left + Columns ? 8 : Left + Columns - x - 1, Rows + 1, Color.Black);
    Timing.DelayMilliseconds(1000);
}

// The row of the graph for a temperature, held to its top and bottom.
static int RowOf(int tenths)
{
    var up = (tenths - Coldest * 10) * RowsPerDegree / 10;
    return Top + Rows - 1 - (up < 0 ? 0 : up > Rows - 1 ? Rows - 1 : up);
}

// A temperature from 0.0 to 99.9 degrees in four places, which wipe out the ones before.
static void Number(Display tft, int x, int y, int tenths, int scale, Rgb color)
{
    tenths = tenths < 0 ? 0 : tenths > 999 ? 999 : tenths;
    var place = Font5x7.Advance * scale;
    tft.Write(x, y, tenths / 100, color, Color.Black, scale);
    tft.Write(x + place, y, tenths / 10 % 10, color, Color.Black, scale);
    tft.Write(x + 2 * place, y, ".", color, Color.Black, scale);
    tft.Write(x + 3 * place, y, tenths % 10, color, Color.Black, scale);
}
