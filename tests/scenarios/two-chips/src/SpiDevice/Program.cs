// The SPI peripheral of the two-chips scenarios, in mode 1, its select on GPIO 17: each transfer's bytes go back in the
// next one; Main says how many it echoed and shows the count's lowest bit on GPIO 15.
using System;
using ChipSharp.Hardware;

class Program
{
    static readonly byte[] Received = new byte[8];
    static readonly byte[] Reply = new byte[8];
    static readonly byte[] Message = new byte[8];
    static volatile int s_echoed;

    static void Main()
    {
        Pin.Output(15);
        SpiPeripheral.Open(0, sck: 18, tx: 19, rx: 16, select: 17, mode: 1, Received, Reply);
        Console.WriteLine("device ready");
        var said = 0;
        while (true)
        {
            var echoed = s_echoed;
            if (echoed != said)
            {
                said = echoed;
                Pin.Write(15, (said & 1) != 0);
                Console.WriteLine($"echo {said}");
            }
        }
    }

    [Interrupt(Event.SpiPeripheral)]
    static void Take()
    {
        var length = SpiPeripheral.Read(0, Message);
        if (length > 0)
        {
            SpiPeripheral.Reply(0, Message.AsSpan(0, length));
            s_echoed++;
        }
    }
}
