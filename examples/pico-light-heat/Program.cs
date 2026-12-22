// The light, the ultraviolet and the warmth of what a sensor looks at, on the Raspberry Pi Pico, every two seconds over the
// serial port (GPIO 0, 115200 baud), from whichever of three sensors are there: a VEML7700 (lux), an LTR390 (the UV index) and
// an MLX90614 (the temperature of a cup, a wall or a motor, without touching it; not a medical thermometer). Not yet tried on
// a real board.
//
//   1659 lx  UV index 5.5  28.75 C, the sensor 24.37 C
//
// All three share I2C0: README.md has the wiring. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);          // no faster: the MLX90614 is made for 100 kHz
var light = new Veml7700(bus: 0);
var sun = new Ltr390(bus: 0);
var heat = new Mlx90614(bus: 0);

while (true)
{
    // Read says false until Open has found the sensor, and when it has gone: then Open looks for it again
    if (light.Read() || light.Open() && light.Read())
    {
        Console.Write($"{light.Lux} lx  ");
        if (light.Saturated) light.Open(Veml7700Gain.Eighth, Veml7700Time.Milliseconds25);       // brighter than 35000 lx: the sun
    }

    if (sun.ReadUv() || sun.Open() && sun.ReadUv())
    {
        Console.Write($"UV index {sun.UvIndexHundredths / 100}.{sun.UvIndexHundredths / 10 % 10}  ");
    }

    if (heat.Read() || heat.Open() && heat.Read())
    {
        Print(heat.ObjectHundredths);
        Console.Write(" C, the sensor ");
        Print(heat.AmbientHundredths);
        Console.Write(" C");
    }

    Console.WriteLine();
    Timing.DelayMilliseconds(2000);
}

// Hundredths with a point: -25 is -0.25.
static void Print(int hundredths)
{
    var size = hundredths < 0 ? -hundredths : hundredths;
    Console.Write($"{(hundredths < 0 ? "-" : "")}{size / 100}.{size % 100:D2}");
}
