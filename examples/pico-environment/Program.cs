// The air's temperature, humidity and pressure on the Raspberry Pi Pico, every two seconds over the serial port (GPIO 0,
// 115200 baud), from whichever of four sensors are on the bus: an SHT4x (temperature and humidity), a BMP180 (pressure
// and temperature), an MCP9808 (temperature, the most exact) and an LM75 (temperature, the cheapest). Not yet tried on a
// real board.
//
//   SHT4x 25.00 C 45.00 %  BMP180 15.00 C 699.62 hPa  MCP9808 25.25 C  LM75 23.12 C
//
// All four share I2C0: README.md has the wiring. A sensor that does not answer is left out of the line, and looked for
// again each time. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var air = new Sht4x(bus: 0);
var weather = new Bmp180(bus: 0);
var exact = new Mcp9808(bus: 0);
var cheap = new Lm75(bus: 0);               // a 9-bit LM75A wants Open(Lm75Resolution.Half) below

while (true)
{
    // Read says false until Open has found the sensor, and when it has gone: then Open looks for it again
    if (air.Read() || air.Open() && air.Read())
    {
        Print("SHT4x ", air.CelsiusHundredths, " C ");
        Print("", air.HumidityHundredths, " %  ");
    }

    if (weather.Read() || weather.Open() && weather.Read())
    {
        Print("BMP180 ", weather.CelsiusHundredths, " C ");
        Print("", weather.Pascals, " hPa  ");
    }

    if (exact.Read() || exact.Open() && exact.Read())
    {
        Print("MCP9808 ", exact.CelsiusHundredths, " C  ");
    }

    if (cheap.Read() || cheap.Open() && cheap.Read())
    {
        Print("LM75 ", cheap.CelsiusHundredths, " C");
    }

    Console.WriteLine();
    Timing.DelayMilliseconds(2000);
}

// Hundredths with a point: -25 is -0.25; pascals are hundredths of a hectopascal.
static void Print(string name, int hundredths, string unit)
{
    var size = hundredths < 0 ? -hundredths : hundredths;
    Console.Write($"{name}{(hundredths < 0 ? "-" : "")}{size / 100}.{size % 100:D2}{unit}");
}
