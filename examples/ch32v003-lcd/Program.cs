// A potentiometer's reading and voltage on a 16x2 character LCD, on WCH's CH32V003 evaluation board, with no heap:
//
//   +----------------+
//   |Knob on PD4     |
//   |0512 = 1.650 V  |      the reading, 0 to 1023, and its voltage, 0 to 3.3 V
//   +----------------+
//
// The board reads the knob on an analog input (Adc.Read: A7, on PD4, in 10 bits against the chip's VDD) ten times a
// second, and writes the row again when the reading has moved by 2 or more. The LCD is an HD44780 behind a PCF8574 I2C
// backpack at address 39, on the chip's I2C bus: SDA on PC1, SCL on PC2. It is examples/stm8-lcd on the CH32V003:
// the same legs of the chip (the CH32V003F4P6 has the STM8S103F3P6's pinout: its PC1 and PC2 are the STM8's PB5 and
// PB4), the knob on PD4.
//
// Lcd comes from ChipSharp.Components, unchanged from the Pico's, the Uno's and the STM8's. The numbers are written as
// the STM8's are, a digit at a time with Lcd.Write of a char, in fixed places with leading zeros: fixed widths need no
// clearing ("0099" leaves nothing of a "1023" before it). The voltage is the reading's share of VDD, in whole
// millivolts: the chip has no float, and a double would take 3 KB more of its flash.
//
// Wiring (README.md has it pin by pin, by the labels on the board): the backpack's SDA to PC1, SCL to PC2, VCC to the
// board's VCC and GND to GND; the potentiometer's ends to VCC and GND and its wiper to PD4. The chip has no pull-ups
// on I2C's pins: the backpack's own resistors (to its VCC) pull SDA and SCL up. Without an LCD, Lcd.Open returns false
// and the Lcd calls do nothing.
//
// Build it with ChipSharp for the target "ch32v003-evt", then flash the .bin through a WCH-LinkE (see README.md):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003Lcd.dll -t ch32v003-evt
//   chipsharp flash bin\Release\net10.0\Ch32v003Lcd.dll -t ch32v003-evt
// Simulate (an LCD at address 39, the knob at 0 V, then at half way after 400 ms):
//   chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Lcd.bin --ms 1000 --i2c 0:39=lcd1602 --adc PD4=0V
//     --adc PD4=1.65V@400ms

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Bus = 0;              // the chip's I2C bus, I2C1: SDA PC1, SCL PC2
const int Knob = 28;            // PD4 (A7), the potentiometer's wiper: 0 to VDD
const int Vdd = 3300;           // the board's VCC in millivolts: 3.3 V from the WCH-LinkE (5000 on 5 V)

Adc.Input(Knob);
I2c.Open(Bus, sda: 17, scl: 18, frequency: 100_000);
Lcd.Open(Bus);  // a 16x2 behind the usual backpack; false when no LCD answers: the Lcd calls then do nothing
Lcd.Line(0, "Knob on PD4");
Lcd.Line(1, "0000 = 0.000 V");
var shown = -100;
while (true)
{
    var reading = Adc.Read(Knob);                   // 0 to 1023
    if (reading >= shown + 2 || reading <= shown - 2)
    {
        var millivolts = reading * Vdd / 1024;      // as Adc.Volts has it: VDD is 1024
        Screen.Digits(0, reading, 4);
        Screen.Digits(7, millivolts / 1000, 1);
        Screen.Digits(9, millivolts, 3);            // the last three digits: the millivolts after the point
        shown = reading;
    }

    Timing.DelayMilliseconds(100);
}

static class Screen
{
    // Writes the last count digits of value (0 or more) on the LCD's second row, from column on, with leading zeros.
    public static void Digits(int column, int value, int count)
    {
        for (var at = column + count - 1; at >= column; at--)
        {
            Lcd.Write(at, 1, (char)('0' + value % 10));
            value /= 10;
        }
    }
}
