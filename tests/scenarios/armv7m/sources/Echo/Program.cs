using System;
using ChipSharp.Hardware;

class Program
{
    static void Main()
    {
        ConsolePort.Open();
        while (!ConsolePort.Connected())
        {
            Timing.DelayMilliseconds(1);
        }

        ConsolePort.Write("open\r\n"u8);
        Span<byte> buffer = stackalloc byte[16];
        while (true)
        {
            var count = ConsolePort.Read(buffer);
            if (count > 0)
            {
                ConsolePort.Write(buffer[..count]);
            }
            else
            {
                Timing.DelayMilliseconds(1);
            }
        }
    }
}