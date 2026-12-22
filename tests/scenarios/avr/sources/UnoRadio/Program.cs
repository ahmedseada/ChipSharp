// An HC-12 in transparent mode on the Uno's one port at 9600 baud: send a packet, count what comes back.
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 9600);
var back = 0;
for (var round = 0; round < 3; round++)
{
    Uart.Write(0, "ChipSharp packet\n"u8);
    for (var i = 0; i < 60; i++)
    {
        while (Uart.Available(0) > 0)
        {
            Uart.ReadByte(0);
            back++;
        }

        Timing.DelayMilliseconds(2);
    }
}

Console.WriteLine($"radio back {back}");
