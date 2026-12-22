// The I2C controller of the two-chips scenarios on an Uno (A4 and A5): probes the device at 66 and at 67, then writes it
// three values (the command 7 and the value) and reads each back, two bytes: the value and the value plus one.
using System;
using ChipSharp.Hardware;

Span<byte> read = stackalloc byte[2];
I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
Timing.DelayMilliseconds(2);
Console.WriteLine($"probe {I2c.Probe(0, 66)} {I2c.Probe(0, 67)}");
for (var value = 100; value < 103; value++)
{
    Console.WriteLine($"write {I2c.Write(0, 66, 7, (byte)value)}");
    Timing.DelayMilliseconds(1);
    Console.WriteLine($"read {I2c.Read(0, 66, read)} {read[0]} {read[1]}");
}
