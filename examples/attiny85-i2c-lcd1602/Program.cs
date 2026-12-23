// Shows a title and a count on a 16x2 character LCD, an HD44780 behind a PCF8574 I2C backpack at address 39, the count
// going up once a second:
//
//   +----------------+
//   |Hello, ChipSharp|
//   |count 12        |
//   +----------------+
//
// Not yet tried on a real chip.
//
// The ATtiny85 has no I2C controller: ChipSharp's I2c drives the bus with the chip's USI in its two-wire mode, SDA on
// PB0 (the chip's pin 5) and SCL on PB2 (pin 7), as Atmel's AVR310 does. The USI has no pull-ups of its own and
// I2c.Open turns on none: the backpack's own resistors (4.7 or 10 kOhm on SDA and SCL, on most modules) pull the bus
// up. If no LCD answers, the program lights an LED on PB1 (pin 6) and stops; it writes nothing to the console.
//
// It is built for "attiny85", the chip on its own at 8 MHz, where it takes 6.8 KB of the 8 KB. It does not fit the
// Digispark: the build asks 7.0 KB of flash, 1.2 KB more than the 6012 bytes micronucleus leaves (the I2C and LCD code
// and the count's digits; Lcd.Open and one line alone take 5.6 KB there).
//
// Lcd comes from ChipSharp.Components: plain C# over I2c, which ChipSharp compiles with the program. Lcd.Write writes
// the count digit by digit, with no string made. Build and flash it as examples/attiny85-blink says, with
// Attiny85I2cLcd1602.dll; simulate it with a simulated LCD at address 39:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85I2cLcd1602.hex --chip attiny85 --ms 3500 --i2c 0:39=lcd1602

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;              // the USI: SDA PB0, SCL PB2
const int Led = 1;              // PB1 (pin 6): lit when no LCD answers

I2c.Open(Bus, sda: 0, scl: 2, frequency: 100_000);
if (!Lcd.Open(Bus))             // a 16x2 behind the usual backpack: LcdAddress.Pcf8574
{
    Pin.Output(Led);
    Pin.Write(Led, true);
    return;
}

Lcd.Line(0, "Hello, ChipSharp");
Lcd.Line(1, "count");
for (var count = 0; ; count++)
{
    Lcd.Write(6, 1, count);
    Timing.DelayMilliseconds(1000);
}
