// A potentiometer sets an LED's brightness on the WeAct H743: the program reads the knob's voltage on an analog input
// (ADC1, 16 bits) and drives the LED with PWM (TIM3), high for as much of each millisecond as the knob is turned up.
// Each change of 0.1 V or more goes to the console (USART1, PA9 at 115200 baud, through a USB-UART adapter):
//
//   knob 1.650 V, LED 50%
//
// Wiring (the board's labels):
//   the potentiometer's ends to 3V3 and GND, its wiper to PA0 (ADC1's INP16)
//   an LED from PB0 (TIM3's channel 3) through a 220 ohm resistor to GND
// The board's own LED (PE3) has no timer channel, so the LED is one of your own. No heap: numbers, and text printed
// straight away.
//
// It is examples\pico-adc-pwm with the WeAct H743's pins and its ADC's 16 bits: the portable API alone.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\H743AdcPwm.dll -t weact-h743
// Flash:     chipsharp flash bin\Release\net10.0\H743AdcPwm.dll -t weact-h743 (see README.md)

using System;
using ChipSharp.Hardware;

const int Knob = 0;         // PA0: ADC1's INP16, 0 to 3.3 V
const int Lamp = 16;        // PB0: TIM3's channel 3, the LED
const int Highest = 65535;  // ADC1's highest reading: 16 bits

Adc.Input(Knob);
Pwm.Output(Lamp, 1000);     // 1000 periods a second: too fast to see the LED blink
var shown = -1000;
while (true)
{
    var reading = Adc.Read(Knob);           // 0 to 65535
    Pwm.Duty(Lamp, reading / (double)Highest);  // 0 (off) to 1 (fully on)
    var millivolts = reading * 3300 / (Highest + 1);
    if (millivolts >= shown + 100 || millivolts <= shown - 100)
    {
        Console.WriteLine($"knob {millivolts / 1000}.{millivolts % 1000:D3} V, LED {reading * 100 / Highest}%");
        shown = millivolts;
    }

    Timing.DelayMilliseconds(20);
}
