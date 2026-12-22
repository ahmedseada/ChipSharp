// LED and key boards on an Arduino Uno: a TM1638 "LED&KEY" board counts the presses of its buttons, and an HT16K33
// 4-digit 7-segment backpack shows the time since the start, its colon blinking. No heap, which the Uno has none of.
//
//   S1 counts up, S2 counts down, S8 sets the count to 0; each button lights its LED while it is held.
//
// The serial port (USART0: D1 sends, 115200 baud) says whether the backpack answered, and each new count. It is
// examples/pico-led-keys on the Uno, without the 8x8 matrix.

using ChipSharp.Components;
using ChipSharp.Hardware;

var board = new Tm1638(stb: 2, clk: 3, dio: 4);   // STB on D2, CLK on D3, DIO on D4
board.Clear();
board.Brightness(4);                               // 0 to 7: the LED&KEY board is bright

I2c.Open(0, sda: 18, scl: 19, frequency: 400_000); // A4 and A5
var digits = new Ht16k33(bus: 0);                  // the 4-digit backpack: its A0 to A2 pads open
Console.WriteLine(digits.Open() ? "4 digits: ready" : "4 digits: no answer");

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
        // every half second: the time, its colon on for half of each second
        var seconds = tenths / 10;
        digits.Time(seconds / 60 % 100, seconds % 60, colon: tenths % 10 < 5);
    }

    tenths++;
    Timing.DelayMilliseconds(100);
}
