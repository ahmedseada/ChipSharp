// A command prompt on the Raspberry Pi Pico's own USB port: open the board's serial port, press Enter, then type a
// command. Not yet tried on a real board.
//
//     on           lights the LED (GPIO 25)
//     off          puts it out
//     status       says whether it is lit, and how many commands have come
//     (Enter)      the list of commands
//     anything else is answered with what was typed
//
// Built for the board "pico-usb", the console is the micro-USB port the Pico is powered and flashed through: the program
// makes it a CDC serial port (a "USB Serial Device" on Windows 10 and 11, which needs no driver), so no USB-UART adapter
// is needed. What is written before a terminal has opened the port (with DTR on, as PuTTY and the Arduino IDE's serial
// monitor do) is dropped, so the program waits for a line first: the list comes after the first Enter. Console.Read
// waits for the next char; the bytes typed wait in the USB console's buffer meanwhile, so none is lost while the program
// is busy. Each char is sent back as it comes.
//
// It is examples/promicro-serial with the Pico's LED: a line is read char by char into a span on the stack
// (stackalloc), as Console.ReadLine would make a string; no heap. Built for "pico" instead, the same program runs on
// UART0 (GPIO 0 and 1, 115200 baud). Build and flash it with ChipSharp for the target "pico-usb":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb
//     chipsharp flash bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb
//
// and simulate it, the PC typing Enter, on and status:
//   node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoUsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"

using System;
using ChipSharp.Hardware;

const int Led = 25;                 // the Pico's LED, lit while high

Pin.Output(Led);
var on = false;
var commands = 0;
Span<char> line = stackalloc char[24];
while (true)
{
    Console.Write("> ");
    var typed = line[..Prompt.ReadLine(line)];
    switch (typed)
    {
        case "":
            Console.WriteLine("ChipSharp on a Pico, over USB. Commands: on, off, status");
            break;
        case "on":
            commands++;
            on = true;
            Pin.Write(Led, on);
            Console.WriteLine("LED on");
            break;
        case "off":
            commands++;
            on = false;
            Pin.Write(Led, on);
            Console.WriteLine("LED off");
            break;
        case "status":
            commands++;
            Console.WriteLine($"LED {(on ? "on" : "off")}, {commands} commands");
            break;
        default:
            commands++;
            Console.Write("you said: ");
            foreach (var c in typed)
            {
                Console.Write(c);
            }

            Console.WriteLine();
            break;
    }
}

// Reads a line from the console as Console.ReadLine does: up to Enter ("\r", "\n" or "\r\n", as a terminal sends it),
// without it. Each char is sent back as it comes; a backspace takes the last one back; what does not fit is dropped.
static class Prompt
{
    static int previous;                // the char before: a "\n" right after a "\r" ends no line of its own

    public static int ReadLine(Span<char> line)
    {
        var length = 0;
        while (true)
        {
            var c = Console.Read();
            var last = previous;
            previous = c;
            if (c == '\n' && last == '\r')
            {
                continue;
            }

            if (c is '\r' or '\n')
            {
                Console.WriteLine();
                return length;
            }

            if (c is '\b' or 127)
            {
                if (length > 0)
                {
                    length--;
                    Console.Write("\b \b");
                }
            }
            else if (length < line.Length)
            {
                line[length++] = (char)c;
                Console.Write((char)c);
            }
        }
    }
}
