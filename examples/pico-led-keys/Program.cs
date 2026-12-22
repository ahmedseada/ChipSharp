// LED and key boards on the Raspberry Pi Pico: a TM1638 "LED&KEY" board counts the presses of its buttons, and two
// HT16K33 backpacks on I2C show the time since the start (a 4-digit 7-segment backpack, its colon blinking) and a
// beating heart (an 8x8 matrix backpack). No heap.
//
//   S1 counts up, S2 counts down, S8 sets the count to 0; each button lights its LED while it is held.
//
// The console (UART0, GPIO 0, 115200 baud) prints which backpacks answered and each new count.

using ChipSharp.Components;
using ChipSharp.Hardware;

var board = new Tm1638(stb: 10, clk: 11, dio: 12);
board.Clear();
board.Brightness(4);                               // 0 to 7: the LED&KEY board is bright

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var digits = new Ht16k33(bus: 0);                  // the 4-digit backpack: its A0 to A2 pads open
var matrix = new Ht16k33(bus: 0, AddressPins.A0);  // the 8x8 backpack: its A0 pad bridged
Console.WriteLine(digits.Open() ? "4 digits: ready" : "4 digits: no answer");
Console.WriteLine(matrix.Open() ? "8x8 matrix: ready" : "8x8 matrix: no answer");
digits.Brightness(8);

var count = 0;
var held = 0;                                      // the buttons held at the last look
var tenths = 0;                                    // tenths of a second since the start, about
board.Number(count);
while (true)
{
    var buttons = board.Buttons();
    if (buttons != held)
    {
        board.Leds(buttons);
        var pressed = buttons & ~held;             // the buttons pressed since the last look
        held = buttons;
        var before = count;
        if (Bits.IsSet(pressed, 0))
        {
            count++;
        }

        if (Bits.IsSet(pressed, 1))
        {
            count--;
        }

        if (Bits.IsSet(pressed, 7))
        {
            count = 0;
        }

        if (count != before)
        {
            board.Number(count);
            Console.WriteLine($"count {count}");
        }
    }

    if (tenths % 5 == 0)
    {
        // every half second: the time with its colon on for half of each second, and the heart big or small
        var seconds = tenths / 10;
        digits.Time(seconds / 60 % 100, seconds % 60, colon: tenths % 10 < 5);
        matrix.Show(tenths % 10 < 5 ? Pictures.Big : Pictures.Small);
    }

    tenths++;
    Timing.DelayMilliseconds(100);
}

// The two hearts, each row drawn as text: constant data in flash, as a table of numbers would be.
static class Pictures
{
    public static readonly byte[] Big =
    {
        Picture.Row("........"),
        Picture.Row(".##..##."),
        Picture.Row("########"),
        Picture.Row("########"),
        Picture.Row(".######."),
        Picture.Row("..####.."),
        Picture.Row("...##..."),
        Picture.Row("........"),
    };

    public static readonly byte[] Small =
    {
        Picture.Row("........"),
        Picture.Row("........"),
        Picture.Row("..#..#.."),
        Picture.Row(".######."),
        Picture.Row("..####.."),
        Picture.Row("...##..."),
        Picture.Row("........"),
        Picture.Row("........"),
    };
}
