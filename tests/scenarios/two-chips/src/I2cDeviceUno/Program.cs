// The I2C target of the two-chips scenarios on an Uno (A4 and A5), at address 66: a write of the command 7 and a value
// keeps the value, and the reads after it get the value and the value plus one. Main says each value kept and shows the
// last one's lowest bit on D13.
using System;
using ChipSharp.Hardware;

class Program
{
    static readonly byte[] Received = new byte[8];
    static readonly byte[] Reply = new byte[8];
    static readonly byte[] Message = new byte[8];
    static volatile int s_stored;

    static void Main()
    {
        Pin.Output(13);
        I2cTarget.Open(0, sda: 18, scl: 19, address: 66, Received, Reply);
        Console.WriteLine("device ready");
        var said = 0;
        while (true)
        {
            var stored = s_stored;
            if (stored != said)
            {
                said = stored;
                Pin.Write(13, (said & 1) != 0);
                Console.WriteLine($"stored {said}");
            }
        }
    }

    [Interrupt(Event.I2cTarget)]
    static void Take()
    {
        var length = I2cTarget.Read(0, Message);
        if (length == 2 && Message[0] == 7)
        {
            I2cTarget.Reply(0, Message[1], (byte)(Message[1] + 1));
            s_stored = Message[1];
        }
    }
}
