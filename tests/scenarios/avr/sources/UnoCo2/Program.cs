// An MH-Z19 CO2 sensor on the Uno's one port at 9600 baud: open, read a few times.
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 9600);
var sensor = new MhZ19(port: 0);
var opened = sensor.Open();
var reads = 0;
for (var i = 0; i < 3; i++)
{
    if (sensor.Read(early: true))
    {
        reads++;
    }

    Timing.DelayMilliseconds(200);
}

Console.WriteLine($"mhz19 open {opened} reads {reads} ppm {sensor.Ppm} warming {sensor.WarmingUp}");
