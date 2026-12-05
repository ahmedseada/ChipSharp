// A command prompt on the Pro Micro's USB console: open the board's serial port, press Enter, then type a command.
// Not yet tried on a real board.
//
//     on           lights the RX LED
//     off          puts it out
//     status       says whether it is lit, and how many commands have come
//     (Enter)      the list of commands
//     anything else is answered with what was typed
//
// The console is the chip's own USB port: the program makes it a CDC serial port (a "USB Serial Device" on Windows 10
// and 11, which needs no driver), as the Arduino Leonardo's Serial is. As there, what is written before a terminal has
// opened the port (with DTR on, as the Arduino IDE's serial monitor and PuTTY do) is dropped, so the program waits for
// a line first: the list comes after the first Enter. Console.Read waits for the next char; the bytes typed wait in the
// USB port's own buffers meanwhile, so none is lost while the program is busy. Each char is sent back as it comes.
//
// It is examples/ch32v003-serial with the Pro Micro's LED: a line is read char by char into a span on the stack
// (stackalloc), as Console.ReadLine would make a string, which needs a heap the chip's 2.5 KB of RAM has no room for.
// The RX LED is on PB0 (pin 17), lit while the pin is low. Build and flash it as examples/promicro-blink says, with
// ProMicroSerial.dll; simulate it, the PC typing Enter, on and status:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroSerial.hex --chip atmega32u4 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"

using System;
using ChipSharp.Hardware;

const int RxLed = 17;               // PB0: lit while low
const bool LedLitWhenHigh = false;

Pin.Output(RxLed);
Pin.Write(RxLed, !LedLitWhenHigh);  // off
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
            Console.WriteLine("ChipSharp on a Pro Micro. Commands: on, off, status");
            break;
        case "on":
            commands++;
            on = true;
            Pin.Write(RxLed, on == LedLitWhenHigh);
            Console.WriteLine("LED on");
            break;
        case "off":
            commands++;
            on = false;
            Pin.Write(RxLed, on == LedLitWhenHigh);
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
