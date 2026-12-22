// A PMS5003 dust sensor on the Uno's one port at 9600 baud: open, read a few times.
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 9600);
var sensor = new Pms5003(port: 0);
var opened = sensor.Open(3000);
var reads = 0;
for (var i = 0; i < 4; i++)
{
    if (sensor.Read(early: true))
    {
        reads++;
    }

    Timing.DelayMilliseconds(300);
}

Console.WriteLine($"pms open {opened} reads {reads} pm25 {sensor.Pm25} pm10 {sensor.Pm10} warming {sensor.WarmingUp}");
