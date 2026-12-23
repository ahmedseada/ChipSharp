// A potentiometer sets an LED's brightness: the Pro Micro reads the knob's voltage on an analog input and drives the
// LED with PWM, high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the
// USB console. Not yet tried on a real board.
//
// Wire the potentiometer's ends to VCC (5 V on the 5 V Pro Micro) and GND and its wiper to A0 (pin 18, ADC7), and an
// LED from D9 (Timer1's compare A, a PWM output at any frequency) through a 220 ohm resistor to GND. Adc.Read gives 0
// to 1023 for 0 to 5 V; Pwm.PulseMicroseconds sets how long D9 is high in each 1000 us period, the knob's share of it,
// in whole microseconds: Pwm.Duty would take a double, whose division the AVR does in software. No heap: numbers, and
// text printed straight away. Written before a terminal opens the USB port, the lines are dropped, as the Leonardo's
// Serial drops them: open it, then turn the knob. It is examples/pico-adc-pwm on the Pro Micro's pins.
//
// Build and flash it as examples/promicro-blink says, with ProMicroAdcPwm.dll; simulate it with the knob at 0 V, at
// 2.5 V from 0.4 s and at 5 V from 0.8 s:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroAdcPwm.hex --chip atmega32u4 --ms 1200 --adc A0=0V --adc A0=2.5V@400ms --adc A0=5V@800ms

using ChipSharp.Hardware;

const int Knob = 18;    // A0 (PF7, ADC7), the potentiometer's wiper: 0 to 5 V
const int Lamp = 9;     // D9 (PB5): the LED, Timer1's PWM output
const int Period = 1000;

Adc.Input(Knob);
Pwm.Output(Lamp, 1_000_000 / Period);   // 1000 periods a second: too fast to see the LED blink
var shown = -1000;
while (true)
{
    var reading = Adc.Read(Knob);                       // 0 to 1023
    Pwm.PulseMicroseconds(Lamp, reading * Period / 1023);   // 0 (off) to the whole period (fully on)
    var millivolts = reading * 5000 / 1024;
    if (millivolts >= shown + 100 || millivolts <= shown - 100)
    {
        Console.WriteLine($"knob {millivolts / 1000}.{millivolts % 1000:D3} V, LED {reading * 100 / 1023}%");
        shown = millivolts;
    }

    Timing.DelayMilliseconds(20);
}
