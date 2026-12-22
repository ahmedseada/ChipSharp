// A clock on WCH's CH32V003 evaluation board: the date and the time on a 16x2 character LCD, once a second,
//
//   +----------------+
//   |Fri 27 Nov 2026 |
//   |18:00:05        |
//   +----------------+
//
// its time from a DS1307 real-time clock, which keeps it on its battery while the board has no power. The program
// reads the DS1307 once, at start-up, and starts the chip's own clock from it (Clock.Start): from then on
// DateTime.Now is that time plus what SysTick has counted since, so the DS1307 is not read again. A DS1307 that does
// not answer or does not run (a new one is halted) is set to a date to start from, and starts. Over the serial port
// (USART1: PD5 sends, 115200 baud; a WCH-LinkE's RX on PD5) it says where the time came from, as the Uno's does.
//
// It is examples/uno-lcd-clock on the CH32V003's I2C bus, with no heap, and the same screens and lines. The Uno's
// writes the text with TryFormat ("ddd dd MMM yyyy"), which brings DateTime's formats along: 18.6 KB, more than the
// chip's 16 KB of flash. Here the text is written into a span on the stack digit by digit, the names of the day and
// the month taken from fixed text in flash, and the LCD shows the span; the console's line is a span too, written a
// char at a time.
//
// Wiring (README.md has it pin by pin): the LCD's backpack (address 39) and the DS1307 (104) both on the chip's
// I2C bus, SDA to PC1 and SCL to PC2, their VCC to the board's VCC and GND to GND, the board on 5 V (a DS1307 needs
// 4.5 to 5.5 V; the chip runs on 2.7 to 5.5 V). The chip has no pull-ups on I2C's pins: the backpack's resistors (to
// its VCC) pull SDA and SCL up for both.
//
// Build it with ChipSharp for the target "ch32v003-evt", then flash the .bin through a WCH-LinkE (see README.md):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003LcdClock.dll -t ch32v003-evt
//   chipsharp flash bin\Release\net10.0\Ch32v003LcdClock.dll -t ch32v003-evt
// Simulate (a simulated LCD and a simulated DS1307, from the PC's time, from a date, or halted):
//   chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003LcdClock.bin --ms 3500 --i2c 0:39=lcd1602
//     --i2c 0:104=ds1307@2026-11-27T18:59:58

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;                  // the chip's I2C bus, I2C1: SDA PC1 (pin 17), SCL PC2 (pin 18)

I2c.Open(Bus, sda: 17, scl: 18, frequency: 100_000);
if (!Lcd.Open(Bus))                 // a 16x2 behind the usual backpack: LcdAddress.Pcf8574
{
    Console.WriteLine("No LCD answers at address 39: check its wiring.");
    return;
}

if (Ds1307.Open(Bus) && Ds1307.Running)
{
    Clock.Start(Ds1307.Read());
    Console.Write("The time from the DS1307: ");
}
else
{
    // no DS1307, or a halted one: set it (when there is one) and the chip's clock to a date to start from
    var start = new DateTime(2026, 11, 27, 18, 0, 0);
    Ds1307.Write(start);
    Clock.Start(start);
    Console.Write("No DS1307 running: the clock starts at ");
}

Span<char> text = stackalloc char[19];
foreach (var c in text[..Text.Stamp(text, DateTime.Now)])
{
    Console.Write(c);
}

Console.WriteLine();
while (true)
{
    var now = DateTime.Now;
    Lcd.Line(0, text[..Text.Date(text, now)]);
    Lcd.Line(1, text[..Text.Time(text, now)]);

    // until the next second starts
    Timing.DelayMilliseconds(1000 - DateTime.Now.Millisecond);
}

// The date and the time as text, written into a span: numbers digit by digit, names from fixed text in flash. Each
// method returns the length of what it wrote.
static class Text
{
    const string Days = "SunMonTueWedThuFriSat";                     // by DayOfWeek: Sunday is 0
    const string Months = "JanFebMarAprMayJunJulAugSepOctNovDec";

    // "Fri 27 Nov 2026", as the format "ddd dd MMM yyyy" writes it
    public static int Date(Span<char> text, DateTime time)
    {
        Name(text, 0, Days, (int)time.DayOfWeek);
        text[3] = ' ';
        Digits(text, 4, time.Day);
        text[6] = ' ';
        Name(text, 7, Months, time.Month - 1);
        text[10] = ' ';
        Digits(text, 11, time.Year / 100);
        Digits(text, 13, time.Year % 100);
        return 15;
    }

    // "18:00:05", as "HH:mm:ss" writes it
    public static int Time(Span<char> text, DateTime time)
    {
        Digits(text, 0, time.Hour);
        text[2] = ':';
        Digits(text, 3, time.Minute);
        text[5] = ':';
        Digits(text, 6, time.Second);
        return 8;
    }

    // "2026-11-27 18:00:05", as "yyyy-MM-dd HH:mm:ss" writes it: the console's
    public static int Stamp(Span<char> text, DateTime time)
    {
        Digits(text, 0, time.Year / 100);
        Digits(text, 2, time.Year % 100);
        text[4] = '-';
        Digits(text, 5, time.Month);
        text[7] = '-';
        Digits(text, 8, time.Day);
        text[10] = ' ';
        Time(text[11..], time);
        return 19;
    }

    // two digits of value, 0 to 99, at text[at]
    static void Digits(Span<char> text, int at, int value)
    {
        text[at] = (char)('0' + value / 10);
        text[at + 1] = (char)('0' + value % 10);
    }

    // the three letters of names' index-th name at text[at]
    static void Name(Span<char> text, int at, string names, int index)
    {
        for (var i = 0; i < 3; i++)
        {
            text[at + i] = names[index * 3 + i];
        }
    }
}
