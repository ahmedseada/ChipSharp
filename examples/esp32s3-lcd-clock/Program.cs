// A clock on an ESP32-S3-DevKitC-1: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on
// DateTime.Now is that time plus what SYSTIMER has counted since, so the DS1307 is not read again. A DS1307 that does
// not answer or does not run (a new one is halted) is set to a date to start from, and starts. On the console (both
// Micro-USB ports: "USB", the chip's USB Serial/JTAG, and "UART", UART0 at 115200 baud) it says where the time came from.
//
// It is examples\esp32c5-lcd-clock as it is, pins and all, but for its comments: the S3 has a heap, so DateTime and its
// format strings are used as on a PC (examples\uno-lcd-clock, the Uno's version, writes into a span instead). The
// portable API alone: for a Pico, change the pin numbers and the bus and build with -t pico.
//
// Wiring on the ESP32-S3-DevKitC-1 (pins labelled by their GPIO number), both parts on I2C bus 0 (diagram.json has it
// for Wokwi: a wokwi-lcd1602 with "pins": "i2c" and a wokwi-ds1307):
//   SDA to 4, SCL to 5, VCC to 5V, GND to GND (the DS1307 module wants 5 V; a module's I2C lines are pulled up to its
//   supply, which must not be 5 V for the S3's 3.3 V pins: put an I2C level shifter between them and the pins, or take
//   modules whose pull-ups go to 3V3; the DS1307 itself needs 4.5 to 5.5 V, so it cannot simply run from 3V3)
// 4 and 5 are plain pins (the ESP32-C5's clock uses them too), which I2C0 reaches through the GPIO matrix. I2c.Open
// turns the pins' pull-ups on (weak: the modules' own resistors are the bus's).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3LcdClock.dll -t esp32s3-devkitc (see README.md)
// Simulate (a simulated LCD and DS1307; without @... the DS1307 starts from the PC's time):
//   chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3LcdClock.rom.bin --ms 3500 --i2c 0:39=lcd1602 --i2c 0:104=ds1307@2026-11-27T18:00:00

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // I2C0, here on SDA GPIO 4 and SCL GPIO 5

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
