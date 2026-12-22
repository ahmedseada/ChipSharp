// Two thermocouples on the Raspberry Pi Pico, once a second over the serial port (GPIO 0, 115200 baud): one on a MAX31855,
// which also reads below 0 °C, says how warm the chip itself is and what is wrong with the wires, and one on a MAX6675,
// the older and cheaper chip. The LED is lit while the first is above 60 °C. Not yet tried on a real board.
//
//   MAX31855: 21.75 C (the chip 24.06 C), MAX6675: 22.00 C
//   MAX31855: no thermocouple, MAX6675: 22.25 C
//
// Both chips share SPI0, each with a chip select of its own: README.md has the wiring. With only one of them, leave the
// other's lines out. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high
const int Hot = 60;                         // °C

Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);   // under the slower chip's 4.3 MHz
var kiln = new Max31855(bus: 0, cs: 17);
var oven = new Max6675(bus: 0, cs: 20);
Pin.Output(Led);
Timing.DelayMilliseconds(200);              // the MAX31855's first good measurement

while (true)
{
    Console.Write("MAX31855: ");
    if (kiln.Read())
    {
        Degrees(kiln.CelsiusHundredths);
        Console.Write(" (the chip ");
        Degrees(kiln.ColdJunctionHundredths);
        Console.Write(")");
        Pin.Write(Led, kiln.CelsiusHundredths > Hot * 100);
    }
    else
    {
        Pin.Write(Led, false);
        Console.Write((kiln.Faults & Max31855Faults.Open) != 0 ? "no thermocouple"
            : (kiln.Faults & Max31855Faults.ShortToGround) != 0 ? "a wire touches ground"
            : (kiln.Faults & Max31855Faults.ShortToSupply) != 0 ? "a wire touches the supply"
            : "no chip");
    }

    Console.Write(", MAX6675: ");
    if (oven.Read())
    {
        Degrees(oven.CelsiusHundredths);
    }
    else
    {
        Console.Write(oven.IsOpen ? "no thermocouple" : "no chip");
    }

    Console.WriteLine();
    Timing.DelayMilliseconds(1000);
}

// Hundredths of a degree with a point: -25 is -0.25 C.
static void Degrees(int hundredths)
{
    var size = hundredths < 0 ? -hundredths : hundredths;
    Console.Write($"{(hundredths < 0 ? "-" : "")}{size / 100}.{size % 100:D2} C");
}
