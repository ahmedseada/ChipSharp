// The serial port of the two-chips scenarios that answers: UART1 (GPIO 4 TX, GPIO 5 RX) at 115200 baud. Each byte that
// comes goes back plus one, and is printed; GPIO 15 changes with each; a break is printed too.
using System;
using ChipSharp.Hardware;

Pin.Output(15);
Uart.Open(1, tx: 4, rx: 5, 115_200);
var count = 0;
while (true)
{
    if (Uart.BreakReceived(1))
    {
        Console.WriteLine("a break");
    }

    var value = Uart.ReadByte(1);
    if (value >= 0)
    {
        Uart.WriteByte(1, (byte)(value + 1));
        count++;
        Pin.Write(15, (count & 1) != 0);
        Console.WriteLine($"answered {value}");
    }
}
