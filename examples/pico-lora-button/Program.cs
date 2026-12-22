// Two boards that talk over LoRa: each press of the button sends a numbered packet with an RFM95W module, and each packet
// that comes is printed with its strength. Nothing is sent before the button is pressed. Not yet tried on a real module.
//
// SET THE FREQUENCY FIRST. Which frequencies may be used without a licence, how much power, and how much of the time, is
// the law of the country you are in; your module is made for one band too. So this program has none: it says so and stops
// until you have put yours below, in hertz. README.md says how to find it. Never send without an antenna on the module.
//
// Both boards need the same settings. LoRa packets have no address and no encryption: anyone near can read and send them.
// No heap.

using ChipSharp.Components;
using ChipSharp.Hardware;

var frequency = 0;                   // hertz, for example nine digits for a band in the hundreds of MHz: yours, by law
var power = 2;                       // dBm, 2 to 17: not more than your country allows on that frequency
var quietPerSend = 99;               // times a packet's own time: 99 is a duty cycle of 1 percent

const int Button = 15;
const int Led = 25;

if (frequency == 0)
{
    Console.WriteLine("Set the frequency in Program.cs to one you may use in your country (see README.md)");
    return;
}

Pin.Input(Button, Pull.Up);          // to GND: high until pressed
Pin.Output(Led);
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var radio = new Sx1276(bus: 0, cs: 17, reset: 20);
if (!radio.Open(frequency, power: power))
{
    Console.WriteLine("No radio answers, or it cannot use this frequency");
    return;
}

Console.WriteLine("Listening: press the button to send");
radio.StartListening();
Span<byte> packet = stackalloc byte[32];
byte count = 0;
var held = !Pin.Read(Button);        // held at power-up is no press
while (true)
{
    var length = radio.Receive(packet);
    if (length > 0)
    {
        Console.WriteLine($"Packet {packet[length - 1]}, {length} bytes, {radio.Rssi} dBm, SNR {radio.Snr} dB");
    }

    var down = !Pin.Read(Button);
    if (down && !held)
    {
        // a word, so that other people's packets are told apart, and a number
        "ChipSharp "u8.CopyTo(packet);
        var size = "ChipSharp "u8.Length;
        packet[size++] = ++count;
        Pin.Write(Led, true);
        if (radio.Send(packet[..size]))
        {
            Console.WriteLine($"Sent {count}");
        }
        else
        {
            Console.WriteLine("The radio did not send");
        }

        // the quiet time the duty cycle asks for: the button waits, the radio goes on listening
        var quiet = radio.TimeOnAir(size) / 1000 * quietPerSend;
        for (var i = 0; i < quiet; i += 10)
        {
            Timing.DelayMilliseconds(10);
            if (radio.Available)
            {
                length = radio.Receive(packet);
                Console.WriteLine($"Packet {packet[length - 1]}, {length} bytes, {radio.Rssi} dBm, SNR {radio.Snr} dB");
            }
        }

        Pin.Write(Led, false);       // it may send again
        down = !Pin.Read(Button);
    }

    held = down;
    Timing.DelayMilliseconds(10);
}
