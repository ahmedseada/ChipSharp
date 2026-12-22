// Shows a title and a count on a 16x2 character LCD, an HD44780 behind a PCF8574 I2C backpack at address 39, the
// count going up once a second:
//
//   +----------------+
//   |Hello, ChipSharp|
//   |count 12        |
//   +----------------+
//
// and says over the serial port (GPIO 0, 115200 baud) whether the display answered. No heap: the text is string
// literals, and Lcd.Write writes the count digit by digit, with no string made.
//
// Wiring: the backpack's SDA to GPIO 26 and SCL to GPIO 27, I2C1; VCC to 3V3 and GND to GND, as examples\pico-i2c-lcd1602.
// I2c.Open turns the RP2350's pull-ups on. A real 1602 module is a 5 V part: on the board's 5V pin its text has more
// contrast, but then the backpack's own pull-up resistors take SDA and SCL to 5 V: take them off the backpack (or use a
// level shifter, or a 3.3 V display).
//
// Lcd comes from ChipSharp.Components, the drivers of parts connected to the chip: plain C# over I2c, which ChipSharp
// compiles with the program (what it calls of it). Build it with ChipSharp for the target "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroI2cLcd1602.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroI2cLcd1602.dll -t rp2350-zero   # BOOT held while plugging in

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 1;

I2c.Open(Bus, sda: 26, scl: 27, frequency: 100_000);
if (!Lcd.Open(Bus))                 // a 16x2 behind the usual backpack: LcdAddress.Pcf8574
{
    Console.WriteLine("No LCD answers at address 39: check its wiring.");
    return;
}

Console.WriteLine("LCD 16x2 at address 39 on I2C1");
Lcd.Line(0, "Hello, ChipSharp");
Lcd.Line(1, "count");
for (var count = 0; ; count++)
{
    Lcd.Write(6, 1, count);
    Timing.DelayMilliseconds(1000);
}
