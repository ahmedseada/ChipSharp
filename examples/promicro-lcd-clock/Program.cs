// A clock on a Pro Micro: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power.
// Not yet tried on a real board.
//
// The program reads the DS1307 once, at start-up, and starts the Pro Micro's own clock from it (Clock.Start): from
// then on DateTime.Now is that time plus what Timer1 has counted since. A DS1307 that does not answer or does not run
// (a new one is halted) is set to a date to start from, and starts. Over the USB console it says where the time came
// from (written before a terminal opens the port, the line is dropped, as the Leonardo's Serial drops it; the LCD
// shows the time either way).
//
// No heap, which the ATmega32U4 has none of: the text of the date is written into a span on the stack with TryFormat,
// and the LCD shows the span. It is examples/uno-lcd-clock on the Pro Micro's I2C bus.
//
// Wiring: both on the I2C bus, SDA to D2 and SCL to D3, VCC (5V on the DS1307) to VCC (5 V on the 5 V Pro Micro), GND
// to GND. I2c.Open turns the pins' pull-ups on. Both are 5 V parts, as the 5 V Pro Micro is: no level shifter.
//
// Build and flash it as examples/promicro-blink says, with ProMicroLcdClock.dll; simulate it with a simulated LCD and a
// simulated DS1307 two seconds before 19:00:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroLcdClock.hex --chip atmega32u4 --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:59:58

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // the Pro Micro's one I2C bus: SDA D2 (PD1), SCL D3 (PD0)

I2c.Open(Bus, sda: 2, scl: 3, frequency: 100_000);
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
    // no DS1307, or a halted one: set it (when there is one) and the Pro Micro's clock to a date to start from
    var start = new DateTime(2026, 11, 27, 18, 0, 0);
    Ds1307.Write(start);
    Clock.Start(start);
    Console.WriteLine($"No DS1307 running: the clock starts at {start:yyyy-MM-dd HH:mm:ss}");
}

Span<char> text = stackalloc char[16];
while (true)
{
    var now = DateTime.Now;
    if (now.TryFormat(text, out var length, "ddd dd MMM yyyy"))
    {
        Lcd.Line(0, text[..length]);
    }

    if (now.TryFormat(text, out length, "HH:mm:ss"))
    {
        Lcd.Line(1, text[..length]);
    }

    // until the next second starts
    Timing.DelayMilliseconds(1000 - DateTime.Now.Millisecond);
}
