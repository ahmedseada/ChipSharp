// The SPI controller of the two-chips scenarios, in mode 1 at 125 kHz (an Uno's fastest as a device, with the bytes back
// to back): three transfers of three bytes, the select on GPIO 17; the device sends each back in the transfer after it.
using System;
using ChipSharp.Hardware;

Pin.Write(17, true);
Pin.Output(17);
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 125_000, mode: 1);
Timing.DelayMilliseconds(2);
Span<byte> read = stackalloc byte[3];
for (var start = 1; start < 8; start += 3)
{
    Pin.Write(17, false);
    Spi.Transfer(0, [(byte)start, (byte)(start + 1), (byte)(start + 2)], read);
    Pin.Write(17, true);
    Timing.DelayMilliseconds(1);
    Console.WriteLine($"{start}: {read[0]} {read[1]} {read[2]}");
}
