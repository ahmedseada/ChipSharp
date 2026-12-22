// The SPI controller of the two-chips scenarios on an Uno, in mode 1 at 125 kHz: three transfers of three bytes (D13 the
// clock, D11 out, D12 in), the select on D10; the device sends each back in the transfer after it.
using System;
using ChipSharp.Hardware;

Pin.Write(10, true);
Pin.Output(10);
Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 125_000, mode: 1);
Timing.DelayMilliseconds(2);
Span<byte> read = stackalloc byte[3];
for (var start = 1; start < 8; start += 3)
{
    Pin.Write(10, false);
    Spi.Transfer(0, [(byte)start, (byte)(start + 1), (byte)(start + 2)], read);
    Pin.Write(10, true);
    Timing.DelayMilliseconds(1);
    Console.WriteLine($"{start}: {read[0]} {read[1]} {read[2]}");
}
