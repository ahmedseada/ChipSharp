// A clock on a WEMOS D1 Mini: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on
// DateTime.Now is that time plus what the CPU's cycle count has counted since, so the DS1307 is not read again. A
// DS1307 that does not answer or does not run (a new one is halted) is set to a date to start from, and starts. On the
// console (UART0, the board's CH340, 115200 baud) it says where the time came from.
//
// It is examples\esp32-lcd-clock with the D1 Mini's I2C pins. The ESP8266 has no I2C controller a program can use, so
// the runtime drives the bus in software on any two pins; the board's usual ones are D2 (SDA, GPIO4) and D1 (SCL,
// GPIO5). The ESP8266 has a heap (56 KB), so DateTime and its format strings are used as on a PC. The portable API
// alone: for a Pico, change the pin numbers and the bus and build with -t pico.
//
// Wiring on the D1 Mini, both parts on I2C bus 0:
//   SDA to D2, SCL to D1, VCC to 5V, GND to G (the DS1307 module wants 5 V; a module's I2C lines are pulled up to its
//   supply, which must not be 5 V for the ESP8266's 3.3 V pins: put an I2C level shifter between them and the pins, or
//   take modules whose pull-ups go to 3V3; the DS1307 itself needs 4.5 to 5.5 V, so it cannot simply run from 3V3)
// I2c.Open turns the pins' pull-ups on (weak: the modules' own resistors are the bus's).
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniLcdClock.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniLcdClock.dll -t d1-mini (see README.md)
// Simulate (no LCD or DS1307 there: chipsim's devices plug into a chip's I2C controller, and the ESP8266's bus is
// software on two pins, so the program says that no LCD answers):
//   chipsim esp8266 chipsharp-output\d1-mini\D1MiniLcdClock.bin --ms 500

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // the ESP8266's one I2C bus (in software), here on SDA GPIO4 (D2) and SCL GPIO5 (D1)

I2c.Open(Bus, sda: 4, scl: 5, frequency: 100_000);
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
