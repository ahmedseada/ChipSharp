// A potentiometer sets the brightness of the nRF52840 SuperMini's own LED: the program reads the knob's voltage on an
// analog input (the SAADC) and drives the LED with PWM (PWM0), high for as much of each millisecond as the knob is turned
// up. Each change of 0.1 V or more goes to the console (UARTE0, P0.06 at 115200 baud, through a USB-UART adapter):
//
//   knob 1.650 V, LED 50%
//
// Wiring (the board's pins, the Pro Micro's names in brackets):
//   the potentiometer's ends to VCC (3.3 V) and GND, its wiper to P0.02 (D19, A1): AIN0
// The LED is the board's own, on P0.15: the nRF52840's PWM goes to any pin, so it needs no wiring. No heap: numbers, and
// text printed straight away.
//
// It is examples\pico-adc-pwm with the SuperMini's pins: the portable API alone.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840AdcPwm.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840AdcPwm.dll -t nrf52840-supermini (see README.md)

using System;
using ChipSharp.Hardware;

const int Knob = 2;     // P0.02: AIN0, 0 to 3.3 V
const int Lamp = 15;    // P0.15: the board's LED, lit while high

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
