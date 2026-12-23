// A potentiometer sets an LED's brightness on a Black Pill: the program reads the knob's voltage on an analog input
// (ADC1) and drives the LED with PWM (TIM1), high for as much of each millisecond as the knob is turned up. Each change
// of 0.1 V or more goes to the console (USART1, PA9 at 115200 baud, through a USB-UART adapter):
//
//   knob 1.650 V, LED 50%
//
// Wiring (the board's labels):
//   the potentiometer's ends to 3V3 and GND, its wiper to A1 (PA1, ADC1's IN1)
//   an LED from A8 (PA8, TIM1's channel 1) through a 220 ohm resistor to GND
// PA0 has the board's KEY button on it, so the knob is on PA1; the board's own LED (PC13) has no timer channel, so the
// LED is one of your own. No heap: numbers, and text printed straight away.
//
// It is examples\bluepill-adc-pwm on the STM32F411CE: the same pins, the same program.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillAdcPwm.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillAdcPwm.dll -t blackpill-f411 (see README.md)

using System;
using ChipSharp.Hardware;

const int Knob = 1;     // PA1: ADC1's IN1, 0 to 3.3 V
const int Lamp = 8;     // PA8: TIM1's channel 1, the LED

Adc.Input(Knob);
Pwm.Output(Lamp, 1000); // 1000 periods a second: too fast to see the LED blink
var shown = -1000;
while (true)
{
    var reading = Adc.Read(Knob);        // 0 to 4095
    Pwm.Duty(Lamp, reading / 4095.0);    // 0 (off) to 1 (fully on)
    var millivolts = reading * 3300 / 4096;
    if (millivolts >= shown + 100 || millivolts <= shown - 100)
    {
        Console.WriteLine($"knob {millivolts / 1000}.{millivolts % 1000:D3} V, LED {reading * 100 / 4095}%");
        shown = millivolts;
    }

    Timing.DelayMilliseconds(20);
}
