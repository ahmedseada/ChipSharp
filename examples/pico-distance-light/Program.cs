// Distance, colour and a hand's swipe on the Raspberry Pi Pico, over the serial port (GPIO 0, 115200 baud): a VL53L0X
// measures how far the thing in front of it is, a TCS34725 what colour it is, and an APDS-9960 which way a hand passes over
// it. The LED is lit while something is nearer than 20 cm. Not yet tried on a real board.
//
//   291 mm, red 1200 green 600 blue 300
//   swipe left
//
// The VL53L0X and the TCS34725 answer at the same address, so each has a bus of its own: README.md has the wiring. A
// sensor that is not there is left out. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high
const int Near = 200;                       // mm

Pin.Output(Led);
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
var distance = new Vl53l0x(bus: 0);
var hand = new Apds9960(bus: 0);
var colour = new Tcs34725(bus: 1);
Console.WriteLine(distance.Open() ? "VL53L0X found" : "no VL53L0X");
Console.WriteLine(colour.Open() ? "TCS34725 found" : "no TCS34725");
Console.WriteLine(hand.Open(gestures: true) ? "APDS-9960 found" : "no APDS-9960");

while (true)
{
    if (distance.Read())
    {
        Pin.Write(Led, distance.Valid && distance.Millimeters < Near);
        if (distance.Valid)
        {
            Console.Write($"{distance.Millimeters} mm");
        }
        else
        {
            Console.Write("nothing within reach");
        }

        if (colour.Read())
        {
            Console.Write($", red {colour.Red} green {colour.Green} blue {colour.Blue}");
        }

        Console.WriteLine();
    }

    // a second of looking for a swipe, often enough that the sensor's own memory (0.13 s) never fills
    for (var i = 0; i < 20; i++)
    {
        var swipe = hand.ReadGesture();
        if (swipe != Apds9960Gesture.None)
        {
            Console.WriteLine(swipe switch
            {
                Apds9960Gesture.Up => "swipe up",
                Apds9960Gesture.Down => "swipe down",
                Apds9960Gesture.Left => "swipe left",
                _ => "swipe right",
            });
        }

        Timing.DelayMilliseconds(50);
    }
}
