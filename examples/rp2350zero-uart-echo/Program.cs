// A command prompt on the Waveshare RP2350-Zero's console: type a command and press Enter.
//
//     led on       switches the LED on
//     led off      switches it off
//     status       says whether it is on, and how many commands have come
//     anything else is answered with what was typed
//
// The console is UART0: the RP2350 sends on GPIO 0 and receives on GPIO 1, at 115200 baud. The board has no USB-serial
// chip (its USB-C port is the RP2350's own USB, which ChipSharp does not use yet), so a USB-UART adapter (CP2102,
// CH340G, FT232) brings the console to a PC: its RX to GPIO 0, its TX to GPIO 1, GND to GND. Console.ReadLine waits for
// a line that ends with Enter ("\r", "\n" or "\r\n", as a terminal sends it) and returns it without its end; the chip
// receives on its own meanwhile, into a buffer, so nothing typed is lost while the program is busy. What is typed is
// not echoed back: turn on your terminal's local echo to see it. The line is a string, so this program uses the heap.
// The LED is your own, on GPIO 15 through a resistor, as examples\rp2350zero-blink says. Build it with ChipSharp for the
// target "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroUartEcho.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroUartEcho.dll -t rp2350-zero   # BOOT held while plugging in

using ChipSharp.Hardware;

const int Led = 15; // your LED, through its resistor

Pin.Output(Led);
var on = false;
var commands = 0;
Console.WriteLine("ChipSharp on an RP2350-Zero. Commands: led on, led off, status");
while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    commands++;
    switch (line)
    {
        case "led on":
            on = true;
            Pin.Write(Led, on);
            Console.WriteLine("LED on");
            break;
        case "led off":
            on = false;
            Pin.Write(Led, on);
            Console.WriteLine("LED off");
            break;
        case "status":
            Console.WriteLine($"LED {(on ? "on" : "off")}, {commands} commands");
            break;
        default:
            Console.WriteLine($"you said: {line}");
            break;
    }
}
