// Two boards that talk over LoRa, with an SX1262: each press of the button sends a numbered packet, and each packet that comes
// is printed with its strength. The packets are those of examples/pico-lora-button, whose board has an RFM95W (SX1276): the
// two hear each other. Nothing is sent before the button is pressed. Not yet tried on a real module.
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
var power = 2;                       // dBm, -9 to 22: not more than your country allows on that frequency
var quietPerSend = 99;               // times a packet's own time: 99 is a duty cycle of 1 percent

const int Button = 14;
const int Led = 25;

if (frequency == 0)
{
    Console.WriteLine("Set the frequency in Program.cs to one you may use in your country (see README.md)");
    return;
}

Pin.Input(Button, Pull.Up);          // to GND: high until pressed
Pin.Output(Led);

// the pins of Waveshare's Pico-LoRa-SX1262, which the Pico plugs into; another module has pins and a TCXO of its own
Spi.Open(1, sck: 10, tx: 11, rx: 12, frequency: 8_000_000, mode: 0);
var radio = new Sx1262(bus: 1, cs: 3, busy: 2, reset: 15, tcxo: Sx1262Tcxo.Millivolts1700);
if (!radio.Open(frequency, power: power))
{
    Console.WriteLine(radio.Error switch
    {
        Sx1262Error.Argument => "This radio cannot use this frequency or power",
        Sx1262Error.Clock => "The radio's clock does not start: is the TCXO's voltage right?",
        _ => "No radio answers",
    });
    return;
}

Console.WriteLine("Listening: press the button to send");
radio.StartListening();
Span<byte> packet = stackalloc byte[32];
byte count = 0;
var held = !Pin.Read(Button);        // held at power-up is no press
while (true)
{
    Print(ref radio, packet);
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
            Print(ref radio, packet);
        }

        Pin.Write(Led, false);       // it may send again
        down = !Pin.Read(Button);
    }

    held = down;
    Timing.DelayMilliseconds(10);
}

// The packet that waits, if one does.
static void Print(ref Sx1262 radio, Span<byte> packet)
{
    var length = radio.Receive(packet);
    if (length > 0)
    {
        Console.WriteLine($"Packet {packet[length - 1]}, {length} bytes, {radio.Rssi} dBm, SNR {radio.Snr} dB");
    }
}
