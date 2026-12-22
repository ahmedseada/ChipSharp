// A clock on an nRF52840 SuperMini: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on DateTime.Now
// is that time plus what TIMER1 has counted since, so the DS1307 is not read again. A DS1307 that does not answer or
// does not run (a new one is halted) is set to a date to start from, and starts. On the console (UARTE0, P0.06 at
// 115200 baud, through a USB-UART adapter) it says where the time came from.
//
// It is examples\bluepill-lcd-clock with the SuperMini's I2C pins. The nRF52840 has a heap, so DateTime and its format
// strings are used as on a PC.
//
// Wiring (the board's pins, the Pro Micro's names in brackets), both parts on I2C bus 0 (the chip's TWIM0):
//   SDA to P0.17 (D2), SCL to P0.20 (D3), VCC to the board's 3.3 V (VCC), GND to GND. The nRF52840's pins are not
//   5 V tolerant: power the modules from 3.3 V, so that their pull-ups pull to 3.3 V (an LCD's backpack may want 5 V
//   for its contrast: then take its pull-ups off, and the chip's own, weak, hold the bus).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840LcdClock.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840LcdClock.dll -t nrf52840-supermini (see README.md)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // I2C0: TWIM0, on SDA P0.17 and SCL P0.20

I2c.Open(Bus, sda: 17, scl: 20, frequency: 100_000);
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
