// Thread on the ESP32-C6 SuperMini: two boards or more, and the BOOT button of each switches the LED of all of them, with no
// Wi-Fi, no router and no PC. The first board makes the network; the others get its credentials at the console, once. A key
// typed on the console:
//
//     n   makes a new network, on the first board
//     i   takes the credentials of a network, on the others: paste them and press Enter
//     e   prints this board's network's credentials, to paste into the next board
//     f   forgets the network
//     s   prints the status now
//
// The network's key is never in this program: the first board makes it, and each board keeps it in its flash. Whoever has the
// credentials that e prints is in the network, and any board in it can switch the LEDs.
//
// A program that uses ThreadNetwork is built as an ESP-IDF app by itself (docs/hardware/thread.md); ESP-IDF is installed once
// with chipsharp setup -t esp32c6-supermini --with-wifi. The console is the board's one USB-C port, the chip's USB
// Serial/JTAG controller.
//
// Nothing needs wiring: the status LED is on GPIO 15 (the board file's "LED") and the BOOT button on GPIO 9, to GND ("BOOT").
// GPIO 9 is a strapping pin: held down at reset, BOOT starts the ROM's download mode instead of the program. Pressed once the
// program runs, it is a plain input.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c6ThreadButton.dll -t esp32c6-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c6ThreadButton.dll -t esp32c6-supermini (README.md is the checklist)

using System;
using ChipSharp.Hardware;

const int Led = 15, Button = 9;
const int Port = 5683;                                  // the same on every board
const string Keys = "Keys: n makes a network, i takes a network's credentials, e prints them, f forgets the network, s prints the status";

Pin.Output(Led);
Pin.Input(Button, Pull.Up);                             // high until pressed
Console.WriteLine("ChipSharp on an ESP32-C6: Thread");
Console.WriteLine(Keys);
ThreadNetwork.Open(Port);
if (ThreadNetwork.HasNetwork)
{
    Join();                                             // after a restart: the network this board keeps
}
else
{
    Console.WriteLine("This board has no network yet");
}

Span<byte> message = stackalloc byte[1];
var on = false;
var wasDown = false;
while (true)
{
    if (ThreadNetwork.Receive(message, out _) == 1)     // another board's button: 1 for on, 0 for off
    {
        on = message[0] != 0;
        Pin.Write(Led, on);
    }

    var down = !Pin.Read(Button);
    if (down != wasDown)
    {
        wasDown = down;
        if (down)
        {
            on = !on;
            Pin.Write(Led, on);
            if (!ThreadNetwork.Send(Ipv6Address.AllNodes, Port, (byte)(on ? 1 : 0)))
            {
                Console.WriteLine($"Not sent: {ThreadNetwork.Error}");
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
        case 'n':
            Console.WriteLine("ThreadNetwork.Create: a few seconds");
            Console.WriteLine($"ThreadNetwork.Create: {ThreadNetwork.Create("ChipSharp")}, {ThreadNetwork.Error}");
            PrintStatus();
            return true;
        case 'i':
            Import();
            return true;
        case 'e':
            Export();
            return true;
        case 'f':
            ThreadNetwork.Forget();
            Console.WriteLine("Forgotten: n or i gives this board a network again");
            return true;
        case 's':
            PrintStatus();
            return true;
        default:
            return key is '\r' or '\n' or ' ';
    }
}

// As a router: every board passes the others' messages on, and any of them keeps the network up when the first is off
static void Join()
{
    Console.WriteLine("ThreadNetwork.Join: at most a minute");
    Console.WriteLine($"ThreadNetwork.Join: {ThreadNetwork.Join(ThreadRole.Router)}, {ThreadNetwork.Error}");
    PrintStatus();
}

static void PrintStatus() => Console.WriteLine($"{ThreadNetwork.State}, {ThreadNetwork.Address}");

// The credentials another board printed, one line of digits, then Join
static void Import()
{
    Console.WriteLine("Paste the credentials and press Enter");
    Span<char> credentials = stackalloc char[ThreadNetwork.MaxCredentials];
    var count = 0;
    var key = Console.Read();
    while (key is not ('\r' or '\n' or -1))             // -1: a console that has ended (a file, on the PC)
    {
        if (key != ' ' && count < credentials.Length)
        {
            credentials[count++] = (char)key;
        }

        key = Console.Read();
    }

    if (ThreadNetwork.Import(credentials[..count]))
    {
        Join();
    }
    else
    {
        Console.WriteLine($"ThreadNetwork.Import: {ThreadNetwork.Error}");
    }
}

static void Export()
{
    Span<char> credentials = stackalloc char[ThreadNetwork.MaxCredentials];
    var count = ThreadNetwork.Export(credentials);
    Console.WriteLine(count > 0 ? "Whoever has this line is in the network:" : "No network, so no credentials");
    foreach (var digit in credentials[..count])
    {
        Console.Write(digit);
    }

    Console.WriteLine();
}
