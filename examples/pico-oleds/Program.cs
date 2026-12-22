// Two OLEDs on the Raspberry Pi Pico's I2C0, each for what it is good at:
//
//   - a 2.42-inch SSD1309 (128x64, monochrome, address 60: SA0 low) shows the seconds since the start and the chip's
//     temperature as text, and a bar that grows with the seconds, drawn with Frame;
//   - a 1.5-inch SSD1327 (128x128, 16 greys, address 61: SA0 high) shows the 16 greys as bars, text in three greys, and
//     a picture drawn as text, sent from a monochrome Frame in one grey.
//
// No heap: the pictures are buffers on the stack (1024 and 2048 bytes). The console (UART0, GPIO 0, 115200 baud) says
// which panels answered.

using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var mono = new Ssd1309(bus: 0, reset: 6);                       // RES on GP6
var grey = new Ssd1327(bus: 0, Ssd1306Address.Sa0High, reset: 7); // RES on GP7
Console.WriteLine(mono.Open() ? "SSD1309: ready" : "SSD1309: no answer");
Console.WriteLine(grey.Open() ? "SSD1327: ready" : "SSD1327: no answer");

// the greyscale panel, drawn once: a picture from a monochrome Frame in one grey, three lines of text in three greys,
// and the 16 greys as bars across the top, each filled on the panel itself, with no buffer
Span<byte> picture = stackalloc byte[Ssd1327.MonoFrameSize];
Frame.Rect(picture, Ssd1327.Width, 0, 16, 128, 88, fill: false, on: true);
Frame.Text(picture, Ssd1327.Width, 37, 36, "ChipSharp");
Frame.Picture(picture, Ssd1327.Width, 60, 60, Pictures.Smile);
grey.ShowFrame(picture, level: 6);
grey.Write(0, 13, "brightest", level: 15);
grey.Write(0, 14, "middle", level: 8);
grey.Write(0, 15, "faint", level: 2);
for (var level = 0; level <= Ssd1327.MaxLevel; level++)
{
    grey.Rect(level * 8, 0, 8, 12, level);                        // 8 pixels wide, 12 high
}

// the monochrome panel: text that changes every second, and a bar
Span<byte> frame = stackalloc byte[Ssd1309.Width * Ssd1309.Height / 8];
for (var seconds = 0; ; seconds++)
{
    var degrees = (int)(Adc.Temperature() + 0.5);                // the chip's own sensor, to the nearest degree
    Frame.Clear(frame);
    Frame.Text(frame, Ssd1309.Width, 0, 0, "SSD1309 128x64");
    Frame.Rect(frame, Ssd1309.Width, 0, 40, 128, 12, fill: false, on: true);
    Frame.Rect(frame, Ssd1309.Width, 2, 42, seconds % 60 * 124 / 59, 8, fill: true, on: true);
    mono.Show(frame);
    mono.Write(0, 2, "up");
    mono.Write(3, 2, seconds);
    mono.Write(0, 3, "chip");
    mono.Write(5, 3, degrees);
    Timing.DelayMilliseconds(1000);
}

// A smile, each row drawn as text: constant data in flash, as a table of numbers would be.
static class Pictures
{
    public static readonly byte[] Smile =
    {
        Picture.Row("..####.."),
        Picture.Row(".#....#."),
        Picture.Row("#.#..#.#"),
        Picture.Row("#......#"),
        Picture.Row("#.#..#.#"),
        Picture.Row("#..##..#"),
        Picture.Row(".#....#."),
        Picture.Row("..####.."),
    };
}
