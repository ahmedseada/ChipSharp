// The time, how full a battery is and what it gives, on the Raspberry Pi Pico, once a second over the serial port (GPIO 0,
// 115200 baud): a PCF8563 keeps the date and time on a coin cell of its own, a MAX17048 says how full a LiPo cell is, and an
// INA226 the current and power a load takes. Not yet tried on a real board.
//
//   2026-12-22 18:00:01  battery 87.5 % 3.850 V  load 200 mA 2395 mW
//
// All three share I2C0: README.md has the wiring. The clock is set once, to the time below, when it says that it lost its
// power (a new one, or its coin cell ran out). Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
if (Pcf8563.Open(0) && Pcf8563.LostPower)
{
    Pcf8563.Write(new DateTime(2026, 12, 22, 18, 0, 0));   // put the time now here, and build again
    Pcf8563.ClockOut(Pcf8563ClockOut.Off);                 // its square wave would only cost current
}

var battery = new Max17048(bus: 0);
battery.Open();
var load = new Ina226(bus: 0, averaging: Ina226Averaging.Sixteen);   // 100 mOhm, up to 800 mA; each reading over 35 ms
load.Open();

while (true)
{
    var now = Pcf8563.Read();               // 1 January 0001 when no clock answers
    if (now.Year > 1)
    {
        Console.Write($"{now.Year}-{now.Month:D2}-{now.Day:D2} {now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}  ");
    }

    if (battery.Read())
    {
        var tenths = battery.PercentTenths;
        var millivolts = battery.Millivolts;
        Console.Write($"battery {tenths / 10}.{tenths % 10} % {millivolts / 1000}.{millivolts % 1000:D3} V  ");
    }

    if (load.Read())
    {
        Console.Write($"load {load.Milliamps} mA {load.Milliwatts} mW");
    }

    Console.WriteLine();
    Timing.DelayMilliseconds(1000);
}
