// Zigbee on the ESP32-C6 SuperMini: the board's status LED is a light in a home's Zigbee network. The home's app switches it as
// it does a bought lamp, and the BOOT button switches it at the board, which the app then shows. A key typed on the console:
//
//     c   joins a network with a new install code: the board prints it, and you enter it where the network is run
//     o   joins a network that is open to new devices just now, without a code
//     f   leaves the network and forgets it
//     s   prints the status now
//
// Prefer c: without a code the network sends its key in a way that whoever listens at that moment can read. The code is never
// in this program: the board makes a new one each time. The board keeps its network, so all this is needed once.
//
// A board cannot make a Zigbee network, only join one: something else runs it, such as a USB coordinator on a computer with
// Home Assistant's ZHA or Zigbee2MQTT.
//
// A program that uses Zigbee is built as an ESP-IDF app by itself (docs/hardware/zigbee.md); ESP-IDF is installed once with
// chipsharp setup -t esp32c6-supermini --with-wifi. The console is the board's one USB-C port, the chip's USB Serial/JTAG
// controller.
//
// Nothing needs wiring: the status LED is on GPIO 15 (the board file's "LED") and the BOOT button on GPIO 9, to GND ("BOOT").
// GPIO 9 is a strapping pin: held down at reset, BOOT starts the ROM's download mode instead of the program. Pressed once the
// program runs, it is a plain input.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t esp32c6-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c6ZigbeeLight.dll -t esp32c6-supermini (README.md is the checklist)

using System;
using ChipSharp.Hardware;

const int Led = 15, Button = 9;
const string Keys = "Keys: c joins a network with a new code, o joins an open network, f forgets the network, s prints the status";

Pin.Output(Led);
Pin.Input(Button, Pull.Up);                             // high until pressed
Console.WriteLine("ChipSharp on an ESP32-C6: a Zigbee light");
Console.WriteLine(Keys);
var light = Zigbee.AddDevice(ZigbeeDevice.OnOffLight);
if (Zigbee.HasNetwork)
{
    Join(10_000);                                       // after a restart: the network this board keeps
}
else
{
    Console.WriteLine("This board has no network yet");
}

var on = false;
var wasDown = false;
while (true)
{
    if (Zigbee.TryReadChange(out var change))           // the home's app switched the light
    {
        on = change.Value != 0;
        Pin.Write(Led, on);
        Console.WriteLine($"{change.Attribute} is {change.Value}");
    }

    var down = !Pin.Read(Button);
    if (down != wasDown)
    {
        wasDown = down;
        if (down)
        {
            on = !on;
            Pin.Write(Led, on);
            if (!Zigbee.Report(light, ZigbeeAttribute.OnOff, on ? 1 : 0))
            {
                Console.WriteLine($"Not reported: {Zigbee.Error}");
            }
        }

        Timing.DelayMilliseconds(20);                   // the button's contacts bounce: look again when they are still
    }

    if (Console.KeyAvailable && !Answer(Console.Read()))
    {
        Console.WriteLine(Keys);
    }
}

// What a key asks for; false when it is none of them
static bool Answer(int key)
{
    switch (key)
    {
        case 'c':
            JoinWithNewCode();
            return true;
        case 'o':
            Join(60_000);
            return true;
        case 'f':
            Zigbee.Forget();
            Console.WriteLine("Forgotten: c or o gives this board a network again");
            return true;
        case 's':
            PrintStatus();
            return true;
        default:
            return key is '\r' or '\n' or ' ';
    }
}

// The network this board keeps, or one that is open to new devices
static void Join(int milliseconds)
{
    Console.WriteLine($"Zigbee.Join: at most {milliseconds / 1000} seconds");
    Console.WriteLine($"Zigbee.Join: {Zigbee.Join(ZigbeeRole.EndDevice, milliseconds)}, {Zigbee.Error}");
    PrintStatus();
}

// The same code until a network takes it or a key is pressed: whoever runs the network needs a while to enter it
static void JoinWithNewCode()
{
    if (Zigbee.HasNetwork)
    {
        Console.WriteLine("This board has a network: f forgets it");
        return;
    }

    Span<char> code = stackalloc char[Zigbee.CodeLength];
    Zigbee.CreateCode(code);
    Console.WriteLine("Enter this line where the network is run, and open the network. A key stops:");
    PrintCode(code);
    while (!Zigbee.JoinWithCode(code))
    {
        Console.WriteLine($"Zigbee.JoinWithCode: {Zigbee.Error}");
        if (KeyPressed())
        {
            break;
        }
    }

    PrintStatus();
}

// Whether a key was typed since the last look; Enter is none, which some terminals send after each key
static bool KeyPressed()
{
    var pressed = false;
    while (Console.KeyAvailable)
    {
        pressed |= Console.Read() is not ('\r' or '\n');
    }

    return pressed;
}

// This board's address and its code in the form of a label's QR code, which ZHA and Zigbee2MQTT both read
static void PrintCode(ReadOnlySpan<char> code)
{
    Span<char> address = stackalloc char[32];
    Zigbee.Address.TryFormat(address, out var length);
    Console.Write("Z:");
    foreach (var digit in address[..length])
    {
        if (digit != ':')
        {
            Console.Write(digit);
        }
    }

    Console.Write("$I:");
    foreach (var digit in code)
    {
        Console.Write(digit);
    }

    Console.WriteLine();
}

static void PrintStatus() => Console.WriteLine($"{Zigbee.State}, {Zigbee.Address}");
