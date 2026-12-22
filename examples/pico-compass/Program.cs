// A compass on the Raspberry Pi Pico, twice a second over the serial port (GPIO 0, 115200 baud): the direction of
// magnetic north from a GY-273 module, whichever chip it carries (a QMC5883L, or Honeywell's HMC5883L), and from an
// ADXL345 whether the module is held flat, without which the direction is wrong. The LED is lit while it points north.
// Not yet tried on a real board.
//
//   QMC5883L found
//   323.3 degrees, NW
//   tilted: hold it flat
//
// Both parts share I2C0: README.md has the wiring. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high
const int Flat = 940;                       // thousandths of a g along Z: within 20 degrees of flat

Pin.Output(Led);
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);

// the two chips look the same on a module and answer at addresses of their own
var qst = new Qmc5883l(bus: 0);
var honeywell = new Hmc5883l(bus: 0);
var isQst = qst.Open(Qmc5883lRange.Gauss2);
if (!isQst && !honeywell.Open())
{
    Console.WriteLine("No compass answers: check its wiring.");
    return;
}

Console.WriteLine(isQst ? "QMC5883L found" : "HMC5883L found");
var level = new Adxl345(bus: 0);
var hasLevel = level.Open();

while (true)
{
    if (hasLevel && level.Read() && level.MilliGZ < Flat)
    {
        Pin.Write(Led, false);
        Console.WriteLine("tilted: hold it flat");
    }
    else if (isQst ? qst.Read() : honeywell.Read())
    {
        var tenths = isQst ? qst.HeadingTenths : honeywell.HeadingTenths;
        Pin.Write(Led, tenths < 100 || tenths > 3500);
        Console.WriteLine($"{tenths / 10}.{tenths % 10} degrees, {Name(tenths)}");
    }
    else
    {
        Console.WriteLine("no reading: a magnet near it, or a loose wire");
    }

    Timing.DelayMilliseconds(500);
}

// The nearest of the eight directions.
static string Name(int tenths) => ((tenths + 225) / 450 % 8) switch
{
    0 => "N",
    1 => "NE",
    2 => "E",
    3 => "SE",
    4 => "S",
    5 => "SW",
    6 => "W",
    _ => "NW",
};
