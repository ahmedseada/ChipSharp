// A finger's pulse on the Raspberry Pi Pico: the LED flashes with each beat, and the serial port (GPIO 0, 115200 baud) says
// how many there are a minute, from a MAX30102's infrared light. Not yet tried on a real board.
//
// THIS IS NOT A MEDICAL DEVICE. It is a toy for learning how such a sensor works: a finger that moves, a cold one or the
// light of the room give wrong numbers. Do not use it to find out anything about anybody's health.
//
//   put a finger on the sensor
//   72 a minute
//
// README.md has the wiring. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high

Pin.Output(Led);
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
var sensor = new Max30102(bus: 0);
if (!sensor.Open())
{
    Console.WriteLine("No MAX30102 answers: check its wiring.");
    return;
}

Console.WriteLine("This is not a medical device.");
var pulse = new HeartBeat(samplesPerSecond: 100);
var finger = true;
var lit = 0;                                // the samples (10 ms each) the LED stays lit

while (true)
{
    while (sensor.Read())                   // every sample that waits: 100 a second
    {
        if (pulse.Add(sensor.Infrared))
        {
            lit = 10;
            if (pulse.BeatsPerMinute > 0)
            {
                Console.WriteLine($"{pulse.BeatsPerMinute} a minute");
            }
        }

        Pin.Write(Led, lit > 0);
        lit = Math.Max(lit - 1, 0);
        if (finger != pulse.Finger)
        {
            finger = pulse.Finger;
            Console.WriteLine(finger ? "a finger: hold it still" : "put a finger on the sensor");
        }
    }

    Timing.DelayMilliseconds(20);
}
