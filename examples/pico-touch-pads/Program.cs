// Twelve touch pads on the Raspberry Pi Pico: an MPR121 says which pads (or pieces of foil, or fruit) are touched, a PCF8575
// lights an LED for each, and an MCP4725 gives a voltage that is higher the higher the pad, 0 to 3 V: a control voltage for
// a synthesizer, or a lamp's dimmer. Each change is a line on the serial port (GPIO 0, 115200 baud). Not yet tried on a
// real board.
//
//   pads: 0 3, 1000 mV
//
// All three share I2C0: README.md has the wiring. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Supply = 3300;                    // mV: what the MCP4725 is powered from

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var pads = new Mpr121(bus: 0);
var leds = new Pcf8575(bus: 0);             // each LED from 3.3 V through 1 kOhm to its pin: lit while the pin is low
var voltage = new Mcp4725(bus: 0);          // an Adafruit board: new Mcp4725(0, AddressPins.None, Mcp4725Chip.Mcp4725A1)
if (!pads.Open())
{
    Console.WriteLine("No MPR121 answers: check its wiring.");
    return;
}

leds.Open();                                // every LED off
voltage.Open();
var before = 0;

while (true)
{
    var touched = pads.Read();              // a bit for each pad, or -1
    if (touched >= 0 && touched != before)
    {
        before = touched;
        leds.Write((ushort)~touched);
        var highest = -1;
        Console.Write("pads:");
        for (var pad = 0; pad < 12; pad++)
        {
            if (Bits.IsSet(touched, pad))
            {
                highest = pad;
                Console.Write($" {pad}");
            }
        }

        var millivolts = 3000 * (highest + 1) / 12;
        voltage.Millivolts(millivolts, Supply);
        Console.WriteLine($", {millivolts} mV");
    }

    Timing.DelayMilliseconds(20);
}
