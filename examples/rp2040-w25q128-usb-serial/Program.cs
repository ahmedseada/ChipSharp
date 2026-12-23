// A command prompt on a bare RP2040 board's own USB port (the target "rp2040-w25q128-usb": Raspberry Pi's reference
// design, a 16 MB W25Q128 flash): open the board's serial port, press Enter, then type a command. Not yet tried on a
// real board.
//
//     on           lights the LED
//     off          puts it out
//     status       says whether it is lit, and how many commands have come
//     (Enter)      the list of commands
//     anything else is answered with what was typed
//
// The board has no LED ChipSharp knows of: its pins are your board's. Set Led below to the GPIO your board's LED is on,
// or wire one of your own there: the GPIO through a resistor (220 ohm to 1 kohm) to the LED's anode, its cathode to
// GND. The default, GPIO 25, is where the Raspberry Pi Pico has its LED, and many RP2040 boards copy it; on a board
// with nothing on GPIO 25 the prompt still works, and lights nothing.
//
// Built for "rp2040-w25q128-usb", the console is the USB port the board is powered and flashed through: the program
// makes it a CDC serial port (a "USB Serial Device" on Windows 10 and 11, which needs no driver), so no USB-UART
// adapter is needed. What is written before a terminal has opened the port (with DTR on, as PuTTY and the Arduino
// IDE's serial monitor do) is dropped, so the program waits for a line first: the list comes after the first Enter.
// Closing the port at 1200 baud reboots the board into BOOTSEL, which is how chipsharp flash uploads. Each char is
// sent back as it comes.
//
// It is examples/pico-usb-serial with the LED's pin as a setting, as examples/rp2040-w25q128-blink has it: a line is
// read char by char into a span on the stack (stackalloc), as Console.ReadLine would make a string; no heap. Built for
// "rp2040-w25q128" instead, the same program runs on UART0 (GPIO 0 and 1, 115200 baud). Build and flash it with
// ChipSharp for the target "rp2040-w25q128-usb":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb
//     chipsharp flash bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb
//
// and simulate it, the PC typing Enter, on and status:
//   chipsim rp2040 chipsharp-output\rp2040-w25q128-usb\Rp2040W25q128UsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"

using System;
using ChipSharp.Hardware;

const int Led = 25;                 // the GPIO your LED is on, lit while high: set it for your board (25 is the Pico's)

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
            Console.WriteLine("ChipSharp on an RP2040 board, over USB. Commands: on, off, status");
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
