// A clock on an ESP32-C3 SuperMini: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on
// DateTime.Now is that time plus what the timer has counted since, so the DS1307 is not read again. A DS1307 that does
// not answer or does not run (a new one is halted) is set to a date to start from, and starts. On the USB console it
// says where the time came from.
//
// The C3 has a heap, so DateTime and its format strings are used as on a PC (examples\uno-lcd-clock, the Uno's version,
// writes into a span instead). The portable API alone: for a Pico, change the pin numbers and the bus and build with
// -t pico. Not yet tried on a real board.
//
// Wiring on the ESP32-C3 SuperMini (pins labelled by their GPIO number), both parts on I2C bus 0:
//   SDA to 8, SCL to 9 (the board's SDA and SCL in Arduino's pin map), VCC to 5V, GND to GND (the DS1307 module wants
//   5 V; a module's I2C lines are pulled up to its supply, which must not be 5 V for the C3's 3.3 V pins: put an I2C
//   level shifter between them and the pins, or take modules whose pull-ups go to 3V3; the DS1307 itself needs 4.5 to
//   5.5 V, so it cannot simply run from 3V3)
// I2c.Open turns their pull-ups on (the GPIO matrix takes I2C to any pin). Both are strapping pins, which the bus's
// pull-ups hold high at reset, as booting the program needs; GPIO 8 is the board's LED too, which flickers as the bus
// works (it is lit while SDA is low), and GPIO 9 the BOOT button, not to be pressed while the program uses the bus.
//
// Build it with ChipSharp for the target "esp32c3-supermini", then flash it through the USB-C port (see the README):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32c3LcdClock.dll -t esp32c3-supermini
//   chipsharp flash bin\Release\net10.0\Esp32c3LcdClock.dll -t esp32c3-supermini

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // the C3's one I2C bus, here on SDA GPIO 8 and SCL GPIO 9

I2c.Open(Bus, sda: 8, scl: 9, frequency: 100_000);
if (!Lcd.Open(Bus))                 // a 16x2 behind the usual backpack: LcdAddress.Pcf8574
{
    Console.WriteLine("No LCD answers at address 39: check its wiring.");
    return;
}

if (Ds1307.Open(Bus) && Ds1307.Running)
{
    Clock.Start(Ds1307.Read());
    Console.WriteLine($"The time from the DS1307: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
}
else
{
    // no DS1307, or a halted one: set it (when there is one) and the chip's clock to a date to start from
    var start = new DateTime(2026, 11, 27, 18, 0, 0);
    Ds1307.Write(start);
    Clock.Start(start);
    Console.WriteLine($"No DS1307 running: the clock starts at {start:yyyy-MM-dd HH:mm:ss}");
}

while (true)
{
    var now = DateTime.Now;
    Lcd.Line(0, now.ToString("ddd dd MMM yyyy"));
    Lcd.Line(1, now.ToString("HH:mm:ss"));

    // until the next second starts
    Timing.DelayMilliseconds(1000 - DateTime.Now.Millisecond);
}
