// Two boards that talk through HC-12 433 MHz radio modules: each press of the button sends a numbered line, and each
// line that comes is printed. Nothing is sent before the button is pressed. Not yet tried on real modules.
//
// SET THE CHANNEL FIRST. Which frequencies may be used without a licence, and at what power, is the law of the country
// you are in, and the HC-12's channels run from 433.4 to 473.0 MHz, most of them outside the bands such modules may use.
// So this program has none: it says so and stops until you have put yours below. README.md says how to find it. Never
// send without the antenna on the module.
//
// Both boards need the same channel. The lines have no address and no encryption: anyone near can read and send them.
// No heap.

using ChipSharp.Components;
using ChipSharp.Hardware;

var channel = 0;                     // 1 to 127, 433.4 MHz + 400 kHz for each above 1: one your country allows
var power = Hc12Power.Minus1Dbm;     // the least; more only as far as your country allows on that channel

const int Button = 15;
const int Led = 25;

if (channel == 0)
{
    Console.WriteLine("Set the channel in Program.cs to one you may use in your country (see README.md)");
    return;
}

Pin.Input(Button, Pull.Up);          // to GND: high until pressed
Pin.Output(Led);
Uart.Open(1, tx: 4, rx: 5, baud: 9600);              // the module's RXD on GP4, its TXD on GP5: the factory's 9600 baud
var radio = new Hc12(port: 1, set: 6);               // its SET on GP6
if (!radio.Open() || !radio.Channel(channel) || !radio.Power(power))
{
    Console.WriteLine("The HC-12 does not answer: check its wires, SET and the speed");
    return;
}

Console.WriteLine($"Listening on {Hc12.Kilohertz(channel)} kHz: press the button to send");
Span<byte> line = stackalloc byte[32];
var length = 0;
byte count = 0;
var held = !Pin.Read(Button);        // held at power-up is no press
while (true)
{
    // what came, a byte at a time, printed a line at a time
    for (var c = radio.ReadByte(); c >= 0; c = radio.ReadByte())
    {
        if (c == '\n')
        {
            Console.WriteLine($"Heard {length} bytes, number {(length > 0 ? line[length - 1] - '0' : -1)}");
            length = 0;
        }
        else if (length < line.Length)
        {
            line[length++] = (byte)c;
        }
    }

    var down = !Pin.Read(Button);
    if (down && !held)
    {
        // a word, so that other people's lines are told apart, a number from 1 to 9, and the line's end
        count = (byte)(count % 9 + 1);
        Pin.Write(Led, true);
        var word = "ChipSharp "u8;
        for (var i = 0; i < word.Length; i++)
        {
            radio.WriteByte(word[i]);
        }

        radio.WriteByte((byte)('0' + count));
        radio.WriteByte((byte)'\n');
        Console.WriteLine($"Sent {count}");
        Pin.Write(Led, false);
    }

    held = down;
    Timing.DelayMilliseconds(10);
}
