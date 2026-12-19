// A command prompt on the Blue Pill's own USB port: open the board's serial port, press Enter, then type a command. Not
// yet tried on a real board.
//
//     on           lights the board's LED (PC13)
//     off          puts it out
//     status       says whether it is lit, and how many commands have come
//     (Enter)      the list of commands
//     anything else is answered with what was typed
//
// Built for the board "bluepill-usb", the console is the board's USB port, which is wired to the STM32F103's own USB
// (the board has no USB-serial chip): the program makes it a CDC serial port (a "USB Serial Device" on Windows 10 and
// 11, which needs no driver), so no USB-UART adapter is needed. What is written before a terminal has opened the port
// (with DTR on, as PuTTY and the Arduino IDE's serial monitor do) is dropped, so the program waits for a line first: the
// list comes after the first Enter. Console.Read waits for the next char; the bytes typed wait in the USB console's
// buffer meanwhile, so none is lost while the program is busy. Each char is sent back as it comes.
//
// Check the board's R10 first (README.md): the resistor from A12 (D+) to 3.3V must be 1.5 kohm for every PC to see the
// board; many Blue Pills have 10 kohm there.
//
// It is examples\rp2350zero-usb-serial with the Blue Pill's own LED, on PC13 (pin 45), lit while the pin is low. A line
// is read char by char into a span on the stack (stackalloc); no heap. Build and flash it with ChipSharp for the target
// "bluepill-usb" (the flash goes through an ST-LINK on the SWD header, as for "bluepill"):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\BluePillUsbSerial.dll -t bluepill-usb
//     chipsharp flash bin\Release\net10.0\BluePillUsbSerial.dll -t bluepill-usb

using System;
using ChipSharp.Hardware;

const int Led = 45;                 // PC13, the board's LED: lit while low

Pin.Output(Led);
var on = false;
var commands = 0;
Pin.Write(Led, !on);
Span<char> line = stackalloc char[24];
while (true)
{
    Console.Write("> ");
    var typed = line[..Prompt.ReadLine(line)];
    switch (typed)
    {
        case "":
            Console.WriteLine("ChipSharp on a Blue Pill, over USB. Commands: on, off, status");
            break;
        case "on":
            commands++;
            on = true;
            Pin.Write(Led, !on);
            Console.WriteLine("LED on");
            break;
        case "off":
            commands++;
            on = false;
            Pin.Write(Led, !on);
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
