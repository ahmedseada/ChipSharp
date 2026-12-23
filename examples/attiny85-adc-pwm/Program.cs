// A potentiometer sets an LED's brightness: the ATtiny85 reads the knob's voltage on an analog input and drives the LED
// with PWM, high for as much of each period as the knob is turned up.
// Not yet tried on a real chip. Not yet tried on a real board.
//
// The knob's wiper on PB2 (ADC1), its ends on 5V and GND; the LED on PB1 (Timer1's OC1A), through a 330 ohm resistor
// to GND. Both pins are free on the Digispark too (PB1 is its LED, P1), so the same program builds for both targets:
// "attiny85", the chip on its own at 8 MHz, and "digispark" at 16.5 MHz. Adc.Read gives 0 to 1023 for 0 to 5 V, and
// that reading is the pulse, in microseconds, of a period of about 1024 us (977 Hz): 0 is off, 1023 fully on. Whole
// microseconds need no arithmetic: Pwm.Duty would take a double, whose division alone takes kilobytes of the chip's 8
// (the avr25 core has no multiply). For the same reason the program prints nothing: a console line would take the
// Digispark past its 6012 bytes. No heap.
//
// Build and flash it as examples/attiny85-blink (or examples/digispark-blink) says, with Attiny85AdcPwm.dll; simulate
// it with the knob at 0 V, at 2.5 V from 0.4 s and at 5 V from 0.8 s:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85AdcPwm.hex --chip attiny85 --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85AdcPwm.hex --chip attiny85 --board digispark --ms 1200 --adc PB2=0V --adc PB2=2.5V@400ms --adc PB2=5V@800ms

using ChipSharp.Hardware;

const int Knob = 2;         // PB2 (ADC1): the potentiometer's wiper, 0 to 5 V
const int Lamp = 1;         // PB1 (OC1A): the LED
const int Frequency = 977;  // Hz: a period of about 1024 us, a microsecond for each step of the reading

Adc.Input(Knob);
Pwm.Output(Lamp, Frequency);    // too fast to see the LED blink
while (true)
{
    Pwm.PulseMicroseconds(Lamp, Adc.Read(Knob));    // 0 (off) to 1023 us (fully on)
    Timing.DelayMilliseconds(20);
}
