// A command prompt on an ATmega328P on its own, through a USB-UART adapter: open the adapter's port in a terminal at
// 38400 baud, press Enter, then type a command. Not yet tried on a real chip.
//
//     on           lights the LED on D13
//     off          puts it out
//     status       says whether it is lit, and how many commands have come
//     (Enter)      the list of commands
//     anything else is answered with what was typed
//
// The console is USART0: TX on PD1 (the DIP-28's pin 3), RX on PD0 (pin 2). The chip has no USB, so a USB-UART adapter
// (CH340G, CP2102, PL2303) at 5 V logic carries it to the PC: the adapter's RX to pin 3, its TX to pin 2, GND to GND.
// Uart.Open sets it to 38400 baud, not the console's usual 115200: at 8 MHz 115200 baud is 111111, 3.5% slow, and the
// chip's own oscillator adds its own error, while 38400 is 0.2% off at 8 MHz and at 16 (DS Table 24-6), so a terminal
// reads it on either board. The console keeps that speed, and Console.Read waits for each char from the buffer
// Uart.Open fills, by its interrupt, so nothing typed is lost while the program is busy.
//
// A line is read char by char into a span on the stack (stackalloc), as Console.ReadLine would make a string, which
// needs a heap the chip's 2 KB of RAM has no room for: examples/promicro-serial's prompt, with this chip's console.
// Build it for "atmega328p-bare" or "atmega328p-bare-16mhz" and flash it as examples/atmega328p-blink says, with
// Atmega328pSerial.dll; simulate it at 8 MHz, the terminal typing Enter, on and status:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\atmega328p-bare\Atmega328pSerial.hex --clock 8000000 --ms 700 --send "\r@300ms" --send "on\r@400ms" --send "status\r@500ms"

using System;
using ChipSharp.Hardware;

const int Console0 = 0;             // USART0, the console's port: TX D1 (pin 3), RX D0 (pin 2)
const int Led = 13;                 // D13: PB5, the DIP-28's pin 19, lit when high

Uart.Open(Console0, 1, 0, 38400);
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
            Console.WriteLine("ChipSharp on an ATmega328P. Commands: on, off, status");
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
