// A clock on a Black Pill: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on DateTime.Now
// is that time plus what SysTick has counted since, so the DS1307 is not read again. A DS1307 that does not answer or
// does not run (a new one is halted) is set to a date to start from, and starts. On the console (USART1, PA9 at 115200
// baud, through a USB-UART adapter) it says where the time came from.
//
// It is examples\bluepill-lcd-clock on the STM32F411CE: the same I2C pins, the same program. The Black Pill has a heap,
// so DateTime and its format strings are used as on a PC.
//
// Wiring (the board's labels), both parts on I2C bus 0 (the chip's I2C1):
//   SDA to B7 (PB7), SCL to B6 (PB6), VCC to 5V, GND to GND. PB6 and PB7 are 5 V tolerant (DS10314 Table 8's FT), so
//   modules whose I2C lines are pulled up to 5 V may be wired straight to them; the runtime leaves the chip's own
//   pull-ups off, so the bus needs the modules' resistors.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillLcdClock.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillLcdClock.dll -t blackpill-f411 (see README.md)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // I2C0: I2C1, on SDA PB7 and SCL PB6

I2c.Open(Bus, sda: 23, scl: 22, frequency: 100_000);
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
