// The SPI peripheral of the two-chips scenarios on an Uno, in mode 1 (D13 the clock, D12 out, D11 in, the select on D10):
// each transfer's bytes go back in the next one; Main says how many it echoed and shows the count's lowest bit on D9.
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
        Pin.Output(9);
        SpiPeripheral.Open(0, sck: 13, tx: 12, rx: 11, select: 10, mode: 1, Received, Reply);
        Console.WriteLine("device ready");
        var said = 0;
        while (true)
        {
            var echoed = s_echoed;
            if (echoed != said)
            {
                said = echoed;
                Pin.Write(9, (said & 1) != 0);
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
